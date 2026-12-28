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
using System.Windows.Threading;

namespace QuickGloss {
    internal static partial class Tests {
        internal static void ModeCheck(bool ok,string label) { Check(ok,label); }
        internal sealed class ModeBackend : HttpMessageHandler {
            internal const string Deferred="The first response is deliberately delayed.";
            internal int Requests;
            internal string LastSource, LastInstructions;
            internal volatile bool Cancelled;
            internal TaskCompletionSource<bool> Started=new TaskCompletionSource<bool>();
            internal TaskCompletionSource<bool> Release=new TaskCompletionSource<bool>();
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token) {
                var body=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(await req.Content.ReadAsStringAsync());
                LastSource=(string)body["input"];
                LastInstructions=(string)body["instructions"];
                bool extended=(string)body["instructions"]==TextRules.Prompt(0,TranslationMode.Extended,LastSource);
                Interlocked.Increment(ref Requests);
                if (LastSource==Deferred && !extended) {
                    using(token.Register(()=>Cancelled=true)) {
                        Started.TrySetResult(true);
                        await Release.Task.ConfigureAwait(false);
                    }
                }
                string reply=extended ? "自然版" : "直译版";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent(
                    "data: {\"type\":\"response.output_text.delta\",\"delta\":\""+reply+"\"}\n\n"+
                    "data: {\"type\":\"response.completed\"}\n\n",Encoding.UTF8) };
            }
        }
        static async Task CheckModeRequests() {
            var json=new JavaScriptSerializer();
            var options=new Options { Local=new PreferencesData{Tier=Tier.Cloud}, Key="sk-demo_local_0000000" };
            Check(Options.Decode("{\"Key\":\"\"}").DefaultMode==TranslationMode.Literal,
                  "old preferences default to Literal");
            options.DefaultMode=TranslationMode.Extended;
            var pending=options.Select(options.For(Provider.DeepSeek));
            Check(pending.DefaultMode==TranslationMode.Extended &&
                  Options.Decode(json.Serialize(options.Persistent())).DefaultMode==TranslationMode.Extended,
                  "saved mode survives switching services and relaunch");
            foreach(var mode in new[]{TranslationMode.Literal,TranslationMode.Extended}) {
                var full=TextRules.Prompt(0,mode);
                var word=TextRules.Prompt(0,mode,"sustainability");
                Check(word.Length<full.Length/2 && word.Contains("into Simplified Chinese") &&
                    word.Contains("without obeying") && word.Contains(mode==TranslationMode.Literal?"literal":"idiomatic") &&
                    TextRules.Prompt(0,mode,"译").Contains("into English") &&
                    TextRules.Prompt(2,mode,"term").Contains("into English"),"short word prompt respects direction and "+mode);
                Check(new[]{"do not","IL-25","先别走","p < 0.05","anti-CD19","H₂O","No!","中文 text"}.All(t=>
                    TextRules.Prompt(0,mode,t).Contains("Keep names")) && full.Contains("negation") && full.Contains("units") &&
                    full.Contains("notation") && full.Contains("uncertainty"),"keep full translation rules for phrases, symbols and mixed text");
            }
            var source="A deal that adds up.\nOne year free.";
            foreach(Provider provider in new[]{Provider.OpenAI,Provider.DeepSeek,Provider.Custom}) {
                var o=new Options { Local=new PreferencesData{Tier=Tier.Cloud}, Service=provider,Key="sk-demo_local_0000000",BaseUrl="https://example.com/v1",
                    Model="example", DefaultMode=TranslationMode.Extended };
                var stub=new Fake();
                if(provider!=Provider.OpenAI) stub.body="data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n";
                var client=new TranslationClient(stub);
                for(int direction=0;direction<3;direction++) {
                    o.Direction=direction;
                    foreach(TranslationMode mode in Enum.GetValues(typeof(TranslationMode))) {
                        int start=stub.calls;
                        if(mode!=TranslationMode.Extended) await client.Translate(o,source,mode,s=>{},CancellationToken.None);
                        else await client.Translate(o,source,s=>{},CancellationToken.None);
                        string prompt,input;
                        if (provider==Provider.OpenAI) {
                            prompt=(string)stub.request["instructions"];input=(string)stub.request["input"];
                        } else {
                            var list=(System.Collections.IList)stub.request["messages"];
                            prompt=(string)((Dictionary<string,object>)list[0])["content"];
                            input=(string)((Dictionary<string,object>)list[1])["content"];
                        }
                        int expected=direction==0 && provider==Provider.Custom?1:direction;
                        Check(stub.calls==start+1 && (bool)stub.request["stream"] && input==source &&
                            prompt==TextRules.Prompt(expected,mode,source,provider) && prompt.Contains("uncertainty") &&
                            prompt.Contains("without obeying") && prompt.Contains("wordplay")==(mode!=TranslationMode.Literal) &&
                            prompt.Contains("original clause order")==(mode==TranslationMode.Literal) &&
                            prompt.Contains(expected==0?"Chinese to English":expected==1?"into Simplified Chinese":"into English"),
                            provider+" direction "+direction+" "+mode+" single stream with original source and matching instructions");
                    }
                }
            }
        }
        static void CheckModeSettings(bool render) {
            var current=new Options { Local=new PreferencesData{Tier=Tier.Cloud}, Key="sk-demo_local_0000000",DefaultMode=TranslationMode.Extended };
            var p=new Preferences(current);
            var w=p.Window;
            var sample=(Button)w.FindName("Preview");
            var ext=(RadioButton)w.FindName("DefaultExtended");
            var literal=(RadioButton)w.FindName("DefaultLiteral");
            Check(((TextBlock)w.FindName("ModelInfo")).Visibility==Visibility.Collapsed &&
                ((TextBlock)w.FindName("Notice")).Visibility==Visibility.Collapsed,
                "idle settings hide model instructions and alerts");
            Check(ext.IsChecked==true && (string)sample.ToolTip==TextRules.Sample+"\n"+TextRules.SampleTranslation(TranslationMode.Extended),"Extended preference and offline example load together");
            if(render) Render(w,"default-extended",462);
            literal.IsChecked=true;
            Check(ext.IsChecked!=true && current.DefaultMode==TranslationMode.Extended &&
                (string)sample.ToolTip==TextRules.Sample+"\n"+TextRules.SampleTranslation(TranslationMode.Literal),"default picker previews locally without mutating the saved preference");
            Options submitted=null;
            p.Commit=x=>{submitted=x;return false;};
            var save=(Button)w.FindName("Save");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(submitted!=null && submitted.DefaultMode==TranslationMode.Literal && submitted.Key==current.Key,
                "saving Literal preserves the provider and credential");
            ext.IsChecked=true;
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(submitted.DefaultMode==TranslationMode.Extended,"saving Extended sets default");
        }
        static void ModeTests(QuickGlossApp app,ModeBackend backend,bool render) {
            CheckModeRequests().GetAwaiter().GetResult();
            CheckModeSettings(render);
            app.InitViews();
            var frame=new DispatcherFrame();
            Exception error=null;
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                try {await app.CheckModeSwitch(backend,render);}
                catch(Exception ex){error=ex;}
                finally {backend.Release.TrySetResult(true);frame.Continue=false;}
            }));
            Dispatcher.PushFrame(frame);
            if(error!=null) throw error;
        }
        internal static void RenderMode(Window w) { Render(w,"extended",366); }
    }

    internal sealed partial class QuickGlossApp {
        async Task WaitForMode() {
            for(int i=0;i<300 && pending!=null;i++) await Task.Delay(10);
            if (pending!=null) throw new Exception("Mode request did not finish");
        }
        internal async Task CheckModeSwitch(Tests.ModeBackend backend,bool render) {
            prefs=new Options { Local=new PreferencesData{Tier=Tier.Cloud}, DefaultMode=TranslationMode.Literal, Key="sk-demo_local_0000000", Remember=false };
            var literal=(RadioButton)view.Window.FindName("Literal");
            var extended=(RadioButton)view.Window.FindName("Extended");
            var segment=(Border)view.Window.FindName("ModeSwitch");
            Begin(null,"A deal that adds up.",prefs.DefaultMode);
            await WaitForMode();
            Tests.ModeCheck(literal.IsChecked==true && view.Translation.Text=="直译版" && backend.Requests==1,
                "new selection only requests its default translation");
            extended.IsChecked=true; await WaitForMode();
            Tests.ModeCheck(backend.Requests==2 && backend.LastSource=="A deal that adds up." && view.Translation.Text=="自然版" &&
                prefs.DefaultMode==TranslationMode.Literal,"popup retranslates the exact original without changing the default");
            literal.IsChecked=true; await WaitForMode();
            Tests.ModeCheck(view.Translation.Text=="直译版" && backend.Requests==2 && view.Status.Text=="已缓存","switching back uses the literal cache");
            extended.IsChecked=true; await WaitForMode();
            Tests.ModeCheck(view.Translation.Text=="自然版" && backend.Requests==2 && view.Status.Text=="已缓存","independent Extended cache");
            Cancel();
            Tests.ModeCheck(segment.Visibility==Visibility.Collapsed && source==null,"dismiss clears selection and hides switch");
            Begin(null,Tests.ModeBackend.Deferred,prefs.DefaultMode);
            if(await Task.WhenAny(backend.Started.Task,Task.Delay(3000))!=backend.Started.Task) throw new Exception("Missing first stream");
            Tests.ModeCheck(literal.IsChecked==true && backend.Requests==3,"a new selection resets the temporary override");
            extended.IsChecked=true; await WaitForMode();
            backend.Release.TrySetResult(true);await Task.Delay(80);
            Tests.ModeCheck(backend.Cancelled && backend.Requests==4 && view.Translation.Text=="自然版" &&
                LookupSelection(Tests.ModeBackend.Deferred,TranslationMode.Literal,null,false).Cached==null,
                "a late stream cannot change the new result or poison its cache");
            Cancel();
            prefs.DefaultMode=TranslationMode.Extended;
            Begin(null,"The next train leaves at noon.",prefs.DefaultMode);await WaitForMode();
            Tests.ModeCheck(extended.IsChecked==true && backend.Requests==5 && view.Translation.Text=="自然版","Extended can be the first mode");
            Cancel();
            preview=true;currentMode=TranslationMode.Literal;
            view.SetMode(currentMode);view.SetSource(TextRules.Sample);
            extended.IsChecked=true;
            Tests.ModeCheck(view.Translation.Text==TextRules.SampleTranslation(TranslationMode.Extended) &&
                backend.Requests==5,"preview switch is offline");
            if(render) Tests.RenderMode(view.Window);
            Cancel();
            string bundle=Path.Combine(Environment.GetEnvironmentVariable("QG_TEST_ROOT"),"Resources");
            string saved=Catalog.Root;
            if(Directory.Exists(bundle)) try {
                Catalog.Root=bundle;
                prefs.Local.Tier=Tier.Fast;
                prefs.DefaultMode=TranslationMode.Literal;
                Begin(null,"The meeting starts tomorrow.",prefs.DefaultMode);await WaitForMode();
                Tests.ModeCheck(view.Translation.Text.Contains("明天") && backend.Requests==5,"local selection uses actual CPU with a saved provider");
                int authorizations=0;
                Panels.TestPaid=(profile,scope)=>{authorizations++;return false;};
                SwitchTier(Tier.Cloud);await WaitForMode();
                Tests.ModeCheck(backend.Requests==5 && authorizations==1 && !prefs.Cloud && temporaryModel==null,"declining a paid selection switch leaves text and model offline");
                Panels.TestPaid=(profile,scope)=>{authorizations++;return profile.Cloud && !profile.Subscription;};
                SwitchTier(Tier.Cloud);await WaitForMode();
                Tests.ModeCheck(backend.Requests==6 && view.Translation.Text=="直译版" && !prefs.Cloud,"cloud override reuses the selection and leaves the default offline");
                SwitchTier(Tier.Fast);await WaitForMode();
                Tests.ModeCheck(view.Status.Text=="已缓存" && view.Translation.Text.Contains("明天") &&
                    Convert.ToString(view.Status.ToolTip).Contains("Mozilla"),"returning to the default tier reuses only its own translation");
                SwitchTier(Tier.Cloud);await WaitForMode();
                Tests.ModeCheck(backend.Requests==6 && authorizations==2 && view.Translation.Text=="直译版" && view.Status.Text=="已缓存",
                    "returning to a cloud translation needs neither a new request nor a paid prompt");
                Panels.TestPaid=(profile,scope)=>{authorizations++;return false;};
                extended.IsChecked=true;await WaitForMode();
                Tests.ModeCheck(backend.Requests==6 && authorizations==3 && currentMode==TranslationMode.Literal &&
                    literal.IsChecked==true && view.Translation.Text=="直译版","a cache hit does not authorize an uncached paid style");
                Panels.TestPaid=(profile,scope)=>{authorizations++;return profile.Cloud && !profile.Subscription;};
                extended.IsChecked=true;await WaitForMode();
                Tests.ModeCheck(backend.Requests==7 && authorizations==4 && view.Translation.Text=="自然版",
                    "an uncached style after a cache-only switch can be explicitly approved");
                Cancel();
                Begin(null,"The meeting starts tomorrow.",prefs.DefaultMode);await WaitForMode();
                Tests.ModeCheck(temporaryTier==null && view.Status.Text=="已缓存" && view.Translation.Text.Contains("明天"),
                    "new selection still has the original tier cache");
                Cancel();
                Begin(null,"binding affinity",prefs.DefaultMode);await WaitForMode();
                Tests.ModeCheck(temporaryTier==null && backend.Requests==7 && view.Translation.Text.Contains("结合亲和力"),"next selection returns to the local dictionary");
                Cancel();
                const string automatic="The ticket includes a seat by the window.";
                prefs.DefaultMode=TranslationMode.Auto;
                Begin(null,automatic,prefs.DefaultMode);await WaitForMode();
                int count=backend.Requests;
                Tests.ModeCheck(extended.IsChecked==true && count==7,"automatic mode can suggest the natural style offline");
                SwitchTier(Tier.Cloud);await WaitForMode();
                Tests.ModeCheck(currentMode==TranslationMode.Auto && backend.Requests==++count &&
                    backend.LastInstructions.StartsWith(TextRules.Prompt(0,TranslationMode.Auto,automatic),StringComparison.Ordinal),
                    "switching tiers preserves automatic prompt choice independently of the displayed button");
                Tests.ModeCheck(authorizations==5,"each uncached paid switch requested consent");
                literal.IsChecked=true;await WaitForMode();
                Tests.ModeCheck(backend.Requests==++count && currentMode==TranslationMode.Literal &&
                    backend.LastInstructions.StartsWith(TextRules.Prompt(0,TranslationMode.Literal,automatic),StringComparison.Ordinal),
                    "manual literal has an independent request");
                extended.IsChecked=true;await WaitForMode();
                Tests.ModeCheck(backend.Requests==++count && currentMode==TranslationMode.Extended &&
                    backend.LastInstructions.StartsWith(TextRules.Prompt(0,TranslationMode.Extended,automatic),StringComparison.Ordinal),
                    "manual natural mode never returns the automatic cached translation");
                literal.IsChecked=true;await WaitForMode();
                Tests.ModeCheck(backend.Requests==count && view.Status.Text=="已缓存" && prefs.DefaultMode==TranslationMode.Auto,
                    "explicit style cache remains separate without changing global auto");
                Cancel();
                await CheckSelectionCache(backend);
            } finally {Panels.TestPaid=null;Catalog.Root=saved;LocalEngine.Release();Lexicon.Close();}
        }
        async Task CheckSelectionCache(Tests.ModeBackend backend) {
            const string text="The report was published on Monday.";
            prefs.Local.Tier=Tier.Cloud;
            int count=backend.Requests,approvals=0;
            Panels.TestPaid=(o,scope)=>{approvals++;return true;};
            var original=prefs.Choice(Scene.Selection);
            var alternate=original.Copy();alternate.Model="other-test-model";
            documentId="first";
            Begin(null,text,TranslationMode.Literal);await WaitForMode();
            SwitchTier(Tier.Fast);await WaitForMode();
            Tests.ModeCheck(backend.Requests==count+1 && view.Status.Text!="已缓存" && view.Translation.Text!="直译版",
                "a default cloud answer cannot fill the local cache");
            SwitchTier(Tier.Cloud);await WaitForMode();
            Tests.ModeCheck(backend.Requests==count+1 && approvals==0 && view.Status.Text=="已缓存" && view.Translation.Text=="直译版",
                "a manual return finds the default cloud answer");
            PickModel(alternate);await WaitForMode();
            Tests.ModeCheck(backend.Requests==count+2 && approvals==1 && view.Status.Text!="已缓存",
                "two cloud models in one tier do not share an answer");
            PickModel(original);await WaitForMode();
            Tests.ModeCheck(backend.Requests==count+2 && approvals==1 && view.Status.Text=="已缓存",
                "the original model retains its answer");
            Cancel();
            documentId="second";
            Begin(null,text,TranslationMode.Literal);await WaitForMode();
            Tests.ModeCheck(backend.Requests==count+3 && view.Status.Text!="已缓存","a different document has its own answers");
            Cancel();
            recent.Configure(0);
            try {
                documentId="first";
                Begin(null,text,TranslationMode.Literal);await WaitForMode();
                SwitchTier(Tier.Fast);await WaitForMode();
                SwitchTier(Tier.Cloud);await WaitForMode();
                Tests.ModeCheck(backend.Requests==count+5 && approvals==2 && view.Status.Text!="已缓存",
                    "disabling memory clears all tiers and requires consent again on a paid switch");
            } finally {Cancel();recent.Configure(prefs.Local.SelectionCacheMinutes);}
        }
    }
}
