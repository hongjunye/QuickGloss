using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Threading;
namespace QuickGloss {
    internal sealed partial class DocumentReader {
        internal bool DoneLoading {get{return book!=null && loading==null && translation==null;}}
        internal Reading CurrentBook {get{return book;}}
        internal bool PrefetchRunning {get{return prefetch!=null;}}
        internal Tier ReadingTier {get{return options.Local.Tier;}}
        internal void TestChoose(Tier tier) {ApplyReaderProfile(selectionOptions.ForDocument(tier),false);}
        internal void TestOne(Passage row,Tier? tier=null) {Translate(false,row,row.Done,tier);}
        internal void TestMark(Passage row,TextMark mark) {row.Marks=new List<TextMark>{mark};Pair(row,mark);}
    }
    internal static partial class Tests {
        static int IntegrationTest(string job="integration") {
            ReaderLibraries.Register();
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            UI.LoadStyles(app);
            Exception failure=null;
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                try {if(job.StartsWith("background")) await TransferChecks(job=="background-python");else {await LocalTransferChecks();await IntegrationChecks();}}
                catch(Exception error) {failure=error;}
                finally {LocalEngine.Release();Lexicon.Close();app.Shutdown();}
            }));
            app.Run();
            if(failure!=null) throw new Exception("Integration",failure);
            Console.WriteLine("Passed "+count+" integration checks.");
            return 0;
        }
        static async Task LocalTransferChecks() {
            string folder=Path.Combine(Catalog.Data,"local-ui");
            Directory.CreateDirectory(folder);
            string path=Path.Combine(folder,"sample.bin");
            File.WriteAllBytes(path,new byte[524288]);
            var asset=new AssetInfo{Id="optional",Name="Fixture",Bytes=new FileInfo(path).Length,Hash=BabelRuntime.Digest(path),Url="disabled"};
            File.WriteAllText(Path.Combine(folder,LocalComponents.FileName),LocalComponents.Header+"\n"+asset.Hash+"\tsample.bin\n");
            var list=new[]{asset};
            var source=LocalComponents.Find(folder,list);
            var owner=new Preferences(new Options()).Window;
            owner.WindowStartupLocation=WindowStartupLocation.Manual;
            owner.ShowActivated=false;owner.Left=-8000;owner.Top=25;owner.Show();
            Window panel=null;
            try {
                Panels.DownloadView(owner,list,w=>{
                    panel=w;
                    w.WindowStartupLocation=WindowStartupLocation.Manual;
                    w.ShowActivated=false;w.Left=-7000;w.Top=60;w.Show();w.UpdateLayout();
                    var local=(Button)w.FindName("LocalInstall");
                    Check(w.IsVisible && local.IsVisible && local.IsEnabled && local.ActualWidth>55 && local.ActualHeight>22 &&
                        !asset.Installed && !Transfer.Busy(asset.Id),"local source offers a visible button without automatic installation");
                    local.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                },source);
                using(var stop=new CancellationTokenSource(8000))
                    while(panel.IsVisible) await Task.Delay(15,stop.Token);
                Check(asset.Installed && Transfer.Find("optional").Local && File.Exists(path) && BabelRuntime.Digest(asset.Target)==asset.Hash,
                    "WPF local install verified and closed automatically without an endpoint");
                asset.Remove();
                var fixture=Path.Combine(folder,"本机 模型.GGUF");
                File.Copy(path,fixture,true);
                var model=new AssetInfo{Id="hy3",Name="Local sample",Hash=asset.Hash,Bytes=asset.Bytes,Url="not-a-uri"};
                Panels.DownloadView(owner,new[]{model},w=>{
                    panel=w;
                    w.WindowStartupLocation=WindowStartupLocation.Manual;
                    w.ShowActivated=false;w.Left=-7000;w.Top=60;w.Show();w.UpdateLayout();
                    var pick=(Button)w.FindName("PickComponents");
                    var local=(Button)w.FindName("LocalInstall");
                    var choose=(Action<string[]>)w.FindName("SelectParts");
                    Check(!local.IsVisible && pick.IsVisible && pick.IsEnabled && w.AllowDrop && !model.Installed,
                          "open the component picker without an index or automatic installation");
                    choose(new[]{fixture});
                    w.UpdateLayout();
                    Check(local.IsVisible && local.IsEnabled && !model.Installed &&
                          (string)local.ToolTip==fixture && local.ActualWidth>=56,"show selected file before any disk writes");
                    choose(new[]{path});
                    Check(!local.IsVisible,"a bad selection clears stale component choices");
                    choose(new[]{fixture});
                    local.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                });
                using(var stop=new CancellationTokenSource(8000))
                    while(panel.IsVisible) await Task.Delay(15,stop.Token);
                Check(model.Installed && Transfer.Find("hy3").Local && File.Exists(fixture) && BabelRuntime.Digest(model.Target)==asset.Hash,
                    "WPF confirms a local file and closes on verified completion");
                model.Remove();
            } finally {owner.Close();}
        }
        sealed class ComponentServer:HttpMessageHandler {
            internal Func<HttpRequestMessage,HttpResponseMessage> Reply;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken stop) {
                if(request.Headers.Authorization!=null || request.Headers.Contains("Cookie") || request.RequestUri.Scheme!="https")
                    throw new Exception("unexpected component request");
                stop.ThrowIfCancellationRequested();
                return Task.FromResult(Reply(request));
            }
        }
        static HttpResponseMessage FileReply(byte[] data,int at,int count,bool partial=true) {
            var reply=new HttpResponseMessage((System.Net.HttpStatusCode)(partial?206:200));
            reply.Content=new ByteArrayContent(data,at,count);
            if(partial)reply.Content.Headers.ContentRange=new ContentRangeHeaderValue(at,at+count-1,data.Length);
            return reply;
        }
        static async Task CheckHttpAssets() {
            var sample=new byte[23157];new Random(140).NextBytes(sample);
            var item=new AssetInfo {Id="fixture",Url="https://upstream.invalid/file",Bytes=sample.Length,Name="sample"};
            using(var hash=System.Security.Cryptography.SHA256.Create())
                item.Hash=BitConverter.ToString(hash.ComputeHash(sample)).Replace("-","").ToLowerInvariant();
            Directory.CreateDirectory(Catalog.Home);
            var stop=CancellationToken.None;
            foreach(bool split in new[]{false,true}) {
                int calls=0;
                File.WriteAllBytes(item.Partial,sample.Take(8192).ToArray());
                item.TestServer=new ComponentServer {Reply=req=>{
                    calls++;
                    var range=req.Headers.Range.Ranges.Single();
                    if(range.From!=8192 || range.To!=sample.Length-1)throw new Exception("Range header lost");
                    if(calls==1) {
                        var r=new HttpResponseMessage((System.Net.HttpStatusCode)307);
                        r.Headers.Location=new Uri("/asset",UriKind.Relative);
                        return r;
                    }
                    if(req.RequestUri.AbsolutePath!="/asset")throw new Exception("unexpected redirect");
                    return split?FileReply(sample,8192,sample.Length-8192):FileReply(sample,0,sample.Length,false);
                }};
                await item.Download(delegate{},stop);
                Check(calls==2 && item.Installed && File.ReadAllBytes(item.Target).SequenceEqual(sample),
                    split?"partial HTTPS response resumes at exact byte after redirect":"full HTTPS response preserves existing bytes when Range is ignored");
                item.Remove();
            }
            int denied=0;
            foreach(string location in new[]{"http://cdn.invalid/file","https://name@cdn.invalid/file","/loop"}) {
                int hops=0;
                using(var client=new HttpClient(new ComponentServer {Reply=req=>{
                    hops++;
                    var response=new HttpResponseMessage((System.Net.HttpStatusCode)302);
                    response.Headers.Location=new Uri(location,UriKind.RelativeOrAbsolute);return response;
                }})) {
                    try {using(await AssetInfo.RequestBlock(client,item.Url,0,sample.Length,stop)) {}}
                    catch(HttpRequestException) {if(hops==(location=="/loop"?7:1))denied++;}
                }
            }
            Check(denied==3,"refuse cleartext, userinfo or looping component redirects without a second insecure hop");
            denied=0;
            foreach(var mode in new[]{"range","length","total","webpage","missing","unit"}) {
                using(var reply=FileReply(sample,100,512)) {
                    var h=reply.Content.Headers;
                    if(mode=="length")h.ContentLength=511;
                    if(mode=="total")h.ContentRange=new ContentRangeHeaderValue(100,611,sample.Length+1);
                    if(mode=="missing")h.ContentRange=null;
                    if(mode=="unit")h.ContentRange.Unit="items";
                    if(mode=="webpage")h.ContentType=new MediaTypeHeaderValue("text/html");
                    try {AssetInfo.ResponseEnd(reply,mode=="range"?101:100,sample.Length);}
                    catch(HttpRequestException) {denied++;}
                }
            }
            Check(denied==6,"reject missing or incorrect component range, byte count, unit and HTML bodies");
            int noData=0;
            var missing=new AssetInfo {Id="cpu",Bytes=sample.Length,Url=item.Url,Name="failed CPU fixture",Hash=item.Hash};
            missing.TestServer=new ComponentServer {Reply=req=>{noData++;throw new HttpRequestException("offline");}};
            string notice=null;
            try {await missing.Download(delegate{},stop);}
            catch(Problem e) {notice=e.Message;}
            Check(noData==3 && notice!=null && notice.Contains("未收到组件数据") && notice.Contains("运行库 ZIP") &&
                  !notice.Contains("保留进度") && !File.Exists(missing.Partial),"bounded retries and accurate offline advice without data");
            var routes=new List<string>();
            item.Mirrors=new[]{"https://backup.invalid/file"};
            File.WriteAllBytes(item.Partial,sample.Take(512).ToArray());
            item.TestServer=new ComponentServer {Reply=req=>{
                routes.Add(req.RequestUri.Host);
                if(req.RequestUri.Host=="upstream.invalid")throw new HttpRequestException("offline");
                if(req.Headers.Range.Ranges.Single().From!=512)throw new Exception("mirror offset lost");
                return FileReply(sample,512,sample.Length-512);
            }};
            await item.Download(delegate{},stop);
            Check(routes.SequenceEqual(new[]{"upstream.invalid","backup.invalid"}) && File.ReadAllBytes(item.Target).SequenceEqual(sample),
                "retry the same range on the alternate host and validate the entire asset");
            item.Remove();
            item.Mirrors=null;
            var part=sample.Take(321).ToArray();
            File.WriteAllBytes(item.Partial,part);
            using(var cancelled=new CancellationTokenSource()) {
                item.TestServer=new ComponentServer {Reply=req=>{cancelled.Cancel();return FileReply(sample,0,sample.Length,false);}};
                bool interrupted=false;
                try {await item.Download(delegate{},cancelled.Token);}
                catch(OperationCanceledException) {interrupted=true;}
                Check(interrupted && File.ReadAllBytes(item.Partial).SequenceEqual(part) && !item.Installed,
                    "an interrupted complete response does not discard a pending resume");
            }
        }
        static async Task TransferChecks(bool python) {
            TranslationClient.ConfigureTransport();
            var item=Catalog.Items["cpu"];
            if(python) {
                var runtime=Catalog.Items["babel"].Files.Single(x=>x.Kind=="python");
                item=new AssetInfo {Id="embedded",Name=runtime.Name,License=runtime.License,Path=runtime.Path,
                    Url=runtime.Url,Bytes=runtime.Bytes,Hash=runtime.Hash};
            }
            var list=new[]{item};
            var first=Transfer.Get(list);
            Check(first.Received==0,"clean transfer profile");
            var operation=first.Run();
            using(var limit=new CancellationTokenSource(90000)) {
                while(first.Running && first.Received<524288) await Task.Delay(10,limit.Token);
                first.Pause();await operation;
                Console.WriteLine("Transfer state {0} / {1} {2}",first.Received,first.Total,first.Message);
                Check(!first.Running && !first.Complete && first.Received>0 && File.Exists(item.Partial),"pause real HTTPS transfer");
                var second=Transfer.Get(list);
                Check(second.Received==new FileInfo(item.Partial).Length && second.Fraction>0,"restore progress from partial file");
                Console.WriteLine("Resuming from "+second.Received+" of "+second.Total);
                var run=second.Run();
                Check(ReferenceEquals(second,Transfer.Get(list)) && Transfer.Busy(item.Id),"reopen attaches to same running transfer");
                var owner=new Preferences(new Options()).Window;
                owner.WindowStartupLocation=WindowStartupLocation.Manual;
                owner.ShowActivated=false;owner.Left=-8000;owner.Top=25;owner.Show();
                try {
                    foreach(var button in new[]{"BackgroundDownload","Dismiss"}) {
                        Panels.DownloadView(owner,list,w=>{
                            w.WindowStartupLocation=WindowStartupLocation.Manual;
                            w.ShowActivated=false;w.Left=-7000;w.Top=60;w.Show();w.UpdateLayout();
                            var control=(Button)w.FindName(button);
                            Check(w.IsVisible && control.IsVisible && ((ProgressBar)w.FindName("Progress")).Value>0 &&
                                control.Content.ToString()==(button=="Dismiss"?"×":"后台下载"),"visible progress and "+button);
                            control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            Check(!w.IsVisible && second.Running && ReferenceEquals(second,Transfer.Get(list)),button+" closes only the window");
                        });
                    }
                } finally {owner.Close();}
                bool blocked=false;
                try {second.Discard();} catch(Problem) {blocked=true;}
                Check(blocked,"cannot remove an active transfer");
                await run;
                Console.WriteLine(second.Message);
                Check(second.Complete && item.Installed && second.Fraction==1 && !File.Exists(item.Partial),python?"background completion and verified CPython archive":"background completion and verified CPU runtime");
            }
        }
        static async Task IntegrationChecks() {
            var clock=Stopwatch.StartNew();
            var local=new Options();
            var fake=new Fake();
            var client=new TranslationClient(fake);
            var printing=new DocumentWindow(client,()=>local,delegate{});
            var pick=(System.Windows.Controls.ComboBox)printing.Window.FindName("Engine");
            Check(printing.Selected==Tier.Balanced && pick.Items.Count==2,"document queue excludes Fast and starts on local Balanced");
            local.Local.AllowFastDocuments=true;printing.SetTiers();
            Check(printing.Selected==Tier.Balanced && pick.Items.Count==3,"enabling Fast does not select it for printing");
            pick.SelectedIndex=0;
            Check(printing.Selected==Tier.Fast && pick.SelectedItem.ToString().Contains("不推荐") &&
                  ((TextBlock)printing.Window.FindName("Description")).Text==PreferencesData.FastWarning &&
                  PreferencesData.FastWarning.Contains("漏译") && PreferencesData.FastWarning.Contains("误译"),
                  "explicit Fast document selection shows both the recommendation and quality warning");
            local.Local.AllowFastDocuments=false;printing.SetTiers();
            Check(printing.Selected==Tier.Balanced && pick.Items.Count==2 && local.Local.Tier==Tier.Fast,"revoking Fast on an open queue leaves the floating tier unchanged");
            printing.Window.Close();
            var refused=new DocumentBatch(client){Profile=local,Output="both"};
            refused.Files.Add(new DocumentBatch.Item{File="must-not-open.pdf"});
            bool guarded=false;
            try {await refused.Run(CancellationToken.None);} catch(Problem e) {guarded=e.Message.Contains("极速");}
            Check(guarded && fake.calls==0,"document guard rejects Fast before opening PDF or sending a request");
            local.Local.AllowFastDocuments=true;
            var sample=CreatePdf();
            var temp=new FavoriteStore(Path.Combine(Catalog.Data,"fake-favorites"));
            Func<Options,DocumentReader> open=option=>{
                var reader=new DocumentReader(client,option,false,delegate{},temp);
                Check(reader.ReadingTier==Tier.Balanced && option.Local.Tier==Tier.Fast,"PDF reader defaults to Balanced regardless of opt-in");
                reader.TestChoose(Tier.Fast);
                reader.OpenPdf(sample);return reader;
            };
            try {
                Lexicon.Warm();
                var first=open(local);
                await WaitFor(()=>first.DoneLoading);
                await ArrangeReader(first.Window,1080,625);
                string key=first.CurrentBook.Identity;
                var rows=await first.CurrentBook.Page(0,CancellationToken.None);
                Check(key.Length>0 && !rows.Any(x=>x.Done),"clean PDF does not translate on open");
                ClickReader(first.Window,"TranslatePage");
                await WaitFor(()=>first.DoneLoading);
                Check(rows.All(x=>x.Done) && first.PrefetchRunning,"local page completed and prefetch scheduled");
                await WaitFor(()=>!first.PrefetchRunning);
                var following=await first.CurrentBook.Page(1,CancellationToken.None);
                Check(following.Any(x=>x.Done) && fake.calls==0,"local prefetch completes without a provider request");
                string answer=rows[0].Output;
                first.Window.Close();
                LocalEngine.Release();
                clock.Restart();
                var second=open(local);
                await WaitFor(()=>second.DoneLoading);
                await ArrangeReader(second.Window,1080,625);
                var cached=await second.CurrentBook.Page(0,CancellationToken.None);
                Console.WriteLine("Cached PDF open and first layout "+clock.ElapsedMilliseconds+"ms");
                Check(cached[0].Output==answer && cached.All(x=>x.Done),"PDF translations survive close and reopen");
                ReadingMemory.Remember(second.CurrentBook,1,local);
                Check(ReadingMemory.Position(key)==1,"resume stores the page");
                second.Window.Close();
                ReadingMemory.Clear(key);
                var third=open(local);
                await WaitFor(()=>third.DoneLoading);
                await ArrangeReader(third.Window,1080,625);
                ClickReader(third.Window,"TranslatePage");
                await WaitFor(()=>third.DoneLoading && third.PrefetchRunning);
                third.SetOptions(DemoOptions(),false);
                await Task.Delay(1250);
                Check(!third.PrefetchRunning && fake.calls==0,"changing tiers cancels local prefetch, no cloud fallback");
                third.Window.Close();
                ReadingMemory.Clear(key);
                var remote=new SampleApi();
                var fourth=new DocumentReader(new TranslationClient(remote),DemoOptions(),false,delegate{},temp);
                fourth.OpenPdf(sample);
                await WaitFor(()=>fourth.DoneLoading);
                await ArrangeReader(fourth.Window,1080,625);
                ClickReader(fourth.Window,"TranslatePage");
                await WaitFor(()=>fourth.DoneLoading);
                await Task.Delay(1200);
                Check(remote.Sent.Count>0 && !fourth.PrefetchRunning && !remote.Sent.Contains("The river was quiet."),"cloud translates only selected page");
                fourth.Window.Close();
                ReadingMemory.Clear(key);
            } finally {File.Delete(sample);}
            var webOptions=DemoOptions();webOptions.Local.Tier=Tier.Fast;
            var service=new SampleApi();
            var article=new DocumentReader(new TranslationClient(service),webOptions,false,delegate{},temp);
            var sentences=new[]{"The birds are singing in the garden.","The road crosses a bridge.","He will call me tomorrow.","They were looking for a quiet place."};
            var body=sentences.Select((s,i)=>new Passage(i+1,s)).ToList();
            article.Load(t=>Task.FromResult(new Reading("Long walk",body)),0);
            await WaitFor(()=>article.DoneLoading);
            await ArrangeReader(article.Window,1080,625);
            Check(article.ReadingTier==Tier.Balanced,"web reader defaults to Balanced when selection uses Fast");
            article.TestOne(body[0],Tier.Fast);
            Check(!body[0].Done && article.DoneLoading && !article.PrefetchRunning && service.Sent.Count==0,"hidden Fast shortcut cannot start a paragraph or prefetch");
            webOptions.Local.AllowFastDocuments=true;
            article.SetOptions(webOptions,false);
            article.TestChoose(Tier.Fast);
            article.TestOne(body[0]);
            await WaitFor(()=>article.DoneLoading && !article.PrefetchRunning);
            Check(body.Take(3).All(r=>r.Done) && !body[3].Done && service.Sent.Count==0,"local web click prefetches just two adjacent rows");
            string prior=body[0].Output;
            article.TestOne(body[0],Tier.Cloud);
            await WaitFor(()=>article.DoneLoading);
            Check(webOptions.Local.Tier==Tier.Fast && service.Sent.Count==1 && !article.PrefetchRunning &&
                body[0].Output!=prior && body[0].Done,"temporary cloud retranslates only one row");
            article.TestOne(body[0],Tier.Fast);
            await WaitFor(()=>article.DoneLoading);
            Check(body[0].Output==prior && service.Sent.Count==1 && body[0].TranslatedBy==webOptions.Engine,"temporary local restores prior output without billing");
            var pairing=new Passage(10,"Binding affinity increased.");
            pairing.Set("结合亲和力增加。",true);
            ((CheckBox)article.Window.FindName("AutoMatch")).IsChecked=true;
            var mark=new TextMark {Left=0,LeftLength=16};
            article.TestMark(pairing,mark);
            await WaitFor(()=>mark.Complete);
            Check(mark.Right==0 && mark.RightLength==5 && service.Sent.Count==1,"offline local term pairing has exact offsets");
            Check(DocumentReader.DictionaryMatch(local,"affinity","亲和力与亲和性") == null &&
                DocumentReader.DictionaryMatch(local,"affinity","亲和力与亲和力") == null,"ambiguous dictionary pairing left manual");
            webOptions.Local.AllowFastDocuments=false;
            article.SetOptions(webOptions,false);
            Check(article.ReadingTier==Tier.Balanced && body[0].Output==prior && service.Sent.Count==1,"revocation keeps completed text and reverts to Balanced without billing");
            article.Window.Close();
            var lookup=Lexicon.Find(local,"binding affinity");
            var popup=new ResultView();
            var timings=new List<double>();
            var cards=new List<double>();
            for(int n=0;n<105;n++) {
                clock.Restart();
                lookup=Lexicon.Find(local,"binding affinity");
                if(n>=5) timings.Add(clock.Elapsed.TotalMilliseconds);
                popup.SetSource("binding affinity");popup.DisplayTools(local,lookup);
                var root=(FrameworkElement)popup.Window.Content;
                root.Measure(new Size(366,800));
                root.Arrange(new Rect(0,0,366,root.DesiredSize.Height));root.UpdateLayout();
                if(n>=5) cards.Add(clock.Elapsed.TotalMilliseconds);
            }
            timings.Sort();cards.Sort();
            Console.WriteLine("Hot lookup median/P95 {0:F3}/{1:F3} ms, with offscreen layout {2:F3}/{3:F3} ms",timings[49],timings[94],cards[49],cards[94]);
            Check(popup.Translation.Text.Contains("结合亲和力"),"warm dictionary card");
            popup.Window.Close();
            using(var speech=new System.Speech.Synthesis.SpeechSynthesizer())
            using(var buffer=new MemoryStream()) {
                var installed=speech.GetInstalledVoices().FirstOrDefault(v=>v.Enabled && v.VoiceInfo.Culture.Name=="en-US");
                if(installed==null) Console.WriteLine("SKIP no installed en-US speech voice");
                else {
                    speech.SelectVoice(installed.VoiceInfo.Name);speech.SetOutputToWaveStream(buffer);
                    speech.Speak("affinity");speech.SetOutputToNull();
                    Check(buffer.Length>1000,"offline en-US speech rendered to memory, speaker not used");
                }
            }
        }
        static int Samples(string project,string id,bool raw=false) {
            var dir=Path.Combine(project,"source");
            var samples=File.ReadAllLines(Path.Combine(dir,"Glossary.tsv"))
                .Where(t=>!t.Contains("；") && !t.StartsWith("#")).Take(50).Select(t=>"term\t"+t)
                .Concat(File.ReadAllLines(Path.Combine(dir,"Samples.tsv"))).Select(t=>t.Split('\t')).ToArray();
            Check(samples.Length==150 && samples.All(x=>x.Length==3),"150 pairs, both directions");
            if(!Catalog.LocalIds.Contains(id)) throw new ArgumentException("Unknown local engine");
            var options=new Options();options.Local.Disabled=new[]{"user","extra"};
            options.Local.Tier=id=="mozilla"?Tier.Fast:Tier.Balanced;
            if(id!="mozilla") Catalog.Data=Path.Combine(dir,"lib","130","test");
            var fake=new Fake();
            var api=new TranslationClient(fake);
            var watch=Stopwatch.StartNew();
            Lexicon.Warm();
            Console.WriteLine("Prepare indexes "+watch.ElapsedMilliseconds+"ms");
            var output=Path.Combine(dir,"lib","130",(raw?"engine-":"results-")+id+".tsv");
            using(var file=new StreamWriter(output,false,new System.Text.UTF8Encoding(true))) try {
                file.AutoFlush=true;
                file.WriteLine("category\tdirection\tinput\treference\ttranslation\tlookup\tfirst_ms\ttotal_ms\treview");
                using(var token=new CancellationTokenSource(TimeSpan.FromMinutes(60))) {
                    foreach(int d in new[]{1,2}) {
                        options.Direction=d;
                        foreach(var sample in samples) {
                            string input=sample[d];long first=-1;
                            watch.Restart();
                            Action<string> monitor=part=>{if(first<0) first=watch.ElapsedMilliseconds;};
                            var mode=Language.Style(TranslationMode.Auto,input);
                            var direct=new Language{Direction=d,StyleHint=mode,Prompt=TextRules.Prompt(d,mode,input)};
                            string answer=(raw ? LocalEngine.Translate(options,direct,input,monitor,token.Token) :
                                api.Translate(options,input,monitor,token.Token)).GetAwaiter().GetResult();
                            long total=watch.ElapsedMilliseconds;
                            bool hit=!raw && Lexicon.Find(options,input)!=null;
                            file.WriteLine(String.Join("\t",sample[0],d,input,sample[3-d],answer.Replace("\n"," ").Replace("\t"," ").Replace("\r"," "),hit,first<0?total:first,total,hit?null:Language.Review(input,answer)));
                        }
                    }
                }
            } finally {LocalEngine.Release();Lexicon.Close();}
            Check(fake.calls==0,"no online calls");
            Console.WriteLine(output);
            return 0;
        }
        static int Benchmark(string project) {
            var dir=Path.Combine(project,"source");
            Catalog.Data=Path.Combine(dir,"lib","130","test");
            var fixture=File.ReadAllLines(Path.Combine(dir,"Samples.tsv")).Where(t=>t.StartsWith("research")).Take(12).Select(t=>t.Split('\t')[1]).ToArray();
            var transport=new Fake();
            var api=new TranslationClient(transport);
            var o=new Options();
            var field=typeof(LocalEngine).GetField("worker",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            Lexicon.Warm();
            foreach(string id in new[]{"mozilla","hy3"}) try {
                o.Local.Tier=id=="mozilla"?Tier.Fast:Tier.Balanced;
                var timings=new List<long>();
                long peak=0;
                using(var limit=new CancellationTokenSource(TimeSpan.FromMinutes(3))) {
                    foreach(var phrase in fixture) {
                        var clock=Stopwatch.StartNew();
                        var answer=api.Translate(o,phrase,delegate{},limit.Token).GetAwaiter().GetResult();
                        if(String.IsNullOrWhiteSpace(answer)) throw new Exception(id+" no output");
                        timings.Add(clock.ElapsedMilliseconds);
                        var worker=(Process)field.GetValue(null);
                        worker.Refresh();
                        peak=Math.Max(peak,worker.PeakWorkingSet64);
                    }
                }
                Console.WriteLine("{0} count={1} load_first_ms={2} warm_11_ms={3} worker_peak_bytes={4} timings={5}",
                    id,timings.Count,timings[0],timings.Skip(1).Sum(),peak,String.Join(",",timings));
            } finally {LocalEngine.Release();}
            Check(transport.calls==0,"benchmark runs locally");
            Lexicon.Close();
            return 0;
        }
        static int ReadingQuality(string project) {
                Catalog.Data=Path.Combine(project,"source","lib","130","test");
                var transport=new Fake();
                var api=new TranslationClient(transport);
                var corpus=new[]{
                    "Highlights","Summary","Methods","Results","Discussion","Graphical abstract","Figure 2. Study design and outcomes.",
                    "The three patients show durable platelet recovery without severe toxicity.",
                    "No severe adverse events were observed in the control group.",
                    "The treatment did not reduce mortality.",
                    "The study compared CD19×CD3 and mRNA-LNP in 12 patients.",
                    "A sustained response was observed in three patients with refractory ITP.",
                    "The difference was not statistically significant. Further studies may be needed.",
                    "Warner–Lambert","Introduction","Limitations of the study",
                    "The risk fell from 24% to 12% after 6 months. The result was consistent across groups.",
                    "ABO2203 is an mRNA-LNP encoding a CD19×CD3 T cell engager for B cell depletion",
                    "ABO2203 induces complete B cell depletion with attenuated cytokine release in mice",
                    "ABO2203 achieves rapid, complete B cell depletion in three patients with refractory ITP",
                    "The investigators measured the response at 4 weeks and 12 weeks.",
                    "Fig. S3 | Concentrations were measured in plasma. The dose was 5 mg per day.",
                    "The study included 60 participants. No significant change in weight was observed.",
                    "2.3 Materials and methods",
                    "在对照组中未观察到严重不良事件。差异可能与年龄有关。"
                };
                using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(275)))
                using(var file=new StreamWriter(Path.Combine(project,"source","lib","130","reader-local.tsv"),false,new System.Text.UTF8Encoding(true))) try {
                    file.AutoFlush=true;
                    file.WriteLine("model\tinput\toutput\treview");
                    ReaderLibraries.Register();
                    var html=WebSource.Parse("<html><body><article><h2>Highlights</h2><p>"+corpus[7]+"</p><h2>Summary</h2><p>"+corpus[10]+"</p></article></body></html>","example.invalid",stop.Token);
                    var webRows=html.AllRows.ToArray();
                    string fixture=CreatePdf("BT /F 22 Tf 44 715 Td (Methods) Tj /F 13 Tf 0 -48 Td ("+corpus[8]+") Tj 0 -35 Td ("+corpus[9]+") Tj ET\n");
                    Passage[] pdfRows;
                    try {
                        var pdf=PdfSource.Open(fixture,stop.Token);
                        try {pdfRows=pdf.Pdf.Extract(0,stop.Token).ToArray();}
                        finally {pdf.Pdf.Dispose();}
                    } finally {File.Delete(fixture);}
                    Check(webRows.Count(r=>r.Heading)==2 && webRows.Length==4,"HTML headings and body extracted");
                    Check(pdfRows.Length==3 && pdfRows[0].Heading,"PDF heading and body extracted");
                    Check(ReadingLanguage.Chunks("The dose was 0.5 mg (Fig. 2). The next dose was 2 mg.",1).Count()==2,"decimals and abbreviation kept intact");
                    Check(Language.Review(corpus[17],"ABO2203 是一种编码 CD19×CD3 T 细胞衔接器的 mRNA-LNP，用于 B 细胞耗竭。")==null,"identifier movement preserves full target pair");
                    Check(Language.Review(corpus[17],"ABO2203 CD3×CD19 mRNA-LNP")!=null && Language.Review(corpus[17],"ABO2203 CD19 CD3 mRNA-LNP")!=null,"target pair reversal and missing sign flagged");
                    Check(Language.Review("24% to 12% after 6 months","6 个月后从 24% 降至 12%")==null &&
                          Language.Review("24% to 12% after 6 months","6 个月后从 12% 降至 24%")!=null,"time movement allowed but percentages cannot swap");
                    Check(Language.Review("5 mg after 6 months","6 周后 5 毫克")!=null &&
                          Language.Review("Give 5 mg","给予 5 毫克")==null && Language.Review("Give 5 mg","给予 5 微克")!=null,"time and dose unit integrity");
                    Check(Language.Review("No adverse events were observed.","观察到不良事件。")!=null &&
                          Language.Review("A response was observed.","未见应答。")!=null,"negation lost and negation introduced");
                    Check(Language.Review("ABC 12 mg, DEF 20 mg","DEF 12 毫克，ABC 20 毫克")!=null &&
                          Language.Review("5 mg at 6 months","5 毫克，6 周时")!=null,"swapped labels and translated time units flagged");
                    Check(ReadingLanguage.ReviewPassage("Results","结果")==null &&
                          ReadingLanguage.ReviewPassage("ABSTRACT","摘要")==null &&
                          ReadingLanguage.ReviewPassage("Clinical results were reported.","Clinical results were reported.")!=null,"uppercase section and untranslated prose distinguished");
                    Check(ReadingLanguage.ReviewPassage("No change in weight was observed. No change in height was observed.",
                        "研究人员观察到体重发生变化。研究人员未观察到身高发生变化。")!=null,"one negation cannot mask loss in a second sentence");
                    var en=new Language{Direction=1};
                    Check(ReadingLanguage.Standardize(en,"It fell from 55% to 40%.","下降了55%到40%。")=="从55%下降至40%。" &&
                          ReadingLanguage.Standardize(en,"It fell by 55% to 40%.","下降了55%到40%。")=="下降了55%到40%。","from and by are distinct");
                    string doc="test-reading-"+Guid.NewGuid().ToString("N");
                    try {
                        Lexicon.Change(new[]{new[]{"Summary","本文概要"}});
                        Check(Language.Prepare(new Options{Document=doc,ReadingText=true},"Summary",TranslationMode.Literal).Hit=="本文概要","shared user title overrides defaults");
                    } finally {Lexicon.Change(new[]{new[]{"Summary",""}});}
                    foreach(var tier in new[]{Tier.Fast,Tier.Balanced}) {
                        var o=new Options{DefaultMode=TranslationMode.Literal,Document="offline-local-read"};
                        o.Local.Tier=tier;
                        var memory=new PassageMemory();
                        for(int n=0;n<corpus.Length;n++) {
                            var row=webRows.Concat(pdfRows).FirstOrDefault(r=>r.Source==corpus[n])??new Passage(n+1,corpus[n],n<6 || n==14 || n==15 || n==23);
                            row.Set();
                            row.Translate(api,o,stop.Token,memory).GetAwaiter().GetResult();
                            file.WriteLine(String.Join("\t",o.Local.Active,corpus[n],row.Output.Replace("\n"," ").Replace("\r"," "),row.ReviewTip??""));
                            string expected=ReadingLanguage.Heading(corpus[n]);
                            if(expected!=null) Check(row.Output==expected,tier+" section "+n);
                            if(n==6 || n==21) Check(row.Output.StartsWith(n==6?"图 2　":"图 S3　"),tier+" preserves caption "+n);
                            if(n==7 || n==8 || n==9) Check(row.ReviewTip==null && System.Text.RegularExpressions.Regex.IsMatch(row.Output,"未|没有|无|不降"),tier+" negation "+n);
                            if(n==11) Check(row.Output.Contains("ITP") && row.Output.Contains("应答") && !row.Output.Contains("未见"),tier+" clinical response");
                            if(n==13) Check(row.Output=="华纳-兰伯特",tier+" company name");
                            if(n==16) Check(row.ReviewTip==null && row.Output.Contains("6") && row.Output.Contains("24%") && row.Output.Contains("12%"),tier+" time and percentages");
                            if(n==17) Check(row.Output.Contains("T 细胞衔接器") && row.Output.Contains("用于") && row.ReviewTip==null,tier+" engager, purpose and both identifiers");
                            if(n==24) Check(row.ReviewTip==null && row.Output.Contains("group"),tier+" reverse two-sentence passage");
                        }
                        Check(!o.ReadingText && webRows.All(r=>r.Done) && pdfRows.All(r=>r.Done),tier+" parsed article and PDF completed without changing popup mode");
                    }
                    Check(transport.calls==0,"local reading never requested a provider");
                } finally {LocalEngine.Release();Lexicon.Close();}
                return 0;
        }
        static int CheckOffline(string[] args) {
            string project=Path.GetFullPath(Environment.GetEnvironmentVariable("QG_TEST_ROOT"));
            Catalog.Root=Path.Combine(project,"Resources");
            if(args.Length==2 && args[1]=="indexperf") return QueryTiming(project);
            if(args.Length==2 && System.Text.RegularExpressions.Regex.IsMatch(args[1],@"^(?:oa|ds)-(?:probe|ab|holdout|refine|stable|release|semantics|duration)$")) return CloudExperiment(project,args[1]).GetAwaiter().GetResult();
            if(args.Length==2 && new[]{"configured","scope-plans","scope-typography","scope-papers","scope-layers","scope-reading","scope-terms","scope-counts","scope-check","scope-hy3","replay537","switchfast","articlepdf","articlehy","articlehyfull","boundarypdf","boundaryhy","patentpdf","patenthy","soak","flores-mozilla","flores-hy3","paired-hy3","paired-mozilla","packaged","components","localparts","directparts","ownership","docslive","wire-extra","wire-hy3","wire-cpu","fetch-components","fetch-document","getdocs","gethy","getextra","docs","docshy","docstest","v140","citations","wordbreaks","readingperf","scope-formula","scope-symbols","scope-measure","scope-measure-split","fragments","procedures-before","procedures","relations-base","relations-dev","relations-final","relations-retest","relations-probe","relations-check","wordforms","punctuation","logicpairs","journals","clinical","clinical-fast","clinical-hy","dense-check","dense-fast","amounts","amounts-fast","accuracy","evaluate-fast","evaluate-hy","fastbaseline","fastcheck","hycheck"}.Contains(args[1])) return Verify140(project,args[1]);
            if(args.Length==2 && args[1]=="compat-session") return CompatibleSession(project).GetAwaiter().GetResult();
            if(args.Length==2 && (args[1]=="compat-dev" || args[1]=="compat-holdout")) return CustomDirectionTrials(project,args[1]=="compat-holdout").GetAwaiter().GetResult();
            if(args.Length>1 && args[1]=="tiers") return TierTest(project);
            if(args.Length==2 && args[1]=="live-tier-opt-in") return TierTest(project,true);
            if(args.Length>1 && args[1]=="benchmark") return Benchmark(project);
            if(args.Length>1 && args[1]=="startup") {
                var timer=Stopwatch.StartNew();
                Action<string> memory=phase=>{
                    using(var host=Process.GetCurrentProcess()) Console.WriteLine("{0}: working_set_bytes={1} private_commit_bytes={2} managed={3}",phase,host.WorkingSet64,host.PrivateMemorySize64,GC.GetTotalMemory(false));
                };
                memory("Before WPF");
                ReaderLibraries.Register();
                var app=new QuickGlossApp(new TranslationClient(new Fake()));
                memory("After styles");
                app.InitViews();
                memory("After views");
                long began;
                if(Int64.TryParse(Environment.GetEnvironmentVariable("QG_TEST_CLOCK"),out began))
                    Console.WriteLine("Launch-to-views {0}ms",(Stopwatch.GetTimestamp()-began)*1000L/Stopwatch.Frequency);
                Console.WriteLine("Views {0}ms",timer.ElapsedMilliseconds);
                Lexicon.Warm();
                Console.WriteLine("Index warm {0}ms",timer.ElapsedMilliseconds);
                System.Threading.Thread.Sleep(1200);
                using(var host=Process.GetCurrentProcess())
                    Console.WriteLine("Idle host working_set_bytes={0} private_commit_bytes={1}",host.WorkingSet64,host.PrivateMemorySize64);
                Check(System.Windows.Media.RenderOptions.ProcessRenderMode==System.Windows.Interop.RenderMode.SoftwareOnly,"lightweight popup composition");
                QuickGlossApp.ReaderRendering(true);
                Check(System.Windows.Media.RenderOptions.ProcessRenderMode==System.Windows.Interop.RenderMode.Default,"reader restores system rendering");
                QuickGlossApp.ReaderRendering(false);
                Check(System.Windows.Media.RenderOptions.ProcessRenderMode==System.Windows.Interop.RenderMode.SoftwareOnly,"return to lightweight composition");
                Lexicon.Close(); app.Shutdown();
                return 0;
            }
            if(args.Length>1 && args[1]=="resilience") {
                Directory.CreateDirectory(Catalog.Home);
                CheckHttpAssets().GetAwaiter().GetResult();
                var bytes=System.Text.Encoding.UTF8.GetBytes("local test asset");
                var asset=new AssetInfo{Id="fixture",Name="test",Bytes=bytes.Length,Url="https://example.invalid/test"};
                using(var sha=System.Security.Cryptography.SHA256.Create()) asset.Hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                bool rejected=false;
                try {asset.CheckSpace(asset.Space-1);} catch(Problem) {rejected=true;}
                Check(rejected,"simulated low space before download");
                var previous=Path.Combine(Catalog.Home,"fixture-1234567890.gguf");
                File.WriteAllText(previous,"older");
                File.WriteAllBytes(asset.Partial,new byte[bytes.Length]);
                rejected=false;
                try {asset.Download(delegate{},CancellationToken.None).GetAwaiter().GetResult();} catch(Problem) {rejected=true;}
                Check(rejected && !File.Exists(asset.Partial) && !asset.Installed && asset.PreviousVersion,"reject bad digest and preserve installed version");
                File.WriteAllBytes(asset.Partial,bytes);
                asset.CheckSpace(asset.Space-asset.Bytes);
                bool paused=false;
                try {asset.Download(delegate{},new CancellationToken(true)).GetAwaiter().GetResult();} catch(OperationCanceledException) {paused=true;}
                Check(paused && !asset.Installed && File.Exists(asset.Partial),"cancel retains partial bytes");
                asset.Download(delegate{},CancellationToken.None).GetAwaiter().GetResult();
                Check(asset.Installed && File.ReadAllBytes(asset.Target).SequenceEqual(bytes) && File.ReadAllText(previous)=="older","resume at verification, previous version intact");
                asset.Remove();
                Check(!asset.Installed && asset.PreviousVersion,"remove test asset only");
                var cfg=new Options();
                var plan=new Language{Direction=1};
                bool low=false;
                try {
                    LocalEngine.Translate(cfg,plan,"The results were published yesterday.",s=>{throw new OutOfMemoryException();},CancellationToken.None).GetAwaiter().GetResult();
                } catch(Problem e) {low=e.Message.Contains("内存");}
                Check(low,"simulated out-of-memory on output surfaces a local error");
                try {
                    var result=LocalEngine.Translate(cfg,plan,"The results were published yesterday.",delegate{},CancellationToken.None).GetAwaiter().GetResult();
                    Check(result.Contains("昨天") || result.Contains("昨日"),"worker restart after memory error");
                } finally {LocalEngine.Release();}
                return 0;
            }
            if(args.Length>1 && (args[1]=="integration" || args[1]=="background" || args[1]=="background-python")) return IntegrationTest(args[1]);
            if(args.Length>1 && (args[1]=="cooldown" || args[1]=="cooldownhy")) {
                var profile=new Options();
                if(args[1]=="cooldownhy") {
                    Catalog.Data=Path.Combine(project,"source","lib","140","download-test");
                    profile.Local.Tier=Tier.Balanced;
                    Check(Catalog.Ready("hy3"),"verified isolated Hy-MT3 install");
                }
                var http=new Fake();
                var translator=new TranslationClient(http);
                try {
                    string input="The train leaves in the morning.";
                    Func<string> run=()=>translator.Translate(profile,input,delegate{},CancellationToken.None).GetAwaiter().GetResult();
                    var output=run();
                    var worker=typeof(LocalEngine).GetField("worker",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
                    var process=(Process)worker.GetValue(null);
                    Check(process!=null && !process.HasExited && process.Id!=Process.GetCurrentProcess().Id,"CPU worker active");
                    process.Kill();process.WaitForExit(5000);
                    Check(!String.IsNullOrWhiteSpace(output) && run()==output,"worker recovers after forced exit");
                    int id=((Process)worker.GetValue(null)).Id;
                    using(var monitor=Process.GetProcessById(id)) {
                        long bytes=monitor.WorkingSet64;
                        var clock=Stopwatch.StartNew();
                        Check(monitor.WaitForExit(190000),"CPU model automatically released");
                        Console.WriteLine("Worker resident bytes "+bytes+" released at "+clock.ElapsedMilliseconds+"ms");
                    }
                    Check(run()==output && http.calls==0,"lazy restart after actual idle timeout with zero provider calls");
                } finally {LocalEngine.Release();}
                return 0;
            }
            if(args.Length==2 && args[1]=="reading") return ReadingQuality(project);
            if(args.Length>1 && args[1]=="challenge") {
                var fakeTransport=new Fake();
                var translate=new TranslationClient(fakeTransport);
                var options=new Options();
                int failed=0,complete=0;
                string output=Path.Combine(project,"source","lib","130","challenge-out.tsv");
                using(var file=new StreamWriter(output,false,new System.Text.UTF8Encoding(true))) try {
                    file.WriteLine("kind\tinput\ttranslation\tpass\twarning");
                    foreach(string row in File.ReadAllLines(Path.Combine(project,"source","Challenge.tsv"))) {
                        if(row.Length==0) continue;
                        var cols=row.Split('\t');
                        string result=translate.Translate(options,cols[1],delegate{},CancellationToken.None).GetAwaiter().GetResult();
                        bool pass=cols[2].Split('+').All(set=>set.Split('/').Any(t=>result.Contains(t))) &&
                            (cols.Length<4 || String.IsNullOrEmpty(cols[3]) || !cols[3].Split('/').Any(t=>result.Contains(t))) &&
                            !result.Contains("[QG");
                        file.WriteLine(String.Join("\t",cols[0],cols[1],result,pass,Language.Review(cols[1],result)));
                        complete++;
                        if(!pass) {failed++;Console.WriteLine("CHECK "+cols[1]+" => "+result);}
                    }
                    foreach(string table in new[]{"DrugTerms","PharmaCompanies","DrugBrands","ReferenceNames"}) {
                        int seen=0,miss=0;
                        foreach(string line in File.ReadAllLines(Path.Combine(project,"source",table+".tsv"))) {
                            var c=line.Split('\t');
                            var card=Lexicon.Find(options,c[0]);
                            if(card==null || !card.Primary.Contains(c[1]) || (c.Length==3 && c[2]=="core" && !card.Primary.Contains(c[0]))) {
                                if(miss++<12) Console.WriteLine("CHECK "+c[0]+" => "+(card==null?"none":card.Primary));
                            }
                            seen++;
                        }
                        Check(seen>0 && miss==0,table+" actual lookup "+(seen-miss)+"/"+seen);
                    }
                    var forced=new Options{ForceEngine=true};
                    var plan=Language.Prepare(forced,"Blinatumomab",TranslationMode.Auto);
                    Check(plan.Hit==null && plan.Restore("音译错误")=="贝林妥欧单抗" &&
                        Language.Prepare(forced,"The trial compared blinatumomab.",TranslationMode.Auto).Restore("整句")=="整句",
                        "curated exact generic survives local tier changes without overriding sentences");
                    Check(fakeTransport.calls==0,"challenge offline");
                    Console.WriteLine("Phrase and value checks "+(complete-failed)+"/"+complete);
                } finally {LocalEngine.Release();Lexicon.Close();}
                return failed>0?1:0;
            }
            if(args.Length>1 && args[1]=="connect") {
                TranslationClient.ConfigureTransport();
                var client=new TranslationClient();
                foreach(var provider in new[]{Provider.OpenAI,Provider.DeepSeek}) {
                    using(var timer=new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                        client.Check(ApiProfile.New(provider),timer.Token).GetAwaiter().GetResult();
                    Check(true,"keyless endpoint "+provider);
                }
                return 0;
            }
            if(args.Length>1 && args[1]=="live-opt-in") {
                TranslationClient.ConfigureTransport();
                var saved=Options.Read(Options.Location);
                var client=new TranslationClient();
                int attempts=0,successes=0;
                foreach(Provider provider in new[]{Provider.OpenAI,Provider.DeepSeek,Provider.Custom}) {
                    var p=saved.For(provider);
                    if(!p.HasValidKey()) {Console.WriteLine("SKIP "+provider+" not configured");continue;}
                    var profile=new Options().Select(p);
                    profile.Local.Tier=Tier.Cloud;profile.Direction=1;
                    profile.Local.Disabled=Lexicon.DefaultOrder.ToArray();
                    int updates=0;
                    using(var timeout=new CancellationTokenSource(35000)) try {
                        ++attempts;
                        string output=client.Translate(profile,"The meeting will begin tomorrow at 9.",part=>{updates++;},timeout.Token).GetAwaiter().GetResult();
                        bool ok=updates>0 && (output.Contains("明天") || output.Contains("明日")) && (output.Contains("9") || output.Contains("九"));
                        Console.WriteLine((ok?"PASS ":"FAIL ")+provider+" streamed="+(updates>0)+" meaning="+ok);
                        if(ok) successes++;
                    } catch(Exception error) {Console.WriteLine("FAIL "+provider+" "+(error is Problem?error.Message:error.GetType().Name));}
                }
                Console.WriteLine("Live smoke: "+successes+"/"+attempts);
                return successes==attempts && attempts>0?0:1;
            }
            if(args.Length>1 && args[1]=="bundle") {
                var release=Environment.GetEnvironmentVariable("QG_VERIFY_SIDECARS")??Path.Combine(project,"..","packages","v200-beta2");
                var version=Releases.Current.ToString(3);
                var server=new UpdateServer {target=Releases.Root+"tag/v"+version,version=version,
                    checksum=File.ReadAllText(Path.Combine(release,Releases.Package+".sha256")),
                    package=File.ReadAllBytes(Path.Combine(release,Releases.Package))};
                using(var releases=new Releases(server)) {
                    var latest=releases.Latest(CancellationToken.None).Result;
                    Check(latest==Releases.Current,"versioned local fixture");
                    var bytes=releases.Download(latest,null,CancellationToken.None).Result;
                    Directory.CreateDirectory(Catalog.Data);
                    string path=Path.Combine(Catalog.Data,"QuickGloss.exe");
                    File.WriteAllText(path,"old");
                    UpdateInstall.Replace(path,latest,bytes,delegate{});
                    Check(!server.receivedSecret && bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(project,"QuickGloss.exe"))),"compatible updater installs packaged binary in isolated directory");
                    Catalog.Root=Path.Combine(Catalog.Data,"standalone");
                    foreach(var pack in Catalog.Items.Values.Where(x=>x.Count>0 || x.Id=="mozilla" || x.Id=="bridge")) {
                        var recovery=Path.Combine(release,"QuickGloss-"+pack.Id+".zip");
                        Check(new FileInfo(recovery).Length==pack.Bytes && BabelRuntime.Digest(recovery)==pack.Hash,"recovery download "+pack.Id);
                        using(var zip=new System.IO.Compression.ZipArchive(File.OpenRead(recovery)))
                            Check(zip.GetEntry(pack.Id=="bridge"?"LICENSE":"RESOURCE-NOTICE.md")!=null,"recovery notices "+pack.Id);
                        pack.InstallBuiltIn(recovery);
                        Check(pack.Installed,"verify and install "+pack.Id);
                    }
                    Check(BabelRuntime.Bridge!=null && File.Exists(Path.Combine(Catalog.Items["bridge"].Target,"LICENSE")),"standalone has matching PDF filter and license");
                    Check(Catalog.Ready("mozilla") && Lexicon.Find(new Options(),"affinity").Primary.Contains("亲和力"),"independent resources work without bundled folder");
                    Lexicon.Close();
                }
                return 0;
            }
            if(args.Length>1 && args[1].StartsWith("engine-")) return Samples(project,args[1].Substring(7),true);
            if(args.Length>1 && args[1].StartsWith("samples")) return Samples(project,args[1].Split('-').Last()=="samples"?"mozilla":args[1].Split('-').Last());
            var o=new Options();
            if(args.Length>1 && args[1]=="screens") {
                var output=Environment.GetEnvironmentVariable("QG_FIXTURE_IMAGES")??Path.Combine(project,"source","lib","130","renders");
                Directory.CreateDirectory(output);
                Directory.SetCurrentDirectory(output);
                var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                QuickGlossApp.ReaderRendering(false);
                UI.LoadStyles(app);
                var settings=new Preferences(o);
                Render(settings.Window,"local",462,2);
                var docWindow=new DocumentWindow(new TranslationClient(new Fake()),()=>o,delegate{});
                Render(docWindow.Window,"documents",618,2);
                docWindow.Add(new[]{Path.Combine(project,"source","lib","140","pdf","Layout study.pdf"),Path.Combine(project,"source","lib","140","pdf","Scanned.pdf")});
                ((TextBox)docWindow.Window.FindName("Destination")).Text=@"D:\阅读资料\译文";
                Render(docWindow.Window,"document-queue",618,2);
                var review=new DocumentBatch.Item{File="Layout study.pdf"};
                review.Flag("The event rate fell from 24% to 12%.","事件发生率下降了 12%。","请核对数字、单位、符号和缩写  ·  24% 12% → 12%");
                review.Flag("The median age was 42 years.","平均年龄为 42 岁。","请核对中位数与均值");
                Panels.ReviewPdf(docWindow.Window,review,w=>Render(w,"document-review",572,2));
                for(int n=3;n<=82;n++)
                    review.Flag("Group "+n+" sent a report.","第 "+n+" 组提交了报告。","请核对组别与数字");
                Panels.ReviewPdf(docWindow.Window,review,w=>{
                    var next=(Button)w.FindName("ReviewNext");
                    var prev=(Button)w.FindName("ReviewPrevious");
                    var pages=(ComboBox)w.FindName("ReviewPage");
                    var visible=(StackPanel)w.FindName("ReviewItems");
                    Check(pages.Items.Count==14 && pages.SelectedIndex==0 && !prev.IsEnabled && next.IsEnabled && visible.Children.Count==12,"limit review controls to six pairs");
                    next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(pages.SelectedIndex==1 && prev.IsEnabled && ((TextBlock)visible.Children[0]).Text.StartsWith("7 "),"review next group");
                    pages.SelectedIndex=13;
                    var last=(TextBox)visible.Children[7];
                    Check(visible.Children.Count==8 && !next.IsEnabled && last.IsReadOnly && last.Text.Contains("Group 82") && last.Text.Contains("第 82 组"),"jump past thirty to last pair");
                    prev.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(pages.SelectedIndex==12 && next.IsEnabled && ((TextBlock)visible.Children[0]).Text.StartsWith("73 "),"review previous group");
                    pages.SelectedIndex=0;
                    Render(w,"document-review-many",572,2);
                });
                var limited=new DocumentBatch.Item();
                for(int n=0;n<2550;n++) limited.Flag("a","b","reason");
                Check(limited.Warnings==2550 && limited.Review.Count==2500,"retain count and bound review list");
                limited=new DocumentBatch.Item();
                string longPart=new string('a',3000);
                for(int n=0;n<300;n++) limited.Flag(longPart,longPart,"check");
                int shown=limited.Review.Count;
                limited.Flag("x","y","check");
                Check(limited.Warnings==301 && shown==249 && limited.Review.Count==shown,"bounded review remains a prefix");
                Panels.ConfirmPdf(docWindow.Window,o,new PdfEstimate{Pages=12,Input=23540,Output=11530},w=>Render(w,"document-confirm",490,2));
                Panels.Models(settings.Window,o.Local,w=>Render(w,"models",595,2));
                Panels.Advanced(settings.Window,o.Local,w=>Render(w,"advanced",550,2));
                var assets=new[]{Catalog.Items["cpu"],Catalog.Items["hy3"]};
                Panels.DownloadView(settings.Window,assets,w=>Render(w,"download",480,2));
                var index=LocalComponents.Find(project,assets);
                if(index!=null) Panels.DownloadView(settings.Window,assets,w=>Render(w,"download-local",480,2),index);
                Panels.Dictionaries(settings.Window,o.Local,w=>Render(w,"dictionaries",550,2));
                var popup=new ResultView();
                popup.SetSource("affinity");
                popup.DisplayTools(o,Lexicon.Find(o,"affinity"));
                Render(popup.Window,"word",366,2);
                o.Local.Voice=true;
                popup.DisplayTools(o,Lexicon.Find(o,"affinity"),true);
                Render(popup.Window,"context-start",366,2);
                popup.SetSource("affinity",true); popup.DisplayTools(o,null,false,true);
                popup.SetText("QuickGloss","上下文译文\n受体的结合亲和力高于预期。",true,false);
                Render(popup.Window,"context-result",366,2);
                o.Local.Voice=false;
                ((Button)popup.Window.FindName("MoreWord")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Render(popup.Window,"context-side",366,2);
                popup.RestoreWord();
                ((Button)popup.Window.FindName("MoreWord")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Render(popup.Window,"expanded",366,2);
                popup.SetSource("Blincyto");
                popup.DisplayTools(o,Lexicon.Find(o,"Blincyto"));
                Render(popup.Window,"blincyto",366,2);
                popup.SetSource("The antibody exhibited high binding affinity.");
                popup.DisplayTools(o);
                popup.SetText("QuickGloss","抗体表现出高结合亲和力。",true,false);
                Render(popup.Window,"sentence",366,2);
                ((RadioButton)settings.Window.FindName("Tier3")).IsChecked=true;
                Render(settings.Window,"cloud",462,2);
                ((RadioButton)settings.Window.FindName("SelectDeepSeek")).IsChecked=true;
                Render(settings.Window,"deepseek",462,2);
                ((RadioButton)settings.Window.FindName("SelectCustom")).IsChecked=true;
                Render(settings.Window,"custom",462,2);
                if(Environment.GetEnvironmentVariable("QG_TEST_DESKTOP")!=null) {
                    QuietTests.Verify();
                    Check(Lexicon.Entries().Count==0 && Lexicon.Stars().Count==0,"synthetic gallery starts empty");
                    Lexicon.Change(new[]{new[]{"binding affinity","结合亲和力"},new[]{"confidence interval","置信区间"},new[]{"disease activity","疾病活动度"}});
                    Panels.Terms(settings.Window,"binding affinity",w=>Render(w,"personal",550,2));
                    Lexicon.Star("systemic lupus erythematosus","系统性红斑狼疮");
                    Lexicon.Star("binding affinity","结合亲和力");
                    Lexicon.Star("disease activity","疾病活动度");
                    Panels.Saved(settings.Window,w=>Render(w,"starred",550,2));
                }
                app.Shutdown();return 0;
            }
            var fake=new Fake();
            var api=new TranslationClient(fake);
            Check(!o.Cloud && o.Ready && o.Local.Active=="mozilla","keyless default");
            Check(Catalog.Engine(Tier.Balanced)=="hy3" && Catalog.LocalIds.Length==2,"specified default models");
            Check(Lexicon.Find(o,"binding affinity").Primary.Contains("结合亲和力"),"whole phrase");
            Check(Lexicon.Find(o,"immune checkpoint inhibitor").Primary.Contains("免疫检查点抑制剂") &&
                Lexicon.Find(o,"interquartile range").Primary.Contains("四分位距"),"clinical and statistical phrases");
            var wiki=Lexicon.Find(o,"myasthenia gravis");
            Check(wiki.Primary.Contains("重症肌无力") && wiki.Sources.Contains("Q8285"),"Wikidata source and Simplified Chinese");
            Check(Expressions.Count>=280 && Language.Prepare(o,"We should call it a day.",TranslationMode.Extended).Hit=="我们应该收工。" &&
                Language.Prepare(o,"We should call it a day.",TranslationMode.Literal).Hit==null,"idioms respect explicit literal mode");
            Check(Lexicon.Find(o,"antibodies").Primary.Contains("抗体"),"word forms");
            Check(Lexicon.Find(o,"CAT").Primary.Contains("过氧化氢酶") && !Lexicon.Find(o,"cat").Primary.Contains("过氧化氢酶"),"case sensitivity");
            Check(Lexicon.Find(o,"affinity").Phone.Length>0,"phonetics");
            Lexicon.Change(new[]{new[]{"affinity","词典译名"}});
            try {
                foreach(var scope in new[]{"paper","another-page",""}) {
                    o.Document=scope;
                    Check(Lexicon.Find(o,"affinity").Primary.StartsWith("词典译名"),"user dictionary across documents and popup "+scope);
                    var read=new Options {ReadingText=true,Document=scope};
                    Check(Language.Prepare(read,"affinity",TranslationMode.Literal).Hit=="词典译名","reader uses only chosen user term "+scope);
                }
            } finally {Lexicon.Change(new[]{new[]{"affinity",""}});}
            Check(Language.Review("组间差异并不显著","There is a significant difference.")!=null,"reverse negation");
            Check(Language.Review("A 12, B 21","甲 21，乙 12")!=null,"swapped observations");
            Check(Language.Review("1.0 × 10⁻⁵","1.0 × 10⁵")!=null,"negative exponents");
            var safe=new Options{Explain=true,Context="A secret sk-fake_test_1234567890001."};
            safe.Local.Tier=Tier.Cloud;
            bool blocked=false;
            try {Language.Prepare(safe,"word",TranslationMode.Auto);} catch(Problem) {blocked=true;}
            Check(blocked,"block secrets in additional context");
            var before=o.Local.Fingerprint();
            Lexicon.Manage(Catalog.Items["quick"],false);
            Check(o.Local.Fingerprint()!=before && !Lexicon.Find(o,"affinity").Sources.Contains("QuickGloss"),"uninstall built-in index without stale data");
            Lexicon.Manage(Catalog.Items["quick"],true);
            Check(Lexicon.Find(o,"affinity").Sources.Contains("QuickGloss"),"rebuild from local zip");
            Check(Language.Review("P < 0.05","P > 0.05")!=null,"comparison mismatch");
            Check(Language.Review("not significantly increased","显著增加")!=null,"negation");
            var articles=new List<Passage>{new Passage(1,"This is an abstract.")};
            var book=new Reading("test",articles){Identity="test-article"};
            articles[0].Set("摘要",true);
            ReadingMemory.Put(book.Identity,o,articles[0]);
            var copy=new List<Passage>{new Passage(1,articles[0].Source)};
            Check(!ReadingMemory.Restore(book,copy,0,o) && copy[0].Output=="摘要","persistent memory restores exact profile");
            Func<List<Passage>> clinicalSection=()=>new List<Passage>{new Passage(1,"A clinical trial."),new Passage(2,articles[0].Source),new Passage(3,"Participants with a low baseline risk.")};
            var localRows=clinicalSection();
            ReadingMemory.Restore(book,localRows,0,o);
            Check(!localRows[1].Done,"a biomedical section cannot restore ordinary prose from another section");
            var clinicalProfile=o.Select(o.Snapshot());clinicalProfile.Biomedical=true;
            localRows[1].Set("研究摘要",true);
            ReadingMemory.Put(book.Identity,clinicalProfile,localRows[1]);
            localRows=clinicalSection();
            ReadingMemory.Restore(book,localRows,0,o);
            copy=new List<Passage>{new Passage(1,articles[0].Source)};
            ReadingMemory.Restore(book,copy,0,o);
            Check(localRows[1].Output=="研究摘要" && copy[0].Output=="摘要","reopen clinical and ordinary paragraphs independently");
            o.Local.Tier=Tier.Balanced;
            copy=new List<Passage>{new Passage(1,articles[0].Source)};
            Check(!ReadingMemory.Restore(book,copy,0,o) && !copy[0].Done,"a different model must not restore another cache");
            o.Local.Tier=Tier.Fast;
            foreach(var field in new[]{"style","terms","direction","provider"}) {
                var changed=o.Select(o.Snapshot());
                if(field=="style") changed.DefaultMode=TranslationMode.Literal;
                if(field=="terms") changed.Local.Disabled=new[]{"medicine"};
                if(field=="direction") changed.Direction=2;
                if(field=="provider") {changed.Local.Tier=Tier.Cloud;changed.Service=Provider.DeepSeek;}
                var different=new List<Passage>{new Passage(1,articles[0].Source)};
                ReadingMemory.Restore(book,different,0,changed);
                Check(!different[0].Done,"separate cache keys · "+field);
            }
            ReadingMemory.Clear(book.Identity);
            copy=new List<Passage>{new Passage(1,articles[0].Source)};
            ReadingMemory.Restore(book,copy,0,o);
            Check(!copy[0].Done,"clear one document");
            o.Local.Private=true;
            ReadingMemory.Put(book.Identity,o,articles[0]);
            o.Local.Private=false;
            copy=new List<Passage>{new Passage(1,articles[0].Source)};
            ReadingMemory.Restore(book,copy,0,o);
            Check(!copy[0].Done,"private translations remain transient");
            o.Local.Tier=Tier.Fast;
            o.Key="sk-offline_dummy_000001";
            using(var cancel=new CancellationTokenSource(180000)) {
                try {
                    if(args.Length>1 && args[1]=="packs") {
                        TranslationClient.ConfigureTransport();
                        Lexicon.Close();
                        Catalog.Data=Path.Combine(project,"source","lib","130","test");
                        foreach(var key in new[]{"extra"}) {
                            var asset=Catalog.Items[key];
                            if(!asset.Installed) asset.Download(delegate{},cancel.Token).GetAwaiter().GetResult();
                            Check(asset.Installed,"pack ready "+key);
                        }
                        using(var db=new Lite(Catalog.Items["extra"].Target,true)) {
                            var total=db.Query("SELECT count(*) FROM stardict");
                            Check(Int32.Parse(total[0][0])>3000000,"extended SQLite "+total[0][0]);
                        }
                    }
                    if(args.Length>1 && args[1]=="models") {
                        Catalog.Data=Path.Combine(project,"source","lib","130","test");
                        TranslationClient.ConfigureTransport();
                        foreach(var id in new[]{"cpu","hy3"}) {
                            var asset=Catalog.Items[id];
                            if(!asset.Installed) asset.Download(delegate{},cancel.Token).GetAwaiter().GetResult();
                        }
                        foreach(Tier tier in new[]{Tier.Balanced}) {
                            o.Local.Tier=tier;
                            Check(Catalog.Ready(o.Local.Active),"test bundle "+o.Engine);
                            string answer=api.Translate(o,"The antibody exhibited high binding affinity.",delegate{},cancel.Token).GetAwaiter().GetResult();
                            Console.WriteLine(answer);
                            Check(System.Text.RegularExpressions.Regex.IsMatch(answer,"[一-龥]"),o.Engine);
                            answer=api.Translate(o,"会议将在明天开始。",delegate{},cancel.Token).GetAwaiter().GetResult();
                            Console.WriteLine(answer);
                            Check(System.Text.RegularExpressions.Regex.IsMatch(answer,"(?i)tomorrow"),o.Engine+" reverse");
                        }
                        o.Local.Tier=Tier.Fast;
                    }
                    foreach(string text in new[]{"The antibody exhibited high binding affinity.","The study results did not change significantly.","研究结果并没有显著变化。"}) {
                        var watch=Stopwatch.StartNew();
                        string answer=api.Translate(o,text,delegate{},cancel.Token).GetAwaiter().GetResult();
                        Console.WriteLine(text+" -> "+answer+" "+watch.ElapsedMilliseconds+" ms");
                        Check(System.Text.RegularExpressions.Regex.IsMatch(answer,text[0]>127?"[a-zA-Z]":"[一-龥]"),"Mozilla CPU");
                    }
                    foreach(string check in new[]{"The distance was ≥ 10 km.","The observed frequency is 3.5 × 10⁻⁴.","The label reads H₂O.","The table lists 10 mL and 20 mL."}) {
                        var result=api.Translate(o,check,delegate{},cancel.Token).GetAwaiter().GetResult();
                        Console.WriteLine(result);
                        Check(Language.Review(check,result)==null && !result.Contains("QG"),"protected values in translation");
                    }
                    o.Explain=true;
                    o.Context="The reported binding affinity was higher than the value in the table.";
                    var meaning=api.Translate(o,"affinity",delegate{},cancel.Token).GetAwaiter().GetResult();
                    Check(meaning.StartsWith("上下文译文") && meaning.Contains("结合亲和力"),"fixed engines show translated context");
                    o.Explain=false;o.Context="";
                    Check(api.MatchPhrase(o,"one","一",0,3,cancel.Token).Result=="NONE","local mark");
                    Check(fake.calls==0,"no provider requests when local");
                    o.Local.Tier=Tier.Cloud;
                    Check(api.Translate(o,"binding affinity",delegate{},cancel.Token).Result.Contains("结合亲和力") && fake.calls==0,"dictionary before cloud");
                } finally { LocalEngine.Release();Lexicon.Close(); }
            }
            Console.WriteLine("Passed "+count+" offline checks.");
            return 0;
        }
    }
}
