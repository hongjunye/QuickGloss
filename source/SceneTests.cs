using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace QuickGloss {
 internal static partial class Tests {
  static void CycleScene(Window w,Func<bool> ready=null) {
    var end=DateTime.UtcNow.AddSeconds(4);
    do {
      w.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
      w.UpdateLayout();
      if(ready==null || ready()) return;
      Thread.Sleep(10);
    } while(DateTime.UtcNow<end);
    throw new InvalidOperationException("No expected scene state: "+w.Title);
  }
  // Optional software render. Only synthetic accounts are used, on the
  // test process' own desktop. No screenshots of other applications.
  static void DrawScene(Window w,string file) {
    string root=Environment.GetEnvironmentVariable("QG_SCENE_RENDER");
    if(String.IsNullOrEmpty(root)) return;
    QuietTests.Verify();
    Directory.CreateDirectory(root);
    if(!w.IsVisible) w.Show();
    CycleScene(w);
    var el=(FrameworkElement)w.Content;
    var bmp=new RenderTargetBitmap((int)Math.Ceiling(el.ActualWidth)*2,(int)Math.Ceiling(el.ActualHeight)*2,192,192,PixelFormats.Pbgra32);
    bmp.Render(el);
    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
    using(var dest=File.Create(Path.Combine(root,file+".png"))) png.Save(dest);
  }
  static void SceneChecks(TranslationClient api,PlanService backend) {
    int requests=backend.Calls;
    var initial=new Options();
    Check(initial.Local.Tier==Tier.Fast && initial.Choice(Scene.Reading).Tier==Tier.Balanced &&
      initial.Choice(Scene.Printing).Tier==Tier.Balanced && initial.Local.AutoPrices,
      "new user defaults to fast selection and balanced reading and documents");
    var cloud=planOptions.Select(planOptions.Snapshot());
    cloud.FreezeScenes();
    var a=cloud.Choice(Scene.Selection);
    var paid=SceneChoice.From(cloud.For(Provider.OpenAI),Tier.Cloud);
    Check(a.Same(cloud.ReaderDefault) && a.Same(cloud.PrintDefault) && !a.Paid && paid.Paid,
      "legacy cloud profile migrates to three independent copies without changing billing");
    var skip=cloud.WithDefault(Scene.Selection,a.At(Tier.Fast));
    Check(skip.Local.Tier==Tier.Fast && skip.ReaderDefault.Same(a) && skip.PrintDefault.Same(a),
      "pin selection only without changing the other scenes");
    var balanced=skip.WithDefault(Scene.Printing,a.At(Tier.Balanced));
    var mixed=balanced.WithDefault(Scene.Reading,paid);
    Check(mixed.Resolve(Scene.Reading).Key=="sk-test_local_00000000" && mixed.Resolve(Scene.Printing).Local.Tier==Tier.Balanced &&
      mixed.Local.Tier==Tier.Fast && !balanced.Choice(Scene.Reading).Paid && cloud.Local.Tier==Tier.Cloud,
      "pin a reading API independently and preserve the original object");
    bool blocked=false;
    try {mixed.WithDefault(Scene.Reading,a.At(Tier.Fast));} catch(Problem) {blocked=true;}
    Check(blocked && !mixed.Local.AllowFastDocuments,"advanced feature fast override is closed by default");
    var risk=mixed.Select(mixed.Snapshot());risk.Local.AllowFastDocuments=true;
    risk=risk.WithDefault(Scene.Printing,a.At(Tier.Fast));
    Check(risk.Resolve(Scene.Printing).Local.Tier==Tier.Fast,"explicit advanced override enables fast for documents");
    risk.Local.AllowFastDocuments=false;risk.FreezeScenes();
    Check(risk.PrintDefault.Tier==Tier.Balanced && risk.ReaderDefault.Same(paid),"disabling the override only resets the now-prohibited choice");
    var privateCopy=mixed.Select(mixed.For(Provider.OpenAI));privateCopy.Remember=false;
    Check(!privateCopy.Persistent().For(Provider.OpenAI).Configured && privateCopy.Persistent().For(Provider.ChatGPT).Configured,
      "session-only API is not persisted while the plan remains available");
    var removed=mixed.Forget(Provider.OpenAI);
    Check(!removed.Resolve(Scene.Reading).HasValidKey() && !removed.Resolve(Scene.Reading).Subscription &&
      removed.For(Provider.ChatGPT).Configured,"a deleted key does not silently reroute unpaid or paid work");
    string testVault=PlanAccess.TestRoot;
    PlanAccess.TestRoot=Path.Combine(testVault,"new-install");
    var draft=new Preferences(initial,api);
    var w=draft.Window;
    Func<string,FrameworkElement> el=n=>(FrameworkElement)w.FindName(n);
    Func<string,bool> on=n=>((RadioButton)el(n)).IsChecked==true;
    Action<string> choose=n=>{((RadioButton)el(n)).IsChecked=true;CycleScene(w);};
    Action<string> click=n=>{((Button)el(n)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));CycleScene(w);};
    Func<ComboBox> model=()=>(ComboBox)el("Model");
    Options saved=null;
    Func<Options,bool> commit=o=>{saved=o;return false;};
    draft.Commit=commit;
    w.Show();CycleScene(w);
    Action<Window,string> press=(panel,id)=>((Button)panel.FindName(id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    Action<Window> show=panel=>{panel.MaxHeight=765;panel.Show();CycleScene(panel);};
    Check(on("Tier0") && el("Tier1").IsVisible && el("Tier3").IsVisible &&
      el("SceneRows")==null && el("Tier0Fast")==null && el("BackHome")==null &&
      !el("CloudPanel").IsVisible && el("Advanced").IsVisible,
      "home retains only the original fast, balanced and cloud tabs with no scene page");
    DrawScene(w,"home");
    choose("Tier3");
    Check(el("CloudPanel").IsVisible && el("SelectPlan").IsVisible && el("SelectOpenAI").IsVisible,
      "subscription is nested under cloud on the original main page");
    choose("Tier0");
    draft.ShowAdvanced(p=>{
      show(p);
      Func<string,RadioButton> tab=id=>(RadioButton)p.FindName(id);
      Check(p.FindName("SceneUsage")==null && tab("Tier0Fast")==null && tab("Tier0Balanced")==null && tab("Tier0Cloud")==null &&
        tab("Tier1Balanced").IsChecked==true && tab("Tier2Balanced").IsChecked==true &&
        !tab("Tier1Fast").IsVisible && !tab("Tier2Fast").IsVisible &&
        ((CheckBox)p.FindName("AutoPrices")).IsVisible && ((CheckBox)p.FindName("AllowFastDocuments")).IsVisible,
        "basic settings include only reading and document defaults, fast protection and price updates");
      DrawScene(p,"initial");
      tab("Tier1Cloud").IsChecked=true;CycleScene(p);
      var sources=(ComboBox)p.FindName("SceneSource1");
      Check(sources.IsVisible && !sources.IsEnabled && !((ComboBox)p.FindName("SceneSource2")).IsVisible &&
        p.FindName("SceneSource0")==null,"only cloud rows expose routing and no keys are duplicated");
      press(p,"Done");CycleScene(p);
      Check(p.IsVisible,"newly selected cloud use cannot be confirmed without a configured service");
      tab("Tier1Balanced").IsChecked=true;press(p,"Done");
    });
    click("Save");
    Check(saved!=null && saved.Choice(Scene.Reading).Tier==Tier.Balanced && !el("CloudPanel").IsVisible,
      "incomplete cloud setup never prevents returning to an offline tier");
    w.Close();
    saved=null;
    PlanAccess.TestRoot=testVault;
    draft=new Preferences(cloud,api);draft.Commit=commit;w=draft.Window;
    w.MaxHeight=765;w.Show();CycleScene(w,()=>model().Items.Count==2);
    Check(on("SelectPlan") && el("PricePanel")==null && el("PlanPanel").IsVisible,
      "ChatGPT lives under cloud without the API price panel");
    DrawScene(w,"plan");
    choose("Tier0");click("Save");
    Check(saved!=null && saved.Local.Tier==Tier.Fast && saved.ReaderDefault.Same(a) && saved.PrintDefault.Same(a),
      "classic home switch changes selection only");
    Func<Window,int,ComboBox> account=(p,i)=>(ComboBox)p.FindName("SceneSource"+i);
    Func<Window,int,ComboBox> choice=(p,i)=>(ComboBox)p.FindName("SceneModel"+i);
    Action<Window,int> paidSource=(panel,i)=>{
      var picker=account(panel,i);
      picker.SelectedIndex=Enumerable.Range(0,picker.Items.Count).First(index=>picker.Items[index].ToString()=="OpenAI");
      CycleScene(panel);
    };
    int modelsBefore=backend.Models;
    draft.ShowAdvanced(p=>{
      show(p);
      Check(account(p,0)==null && account(p,1).IsVisible && account(p,2).IsVisible &&
        account(p,1).SelectedItem.ToString()=="ChatGPT 订阅" && choice(p,1).IsReadOnly && backend.Models==modelsBefore,
        "opening basic settings is offline and restores each selected subscription");
      press(p,"SceneRefresh1");CycleScene(p,()=>choice(p,1).Items.Count==2);
      choice(p,1).SelectedIndex=0;CycleScene(p);
      Check(choice(p,1).Text=="model-2" && choice(p,2).Text=="model-3",
        "one subscription can use distinct models in reading and document translation");
      paidSource(p,2);
      Check(!choice(p,2).IsReadOnly && choice(p,2).Text==paid.Model && choice(p,1).Text=="model-2",
        "use an existing paid credential for documents without changing reading");
      DrawScene(p,"advanced");
      press(p,"Done");
    });
    click("Save");
    Check(saved!=null && saved.Local.Tier==Tier.Fast && saved.ReaderDefault.Model=="model-2" &&
      saved.Resolve(Scene.Reading).Subscription && saved.PrintDefault.Same(paid) && saved.For(Provider.OpenAI).Key==cloud.For(Provider.OpenAI).Key,
      "saving fast selection, subscription reading and paid documents retains both credentials");
    string path=Path.Combine(PlanAccess.TestRoot,"three-scenes.dat");
    saved.Save(path);
    var restored=Options.Read(path);
    Check(restored.Choice(Scene.Selection).Same(saved.Choice(Scene.Selection)) && restored.ReaderDefault.Same(saved.ReaderDefault) &&
      restored.PrintDefault.Same(saved.PrintDefault) && !Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains("sk-test"),
      "independent defaults round-trip in protected preferences");
    Check(on("Tier0") && !el("CloudPanel").IsVisible,"closing basic settings leaves the original main page on selection");
    choose("Tier3");CycleScene(w,()=>model().Items.Count==2);
    choose("SelectOpenAI");CycleScene(w,()=>el("RefreshModels").IsEnabled);
    DrawScene(w,"home-api");click("Save");
    Check(saved.PrintDefault.Same(paid) && saved.ReaderDefault.Same(restored.ReaderDefault) &&
      saved.Choice(Scene.Selection).Same(paid) && el("PriceUpdate")==null && el("Destination")==null &&
      ((PasswordBox)el("ApiKey")).SecurePassword.Length==0,"manual activation of saved API at home keeps other defaults and conceals the key");
    w.Close();
    draft=new Preferences(restored,api);draft.Commit=commit;w=draft.Window;
    w.MaxHeight=575;w.Show();CycleScene(w);
    draft.ShowAdvanced(p=>{
      show(p);
      Check(choice(p,1).Text=="model-2" && choice(p,2).Text==paid.Model,"basic settings reopens with each model intact");
      paidSource(p,1);choice(p,1).Text="gpt-5.4-mini";CycleScene(p);
      Check(choice(p,2).Text==paid.Model,"one API key can have a different model on each row");
      press(p,"Done");
    },Scene.Reading);
    CycleScene(w,()=>el("RefreshModels").IsEnabled);
    Check(on("Tier0") && !el("CloudPanel").IsVisible,
      "changing both document settings leaves the home selection and cloud preferences intact");
    click("Save");
    Check(saved.Resolve(Scene.Reading).Model=="gpt-5.4-mini" && saved.Resolve(Scene.Printing).Model==paid.Model &&
      saved.For(Provider.ChatGPT).PlanId==cloud.PlanId,"switching to API keeps ChatGPT signed in");
    draft.ShowAdvanced(p=>{
      show(p);((RadioButton)p.FindName("Tier2Balanced")).IsChecked=true;p.Close();
    });
    click("Save");
    Check(saved.PrintDefault.Same(paid),"closing basic settings without Done discards its model edits");
    choose("Tier3");CycleScene(w,()=>model().Items.Count==2);
    choose("SelectOpenAI");CycleScene(w,()=>el("RefreshModels").IsEnabled);
    var save=el("Save");var scroller=(ScrollViewer)el("SettingsScroll");
    scroller.ScrollToBottom();CycleScene(w);
    var pos=save.TranslatePoint(new Point(),w);
    Check(scroller.ScrollableHeight>0 && pos.Y>0 && pos.Y+save.ActualHeight<=w.ActualHeight && el("Dismiss").IsVisible,
      "save and close remain accessible at small work-area heights");
    DrawScene(w,"small");
    w.Close();
    var dw=new DocumentWindow(api,()=>restored,delegate{});
    Check(dw.Selected==Tier.Cloud && ((ComboBox)dw.Window.FindName("Engine")).Text.Contains("OpenAI"),
      "document window selects the saved document model, not the selection model");
    DrawScene(dw.Window,"document");
    dw.Window.Close();
    var rw=new DocumentReader(api,restored,false,delegate{});
    Check(((Button)rw.Window.FindName("ReadingTier")).ToolTip.ToString().Contains("ChatGPT"),
      "reading window uses the separate ChatGPT choice");
    rw.Window.Close();
    Check(backend.Calls==requests && !backend.Unexpected,"managing settings and viewing estimates never requests a translation");
    LimitChecks(api,cloud,paid,backend);
    RevisionChecks(api,cloud,restored);
    PriceChecks(api,restored);
  }
  static void LimitChecks(TranslationClient api,Options cloud,SceneChoice paid,PlanService backend) {
    int calls=backend.Calls;
    var busy=PlanAccess.Failure(new System.Net.Http.HttpResponseMessage((System.Net.HttpStatusCode)429),
      "{\"error\":{\"code\":\"rate_limit_exceeded\"}}",cloud.PlanId);
    Check(!PlanAccess.Limited(cloud,busy) && !PlanAccess.Paused(cloud.PlanId),
      "a transient rate limit never triggers a paid handoff or marks subscription quota exhausted");
    string id=cloud.PlanId;
    Action send=()=>Task.Run(()=>api.Generate(cloud,"sample","test",s=>{},CancellationToken.None)).GetAwaiter().GetResult();
    bool hit=false;
    backend.Mode="quota";
    try {send();} catch(Exception e) {hit=PlanAccess.Limited(cloud,e);}
    Check(hit && PlanAccess.Paused(id) && backend.Calls==calls+1 && File.Exists(Path.Combine(PlanAccess.TestRoot,id+".paused")),
      "a real limit response leaves an account-specific pause marker");
    try {send();} catch(PlanLimit) {}
    Check(backend.Calls==calls+1 && !backend.Unexpected,"no later request uses the saved API implicitly");
    var wrapper=new Window();
    wrapper.Show();
    Check(Panels.OnLimit(wrapper,cloud,Scene.Selection,"本次划词",p=>{DrawScene(p,"limit");p.Close();})==null,
      "dismissing the subscription prompt authorizes no alternative");
    var batch=new DocumentBatch(api){Profile=cloud};
    var item=new DocumentBatch.Item{Pages=2,English=1050,Chinese=20,Blocks=20};
    item.Done(new string('A',500));item.Done("一二三四五");
    var later=new DocumentBatch.Item{Pages=4,English=1500,Blocks=26};
    var finished=new DocumentBatch.Item{Pages=9,English=15000,Blocks=80};
    finished.Saved.Add("done.pdf");
    batch.Files.AddRange(new[]{new DocumentBatch.Item{Pages=12},item,later,finished,new DocumentBatch.Item{Pages=8,Error="invalid"}});
    var expected=new PdfEstimate();
    expected.Add(2,0,550,15,18,0);expected.Add(4,0,1500,0,26,0);
    var remaining=batch.Remainder(item,"pending");
    Check(remaining.Remaining && remaining.Pages==6 && remaining.Input==expected.Input && remaining.Output==expected.Output,
      "re-estimate only pending document content, excluding completed and failed files");
    Func<Options> attempt=()=>batch.SwitchRemaining(cloud,new PlanLimit("limit"),item,"pending",CancellationToken.None).GetAwaiter().GetResult();
    Check(attempt()==null && batch.Profile.Subscription,"batch stops without an explicit selection");
    batch.SwitchAfterLimit=o=>Task.FromResult(paid);
    Check(attempt()==null && batch.Profile.Subscription,"selecting a paid provider alone never approves a continuation");
    bool offered=false;
    batch.ApproveRemaining=(o,u)=>{offered=u.Input==expected.Input && u.Remaining && !o.Subscription;return Task.FromResult(false);};
    Check(attempt()==null && offered && batch.Profile.Subscription,"declining the remaining charge keeps the subscription selected");
    batch.ApproveRemaining=(o,u)=>Task.FromResult(true);
    var switched=attempt();
    Check(switched!=null && switched.Service==Provider.OpenAI && switched.Model==paid.Model && switched.Usage!=null &&
      cloud.Subscription && cloud.Choice(Scene.Printing).Service==Provider.ChatGPT && !batch.Profile.Subscription,
      "only explicit approval switches the remaining job, never the saved default");
    Check(!Panels.ConfirmPdf(wrapper,switched,remaining,p=>{DrawScene(p,"remaining");p.Close();}) &&
      !Panels.ConfirmPdf(wrapper,cloud,remaining,p=>{DrawScene(p,"allowance");p.Close();}),
      "closing either cost or plan confirmation never starts a job");
    wrapper.Close();
    int messages=0;
    Action recovered=()=>Interlocked.Increment(ref messages);
    PlanAccess.Recovered+=recovered;
    try {
      backend.Mode="";
      int catalogCount=backend.Models;
      var pref=new Preferences(cloud,api);var w=pref.Window;
      w.Show();CycleScene(w);
      Check(backend.Models==catalogCount && PlanAccess.Paused(id),"opening cloud settings does not resume a paused plan");
      ((Button)w.FindName("RefreshModels")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      CycleScene(w,()=>((ComboBox)w.FindName("Model")).Items.Count==2);
      Check(!PlanAccess.Paused(id) && messages==0 && backend.Calls==calls+1,
        "manual catalog refresh permits retry but does not claim recovered quota or probe a translation");
      w.Close();
      send();send();
      Check(messages==1 && backend.Calls==calls+3 && !backend.Unexpected,"first successful manual retry signals recovery just once");
      string eventData="data: {\"type\":\"response.failed\",\"response\":{\"error\":{\"code\":\"subscription_sharing_usage_limit_exceeded\"}}}\n\n";
      bool stopped=false;
      try {TranslationClient.ReadStream(new StringReader(eventData),s=>{},CancellationToken.None,null,id).GetAwaiter().GetResult();}
      catch(PlanLimit) {stopped=true;}
      Check(stopped && PlanAccess.Paused(id) && !PlanAccess.Limited(cloud.Resolve(Scene.Selection,paid),new PlanLimit("limit")),
        "mid-stream failure pauses the subscription while a paid profile is never treated as a subscription");
      PlanAccess.Resume(id);
    } finally {PlanAccess.Recovered-=recovered;}
  }
  static void PriceChecks(TranslationClient api,Options mixed) {
    var open=Provider.OpenAI;var deep=Provider.DeepSeek;
    TranslationClient.ConfigureTransport();
    if(Environment.GetEnvironmentVariable("QG_PRICE_REVIEW")=="1") {
      foreach(var type in new[]{open,deep}) {
        var sheet=PriceSheet.Parse(type,PriceBook.Download(type).GetAwaiter().GetResult(),DateTime.UtcNow);
        var defaults=PriceSheet.Bundled(type);
        Console.WriteLine("PUBLIC_PRICE "+type+" "+sheet.Rates.Count+" "+sheet.Time.ToString("o"));
        foreach(var pair in sheet.Rates) {
          var prior=defaults.Find(pair.Key);
          if(prior==null || prior.Summary!=pair.Value.Summary) Console.WriteLine("CHANGED "+pair.Key+" "+pair.Value.Summary);
        }
        if(type==Provider.OpenAI) {
          Console.WriteLine("PUBLIC_FAST "+sheet.FastRates.Count);
          foreach(var pair in sheet.FastRates) {
            var prior=defaults.Find(pair.Key,true);
            if(prior==null || prior.Summary!=pair.Value.Summary) Console.WriteLine("CHANGED_FAST "+pair.Key+" "+pair.Value.Summary);
          }
          Check(sheet.FastRates.Count>=10 && sheet.Find("gpt-6-luna",true)!=null,"live Fast sheet parses separately");
        }
        Check(sheet.Rates.Count>=2 && sheet.Rates.Count*2>=defaults.Rates.Count,"live public price sheet parses for "+type);
      }
    }
    string table="Prices per 1M tokens\n### Standard pricing data\n| Model | Output | Cached input | Input |\n|---|---|---|---|\n"+
      String.Join("",PriceSheet.Bundled(open).Rates.Keys.Select(k=>"| "+k+" | $1.23 | $0.001 | $0.45 |\n"))+
                "\n### Fast pricing data\n| Model | Input | Cached input | Output |\n|---|---|---|---|\n"+
                String.Join("",PriceSheet.Bundled(open).FastRates.Keys.Select(k=>"| "+k+" | $0.78 | $0.001 | $2.68 |\n"))+
                "\n### Ultrafast pricing data\n| Model | Input | Output |\n| gpt-6-luna | $8.00 | $12.00 |"+
                "\n### Batch\n| Model | Input | Output |\n| gpt-6-luna | $0.01 | $0.08 |";
    string columns="<table><tr><th>MODEL</th><th>deepseek-flash<sup>1</sup></th><th>deepseek-v4-pro</th></tr>"+
      "<tr><td>1M INPUT TOKENS (CACHE HIT)</td><td>$0.01</td><td>$0.02</td></tr>"+
      "<tr><td>1M INPUT TOKENS (CACHE MISS)</td><td>PEAK</td><td>$0.4</td><td>$1.5</td></tr>"+
      "<tr><td>OFF-PEAK</td><td>$0.2</td><td>$0.75</td></tr>"+
      "<tr><td>1M OUTPUT TOKENS</td><td>PEAK</td><td>$0.8</td><td>$3</td></tr>"+
      "<tr><td>OFF-PEAK</td><td>$0.4</td><td>$1.5</td></tr></table>";
    var ds=PriceSheet.Parse(deep,columns,DateTime.UtcNow).Find("deepseek-flash");
    Check(ds.Variable && ds.LowInput==.2m && ds.LowOutput==.4m && ds.Input==.4m && ds.Output==.8m,
      "DeepSeek peak and off-peak estimates use uncached tokens and preserve model columns");
    var basic=PriceSheet.Parse(open,table,DateTime.UtcNow).Find("gpt-6-luna");
    Check(basic.Input==.45m && basic.Output==1.23m,"OpenAI uses named standard columns, never cached input or batch rates");
    Check(!PriceBook.Supported(Provider.ChatGPT) && !PriceBook.Supported(Provider.Custom) &&
      !PriceBook.Due(Provider.ChatGPT,DateTime.UtcNow) && !PriceBook.Due(Provider.Custom,DateTime.UtcNow),
      "no automatic quote requests for subscriptions or custom endpoints");
    var off=mixed.Select(mixed.Snapshot());off.Local.AutoPrices=false;
    Check(!PriceBook.AutoDue(new Options(),open,DateTime.UtcNow) && !PriceBook.AutoDue(off,open,DateTime.UtcNow) &&
      !PriceBook.AutoDue(mixed,deep,DateTime.UtcNow) && PriceBook.AutoDue(mixed,open,DateTime.UtcNow),
      "only configured official providers participate in weekly updates, and opt-out suppresses them");
    bool reject=false;
    try {PriceSheet.Parse(deep,columns.Replace("CACHE MISS","CACHE HIT"),DateTime.UtcNow);}
    catch(Exception) {reject=true;}
    Check(reject,"a missing uncached price column cannot be substituted by the cached price");
    int fetched=0;
    PriceBook.TestFetch=t=>{Interlocked.Increment(ref fetched);return Task.FromResult(t==open?table:columns);};
    try {
      Check(PriceBook.Due(open,DateTime.UtcNow) && PriceBook.Refresh(open,false).Result && fetched==1,
        "configured official provider can update from an empty local price cache");
      var stamp=PriceBook.Get(open).Time;
      Check(!PriceBook.Due(open,stamp.AddDays(7).AddTicks(-1)) && PriceBook.Due(open,stamp.AddDays(7)) &&
        PriceBook.Refresh(open,false).Result && fetched==1,"automatic price interval is exactly seven days and skips recent data");
      PriceBook.DropMemory();
      Check(PriceBook.Get(open).Updated==stamp.Ticks && PriceBook.Get(open).Find("gpt-6-luna").Input==.45m,
        "price timestamp and rates survive restart");
      var pref=new Preferences(mixed.WithDefault(Scene.Selection,mixed.PrintDefault),api);var w=pref.Window;
      w.Show();CycleScene(w);
                Check(w.FindName("PriceUpdate")==null && w.FindName("PriceNote")==null && w.FindName("Destination")==null,
                    "no price controls or recipient caption on the home API tab");
      w.Close();

      var parent=new Window();parent.Show();
      var example=new PdfEstimate{Pages=10,Input=1000000,Output=500000};
      bool sent=Panels.ConfirmPdf(parent,mixed.Resolve(Scene.Printing),example,p=>{
        p.Show();CycleScene(p);
                    Check(p.FindName("InputRate")==null && p.FindName("OutputRate")==null,"OpenAI has no editable prices");
                    var total=(TextBlock)p.FindName("CostText");var get=(Button)p.FindName("RefreshPrice");
                    var note=(TextBlock)p.FindName("QuoteSource");
                    Action click=()=>{get.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));CycleScene(p,()=>get.IsEnabled);};
                    click();
                    Check(fetched==2 && note.Text.Contains("更新成功") && note.Text.Contains("$0.45") && note.Text.Contains("$1.23"),
                        "manual quote button bypasses the seven day wait and displays both rates");
                    PriceBook.TestFetch=t=>Task.FromResult("invalid price page");
                    click();
                    Check(note.Text.Contains("更新失败") && note.Text.Contains("$0.45") &&
                        PriceBook.Get(open).Find("gpt-6-luna").Output==1.23m,"failed fetch keeps last valid rates and shows a notice");
                    PriceBook.TestFetch=t=>Task.FromResult(table.Replace("$1.23","$2.05").Replace("$0.45","$0.55"));
                    click();
                    Check(note.Text.Contains("$0.55") && note.Text.Contains("$2.05") && total.Text.Contains("1.575"),
                        "updating both prices from the document confirmation recalculates estimated cost");
                    PriceBook.TestFetch=t=>Task.FromResult(table);
                    click();
                    Check(total.Text.Contains("1.065") && !note.Text.Contains("手填"),"official rate always replaces the previous quote");
                    DrawScene(p,"official");
        p.Close();
      });
      parent.Close();
      Check(!sent,"updating the quote never confirms the document job");
      var pending=new TaskCompletionSource<string>();
      PriceBook.TestFetch=t=>pending.Task;
      var x=PriceBook.Refresh(deep,true);var y=PriceBook.Refresh(deep,true);
      pending.SetResult(columns);
      Check(x==y && x.Result && PriceBook.Get(deep).Find("deepseek-flash").Variable,
        "concurrent manual updates share one public price request");
      decimal input,output;
      Check(PdfEstimate.Rates(mixed.Resolve(Scene.Printing),out input,out output) && input==.45m && output==1.23m &&
        !PdfEstimate.Rates(mixed.Resolve(Scene.Reading),out input,out output),
        "document quote reads the selected API model and never prices subscription tokens as paid API");
    } finally { PriceBook.TestFetch=null; }
  }
 }
}
