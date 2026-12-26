using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using Page=UglyToad.PdfPig.Content.Page;

namespace QuickGloss {
    internal sealed partial class PdfSource {
        static bool LegendStart(Line line) {
            var m=captionStart.Match(line.Text);
            return m.Success && line.Box.Left<.24 && Regex.IsMatch(line.Text.Substring(m.Length),@"^\s*[|｜]");
        }
        // Some journals put a two-column legend BEFORE the figure page.
        // A reference such as "Fig. 2a)" is not a caption marker.
        string EdgeLegend(int page,bool previous,CancellationToken token) {
            if(page<1 || page>Count) return null;
            try {
                var p=pdf.GetPage(page);
                if(previous && (p.Paths.Count>110 || p.NumberOfImages>1) &&
                    p.Letters.Count(l=>l.Value==" ")<320) return null;
                var edge=p.Letters.Where(l=>previous?l.StartBaseLine.Y<p.Height*.42:l.StartBaseLine.Y>p.Height*.77).ToList();
                if(edge.Count>20000) return null;
                var hits=BuildLines(edge,p.Width,p.Height,token,false).Where(LegendStart).ToList();
                if(hits.Count==1) return captionStart.Match(hits[0].Text).Groups["label"].Value;
            } catch(OperationCanceledException) {throw;} catch(Exception) {token.ThrowIfCancellationRequested();}
            return null;
        }
        // A caption can occupy a horizontal band across BOTH columns. Resolve
        // its reading order separately so the first line is not a heading
        // and a short second column never joins the preceding article text.
        static void LegendBand(Line start,List<Line> lines,double width,double height,ArticleFigure figure) {
            var block=new List<Line>();
            double end=start.Box.Bottom;
            foreach(var l in lines.OrderBy(s=>s.Box.Top)) {
                if(l.Box.Bottom<start.Box.Top+.002 || l.Box.Top<start.Box.Top-.005) continue;
                if(l.Box.Top>end+.011 || l.Box.Top>.951 || (l!=start && LegendStart(l))) break;
                if(l.Size>start.Size*1.14 || l.Figure!=null) continue;
                block.Add(l);end=Math.Max(end,l.Box.Bottom);
            }
            if(!block.Contains(start)) return;
            var ordered=block.OrderBy(l=>l.Box.Left>=.49?1:0).ThenBy(l=>l.Y).ThenBy(l=>l.Left);
            var txt=new StringBuilder();
            Rect bounds=start.Box;
            foreach(var l in ordered) {
                AppendLine(txt,l.Text);bounds.Union(l.Box);
            }
            var others=new HashSet<Line>(block);others.Remove(start);
            lines.RemoveAll(others.Contains);
            start.Text=txt.ToString(); start.Figure=figure;start.Level=0;
            start.Box=bounds;start.Left=bounds.Left*width;start.Right=.99*width;
            start.IsBand=true;
        }
        static bool JournalFrame(List<Line> lines) {
            return lines.Any(l=>l.Box.Top<.061 && Regex.IsMatch(l.Text,@"(?i)(?:doi.org/|doi:\s*)10\.")) &&
                lines.Any(l=>l.Box.Top<.061 && l.Box.Left<.35 && l.Text.Length<75);
        }
        static void TrimByline(List<Line> lines) {
            var received=lines.FirstOrDefault(l=>l.Box.Left<.25 && l.Box.Top<.45 &&
                Regex.IsMatch(l.Text,@"(?i)^(?:Received|Accepted|Published online)\s*:"));
            if(received==null) return;
            var body=lines.FirstOrDefault(l=>l.Box.Left>.22 && l.Box.Left<.46 && l.Box.Width>.44 &&
                l.Size>=9.8 && l.Box.Top>=received.Box.Top+.02 && l.Text.Length>=44);
            if(body==null || body.Box.Top-received.Box.Top>.26) return;
            var byline=lines.Where(l=>l.Box.Top>=received.Box.Top-.014 && l.Box.Bottom<body.Box.Top+.001).ToList();
            if(byline.Count(l=>Regex.IsMatch(l.Text,@"^[\d,¹²³⁴⁵⁶⁷⁸⁹⁰ ]+$"))>=3)
            {
                lines.RemoveAll(byline.Contains);
                var address=lines.FirstOrDefault(l=>l.Box.Top>.82 && l.Size<8 && l.Box.Width>.41 &&
                    Regex.IsMatch(l.Text,@"^(?:[¹1]|\d+\s)*(?:Department|Institute|School|University|Center|Faculty)\b"));
                lines.RemoveAll(l=>l.Box.Top<.14 && (l.Text.Contains("doi.org/") || l.Box.Top<.075 && l.Box.Left<.15 && l.Size>13 && l.Text.Length<35 && lines.Any(t=>t.Box.Top>.08 && t.Box.Top<received.Box.Top && t.Size>l.Size)) ||
                    (address!=null && l.Box.Top>=address.Box.Top && l.Size<8));
            }
        }
        bool ReadPlate(Page page,List<Line> lines,double header,CancellationToken token) {
            var captions=lines.Where(LegendStart).OrderBy(l=>l.Box.Top).ToArray();
            bool dense=(page.Paths.Count>120 || page.NumberOfImages>=3) && lines.Count(l=>l.Text.Length<=16)>40;
            if(!dense && captions.Length==0) {
                dense=(page.Paths.Count>110 || page.NumberOfImages>=3) && lines.Count(l=>l.Text.Length>=44)<24;
                if(!dense) return false;
            }
            var art=new Artwork(page,header,token);
            double width=page.Width,height=page.Height;
            var local=captions.LastOrDefault(l=>l.Box.Top>.205);
            var body=lines.Where(l=>l.Box.Width>.28 && (l.Box.Left<.15 || l.Box.Left>.46 && l.Box.Left<.59) && l.Text.Length>=40 && l.Box.Top>.045 && l.Box.Bottom<.945 &&
                (local==null || l.Box.Bottom<local.Box.Top-.001)).ToList();
            bool found=false;
            if(local!=null) {
                // A single raster immediately above the caption is independent
                // of which text column contains the caption's first word.
                var images=art.Pictures.Where(p=>p.Width>.28 && p.Height>.10 && p.Top>.025 &&
                    Math.Abs(p.Bottom-local.Box.Top)<.022 && Math.Abs(p.Left+p.Right-1)<.18).ToList();
                if(images.Count==1 && !body.Any(l=>Artwork.Inside(images[0],l.Box)) &&
                    !art.Pictures.Any(p=>p.Width>.08 && p.Height>.06 && p!=images[0] &&
                        p.Bottom<local.Box.Top+.01 && !Artwork.Inside(images[0],p))) {
                    var area=images[0];area.Inflate(.005,.003);
                    var label=captionStart.Match(local.Text).Groups["label"].Value;
                    var f=EmbeddedArt(label,area,width,height);
                    lines.RemoveAll(l=>l!=local && Artwork.Inside(area,l.Box));
                    LegendBand(local,lines,width,height,f);
                    found=true;
                }
            }
            if(!found && local!=null && captions.Length==1 && body.Count<4 &&
                (lines.Any(l=>l.Box.Left>.48 && l.Box.Left<.61 && Math.Abs(l.Box.Top-local.Box.Top)<.005 &&
                    l.Text.Length>12 && !captionStart.IsMatch(l.Text)) || local.Box.Width>.65 || Regex.IsMatch(local.Text,@"(?i)see next page"))) {
                // The vertical rule in the caption and a second legend column
                // anchor the full panel group, even if the PDF encodes each
                // subplot as an independent bitmap or just a few vector paths.
                double ceiling=Math.Max(.051,header+.002);
                var whole=new Rect(.022,ceiling,.956,local.Box.Top-.002-ceiling);
                var objects=art.Pictures.Concat(art.Paths).Where(p=>Artwork.Inside(whole,p) &&
                    p.Width<.92 && p.Height<whole.Height+.02).ToList();
                if(objects.Count>=2 && objects.Min(p=>p.Left)<.40 && objects.Max(p=>p.Right)>.60 &&
                    art.Strong(whole) && !lines.Any(l=>l.Box.Top<local.Box.Top && l.Box.Left>.46 &&
                        captionStart.IsMatch(l.Text) && l.Text.Contains("|"))) {
                    var f=EmbeddedArt(captionStart.Match(local.Text).Groups["label"].Value,whole,width,height);
                    lines.RemoveAll(l=>l!=local && Artwork.Inside(whole,l.Box));
                    LegendBand(local,lines,width,height,f);
                    found=true;
                }
            }
            if(!found && dense && captions.Length<=1) {
                // Protect short paragraphs above or below a multi-panel plate.
                var topText=body.Where(l=>l.Box.Top<.285).ToList();
                var bottomText=body.Where(l=>l.Box.Top>.72).ToList();
                double top=Math.Max(.051,header+.002);
                if(topText.Count>=2) top=Math.Max(top,topText.Max(l=>l.Box.Bottom)+.004);
                double bottom=local==null?.945:local.Box.Top-.002;
                if(local==null && bottomText.Count>=2) {
                    bottom=bottomText.Min(l=>l.Box.Top)-.004;
                    var nearby=lines.Where(l=>l.Box.Top>bottom-.027 && l.Box.Bottom<=bottom+.004 &&
                        l.Box.Width>.18 && l.Text.Length>22).ToList();
                    if(nearby.Count>0) bottom=nearby.Min(l=>l.Box.Top)-.004;
                }
                if(bottom>top+.32) {
                    var area=new Rect(.024,top,.952,bottom-top);
                    var interior=lines.Where(l=>Artwork.Inside(area,l.Box)).ToList();
                    if(!interior.Any(l=>l.Figure!=null) && body.Count(l=>Artwork.Inside(area,l.Box))<=1 &&
                        art.Strong(area) && (interior.Count(l=>l.Text.Length<12)>28 || art.Pictures.Count>3)) {
                        string label=local==null?null:captionStart.Match(local.Text).Groups["label"].Value;
                        if(local==null) {
                            var before=EdgeLegend(page.Number-1,true,token);
                            var after=EdgeLegend(page.Number+1,false,token);
                            if(before!=null && after==null) label=before+" · 图注见上一页";
                            else if(after!=null && (before==null || bottomText.Count>=2)) label=after+" · 图注见下一页";
                        }
                        if(label!=null) {
                            var f=EmbeddedArt(label,area,width,height);
                            var hidden=new HashSet<Line>(interior);
                            lines.RemoveAll(l=>hidden.Contains(l) && l!=local);
                            if(local!=null) LegendBand(local,lines,width,height,f);
                            else {
                                var figure=new Line{Figure=f,IsBand=true,Text="",Y=top*height,Box=area,
                                    Size=10,Left=area.Left*width,Right=area.Right*width};
                                lines.Insert(lines.TakeWhile(l=>l.Y<figure.Y).Count(),figure);
                            }
                            found=true;
                        }
                    }
                }
            }
            foreach(var marker in captions) {
                if(!lines.Contains(marker) || marker.Figure!=null) continue;
                if(marker.Box.Top<.12 || page.Paths.Count<20 && page.NumberOfImages==0)
                    LegendBand(marker,lines,width,height,null);
            }
            return found;
        }
    }
}
