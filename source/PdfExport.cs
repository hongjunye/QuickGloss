using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace QuickGloss {
    // Use the same Windows print engine as the reader. Only escaped text and
    // local image bytes are available to the invisible, script-free print view.
    internal static class PdfExport {
        const string Origin="https://quickgloss.invalid/";
        const string Style=@"
@page {size:A4;margin:16mm 15mm 18mm}
* {box-sizing:border-box;-webkit-print-color-adjust:exact;print-color-adjust:exact}
body {margin:0;color:#292520;font:11.5pt/1.65 Georgia,'Microsoft YaHei',serif;overflow-wrap:anywhere}
header {display:flex;color:#a3430c;align-items:center;justify-content:space-between;padding-bottom:9pt;
 border-bottom:1.5pt solid #dd6921;margin-bottom:16pt;font:600 10pt 'Segoe UI','Microsoft YaHei',sans-serif;break-after:avoid}
header b {font-size:14pt;letter-spacing:-.3pt}
.row {display:table;table-layout:fixed;width:100%;margin:0 0 10pt}
.cell {display:table-cell;vertical-align:top;white-space:pre-wrap;orphans:2;widows:2}
.paired .cell {width:50%;padding-right:12pt}
.paired .target {padding:0 0 0 12pt;border-left:.65pt solid #e0d9d3;color:#3c322c;font-family:'Microsoft YaHei','Segoe UI',sans-serif}
.head {font:bold 14pt/1.42 'Segoe UI','Microsoft YaHei',sans-serif;color:#ad460b;break-after:avoid;margin-top:11pt}
.title {font-size:18pt;color:#251e19;margin-top:0}
.keep {break-inside:avoid}
mark {color:inherit;background:#fff1a1}
.small {color:#736151;font:9.5pt/1.55 'Segoe UI','Microsoft YaHei',sans-serif;margin:2pt 0 11pt}
figure {margin:12pt 0;break-inside:avoid}
table {width:100%;border-collapse:collapse;table-layout:fixed;font:9pt/1.5 'Microsoft YaHei','Segoe UI',sans-serif;margin:5pt 0 14pt}
td,th {border:.6pt solid #ddd5cb;vertical-align:top;padding:4pt}
tr {break-inside:avoid}
thead {display:table-header-group;break-inside:avoid}
th {text-align:left}
colgroup+tbody>tr:first-child td,th,td[colspan] {background:#fff1e2;font-weight:bold}
caption {font-weight:bold;text-align:left;padding:5pt 0;break-after:avoid}
.visual {text-align:center;break-inside:avoid;break-after:avoid}
figcaption {break-before:avoid}
.legend {margin:7pt 0 12pt;padding:9pt 12pt;background:#f2f3f5;border-radius:5pt;
 overflow-wrap:anywhere;-webkit-box-decoration-break:clone;box-decoration-break:clone}
.legend .row {margin-bottom:0;font-size:10pt;line-height:1.6}
.legend .row+.row {margin-top:5pt}
.legend .target {border-color:#d6d9dd}
.legend .head {margin-top:0;font-size:11pt}
figure.long {break-inside:auto}
figure.long img {max-height:105mm}
.equation {text-align:center;margin:3pt 0 5pt;break-inside:avoid;color:#94430c}
.cell img.math {vertical-align:middle;max-width:100%;max-height:2.65em;margin:0 .12em}
.equation img {vertical-align:middle;max-width:82%;max-height:24mm;margin-left:8pt}
img {max-width:100%;max-height:160mm;object-fit:contain}
.label {color:#b44b0c;font:bold 10pt 'Segoe UI','Microsoft YaHei',sans-serif;margin:0 0 5pt;break-after:avoid;text-align:center}
";
        static string Escape(string text) {return WebUtility.HtmlEncode(text??"");}
        static bool SafeReference(SavedParagraph row,string key,bool right) {
            string text=right?row.Output:row.Source;
            if(right && String.IsNullOrEmpty(text)) return true;
            int pos=TextMark.Locate(text,key);
            if(pos<0) return false;
            // A mark slicing through a token should stay editable text.
            return row.Marks==null || !row.Marks.Any(m=>m.Overlaps(right,pos,key.Length) &&
                (m.Start(right)>pos || m.Start(right)+m.Length(right)<pos+key.Length));
        }
        static Dictionary<string,string> InlinePictures(ReadingFile file,List<SavedParagraph> rows,int index,
            HashSet<SavedParagraph> used) {
            var row=rows[index];
            if(file.OriginalPdf || row.Image!=null || String.IsNullOrEmpty(row.Source) || row.Source.IndexOf('⟦')<0 ||
                file.Bilingual && !String.IsNullOrEmpty(row.Output) &&
                !ReadingFormat.EquationTokens(row.Source).SequenceEqual(ReadingFormat.EquationTokens(row.Output))) return null;
            var map=new Dictionary<string,string>();
            var seen=new HashSet<string>();
            for(int i=index+1;i<rows.Count && i<=index+64;i++) {
                var item=rows[i];
                if(item.Image==null || !String.IsNullOrEmpty(item.Source) || !ArticleFigure.IsEquationLabel(item.Label)) break;
                if(!seen.Add(item.Label)) return null;
                if(!file.Pictures.ContainsKey(item.Image) || !SafeReference(row,item.Label,false) ||
                    file.Bilingual && !SafeReference(row,item.Label,true)) continue;
                map.Add(item.Label,item.Image);
            }
            if(map.Count==0) return null;
            foreach(var item in rows.Skip(index+1).Take(seen.Count)) if(map.ContainsKey(item.Label)) used.Add(item);
            return map;
        }
        static void Fragment(StringBuilder html,string text,Dictionary<string,string> images) {
            if(images==null) {html.Append(Escape(text));return;}
            int at=0;
            foreach(Match token in ReadingFormat.EquationReferences(text)) {
                string src;
                if(!images.TryGetValue(token.Value,out src)) continue;
                html.Append(Escape(text.Substring(at,token.Index-at)));
                html.Append("<img class='math' src='").Append(Escape(src)).Append("' alt='")
                    .Append(Escape(token.Value)).Append("'>");
                at=token.Index+token.Length;
            }
            html.Append(Escape(text.Substring(at)));
        }
        static void Cell(StringBuilder html,SavedParagraph item,bool right,Dictionary<string,string> images) {
            string text=(right?item.Output:item.Source)??"";
            html.Append(right?"<div class='cell target'>":"<div class='cell'>");
            int pos=0;
            if(item.Marks!=null) foreach(var mark in item.Marks.OrderBy(m=>m.Start(right))) {
                int start=mark.Start(right),end=start+mark.Length(right);
                if(start<0 || end>text.Length || end<=pos) continue;
                if(start>pos) Fragment(html,text.Substring(pos,start-pos),images);
                start=Math.Max(pos,start);
                html.Append("<mark>");Fragment(html,text.Substring(start,end-start),images);html.Append("</mark>");
                pos=end;
            }
            Fragment(html,text.Substring(pos),images);html.Append("</div>");
        }
        // Reflowed PDFs have no HTML figure nodes. Limit grouping to explicit
        // figure headings and consecutive panels or legend notes on the same page.
        static readonly Regex FigureHeading=new Regex(@"^(?:Fig(?:ure)?\.?|图)\s*S?\d+[a-z]?\s*(?:[.:：|。]|$)",RegexOptions.IgnoreCase);
        static readonly Regex LegendLine=new Regex(
            @"^(?:[（(][A-Z](?:(?:[–—,-]|\s+and)\s*[A-Z])*[)）]|"+
            @"Each (?:data )?(?:dot|point|symbol|bar|line) (?:represents|indicates|denotes|shows)\b|"+
            @"Error bars (?:represent|indicate|denote|show)\b|Data are (?:shown|presented|expressed) as\b|"+
            @"每个(?:点|数据点|符号)(?:代表|表示)|误差(?:线|棒)(?:代表|表示))",RegexOptions.IgnoreCase);
        // Keep the original grid intact. Print an available translation
        // beneath it, with the same logical cells and no tab-delimited prose.
        static bool PrintTable(StringBuilder html,SavedParagraph row,PdfTable table,bool bilingual) {
            var text=bilingual && row.Output!=null?row.Output.Split('\n','\t'):null;
            if(text!=null && text.Length!=table.Cells.Count+1) return false;
            if(!String.IsNullOrEmpty(row.Image)) {
                html.Append("<figure><div class='visual'><img src='").Append(Escape(row.Image)).Append("'></div>");
                if(table.Title.Length>0) html.Append("<figcaption class='legend'>").Append(Escape(table.Title)).Append("</figcaption>");
                html.Append("</figure>");
            } else {
                if(text!=null) PrintTable(html,row,table,false);
                else text=row.Source.Split('\n','\t');
            }
            if(text==null) return true;
            html.Append("<table><caption>").Append(Escape(text[0])).Append("</caption><colgroup>");
            foreach(var width in table.Widths) html.Append("<col style='width:")
                .Append((width*100).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)).Append("%'>");
            int headers=table.HeaderRows;
            html.Append(headers>0?"</colgroup><thead>":"</colgroup><tbody>");
            int i=0;
            for(int r=0;r<table.Rows;r++) {
                if(r>0 && r==headers) html.Append("</thead><tbody>");
                html.Append("<tr>");
                while(i<table.Cells.Count && table.Cells[i].Row==r) {
                    var cell=table.Cells[i++];
                    html.Append(r<headers?"<th":"<td");
                    if(cell.Across>1) html.Append(" colspan='").Append(cell.Across).Append("'");
                    if(cell.Down>1) html.Append(" rowspan='").Append(cell.Down).Append("'");
                    html.Append(">").Append(Escape(text[i])).Append(r<headers?"</th>":"</td>");
                }
                html.Append("</tr>");
            }
            html.Append("</tbody></table>");
            return true;
        }
        internal static string Html(ReadingFile file) {
            var html=new StringBuilder("<!doctype html><html><head><meta charset='utf-8'><meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; img-src 'self'; style-src 'unsafe-inline'\"><title>");
            html.Append(Escape(file.Title)).Append("</title><style>").Append(Style).Append("</style></head><body><header><b>QuickGloss</b>")
                .Append(file.Bilingual?"双语对照":"原文").Append("</header>");
            int page=0;
            foreach(var group in file.Pages) {
                if(file.OriginalPdf) html.Append("<div class='small' style='break-after:avoid'>第 ").Append(++page).Append(" 页</div>");
                bool legend=false;
                var used=new HashSet<SavedParagraph>();
                for(int index=0;index<group.Count;index++) {
                    var row=group[index];
                    if(used.Contains(row)) continue;
                    if(file.OriginalPdf) {
                        if(legend && !LegendLine.IsMatch(row.Source)) {
                            html.Append("</section>");
                            legend=false;
                        }
                        if(!legend && FigureHeading.IsMatch(row.Source)) {
                            html.Append("<section class='legend'>");
                            legend=true;
                        }
                    }
                    PdfTable table;
                    if(file.Tables.TryGetValue(row,out table) &&
                        PrintTable(html,row,table,file.Bilingual)) continue;
                    if(row.Image!=null && String.IsNullOrEmpty(row.Source) && ArticleFigure.IsEquationLabel(row.Label)) {
                        html.Append("<div class='equation'>").Append(Escape(row.Label));
                        if(row.Image.Length>0) html.Append("<img src='").Append(Escape(row.Image)).Append("'>");
                        else html.Append("　未加载公式图片");
                        html.Append("</div>");
                        continue;
                    }
                    if(row.Image!=null) {
                        bool large=row.Source.Length+(row.Output??"").Length>650;
                        html.Append(large?"<figure class='long'>":"<figure>");
                        html.Append("<div class='visual'>");
                        if(row.Image.Length>0) html.Append("<img src='").Append(Escape(row.Image)).Append("'>");
                        html.Append("</div><figcaption class='legend'><div class='label'>").Append(Escape(row.Label)).Append("</div>");
                    }
                    html.Append("<div class='row");
                    if(file.Bilingual) html.Append(" paired");
                    if(row.Level>0) html.Append(row.Level==1?" head title":" head");
                    if(row.Source.Length+(row.Output??"").Length<500) html.Append(" keep");
                    html.Append("'>");
                    var refs=InlinePictures(file,group,index,used);
                    Cell(html,row,false,refs);
                    if(file.Bilingual) Cell(html,row,true,refs);
                    html.Append("</div>");
                    if(row.Image!=null) html.Append("</figcaption></figure>");
                    if(!String.IsNullOrEmpty(row.Byline)) html.Append("<div class='small'>").Append(Escape(row.Byline)).Append("</div>");
                }
                if(legend) html.Append("</section>");
            }
            return html.Append("</body></html>").ToString();
        }
        internal static async Task Write(ReadingFile file,string path,CancellationToken stop,string profile=null) {
            if(!file.Pages.SelectMany(p=>p).Any(r=>r.Source.Length!=0 || r.Image!=null))
                throw new Problem("未检测到可导出的正文，请先进行 OCR，或选择 QuickGloss 格式保留原 PDF。");
            var resources=await Task.Run(()=>{
                var local=new Dictionary<string,byte[]> {{Origin,Encoding.UTF8.GetBytes(Html(file))}};
                foreach(var image in file.PrintImages) local.Add(Origin+image.Key,image.Value);
                foreach(var image in file.Pictures) {
                    stop.ThrowIfCancellationRequested();
                    local.Add(Origin+image.Key,ReadingFile.Png(image.Value));
                }
                return local;
            },stop);
            ImportBrowser.PrepareLoader();
            var environment=await CoreWebView2Environment.CreateAsync(null,profile??Path.Combine(Path.GetDirectoryName(Options.Location),"BrowserData"));
            var options=environment.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled=true;
            using(var host=new HwndSource(new HwndSourceParameters("QuickGloss print"){WindowStyle=0,Width=1,Height=1})) {
                var controller=await environment.CreateCoreWebView2ControllerAsync(host.Handle,options);
                try {
                    controller.IsVisible=false;
                    controller.Bounds=new System.Drawing.Rectangle(0,0,900,1150);
                    var core=controller.CoreWebView2;
                    core.Settings.IsScriptEnabled=false;
                    core.Settings.IsWebMessageEnabled=false;
                    core.Settings.AreHostObjectsAllowed=false;
                    core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
                    core.WebResourceRequested+=(s,e)=>{
                        byte[] data;
                        bool ok=resources.TryGetValue(e.Request.Uri,out data);
                        string mime=e.Request.Uri==Origin?"text/html; charset=utf-8":"image/png";
                        e.Response=environment.CreateWebResourceResponse(new MemoryStream(data??new byte[0]),ok?200:404,ok?"OK":"Not Found",
                            "Content-Type: "+mime+"\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
                    };
                    var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    core.NavigationCompleted+=(s,e)=>ready.TrySetResult(e.IsSuccess);
                    core.Navigate(Origin);
                    if(await Task.WhenAny(ready.Task,Task.Delay(60000,stop))!=ready.Task || !await ready.Task) {
                        stop.ThrowIfCancellationRequested();
                        throw new Problem("排版超时或失败，请稍后重试。");
                    }
                    stop.ThrowIfCancellationRequested();
                    var settings=environment.CreatePrintSettings();
                    settings.ShouldPrintBackgrounds=true;
                    settings.ShouldPrintHeaderAndFooter=false;
                    settings.PageWidth=210/25.4; settings.PageHeight=297/25.4;
                    settings.MarginTop=settings.MarginBottom=settings.MarginLeft=settings.MarginRight=0;
                    using(var pdf=await core.PrintToPdfStreamAsync(settings))
                    using(var output=File.Create(path)) {
                        if(pdf==null) throw new IOException();
                        var block=new byte[65536];
                        int n;
                        while((n=pdf.Read(block,0,block.Length))>0) {
                            stop.ThrowIfCancellationRequested();
                            output.Write(block,0,n);
                        }
                        if(output.Length<100) throw new IOException();
                    }
                } finally {controller.Close();}
            }
        }
    }
}
