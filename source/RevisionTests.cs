using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace QuickGloss {
    internal static partial class Tests {
        // Deliberately accepts only local test credentials. No production
        // requests, real user documents or translation-quality experiments.
        sealed class SpeedWire : HttpMessageHandler {
            internal int Calls;
            internal string Tier="",Model="";
            internal bool Reject;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage msg,CancellationToken token) {
                var auth=msg.Headers.Authorization.Parameter;
                if(!(auth.StartsWith("FAKE_") || auth.StartsWith("sk-test") || auth=="test-local"))
                    throw new InvalidOperationException("Unexpected credential");
                var data=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(
                    await msg.Content.ReadAsStringAsync().ConfigureAwait(false));
                Calls++;
                Tier=data.ContainsKey("service_tier")?(string)data["service_tier"]:"";
                Model=(string)data["model"];
                if(Reject) return new HttpResponseMessage(HttpStatusCode.BadRequest) {
                    Content=new StringContent("{\"error\":{\"code\":\"subscription_sharing_unsupported_capability\",\"param\":\"service_tier\"}}")};
                string chunks=msg.RequestUri.AbsolutePath.EndsWith("/responses")?
                    "data: {\"type\":\"response.output_text.delta\",\"delta\":\"ok\"}\n\ndata: {\"type\":\"response.completed\"}\n\n":
                    "data: {\"choices\":[{\"delta\":{\"content\":\"ok\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n";
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(chunks)};
            }
        }
        static void PressControl(Window w,string name) {
            var b=(ButtonBase)w.FindName(name);
            if(!b.IsEnabled) throw new InvalidOperationException("Disabled fixture button: "+name);
            var toggle=b as ToggleButton;
            if(toggle!=null) toggle.IsChecked=toggle.IsChecked!=true;
            b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if(w.IsVisible) CycleScene(w);
        }
        static void CheckBolt(ToggleButton button,bool fast,string scope) {
            button.ApplyTemplate();
            var surface=button.Template.FindName("Hit",button) as Grid;
            var icon=button.Template.FindName("Bolt",button) as System.Windows.Shapes.Path;
            var cue=button.Template.FindName("KeyCue",button) as Border;
            Check(button.IsTabStop && button.Focusable && button.FocusVisualStyle==null &&
                  surface!=null && ((SolidColorBrush)surface.Background).Color.A==0 &&
                  button.IsChecked==fast && icon!=null && ((SolidColorBrush)icon.Fill).Color.A==(fast?255:0),
                  scope+" bolt has no focus frame and the correct "+(fast?"filled":"hollow")+" icon");
            // Route synthetic events only to this fixture. Do not send system input.
            button.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(button),
                Environment.TickCount,Key.LeftShift){RoutedEvent=Keyboard.PreviewKeyDownEvent});
            Check(cue!=null && ((SolidColorBrush)cue.Background).Color.A>0,scope+" keyboard cue is visible");
            button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left) {
                RoutedEvent=Mouse.PreviewMouseDownEvent});
            Check(((SolidColorBrush)cue.Background).Color.A==0 && button.IsChecked==fast,
                  scope+" pointer clears the keyboard cue without changing the speed");
        }
        static void RevisionChecks(TranslationClient api,Options plan,Options mixed) {
            var open=plan.Select(plan.For(Provider.OpenAI));
            var fast=open.Select(open.Snapshot());fast.FastTier="fast";
            Check(open.CacheId!=fast.CacheId && !open.Choice(Scene.Selection).Same(fast.Choice(Scene.Selection)),
                "cloud speed has a separate cache identity and scene choice");
            var paidFast=fast.Choice(Scene.Selection);
            var holder=mixed.WithDefault(Scene.Printing,paidFast);
            var file=Path.Combine(PlanAccess.TestRoot,"speed.dat");
            holder.Save(file);
            var saved=Options.Read(file);
            Check(saved.Resolve(Scene.Printing).FastTier=="fast" && saved.FastTier=="" && saved.Resolve(Scene.Reading).FastTier=="",
                "encrypted storage keeps a Fast opt-in limited to the chosen scene");
            Check(!CloudSpeed.Valid(Provider.ChatGPT,"ultrafast") && !CloudSpeed.Valid(Provider.DeepSeek,"fast") &&
                !CloudSpeed.Valid(Provider.Custom,"priority"),"arbitrary speed overrides and incompatible providers are rejected");
            var list=ModelItem.Filter("{\"models\":["+
                "{\"slug\":\"other\",\"visibility\":\"list\",\"service_tiers\":[{\"id\":\"ultrafast\"}]},"+
                "{\"slug\":\"legacy\",\"visibility\":\"list\",\"additional_speed_tiers\":[\"fast\"]},"+
                "{\"slug\":\"listed\",\"visibility\":\"list\",\"service_tiers\":[{\"id\":\"fast\"}]},"+
                "{\"slug\":\"named-fast\",\"visibility\":\"list\",\"display_name\":\"Fast\"}]}",
                Provider.ChatGPT);
            Check(list[0].FastTier=="" && list[1].FastTier=="fast" && list[2].FastTier=="fast" && list[3].FastTier=="",
                "only advertised speed metadata grants an account capability, never title, Ultrafast or inferred rank");
            var handler=new SpeedWire();
            var fake=new TranslationClient(handler);
            Action<Options> run=o=>fake.Generate(o,"test","test",s=>{},CancellationToken.None).GetAwaiter().GetResult();
            run(open);
            Check(handler.Tier=="default","standard OpenAI overrides a project-wide Fast default");
            run(fast);
            Check(handler.Tier=="fast" && handler.Model==fast.Model,"OpenAI enables the requested Fast tier without changing the model");
            // The same API profile and model can legitimately have different
            // billing tiers in the selection popup and a document job.
            var sol=SceneChoice.From(open,Tier.Cloud);sol.Model="gpt-6.2-sol";
            var separate=open.WithDefault(Scene.Reading,sol).WithDefault(Scene.Printing,paidFast);
            separate.Save(file);
            var reloaded=Options.Read(file);
            foreach(var scene in new[]{Scene.Selection,Scene.Reading,Scene.Printing}) {
                var request=reloaded.Resolve(scene);
                request.ReadingText=scene!=Scene.Selection;
                run(request);
                Check(handler.Model==(scene==Scene.Reading?sol.Model:open.Model) &&
                      handler.Tier==(scene==Scene.Printing?"fast":"default"),scene+" keeps its own model and service tier after reload");
            }
            sol.FastTier="fast";run(reloaded.Resolve(Scene.Reading,sol));
            Check(handler.Tier=="fast" && handler.Model==sol.Model,"OpenAI Sol keeps its model when Fast is enabled");
            run(plan);
            Check(handler.Tier=="","standard ChatGPT keeps the normal stateless subscription payload");
            var accelerated=plan.Select(plan.Snapshot());accelerated.FastTier="priority";
            run(accelerated);
            Check(handler.Tier=="priority" && handler.Model==plan.Model,"subscription requests send the advertised Fast service tier");
            var denied=false;int before=handler.Calls;
            handler.Reject=true;
            try {run(accelerated);} catch(Problem e) {denied=e.Message.StartsWith(CloudSpeed.Unavailable,StringComparison.Ordinal);}
            Check(denied && !PlanAccess.Paused(plan.PlanId) && handler.Calls==before+1,
                "unsupported Fast reports a manual action, no duplicate, auto-billing or quota pause");
            denied=false;before=handler.Calls;
            try {run(fast);} catch(Problem e) {denied=e.Message.StartsWith(CloudSpeed.Unavailable,StringComparison.Ordinal);}
            Check(denied && handler.Calls==before+1,"OpenAI Fast rejection cannot silently retry at a different price");
            handler.Reject=false;
            CloudSpeed.Catalog(plan.PlanId,list);denied=false;before=handler.Calls;
            try {run(accelerated);} catch(Problem e) {denied=e.Message.StartsWith(CloudSpeed.Unavailable,StringComparison.Ordinal);}
            Check(denied && handler.Calls==before,"catalog withdrawal prevents another unsupported request");
            api.ListModels(plan,CancellationToken.None).GetAwaiter().GetResult();
            foreach(var service in new[]{Provider.DeepSeek,Provider.Custom}) {
                var p=ApiProfile.New(service);p.Key="test-local";
                if(service==Provider.Custom) {p.Model="test-model";p.BaseUrl="https://local.invalid/v1";}
                run(plan.Select(p));
                Check(handler.Tier=="","no service tier ever reaches "+service);
            }
            var expected="Cancel";
            var last="";
            int prompts=0;
            Panels.DialogTest=panel=>{
                panel.Show();CycleScene(panel);
                prompts++;
                last=panel.Title;
                Check(panel.WindowStyle==WindowStyle.None && panel.Owner!=null && panel.FindName("Surface") is Border &&
                      panel.FindName("Message") is TextBlock && panel.FindName("Dismiss")!=null,
                    "branded confirmation is owned, dismissible and uses the shared surface");
                if(panel.FindName("Cancel")!=null)
                    Check(((Button)panel.FindName("Cancel")).IsDefault && !((Button)panel.FindName("Accept")).IsDefault,
                          "confirmation defaults to the non-destructive action");
                if(last.Contains("全文翻译")) DrawScene(panel,"risk");
                if(last.Contains("快速模式")) DrawScene(panel,"speed-prompt");
                if(last.Contains("导入")) DrawScene(panel,"import");
                PressControl(panel,expected);
            };
            try {
                var pref=new Preferences(plan,api);
                var w=pref.Window;
                Options applied=null;
                int saves=0;
                pref.Commit=next=>{saves++;applied=next;return true;};
                w.Show();var models=(ComboBox)w.FindName("Model");
                CycleScene(w,()=>models.Items.Count==2);
                var bolt=(ToggleButton)w.FindName("CloudSpeed");
                Check(bolt.IsVisible && bolt.IsEnabled && bolt.IsChecked==false,"linked eligible plan starts on hollow standard bolt");
                CheckBolt(bolt,false,"home");
                PressControl(w,"CloudSpeed");
                Check(!bolt.IsChecked.Value && last.Contains("快速模式"),"declining faster plan consumption keeps standard");
                expected="Accept";PressControl(w,"CloudSpeed");
                Check(bolt.IsChecked.Value && pref.UnsavedSettings(),"Fast opt-in is visible and pending before save");
                DrawScene(w,"plan-fast");
                PressControl(w,"Save");
                Check(saves==1 && applied.FastTier=="priority" && applied.Subscription && w.IsVisible && !pref.UnsavedSettings(),
                    "save stays open and clears the dirty state, retaining the subscription");
                models.SelectedIndex=0;CycleScene(w);
                Check(bolt.IsEnabled && !bolt.IsChecked.Value,"new plan model does not inherit the other model's faster quota use");
                models.SelectedIndex=1;CycleScene(w);
                Check(bolt.IsChecked==true,"returning to the chosen model restores only its own Fast opt-in");
                PressControl(w,"CloudSpeed");PressControl(w,"Save");
                Check(saves==2 && w.IsVisible && applied.FastTier=="" && !pref.UnsavedSettings(),"second save switches back to standard and stays open");
                ((RadioButton)w.FindName("SelectOpenAI")).IsChecked=true;
                CycleScene(w,()=>models.Items.Count>0);
                Check((string)((RadioButton)w.FindName("SelectOpenAI")).Content=="OpenAI" && w.FindName("PriceUpdate")==null &&
                      w.FindName("Destination")==null && bolt.IsEnabled && !bolt.IsChecked.Value,"uncluttered OpenAI selector and standard speed");
                PressControl(w,"CloudSpeed");PressControl(w,"Save");
                Check(w.IsVisible && applied.Service==Provider.OpenAI && applied.FastTier=="fast" && applied.For(Provider.ChatGPT).FastTier=="",
                    "API Fast uses a distinct choice and preserves subscription login");
                CheckBolt(bolt,true,"home");
                run(applied.Resolve(Scene.Selection));
                Check(handler.Tier=="fast" && handler.Model==applied.Model,"saved home bolt reaches the selection request");
                PressControl(w,"CloudSpeed");PressControl(w,"Save");
                run(applied.Resolve(Scene.Selection));
                Check(handler.Tier=="default" && handler.Model==applied.Model,"switching home bolt off restores standard requests");
                PressControl(w,"CloudSpeed");PressControl(w,"Save");
                DrawScene(w,"openai-fast");
                var apiKey=(PasswordBox)w.FindName("ApiKey");
                const string synthetic="sk-test_replace_00000000";
                apiKey.Password=synthetic;
                Check(((Button)w.FindName("Save")).Content.ToString()=="保存设置" && pref.UnsavedSettings(),
                    "a pending key replacement immediately resets the saved indicator");
                PressControl(w,"Save");
                Check(w.IsVisible && apiKey.SecurePassword.Length==0 && applied.Key==synthetic && !pref.UnsavedSettings(),
                    "saving a replaced key clears the password field and keeps the editor open");
                PressControl(w,"Save");
                Check(applied.Key==synthetic && applied.FastTier=="fast" && applied.For(Provider.ChatGPT).PlanId==plan.PlanId,
                    "saving with the cleared field preserves the saved key, plan and speed");
                pref.Commit=next=>{throw new Problem("模拟写入失败");};
                PressControl(w,"Forget");
                Check(w.IsVisible && ((TextBlock)w.FindName("Notice")).Text=="模拟写入失败" &&
                    ((Button)w.FindName("Forget")).IsVisible && !pref.UnsavedSettings(),
                    "a failed key removal leaves the credentials intact and the error visible");
                models.Text="gpt-5.4-nano";CycleScene(w);
                Check(!bolt.IsEnabled && !bolt.IsChecked.Value,"unpriced model disables Fast");
                models.Text="gpt-6-luna";CycleScene(w);
                Check(bolt.IsEnabled && bolt.IsChecked==true,"supported typed ID restores the correct speed");
                ((RadioButton)w.FindName("SelectDeepSeek")).IsChecked=true;CycleScene(w);
                Check(!bolt.IsVisible,"no speed switch on DeepSeek");
                ((RadioButton)w.FindName("SelectCustom")).IsChecked=true;CycleScene(w);
                Check(!bolt.IsVisible,"no speed switch on custom endpoints");
                ((RadioButton)w.FindName("SelectPlan")).IsChecked=true;CycleScene(w,()=>models.Items.Count==2);
                var accounts=(ComboBox)w.FindName("PlanAccount");
                accounts.SelectedIndex=accounts.Items.Count-1;CycleScene(w);
                var login=(Button)w.FindName("PlanIn");
                Check(login.IsVisible && !bolt.IsVisible && ((SolidColorBrush)login.Background).Color==Colors.White,"light login button and no bolt for unlinked accounts");
                DrawScene(w,"login");
                w.Close();

                var home=new Preferences(mixed,api);w=home.Window;w.Show();CycleScene(w);
                home.Commit=next=>{applied=next;return true;};
                var voice=(CheckBox)w.FindName("Speak");
                voice.IsChecked=!mixed.Local.Voice;
                bool asked=false;
                home.ShowAdvanced(dialog=>{
                    dialog.Show();CycleScene(dialog);
                    int prior=prompts;
                    var check=(CheckBox)dialog.FindName("AllowFastDocuments");
                    Check(check.Content.ToString().EndsWith("选择极速翻译") && check.IsChecked==false && check.ToolTip==null,
                        "permission uses the requested wording and has no idle quality notice");
                    expected="Dismiss";PressControl(dialog,"AllowFastDocuments");
                    Check(!check.IsChecked.Value && prompts==prior+1 && !((RadioButton)dialog.FindName("Tier1Fast")).IsVisible,
                        "dismissing the risk dialog keeps Fast hidden");
                    expected="Accept";PressControl(dialog,"AllowFastDocuments");
                    Check(check.IsChecked.Value && prompts==prior+2 && ((RadioButton)dialog.FindName("Tier2Fast")).IsVisible,
                        "accepting the one-time risk prompt exposes both local Fast options");
                    ((RadioButton)dialog.FindName("Tier2Fast")).IsChecked=true;CycleScene(dialog);
                    PressControl(dialog,"AllowFastDocuments");
                    Check(!check.IsChecked.Value && prompts==prior+2 && ((RadioButton)dialog.FindName("Tier2Balanced")).IsChecked==true,
                        "unchecking needs no warning and restores balanced documents");
                    asked=true;dialog.Close();
                });
                Check(asked && home.UnsavedSettings(),"cancelling basic settings preserves a pending word-card edit");
                expected="Alternative";
                Check(Panels.Ask(w,"导入预览","请选择重复词条的处理方式。","跳过重复项","覆盖重复项")==Panels.Reply.Secondary,
                    "three-way custom dialog distinguishes overwrite from cancel and skip");
                expected="Dismiss";
                Check(Panels.Ask(w,"导入预览","请选择重复词条的处理方式。","跳过重复项","覆盖重复项")==Panels.Reply.Cancel,
                      "closing the three-way dialog cancels the import");
                expected="Accept";
                StandaloneChecks(home,api,mixed);
                PressControl(w,"Save");
                Check(applied.Local.Voice!=mixed.Local.Voice && applied.PrintDefault.FastTier=="fast" &&
                      applied.ReaderDefault.FastTier=="fast" && !home.UnsavedSettings(),
                    "saving pending home changes after direct saves cannot overwrite scene speeds");
                w.Close();
            } finally {Panels.DialogTest=null;}
            OfficialPriceChecks(plan,open);
            ((QuickGlossApp)Application.Current).ExerciseEntryPoints(mixed,PressControl,Check);
        }
        static void StandaloneChecks(Preferences home,TranslationClient api,Options initial) {
            var saved=initial;
            var wire=new SpeedWire();
            var capture=new TranslationClient(wire);
            var scratch=Path.Combine(PlanAccess.TestRoot,"direct-settings.dat");
            foreach(var scene in new[]{Scene.Printing,Scene.Reading}) {
                Window owner=null;
                int handled=0;
                Action open=()=>{
                    var stage=saved.Select(saved.Snapshot());
                    home.IncludeBasicDraft(stage);
                    int windows=Application.Current.Windows.Count;
                    var before=Application.Current.Windows.OfType<Window>().Where(w=>w.Title.Contains("Settings")).ToList();
                    Panels.EditDefaults(owner,stage,api,scene,(page,next)=>{
                        next.Save(scratch);
                        saved=Options.Read(scratch);
                        home.SyncBasic(saved);
                        handled++;return true;
                    },panel=>{
                        panel.MaxHeight=850;panel.Show();CycleScene(panel);
                        Check(panel.Owner==owner && Application.Current.Windows.Count==windows+1 &&
                              Application.Current.Windows.OfType<Window>().Where(w=>w.Title.Contains("Settings")).SequenceEqual(before),
                            "direct basic settings creates just one window owned by "+scene);
                        string name="SceneSpeed"+(int)scene;
                        var bolt=(ToggleButton)panel.FindName(name);
                        Check(bolt.IsEnabled && bolt.IsChecked==false,"standalone editor exposes the eligible "+scene+" speed");
                        CheckBolt(bolt,false,scene.ToString());
                        PressControl(panel,name);
                        PressControl(panel,"Save");
                        Check(handled==1 && panel.IsVisible && saved.Choice(scene).FastTier=="fast" && saved.Local.Voice==initial.Local.Voice &&
                              saved.Choice(Scene.Selection).Same(initial.Choice(Scene.Selection)),
                              "direct save stays open and does not commit pending selection or card edits for "+scene);
                        if(scene==Scene.Printing) Check(saved.ReaderDefault.FastTier=="","document speed cannot change reading speed");
                        CheckBolt(bolt,true,scene.ToString());
                        var choice=saved.Resolve(scene);
                        choice.ReadingText=true;
                        capture.Generate(choice,"test","test",s=>{},CancellationToken.None).GetAwaiter().GetResult();
                        Check(wire.Tier=="fast" && wire.Model==choice.Model,"reloaded "+scene+" bolt reaches the correct request");
                        DrawScene(panel,scene==Scene.Printing?"standalone-document":"standalone-reader");
                        PressControl(panel,"Save");
                        Check(handled==2 && panel.IsVisible,"direct settings may be saved twice without reopening");
                        ((RadioButton)panel.FindName("Tier"+(int)scene+"Balanced")).IsChecked=true;
                        panel.Close();
                    });
                };
                if(scene==Scene.Printing) {
                    var doc=new DocumentWindow(api,()=>saved,open);owner=doc.Window;doc.Show();CycleScene(owner);
                    var pin=(Button)owner.FindName("PinEngine");var engine=(ComboBox)owner.FindName("Engine");
                    Check(pin.IsVisible && !pin.IsEnabled && pin.Content.ToString().Contains("已设为默认"),
                        "already default document engine keeps a visible status button");
                    int selected=engine.SelectedIndex;engine.SelectedIndex=0;CycleScene(owner);
                    Check(pin.IsVisible && pin.IsEnabled && (string)pin.Content=="设为默认模型","temporary engine enables a single pin action");
                    DrawScene(owner,"pin");
                    engine.SelectedIndex=selected;CycleScene(owner);
                    PressControl(owner,"Settings");
                    doc.SetTiers();CycleScene(owner);
                    Check(handled==2 && saved.PrintDefault.FastTier=="fast" && engine.Text.Contains("快速") &&
                        pin.IsVisible && !pin.IsEnabled,"document route is updated without needing the main form");
                    doc.RememberModel=choice=>{
                        saved=saved.WithDefault(Scene.Printing,choice);home.SyncPin(saved,Scene.Printing);return true;
                    };
                    var original=saved.Choice(Scene.Printing);
                    engine.SelectedIndex=0;PressControl(owner,"PinEngine");
                    Check(saved.PrintDefault.Tier==Tier.Balanced && saved.ReaderDefault.Same(initial.ReaderDefault) &&
                         saved.Local.Tier==initial.Local.Tier && !pin.IsEnabled,"pin affects only the document preference");
                    saved=saved.WithDefault(Scene.Printing,original);home.SyncPin(saved,Scene.Printing);
                } else {
                    var reader=new DocumentReader(api,saved,false,open);owner=reader.Window;reader.Show();CycleScene(owner);
                    PressControl(owner,"Settings");
                    Check(handled==2 && saved.ReaderDefault.FastTier=="fast" && saved.PrintDefault.FastTier=="fast",
                        "reader opens the same independent editor and preserves the document setting");
                }
                owner.Close();
            }
        }
        static void OfficialPriceChecks(Options plan,Options open) {
            var parent=new Window();parent.Show();
            var estimate=new PdfEstimate {Input=488246,Output=12172,Pages=62,Scans=61};
            var fast=open.Select(open.Snapshot());fast.FastTier="fast";
            decimal input,output;
            Check(PdfEstimate.Rates(fast,out input,out output) && input==.2m && output==1m,
                "OpenAI Fast uses the separate public Fast table");
            var deep=plan.Select(ApiProfile.New(Provider.DeepSeek));
            var custom=plan.Select(new ApiProfile {Service=Provider.Custom,BaseUrl="https://example.invalid/v1",Model="example-model"});
            foreach(var example in new[]{open,fast,deep,custom,plan}) {
                var profile=example;
                bool accepted=Panels.ConfirmPdf(parent,profile,estimate,p=>{
                    p.Show();CycleScene(p);
                    var a=p.FindName("InputRate") as TextBox;var b=p.FindName("OutputRate") as TextBox;
                    var total=p.FindName("CostText") as TextBlock;var approve=p.FindName("ApproveCost") as Button;
                    bool editable=profile.Service==Provider.Custom;
                    Check((a!=null)==editable && (b!=null)==editable && (p.FindName("RefreshPrice")!=null)==PriceBook.Supported(profile.Service),
                        "manual rates exclusively on custom endpoints and refresh exclusively on official API: "+profile.Service+profile.SpeedSuffix);
                    if(editable) {
                        a.Text="100";CycleScene(p);
                        Check(!approve.IsEnabled,"partial manual price cannot be approved");
                        b.Text="0.5";CycleScene(p);
                        Check(approve.IsEnabled && total.Text.Contains("48.830686"),"manual quote is confined to the custom API");
                        a.Text="0.8";b.Text="2.4";CycleScene(p);
                            DrawScene(p,"custom");a.Text="-1";
                        Check(!approve.IsEnabled,"negative manual quote rejected");
                    } else if(!profile.Subscription) {
                        if(profile.Service==Provider.OpenAI) {
                            bool quick=profile.FastTier!="";
                            Check(total.Text.Contains(quick?"0.109821":"0.054911") &&
                                ((TextBlock)p.FindName("QuoteSource")).Text.Contains(quick?"快速":"标准"),
                                "official document estimate cannot include custom prices: "+(quick?"Fast":"Standard"));
                            DrawScene(p,quick?"cost-fast":"cost-standard");
                        } else {
                            Check(total.Text.Contains("低峰至高峰"),"DeepSeek estimate is a read-only price range");
                            DrawScene(p,"deepseek");
                        }
                    } else Check(total==null,"subscription usage is never billed as API pricing");
                    p.Close();
                });
                Check(!accepted,"closing confirmation never starts document translation");
            }
            var unknown=open.Select(open.Snapshot());unknown.Model="not-a-listed-model";
            Panels.ConfirmPdf(parent,unknown,estimate,p=>{
                p.Show();CycleScene(p);
                Check(p.FindName("InputRate")==null && p.FindName("OutputRate")==null && ((TextBlock)p.FindName("CostText")).Text.Contains("未知") &&
                    ((Button)p.FindName("ApproveCost")).Content.ToString().Contains("未知"),"unknown official rate stays read-only and requires explicit unknown-cost confirmation");
                p.Close();
            });
            parent.Close();
            var prior=Catalog.Data;
            try {
                Catalog.Data=Path.Combine(PlanAccess.TestRoot,"legacy-price-fixture");
                string file=Path.Combine(Catalog.Data,"Prices","OpenAI.json");
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var sheet=PriceSheet.Bundled(Provider.OpenAI);
                sheet.Rates["gpt-6-luna"].Input=.37m;
                long timestamp=DateTime.UtcNow.AddDays(-3).Ticks;
                // R2 files contain no FastRates field.
                File.WriteAllText(file,new JavaScriptSerializer().Serialize(new {
                    Version=1,Service=Provider.OpenAI,Updated=timestamp,Rates=sheet.Rates}));
                PriceBook.DropMemory();
                var legacy=PriceBook.Get(Provider.OpenAI);
                Check(legacy.Updated==timestamp && legacy.Find("gpt-6-luna").Input==.37m &&
                    !PriceBook.Due(Provider.OpenAI,DateTime.UtcNow),
                    "the previous Beta price cache retains its published standard price and update schedule");
                Check(legacy.Find("gpt-6-luna",true).Input==.2m && legacy.Label(true).Contains("内置") &&
                    !legacy.Label(false).Contains("内置"),"old standard rates never stand in for Fast rates");
            } finally { Catalog.Data=prior; PriceBook.DropMemory(); }
        }
    }

    // Exercise the production modal entry points. Never initialize the tray
    // or global listener. Settings storage is directed at the synthetic vault.
    internal sealed partial class QuickGlossApp {
        internal void ExerciseEntryPoints(Options sourceOptions,Action<Window,string> click,Action<bool,string> check) {
            QuietTests.Verify();
            if(!selfTest || String.IsNullOrEmpty(PlanAccess.TestRoot) ||
                Path.GetDirectoryName(Options.Location)!=PlanAccess.TestRoot)
                throw new InvalidOperationException("Test preferences must be isolated");
            prefs=sourceOptions.Select(sourceOptions.Snapshot());
            prefs.Local.PdfMenu=prefs.Local.AutoStart=false;prefs.Local.Shortcut="";
            paused=true;
            Action<Window,Scene> test=(origin,scene)=>{
                bool single=false,inside=false,kept=false,escapes=false,changed=false;
                Exception error=null;
                var prior=settings;
                var start=prefs.Choice(scene);
                var others=prefs.Choice(scene==Scene.Printing?Scene.Reading:Scene.Printing);
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,new Action(()=>{
                    var dialog=Windows.Cast<Window>().SingleOrDefault(w=>w.Title=="QuickGloss · 基础设置" && w.IsVisible);
                    if(dialog==null) return;
                    try {
                        single=dialog.Owner==origin && settings==prior && (settings==null || settings.Window.WindowState==WindowState.Minimized) &&
                            !Windows.Cast<Window>().Any(w=>w.Title.Contains("Settings") && w.IsVisible && w.WindowState!=WindowState.Minimized);
                        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,new Action(()=>{
                            var prompt=Windows.Cast<Window>().SingleOrDefault(w=>w.Title.EndsWith("风险提示") && w.IsVisible);
                            if(prompt==null) return;
                            inside=prompt.Owner==dialog && ((Button)prompt.FindName("Cancel")).IsDefault;
                            prompt.Close();
                        }));
                        click(dialog,"AllowFastDocuments");
                        escapes=dialog.IsVisible && ((CheckBox)dialog.FindName("AllowFastDocuments")).IsChecked==false;
                        var mode=(RadioButton)dialog.FindName("Tier"+(int)scene+"Balanced");
                        mode.IsChecked=true;click(dialog,"Save");
                        kept=dialog.IsVisible && ((Button)dialog.FindName("Save")).Content.ToString().Contains("已保存");
                        var stored=Options.Read(Options.Location);
                        changed=stored.Choice(scene).Tier==Tier.Balanced && start.Tier==Tier.Cloud &&
                            stored.Choice(scene==Scene.Printing?Scene.Reading:Scene.Printing).Same(others) &&
                            stored.Choice(Scene.Selection).Same(sourceOptions.Choice(Scene.Selection));
                    } catch(Exception e) {error=e;}
                    finally {dialog.Close();}
                }));
                click(origin,"Settings");
                if(error!=null) throw error;
                check(single,"production "+scene+" opens basic settings directly without showing or restoring home");
                check(inside && escapes,"nested themed warning can be dismissed without granting permission or closing "+scene);
                check(kept && changed && paused && settings==prior,"real "+scene+" save remains open and preserves the paused state and other scenes");
            };
            OpenDocuments();
            test(documents.Window,Scene.Printing);
            Configure();
            var home=settings.Window;
            home.WindowState=WindowState.Minimized;
            OpenReader();
            test(reader.Window,Scene.Reading);
            check(!settings.UnsavedSettings(),"inactive home tracks committed changes from the reader");
            reader.Window.Close();
            documents.Window.Close();
            home.Close();
            check(settings==null && reader==null && documents==null && listener==null && tray==null,
                "isolated navigation exits without a hidden home, tray or listener");
        }
    }
}
