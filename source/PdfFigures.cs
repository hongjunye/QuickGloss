using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickGloss {
    internal sealed partial class PdfSource {
        // Geometry stays in normalized top-left page coordinates. Use the original
        // page renderer so vector paths, inset rasters and panel letters stay together.
        static readonly Regex captionStart=new Regex(
            @"^(?<label>(?:(?:Supplementary\s+|Extended Data\s+)?Fig(?:ure)?\.?\s*|图\s*|(?:Prompt|Listing)\s+(?=\d{1,3}[:：]))[A-Z]?\d{1,3}[a-z]?)(?=\s|[.：:。|｜、—–]|$)",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static bool Prose(Line line) {
            return line.Figure!=null || (line.Text.Length>=32 && line.Box.Width>.19 &&
                Regex.IsMatch(line.Text,@"[a-zA-Z]{3}\s+[a-zA-Z]{2}|[\u3400-\u9fff]{6}"));
        }
        void DetectFigures(UglyToad.PdfPig.Content.Page page,List<Line> lines,double width,double height,CancellationToken token,bool rotated,double header) {
            if(lines.Count>4000) return;
            var captions=lines.Where(l=>l.Figure==null && captionStart.IsMatch(l.Text)).Take(32).ToArray();
            var graphical=lines.FirstOrDefault(l=>abstractLabel.IsMatch(l.Text));
            if(captions.Length==0 && graphical==null && page.Paths.Count<150 && page.NumberOfImages==0) return;
            var art=new Artwork(page,header,token);
            if(graphical!=null) {
                var frame=art.Framed(graphical);
                // Web print styles can leave a rule and a generous margin
                // between the graphical abstract heading and a single raster.
                if(frame.IsEmpty) {
                    var nearby=art.Pictures.Where(b=>b.Top>=graphical.Box.Bottom-.002 &&
                        b.Top<graphical.Box.Bottom+.098 && b.Width>.25 && b.Height>.14 &&
                        (Math.Abs(b.Left-graphical.Box.Left)<.05 || Math.Abs(b.Left+b.Width/2-.5)<.06)).ToList();
                    if(nearby.Count==1 && !lines.Any(l=>l!=graphical && l.Box.Top>=graphical.Box.Bottom &&
                        l.Box.Top<nearby[0].Bottom && l.Box.Right>nearby[0].Left && l.Box.Left<nearby[0].Right &&
                        l.Text.Length>3)) {
                        frame=nearby[0]; frame.Inflate(.004,.004);
                    }
                }
                if(!frame.IsEmpty) {
                    graphical.Figure=EmbeddedArt("图形摘要",frame,width,height);
                    graphical.Level=0;
                    lines.RemoveAll(l=>l!=graphical && Artwork.Inside(frame,l.Box));
                }
            }
            if(captions.Length==0) {
                if(lines.Any(l=>l.Figure!=null)) return;
                if(graphical==null && !WholeArtwork(page,lines,art,token)) InlinePictures(page,lines,art);
                return;
            }
            foreach(var first in captions) {
                token.ThrowIfCancellationRequested();
                if(!lines.Contains(first)) continue;
                var match=captionStart.Match(first.Text);
                if(first.Figure!=null || first.Box.Left>.84 ||
                    Regex.IsMatch(first.Text.Substring(match.Length),@"(?i)^\s+(?:shows?|illustrates?|demonstrates?|compares?|depicts?|presents?|summarizes?|provides?|indicates?|is|was|and|in)\b")) continue;
                var raster=art.CenteredImage(first);
                bool centered=Math.Abs(first.Box.Left+first.Box.Width*.5-.5)<.09 && first.Box.Width<.21;
                var side=Rect.Empty;
                if(!centered && first.Box.Top<.44 && (first.Box.Top<.20 || first.Box.Left>.55) &&
                    !art.Strong(new Rect(.01,0,.98,Math.Max(.001,first.Box.Top-.012))))
                    side=art.Beside(first,lines);
                if(first.Box.Top<.105 && side.IsEmpty) continue;
                // Require a physical gap above a caption. A body reference starting
                // with "Figure 2 shows ..." must not turn the preceding text into art.
                bool right=!centered && first.Box.Left>=.48;
                // Paired charts often have no prose in either column. Establish
                // the gutter from the two captions before consuming either one.
                bool peer=captions.Any(l=>l!=first && l.Box.Top>.055 && l.Box.Left>=.492 && l.Box.Width>.18 &&
                    l.Box.Left>=first.Box.Right-.003 && Math.Abs(l.Box.Top-first.Box.Top)<.25 &&
                    art.Strong(new Rect(.50,Math.Max(0,l.Box.Top-.38),.49,Math.Min(.38,l.Box.Top))));
                bool single=right || (first.Box.Right<.525 && first.Box.Left<.22 &&
                    (peer || lines.Count(l=>l.Box.Left>=.48 && l.Box.Top<first.Box.Bottom+.04 &&
                        l.Box.Bottom>first.Box.Top-.24 && Prose(l))>=2));
                // A short caption can sit below a full-width flowchart.
                // Text in its right-hand boxes looks just like a column.
                // Require a real enclosing frame and nested drawn nodes.
                if(single && !right && first.Box.Left<.235 && Regex.IsMatch(first.Text.Substring(match.Length),@"^\s*[.:：]")) {
                    var frame=art.Paths.Where(p=>p.Width>.53 && p.Width<.89 && p.Height>.16 && p.Height<.76 &&
                        Math.Abs(p.Left-first.Box.Left)<.025 && p.Bottom<first.Box.Top+.001 &&
                        p.Bottom>first.Box.Top-.032 && p.Right>.70).OrderByDescending(p=>p.Width*p.Height).FirstOrDefault();
                    if(frame.Width>0 && art.Paths.Where(p=>p.Height>.02 && p.Width>.055 && p.Width<frame.Width*.77 &&
                        frame.Contains(p)).Distinct().Take(4).Count()==4)
                        single=false;
                }
                double x1=right?.501:Math.Max(.017,first.Box.Left-.028);
                double x2=single&&!right?.497:Math.Min(.985,Math.Max(.94,first.Box.Right+.017));
                if(!single && first.Box.Left>.18) x1=Math.Min(.138,first.Box.Left-.025);
                if(centered) { x1=.018; x2=.982; }
                if(peer && single && !right) x2=Math.Max(x2,Math.Min(.5,first.Box.Right+.012));
                if(!side.IsEmpty) {
                    if(first.Box.Left>.5) {x1=first.Box.Left-.01;x2=.986;}
                    else {x1=.012;x2=first.Box.Right+.01;}
                }
                double bottom=first.Box.Top-.003;
                var above=lines.Where(l=>l!=first && l.Box.Bottom<=first.Box.Top+.002 &&
                    l.Box.Right>x1+.009 && l.Box.Left<x2-.009).ToList();
                double top=above.Where(l=>Prose(l) || (l.Box.Bottom<.08 && l.Text.Length>4 &&
                        !above.Any(t=>t!=l && Math.Abs(t.Y-l.Y)<l.Size*.4 && t.Text.Length>4 && t.Box.Left>=x1 && t.Box.Right<=x2)) ||
                    (!rotated && l.Level>0 && l.Text.Length>=10) || captionStart.IsMatch(l.Text))
                    .Select(l=>l.Box.Bottom+.006).DefaultIfEmpty(.062).Max();
                // Account for short final lines of a paragraph above the artwork.
                foreach(var shortLine in above.Where(l=>l.Box.Top>=top-.005 && l.Box.Top<top+.022 && l.Text.Length>=10 &&
                        endOfParagraph.IsMatch(l.Text) && l.Level==0)) top=Math.Max(top,shortLine.Box.Bottom+.006);
                var area=!side.IsEmpty?side:raster;
                var panel=Regex.IsMatch(first.Text.Substring(match.Length),@"^\s*[:：]") ||
                    (first.Box.Top>.91 || (!single && Regex.IsMatch(first.Text.Substring(match.Length),@"^\s*\.")))?
                    art.Panel(first,above):Rect.Empty;
                // A chart's inner frame often excludes both axis titles.
                // Do not crop a whole column down to a small plot rectangle.
                if(single && !panel.IsEmpty && first.Box.Top<=.91) {
                    if(panel.Width<first.Box.Width*.86) panel=Rect.Empty;
                    else if(panel.Left>x1 && panel.Left-x1<.04) panel=new Rect(x1,panel.Top,panel.Right-x1,panel.Height);
                }
                bool framed=false;
                if(area.IsEmpty && !panel.IsEmpty &&
                    !lines.Any(l=>l!=first && Artwork.Inside(panel,l.Box) && (l.Figure!=null || captionStart.IsMatch(l.Text))) &&
                    (top>panel.Top+.025 || !art.Strong(panel) || first.Box.Top>.91)) {
                    area=panel;framed=true;
                }
                if(Regex.IsMatch(match.Value,@"(?i)^(?:Prompt|Listing)") && !framed) continue;
                // Multiple panel labels and at least two rows of screenshots
                // are stronger evidence than prose inside a diagram.
                if(area.IsEmpty && !single && first.Box.Width>.46 && bottom>.43 &&
                    above.Count(l=>Regex.IsMatch(l.Text,@"^\([a-zA-Z]\)\s+"))>=2) {
                    double boundary=above.Where(l=>l.Figure!=null || captionStart.IsMatch(l.Text))
                        .Select(l=>l.Box.Bottom).DefaultIfEmpty(art.Ceiling).Max();
                    var panels=art.Pictures.Where(p=>p.Width>.12 && p.Height>.045 &&
                        p.Left>=x1-.02 && p.Right<=x2+.02 && p.Top>=boundary && p.Bottom<bottom).ToList();
                    if(panels.Count>=4 && panels.Max(p=>p.Bottom)>bottom-.07 &&
                        panels.Max(p=>p.Top)-panels.Min(p=>p.Top)>.15 &&
                        !above.Any(l=>l.Box.Top>=panels.Min(p=>p.Top) && l.Box.Width>.52 && Prose(l))) {
                        top=Math.Max(boundary,panels.Min(p=>p.Top)-.02);
                        area=new Rect(x1,top,x2-x1,bottom-top);
                    }
                }
                if(area.IsEmpty) {
                    if(Math.Abs(top-.062)<.0001 && above.Any(l=>l.Box.Top>.048 && l.Box.Top<.066 &&
                        l.Box.Bottom>.062 && l.Box.Bottom<.082 && l.Box.Width>.06)) top=.046;
                    // A plot can contain searchable words, rotated ticks, even
                    // complete sentences. Use the surrounding drawing density
                    // to distinguish these from actual paragraphs and headings.
                    double barrier=above.Where(l=>l.Figure!=null || captionStart.IsMatch(l.Text) ||
                        (l.Box.Width>.24 && l.Text.Length>=42 && l.Size>=first.Size*.93 && l.Box.Height>=first.Box.Height*.8) ||
                        (l.Level>0 && l.Box.Width>.24 && l.Size>first.Size*1.25))
                        .Select(l=>l.Box.Bottom+.004).DefaultIfEmpty(art.Ceiling).Max();
                    barrier=Math.Max(art.Ceiling,barrier);
                    if(bottom-barrier>.07 && top>barrier+.024 &&
                        art.Strong(new Rect(x1,barrier,x2-x1,top-barrier))) top=barrier;
                    foreach(var bitmap in art.Pictures)
                        if(bitmap.Top<top && bitmap.Bottom>top+.045 && bitmap.Bottom<=bottom+.002 && bitmap.Width>.17 &&
                            bitmap.Left>=x1-.02 && bitmap.Right<=x2+.02) top=Math.Min(top,bitmap.Top-.005);
                    top=Math.Max(top,art.Ceiling);
                    if(Math.Abs(top-.062)<.0001 && !above.Any(l=>l.Box.Bottom>.05 && l.Box.Bottom<.062))
                        top=Math.Max(.054,art.Ceiling);
                    // A short centred author line with researcher badges between a
                    // title and a teaser image is not a row of panel headings.
                    if(page.Number==1 && top<.18 && first.Box.Top<.45 && !single &&
                        above.Any(l=>l.Box.Width>.45 && l.Size>first.Size*1.45)) {
                        var byline=above.Where(l=>l.Box.Top>=top && l.Box.Bottom<.195 && l.Box.Left>.24 &&
                            l.Box.Right<.76 && l.Box.Height>=first.Box.Height*.94 &&
                            Regex.IsMatch(l.Text,@"^(?:and\s+)?\p{Lu}[\p{L}. -]+\s+\p{Lu}[\p{L}. -]+$")).ToList();
                        if(byline.Count>=2 && byline.Max(l=>l.Box.Top)-byline.Min(l=>l.Box.Top)<.005 &&
                            art.Pictures.Count(p=>p.Top>byline.Max(l=>l.Box.Bottom) && p.Bottom<=bottom && p.Width>.1)>=2)
                            top=byline.Max(l=>l.Box.Bottom)+.004;
                    }
                    if(page.Number==1 && single && header>.14 && header<bottom-.05) top=Math.Max(header,top);
                    if(bottom-top<.055 || x2-x1<.19) continue;
                    // Insets and the axis on the outside of a column can extend
                    // beyond the caption. Grow the image box, not the text column.
                    double left=x1,rightEdge=x2;
                    foreach(var bitmap in art.Pictures) {
                        if(bitmap.Width<.11 || bitmap.Height<.04 || bitmap.Top<top-.008 || bitmap.Bottom>bottom+.004 ||
                            bitmap.Left<x1-.055 || bitmap.Right>x2+.055) continue;
                        left=Math.Min(left,Math.Max(right?.499:.003,bitmap.Left-.004));
                        rightEdge=Math.Max(rightEdge,Math.Min(single&&!right?.506:.997,bitmap.Right+.004));
                    }
                    area=new Rect(left,top,rightEdge-left,bottom-top);
                    if(!art.Strong(area) && !art.HasPlot(area) && !(Regex.IsMatch(first.Text.Substring(match.Length),@"^\s*[:：]") &&
                        art.Paths.Count(p=>Artwork.Inside(area,p))>=12 &&
                        above.Count(l=>Artwork.Inside(area,l.Box) && l.Text.Length<22)>=3)) continue;
                }
                var interior=lines.Where(l=>l!=first && Artwork.Inside(area,l.Box)).ToList();
                if(interior.Any(l=>l.Figure!=null || (!framed && l.Text.Length>64 && l.Size>first.Size*1.05 && l.Box.Width>.31))) continue;
                // A single self-contained bitmap with only page divider rules
                // around it needs no surrounding column, margin or divider.
                if(interior.Count==0 && !framed && area.Width>.7 && art.Pictures.Count==1) {
                    var image=art.Pictures[0];
                    if(area.Contains(image) && image.Width>.31 && image.Height>.21 &&
                        first.Box.Top-image.Bottom<.052 && !art.Paths.Any(p=>Artwork.Inside(area,p) &&
                        !(p.Height<.004 && p.Width>image.Width && p.Bottom<image.Top))) {
                        // Retain the same axis margins as a multi-panel crop.
                        // The final ink pass still trims exterior whitespace.
                        // Never cross into a divider, heading or caption.
                        var available=area;
                        double rule=art.Paths.Where(p=>p.Height<.004 && p.Width>image.Width && p.Bottom<=image.Top &&
                                p.Left<image.Right && p.Right>image.Left).Select(p=>p.Bottom+.0015).DefaultIfEmpty(0).Max();
                        area=image; area.Inflate(.013,.011);
                        area.Intersect(available);
                        if(rule>area.Top && rule<=image.Top) area=new Rect(area.Left,rule,area.Width,area.Bottom-rule);
                    }
                }
                var block=new List<Line>{first};
                var caption=new StringBuilder(first.Text);
                Rect bounds=first.Box;
                Line prior=first;
                bool labelOnly=first.Text.Substring(match.Length).Trim(' ','.',':','：').Length==0;
                foreach(var next in lines.Where(l=>l!=first && l.Box.Left>=x1-.006 && l.Box.Left<x2-.012 &&
                        l.Y>=first.Y-first.Size*.22).OrderBy(l=>l.Y).ThenBy(l=>l.Left)) {
                    if(next.Y<=first.Y+first.Size*.22 && next.Left<first.Left) continue;
                    bool same=Math.Abs(next.Y-prior.Y)<first.Size*.32;
                    bool detached=labelOnly && prior==first && Math.Abs(next.Left-first.Left)<first.Size*1.5 &&
                        next.Box.Top-first.Box.Bottom<.014 && next.Box.Width>.16;
                    double em=labelOnly?prior.Size:first.Size;
                    double spacing=centered?(prior==first?2.55:2.08):1.85;
                    if((!detached && (next.Y-prior.Y>em*spacing || Math.Abs(next.Size-em)>.23*em)) ||
                        (detached && next.Size>1.65*first.Size) ||
                        next.Figure!=null || captionStart.IsMatch(next.Text) ||
                        Regex.IsMatch(next.Text,@"(?i)^(?:https?://|doi:|10\.1371/)") ||
                        (!same && !(centered && prior==first) && Math.Abs(next.Left-(centered?prior.Left:first.Left))>first.Size*2.8) ||
                        (!same && endOfParagraph.IsMatch(prior.Text) && prior.Box.Right<(centered?.855:Math.Min(x2,first.Box.Right))-.075 &&
                        !panelCaption.IsMatch(next.Text))) break;
                    if(same && next.Left<prior.Right-2) continue;
                    AppendLine(caption,next.Text);
                    bounds.Union(next.Box); block.Add(next); prior=next;
                }
                var figure=EmbeddedArt(match.Groups["label"].Value,area,width,height);
                var remove=new HashSet<Line>(interior.Concat(block));
                lines.RemoveAll(l=>l!=first && remove.Contains(l));
                first.Text=caption.ToString();
                first.Box=bounds; first.Level=0; first.Figure=figure;
                first.Left=Math.Min(first.Left,bounds.Left*width);
                if(!side.IsEmpty) first.Left=Math.Min(first.Left,side.Left*width);
                first.Right=Math.Max(first.Right,bounds.Right*width);
            }
            // An already captured table must not hide an independent
            // raster whose caption is printed above it.
            if(!lines.Any(l=>l.Figure!=null && !l.Figure.IsTable)) InlinePictures(page,lines,art);
        }
        internal static BitmapSource CropFigure(BitmapSource page,ArticleFigure figure) {
            var image=CropFigure(page,figure.Crop);
            if(image==null || figure.Rotate==0) return image;
            var upright=new TransformedBitmap(image,new RotateTransform(figure.Rotate));
            upright.Freeze();return upright;
        }
        internal static BitmapSource CropFigure(BitmapSource page,Rect rect) {
            int w=page.PixelWidth,h=page.PixelHeight;
            int x=Math.Max(0,(int)Math.Floor(w*rect.X)),y=Math.Max(0,(int)Math.Floor(h*rect.Y));
            int right=Math.Min(w,(int)Math.Ceiling(w*rect.Right)),bottom=Math.Min(h,(int)Math.Ceiling(h*rect.Bottom));
            if(right<=x || bottom<=y) return null;
            var crop=new CroppedBitmap(page,new Int32Rect(x,y,right-x,bottom-y));
            crop.Freeze();
            // Measure whitespace on a small preview. The visible crop still uses
            // full-resolution pixels from the PDF, including axes outside the plot.
            double scale=Math.Min(1,380.0/Math.Max(crop.PixelWidth,crop.PixelHeight));
            var small=new TransformedBitmap(crop,new System.Windows.Media.ScaleTransform(scale,scale));
            var preview=new FormatConvertedBitmap(small,System.Windows.Media.PixelFormats.Bgra32,null,0);
            int pw=preview.PixelWidth,ph=preview.PixelHeight;
            var rgb=new byte[pw*ph*4];
            preview.CopyPixels(rgb,pw*4,0);
            int l=pw,t=ph,r=-1,b=-1;
            for(int j=0;j<ph;j++) for(int i=0;i<pw;i++) {
                int p=(j*pw+i)*4;
                if(rgb[p+3]<20 || (rgb[p]>241 && rgb[p+1]>241 && rgb[p+2]>241)) continue;
                l=Math.Min(l,i);r=Math.Max(r,i);t=Math.Min(t,j);b=Math.Max(b,j);
            }
            if(r-l<16 || b-t<12) return crop;
            // Round outwards on both axes so a fractional preview pixel
            // cannot shave an edge off the full-resolution axis labels.
            // Six preview pixels can occupy too much of the short axis
            // on a landscape page. Bound extra whitespace separately in
            // each page coordinate while retaining anti-aliased labels.
            int dx=Math.Max(2,Math.Min(6,(int)(.018*w*pw/crop.PixelWidth)));
            int dy=Math.Max(2,Math.Min(6,(int)(.018*h*ph/crop.PixelHeight)));
            int left=Math.Max(0,(l-dx)*crop.PixelWidth/pw),upper=Math.Max(0,(t-dy)*crop.PixelHeight/ph);
            int endX=Math.Min(crop.PixelWidth,((r+dx+1)*crop.PixelWidth+pw-1)/pw);
            int endY=Math.Min(crop.PixelHeight,((b+dy+1)*crop.PixelHeight+ph-1)/ph);
            var trimmed=new CroppedBitmap(crop,new Int32Rect(left,upper,endX-left,endY-upper));
            trimmed.Freeze();
            return trimmed;
        }
    }
}
