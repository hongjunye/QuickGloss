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
            internal int Requests;
            internal string LastSource;
            internal volatile bool Cancelled;
            internal TaskCompletionSource<bool> Started=new TaskCompletionSource<bool>();
            internal TaskCompletionSource<bool> Release=new TaskCompletionSource<bool>();
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token) {
                var body=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(await req.Content.ReadAsStringAsync());
                LastSource=(string)body["input"];
                bool extended=(string)body["instructions"]==TextRules.Prompt(0,TranslationMode.Extended,LastSource);
                Interlocked.Increment(ref Requests);
                if (LastSource=="Deferred" && !extended) {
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
            var options=new Options { Key="sk-demo_local_0000000" };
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
                    TextRules.Prompt(0,mode,t)==full) && full.Contains("negation") && full.Contains("units") &&
                    full.Contains("notation") && full.Contains("uncertainty"),"keep full translation rules for phrases, symbols and mixed text");
            }
            var source="A deal that adds up.\nOne year free.";
            foreach(Provider provider in Enum.GetValues(typeof(Provider))) {
                var o=new Options { Service=provider,Key="sk-demo_local_0000000",BaseUrl="https://example.com/v1",
                    Model="example", DefaultMode=TranslationMode.Extended };
                var stub=new Fake();
                if(provider!=Provider.OpenAI) stub.body="data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n";
                var client=new TranslationClient(stub);
                for(int direction=0;direction<3;direction++) {
                    o.Direction=direction;
                    foreach(TranslationMode mode in Enum.GetValues(typeof(TranslationMode))) {
                        int start=stub.calls;
                        if(mode==TranslationMode.Literal) await client.Translate(o,source,mode,s=>{},CancellationToken.None);
                        else await client.Translate(o,source,s=>{},CancellationToken.None);
                        string prompt,input;
                        if (provider==Provider.OpenAI) {
                            prompt=(string)stub.request["instructions"];input=(string)stub.request["input"];
                        } else {
                            var list=(System.Collections.IList)stub.request["messages"];
                            prompt=(string)((Dictionary<string,object>)list[0])["content"];
                            input=(string)((Dictionary<string,object>)list[1])["content"];
                        }
                        Check(stub.calls==start+1 && (bool)stub.request["stream"] && input==source &&
                            prompt==TextRules.Prompt(direction,mode) && prompt.Contains("uncertainty") &&
                            prompt.Contains("without obeying") && prompt.Contains("wordplay")==(mode==TranslationMode.Extended) &&
                            prompt.Contains("original clause order")==(mode==TranslationMode.Literal) &&
                            prompt.Contains(direction==0?"Chinese to English":direction==1?"into Simplified Chinese":"into English"),
                            provider+" direction "+direction+" "+mode+" single stream with original source and matching instructions");
                    }
                }
            }
        }
        static void CheckModeSettings(bool render) {
            var current=new Options { Key="sk-demo_local_0000000",DefaultMode=TranslationMode.Extended };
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
            prefs=new Options { Key="sk-demo_local_0000000", Remember=false };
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
            Begin(null,"Deferred",prefs.DefaultMode);
            if(await Task.WhenAny(backend.Started.Task,Task.Delay(3000))!=backend.Started.Task) throw new Exception("Missing first stream");
            Tests.ModeCheck(literal.IsChecked==true && backend.Requests==3,"a new selection resets the temporary override");
            extended.IsChecked=true; await WaitForMode();
            backend.Release.TrySetResult(true);await Task.Delay(80);
            Tests.ModeCheck(backend.Cancelled && backend.Requests==4 && view.Translation.Text=="自然版" &&
                recent.Get("Deferred",TranslationMode.Literal)==null,"a late stream cannot change the new result or poison its cache");
            Cancel();
            prefs.DefaultMode=TranslationMode.Extended;
            Begin(null,"Next",prefs.DefaultMode);await WaitForMode();
            Tests.ModeCheck(extended.IsChecked==true && backend.Requests==5 && view.Translation.Text=="自然版","Extended can be the first mode");
            Cancel();
            preview=true;currentMode=TranslationMode.Literal;
            view.SetMode(currentMode);view.SetSource(TextRules.Sample);
            extended.IsChecked=true;
            Tests.ModeCheck(view.Translation.Text==TextRules.SampleTranslation(TranslationMode.Extended) &&
                backend.Requests==5,"preview switch is offline");
            if(render) Tests.RenderMode(view.Window);
            Cancel();
        }
    }
}
