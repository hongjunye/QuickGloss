using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using UglyToad.PdfPig.Content;

namespace QuickGloss {
    internal sealed partial class PdfSource {
        // Caption coordinates describe text, not the width of the artwork. Use
        // painted objects on the same page as independent evidence. No image
        // decoding, screen capture, per-publisher coordinates or PDF mutation.
        sealed class Artwork {
            internal readonly List<Rect> Pictures=new List<Rect>(),Paths=new List<Rect>();
            internal readonly double Ceiling;
            internal Artwork(Page page,double header,CancellationToken token) {
                Ceiling=header>0?Math.Min(.14,header+.005):.014;
                double w=page.Width,h=page.Height;
                Func<UglyToad.PdfPig.Core.PdfRectangle,Rect> project=r=>{
                    var b=new Rect(new Point(r.Left/w,1-r.Top/h),new Point(r.Right/w,1-r.Bottom/h));
                    b.Intersect(new Rect(0,0,1,1));
                    return b;
                };
                // Some PDFs have valid text but unsupported image streams. A
                // broken graphic must not prevent reading the rest of the page.
                try {
                    foreach(var img in page.GetImages().Take(1024)) {
                        token.ThrowIfCancellationRequested();
                        var b=project(img.BoundingBox);
                        if(!b.IsEmpty && b.Width>.012 && b.Height>.009 && b.Width*b.Height<.91) Pictures.Add(b);
                    }
                } catch(OperationCanceledException) {throw;} catch(Exception) {Pictures.Clear();}
                try {
                    foreach(var path in page.Paths.Take(50000)) {
                        if(path.IsClipping || (!path.IsStroked && !path.IsFilled)) continue;
                        token.ThrowIfCancellationRequested();
                        var bounds=path.GetBoundingRectangle();
                        if(!bounds.HasValue) continue;
                        var b=project(bounds.Value);
                        if(b.IsEmpty || b.Width*b.Height>.70 || b.Width>.965 || b.Height>.95) continue;
                        Paths.Add(b);
                    }
                } catch(OperationCanceledException) {throw;} catch(Exception) {Paths.Clear();}
            }
            internal static bool Inside(Rect outer,Rect item) {
                return !item.IsEmpty && outer.Contains(item.Left+item.Width*.5,item.Top+item.Height*.5);
            }
            internal bool Strong(Rect area) {
                if(area.IsEmpty || area.Width<.14 || area.Height<.05) return false;
                int paths=0;
                double surface=0;
                Rect extent=Rect.Empty;
                foreach(var p in Pictures) if(Inside(area,p)) {
                    extent.Union(p); surface+=p.Width*p.Height;
                }
                foreach(var p in Paths) if(Inside(area,p)) {
                    extent.Union(p); paths++;
                }
                return (paths>=36 || surface>.025) && extent.Width>.145 && extent.Height>.046;
            }
            // Sparse vector plots can be one connected path. A complete
            // frame, two axes and a contained trace are independent of the
            // amount of text or the number of rules in a preceding table.
            internal bool HasPlot(Rect area) {
                if(area.IsEmpty || area.Height<.08 || area.Width<.23) return false;
                var marks=Paths.Where(b=>Inside(area,b)).Take(128).ToList();
                if(marks.Count<4) return false;
                foreach(var box in marks.Where(p=>p.Width>area.Width*.56 && p.Height>.07 &&
                        p.Height>area.Height*.42 && p.Top>=area.Top-.002 && p.Bottom<=area.Bottom &&
                        p.Left>=area.Left-.003 && p.Right<=area.Right+.003)) {
                    if(!marks.Any(p=>p.Width<.009 && Math.Abs(p.Left-box.Left)<.006 &&
                            p.Height>box.Height*.70 && Math.Abs(p.Bottom-box.Bottom)<.007)) continue;
                    if(!marks.Any(p=>p.Height<.006 && Math.Abs(p.Bottom-box.Bottom)<.006 &&
                            p.Width>box.Width*.7 && Math.Abs(p.Right-box.Right)<.008)) continue;
                    if(marks.Any(p=>p.Width>box.Width*.45 && p.Height>box.Height*.26 &&
                            p.Width<box.Width*.993 && p.Top>=box.Top && p.Bottom<=box.Bottom+.001 &&
                            p.Left>=box.Left && p.Right<=box.Right+.001)) return true;
                }
                return false;
            }
            internal Rect Framed(Line title) {
                // A framed abstract often consists of four separate border strokes,
                // small bitmaps and labels; cutting around a single bitmap loses panels.
                foreach(var b in Pictures.Concat(Paths).Where(r=>r.Top>=title.Box.Bottom-.003 &&
                    r.Top<title.Box.Bottom+.048 && Math.Abs(r.Left-title.Box.Left)<.045 && r.Width>.21)) {
                    double bottom=b.Bottom;
                    if(b.Height<.005) {
                        var edge=Paths.Where(p=>Math.Abs(p.Top-b.Top)<.005 && Math.Abs(p.Left-b.Left)<.006 &&
                            p.Height>.105 && p.Width<.006).OrderByDescending(p=>p.Height).FirstOrDefault();
                        bottom=edge.Bottom;
                        if(!Paths.Any(p=>Math.Abs(p.Bottom-bottom)<.006 && Math.Abs(p.Left-b.Left)<.006 &&
                            Math.Abs(p.Width-b.Width)<.012)) continue;
                    }
                    if(bottom<=b.Top+.10) continue;
                    return new Rect(b.Left-.005,b.Top-.005,b.Width+.010,bottom-b.Top+.010);
                }
                return Rect.Empty;
            }
            // Some vector charts consist of a few paths and a bounding
            // rectangle. Other publishers draw the frame with separate rules.
            internal Rect Panel(Line caption,List<Line> text) {
                double y=caption.Box.Top,x=caption.Box.Left;
                var boxes=Paths.Where(p=>p.Width>.25 && p.Height>.072 && p.Height<.76 &&
                    p.Bottom<=y+.001 && p.Bottom>=y-.034 && Math.Abs(p.Left-x)<.065 && p.Width<.88)
                    .OrderByDescending(p=>p.Width*p.Height).ToList();
                foreach(var line in Paths.Where(p=>p.Height<.005 && p.Width>.4 && p.Bottom<=y && p.Bottom>y-.022 &&
                    Math.Abs(p.Left+p.Width/2-.5)<.06 && x<.23)) {
                    var top=Paths.Where(p=>p.Height<.005 && Math.Abs(p.Left-line.Left)<.004 &&
                        Math.Abs(p.Right-line.Right)<.004 && line.Top-p.Top>.08 && line.Top-p.Top<.43)
                        .OrderBy(p=>p.Top).FirstOrDefault();
                    if(top.Width>0) boxes.Add(new Rect(top.Left,top.Top,line.Width,line.Bottom-top.Top));
                }
                foreach(var b in boxes) {
                    if(Pictures.Any(p=>Inside(b,p) && p.Width>.13)) continue;
                    // Searchable program listings often have just one
                    // filled background and its outline.
                    bool listing=b.Width>.46 && b.Height>.14 &&
                        text.Count(l=>Inside(b,l.Box) && l.Size<caption.Size*.93)>=6;
                    if(!listing && Paths.Count(p=>Inside(b,p))<5 &&
                        !(Paths.Any(p=>p.Height<.004 && Math.Abs(p.Top-b.Top)<.003 && Math.Abs(p.Width-b.Width)<.004 && Math.Abs(p.Left-b.Left)<.004) &&
                          Paths.Any(p=>p.Height<.004 && Math.Abs(p.Bottom-b.Bottom)<.003 && Math.Abs(p.Width-b.Width)<.004 && Math.Abs(p.Left-b.Left)<.004))) continue;
                    var area=b;area.Inflate(.007,.012);
                    area.Intersect(new Rect(0,0,1,y-.002));
                    if(!area.IsEmpty) return area;
                }
                return Rect.Empty;
            }
            internal Rect CenteredImage(Line first) {
                // A centred, stand-alone number below a raster is not a right column.
                double center=first.Box.Left+first.Box.Width*.5;
                if(Math.Abs(center-.5)>.10 || first.Box.Width>.24) return Rect.Empty;
                var nearby=Pictures.Where(p=>first.Box.Top-p.Bottom>=-.002 && first.Box.Top-p.Bottom<.05 &&
                    p.Width>.24 && p.Height>.065 && Math.Abs(p.Left+p.Width*.5-center)<.095).ToArray();
                if(nearby.Length!=1) return Rect.Empty;
                var b=nearby[0];
                var band=new Rect(.005,Math.Max(0,b.Top),.99,b.Height);
                if(Pictures.Any(p=>p!=b && Inside(band,p) && !b.Contains(p) && p.Width*p.Height>.002) ||
                   Paths.Count(p=>Inside(band,p) && !Inside(b,p))>8) return Rect.Empty;
                b.Inflate(.005,.005);
                return b;
            }
            internal Rect Beside(Line cap,List<Line> lines) {
                bool right=cap.Box.Left>.52;
                if(!right && (cap.Box.Right>.445 || cap.Box.Left>.22)) return Rect.Empty;
                double left=right?.012:cap.Box.Right+.012,edge=right?cap.Box.Left-.008:.988;
                double top=Math.Max(Ceiling,cap.Box.Top-.024);
                double bottom=lines.Where(l=>l!=cap && l.Box.Top>cap.Box.Top+.04 &&
                    l.Box.Left>=left-.008 && l.Box.Left<edge-.075 &&
                    (captionStart.IsMatch(l.Text) || (Prose(l) && l.Size>=cap.Size*.94 && l.Box.Width>.255)))
                    .Select(l=>l.Box.Top-.008).DefaultIfEmpty(.948).Min();
                if(bottom-top<.16 || edge-left<.22) return Rect.Empty;
                var region=new Rect(left,top,edge-left,bottom-top);
                if(!Strong(region)) return Rect.Empty;
                var start=new Rect(left,top,edge-left,Math.Min(.155,region.Height));
                // The centre of a tall chart lies far below its title. A frame
                // or raster that actually starts beside the caption also counts.
                if(!Strong(start) && !Pictures.Concat(Paths).Any(b=>region.Contains(b) && b.Width>.18 &&
                    b.Height>.11 && b.Top<=cap.Box.Top+.06)) return Rect.Empty;
                // A neighbouring figure with a caption of its own belongs to its column.
                if(lines.Any(l=>l!=cap && captionStart.IsMatch(l.Text) && l.Box.Left>=left &&
                    l.Box.Left<edge && Math.Abs(l.Box.Top-bottom)<.024)) return Rect.Empty;
                return region;
            }
        }
        static readonly Regex nextLegend=new Regex(@"(?i)(?:legend|caption|description|figure)\s+(?:is\s+)?(?:on\s+)?(?:the\s+)?(?:next|following)\s+page|图注见下页");
        static readonly Regex abstractLabel=new Regex(@"(?i)^(?:graphical abstract|visual abstract|图形摘要|图文摘要)\s*[:：]?$");
        string AdjacentLabel(Page page,bool explicitHint,bool fullRaster,CancellationToken stop) {
            if(page.Number>=Count) return null;
            try {
                var next=pdf.GetPage(page.Number+1);
                if(next.Letters.Count>45000) return null;
                var glyphs=next.Letters.Where(g=>explicitHint || g.StartBaseLine.Y>next.Height*.81).ToList();
                foreach(var band in Baselines(glyphs,stop)) {
                    if(band.Glyphs.Count==0) continue;
                    var line=MakeLine(band.Glyphs.OrderBy(g=>g.StartBaseLine.X).ToList(),next.Width,next.Height,band.Y,false);
                    if(line==null) continue;
                    var match=captionStart.Match(line.Text);
                    if(!match.Success) continue;
                    string rest=line.Text.Substring(match.Length);
                    // A web printout may place a title-style caption (without a
                    // colon or period) at the top of the next sheet.
                    if(explicitHint || Regex.IsMatch(rest,@"^\s*[.：:。|｜、—–]") ||
                        (fullRaster && line.Box.Top<.13 && Regex.IsMatch(rest,@"^\s+[A-Z][a-z]{2,}\b")))
                        return match.Groups["label"].Value;
                }
            } catch(OperationCanceledException) {throw;} catch(Exception) {return null;}
            return null;
        }
        static ArticleFigure EmbeddedArt(string label,Rect area,double width,double height) {
            area.Intersect(new Rect(0,0,1,1));
            var figure=new ArticleFigure{Label=label,Crop=area,
                Height=Math.Max(110,Math.Min(510,460*area.Height*height/(area.Width*width)))};
            figure.Set(null,"正在载入原图…");
            return figure;
        }
        static void InlinePictures(Page page,List<Line> lines,Artwork art) {
            // No captions at all. Only promote an isolated body-sized raster
            // between text blocks. Leave backgrounds, scans and small badges alone.
            if(!lines.Any(Prose)) return;
            int index=0;
            foreach(var image in art.Pictures.OrderBy(b=>b.Top)) {
                if(index>=12 || image.Top<Math.Max(.07,art.Ceiling) || image.Bottom>.96 ||
                    image.Width<.28 || image.Height<.105 || image.Width*image.Height<.054 ||
                    lines.Any(l=>Artwork.Inside(image,l.Box) || (l.Figure!=null && l.Box.IntersectsWith(image)))) continue;
                if(!lines.Any(l=>l.Box.Top>=image.Bottom-.002 && Prose(l)) ||
                    !lines.Any(l=>l.Box.Bottom<=image.Top+.002)) continue;
                var area=image;
                area.Inflate(.003,.003);
                var heading=lines.LastOrDefault(l=>l.Figure==null && l.Box.Bottom<=image.Top+.002 &&
                    image.Top-l.Box.Bottom<.04 && l.Box.Left<=image.Left+.03 &&
                    Regex.IsMatch(l.Text,@"(?i)^(?:(?:Extended Data|Supplementary)\s+)?(?:Table|表)\s*[A-Z]?\d{1,3}\s*[|｜.:：]"));
                if(heading!=null && !lines.Any(l=>l.Box.Top>heading.Box.Bottom && l.Box.Bottom<image.Top)) {
                    var label=Regex.Match(heading.Text,@"(?i)^.*?(?:Table|表)\s*[A-Z]?\d{1,3}").Value;
                    heading.Figure=EmbeddedArt(label,area,page.Width,page.Height);
                    heading.Figure.TableImage=true;heading.Level=0;
                    continue;
                }
                var item=new Line{Text="",Box=image,Left=image.Left*page.Width,Right=image.Right*page.Width,
                    Y=image.Top*page.Height,Size=10,Figure=EmbeddedArt("插图 "+(++index),area,page.Width,page.Height)};
                int before=lines.FindIndex(l=>l.Y>item.Y);
                lines.Insert(before<0?lines.Count:before,item);
            }
        }
        bool WholeArtwork(Page page,List<Line> lines,Artwork art,CancellationToken stop) {
            var hint=lines.FirstOrDefault(l=>l.Box.Top>.65 && nextLegend.IsMatch(l.Text));
            if(hint==null && art.Paths.Count<150 && art.Pictures.Count==0) return false;
            if(lines.Count(l=>Prose(l) && l.Box.Width>.30 && l.Box.Height>.008)>1) return false;
            var region=new Rect(.007,art.Ceiling,.986,(hint==null?.964:hint.Box.Top-.005)-art.Ceiling);
            if(!art.Strong(region)) return false;
            // A single self-contained raster on a continuation page can
            // sit below a bitmap masthead. Keep vector overlays if present.
            var large=art.Pictures.Where(p=>p.Width>.32 && p.Height>.52 && p.Top>.07 && p.Bottom<.94).ToArray();
            if(large.Length==1 && !art.Pictures.Any(p=>p!=large[0] && p.Bottom>.08 && !Artwork.Inside(large[0],p)) &&
                !lines.Any(l=>l.Box.Top>.08 && l.Box.Bottom<.93 && !Artwork.Inside(large[0],l.Box)) &&
                !art.Paths.Any(p=>p.Top>.08 && p.Bottom<.93 && !Artwork.Inside(large[0],p))) {
                region=large[0];region.Inflate(.006,.006);
            }
            var full=art.Pictures.Where(p=>p.Width>.44 && p.Height>.58 && p.Top>.02 && p.Bottom<.98).ToList();
            bool single=full.Count==1 && !lines.Any(l=>l.Text.Length>6 && l.Box.Top>.05 && l.Box.Bottom<.96);
            string label=AdjacentLabel(page,hint!=null,single,stop);
            if(single && label!=null && hint==null && !art.Paths.Any(r=>r.Width>.04 && r.Height>.04 &&
               !Artwork.Inside(full[0],r)) && !art.Pictures.Any(r=>r!=full[0] && r.Width>.07 && !Artwork.Inside(full[0],r))) {
                region=full[0];region.Inflate(.005,.005);
            }
            if(label==null && hint==null) return false;
            var figure=EmbeddedArt((label??"插图")+" · 图注见下一页",region,page.Width,page.Height);
            // Keep the original caption at its original position for selection,
            // translation, page navigation and export. Never duplicate it.
            lines.RemoveAll(l=>l==hint || Artwork.Inside(region,l.Box));
            lines.Insert(0,new Line{Text="",Box=region,Left=region.Left*page.Width,Right=region.Right*page.Width,
                Y=region.Top*page.Height,Size=10,Figure=figure});
            return true;
        }
    }
}
