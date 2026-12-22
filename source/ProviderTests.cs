using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace QuickGloss {
    internal static partial class Tests {
        static bool Rejects(Action action) {
            try { action(); return false; } catch(Problem) {return true;}
        }
        static async Task ProviderTests() {
            var json=new JavaScriptSerializer();
            var old=Options.Decode(json.Serialize(new {Key="sk-test_local_000000000",Model="gpt-6-luna",Direction=2,CopyFallback=false}));
            Check(old.Service==Provider.OpenAI && old.Key=="sk-test_local_000000000" && old.Model=="gpt-6-luna" &&
                    !old.CopyFallback && old.Direction==2 && old.Others.Count==0,"v1.4 OpenAI credentials and preferences migrate in memory");
            var ds=old.For(Provider.DeepSeek);
            Check(ds.Model=="deepseek-flash" && ds.Key=="" && ds.Root=="https://api.deepseek.com","DeepSeek has its own key slot and default model");
            ds.Key=old.Key;
            Check(Rejects(()=>old.CheckDestination(ds)),"block the OpenAI credential at DeepSeek");
            ds.Key="mock-deepseek-credential";
            ds.Validate(true); old.CheckDestination(ds);
            var next=old.Select(ds);
            var stored=Options.Decode(json.Serialize(next.Persistent()));
            Check(stored.Service==Provider.DeepSeek && stored.Key==ds.Key && stored.Direction==2 &&
                stored.For(Provider.OpenAI).Key==old.Key && stored.For(Provider.OpenAI).Model==old.Model &&
                stored.For(Provider.Custom).Key=="","independent provider profiles round-trip");
            Check(Rejects(()=>TextRules.Validate("Here "+ds.Key,stored)) &&
                Rejects(()=>TextRules.Validate("Here "+ds.Key,stored.Select(stored.For(Provider.OpenAI)))),"selected text cannot expose active or inactive keys");
            var back=stored.Select(stored.For(Provider.OpenAI));
            Check(back.Key==old.Key && back.Others.Count==1 && back.For(Provider.DeepSeek).Key==ds.Key,"switch back without losing saved credentials");
            Check(back.Forget(Provider.DeepSeek).Key==old.Key && back.Forget(Provider.DeepSeek).Others.Count==0 &&
                back.Forget(Provider.OpenAI).Key.Length==0 && back.Forget(Provider.OpenAI).For(Provider.DeepSeek).Key==ds.Key,
                "forget removes only one provider");
            next.Remember=false;
            var blob=json.Serialize(next.Persistent());
            Check(!blob.Contains(ds.Key) && blob.Contains(old.Key) && Options.Decode(blob).Key=="","session key excluded while preserving the saved account");
            Check(!json.Serialize(next.Select(old.Snapshot()).Persistent()).Contains(ds.Key),"inactive session key excluded");
            var handler=new Fake {code=401};
            var client=new TranslationClient(handler);
            var stop=CancellationToken.None;
            await client.Check(ds,stop);
            Check(!handler.hasAuthorization && handler.request.Count==0 && handler.url=="https://api.deepseek.com/chat/completions",
                "DeepSeek connectivity check omits key, model and selected text");
            handler.code=200;
            handler.body="{\"data\":[{\"id\":\"deepseek-v4-pro\"},{\"id\":\"deepseek-v4-flash\"},{\"id\":\"deepseek-flash\"},{\"id\":\"embedding-test\"}]}";
            var rows=await client.ListModels(ds,stop);
            Check(handler.hasAuthorization && handler.url=="https://api.deepseek.com/models" && handler.request==null &&
                    rows.Count==2 && rows[0].Name==ds.Model && rows[1].Name=="deepseek-v4-pro","DeepSeek models and alias deduplication");
            string chunks=": keep-alive\r\n\r\ndata: {\"choices\":[{\"delta\":{\"reasoning_content\":\"private\"}}]}\r\n\r\n"
                +"data: {\"choices\":[{\"delta\":{\"content\":\"Hi\"},\"finish_reason\":null}]}\n\n"
                +"data: {\"choices\":[{\"delta\":{\"content\":\"!\"}}]}\n\ndata: {\"choices\":[]}\n\n";
            handler.body=chunks+"data: {\"choices\":[{\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n";
            var output=new List<string>();
            string result=await client.Translate(next,"你好",output.Add,stop);
            Check(output.SequenceEqual(new[]{"Hi","Hi!"}) && result=="Hi!","Chat Completions renders translated text only, incrementally");
            var messages=(System.Collections.IList)handler.request["messages"];
            var prompt=(Dictionary<string,object>)messages[0];
            var user=(Dictionary<string,object>)messages[1];
            Check(handler.url==ds.GenerateUrl && handler.hasAuthorization && (bool)handler.request["stream"] &&
                (string)handler.request["model"]==ds.Model && (string)((Dictionary<string,object>)handler.request["thinking"])["type"]=="disabled" &&
                (string)prompt["role"]=="system" && ((string)prompt["content"]).Contains("into English") &&
                (string)user["role"]=="user" && (string)user["content"]=="你好" && !handler.request.ContainsKey("input"),
                "DeepSeek request uses its own protocol, selected direction and thinking disabled");
            var custom=next.For(Provider.Custom);
            custom.Key="mock-custom-credential";
            custom.BaseUrl=" https://API.example.com/v1/chat/completions/ ";
            custom.Model="vendor/text-model:free";
            custom.Validate(true); next.CheckDestination(custom);
            var third=next.Select(custom);
            Check(custom.Root=="https://api.example.com/v1" && custom.ModelsUrl=="https://api.example.com/v1/models" &&
                third.Others.Count==2,"custom base URL normalization and namespaced models");
            var changed=third.Snapshot(); changed.BaseUrl="https://other.example.com/v1";
            Check(Rejects(()=>third.CheckDestination(changed)),"a custom credential stays bound to its saved address");
            string[] invalid={"relative","http://api.example.com","https://u:p@api.example.com/v1",
                "https://api.example.com/?key=example","https://api.example.com/#pass","https://example.com\\redirect",
                "https://localhost/v1"};
            Check(invalid.All(s=>Rejects(()=>ApiProfile.Normalize(s))),"reject insecure or ambiguous custom addresses");
            handler.body=chunks+"data: [DONE]\n";
            result=await client.Translate(third,"你好",output.Add,stop);
            Check(result=="Hi!" && handler.url=="https://api.example.com/v1/chat/completions" &&
                handler.request.Count==3 && handler.request.ContainsKey("messages") && !handler.request.ContainsKey("thinking"),
                "compatible request accepts DONE and excludes vendor parameters");
            handler.body="{\"data\":[{\"id\":\"vendor/text-model:free\"},{\"id\":\"vendor/embedding-small\"}]}";
            rows=await client.ListModels(third,stop);
            Check(handler.url==third.ModelsUrl && rows.Count==1 && rows[0].Name==third.Model,"custom model catalog includes namespaced IDs");
            foreach(var tail in new[]{"","data: {\"choices\":[{\"finish_reason\":\"length\"}]}\n","data: {\"error\":{}}\n","data: malformed\n"}) {
                bool blocked=false;
                try { await TranslationClient.ReadChat(new StringReader(chunks+tail),output.Add,stop); }
                catch(Problem) { blocked=true; }
                Check(blocked,"reject truncated, failed or invalid Chat Completions stream");
            }
            handler.code=402; handler.body=ds.Key;
            bool handled=false;
            try { await client.Translate(next,"你好",output.Add,stop); }
            catch(Problem ex) { handled=ex.Message.Contains("余额") && !ex.Message.Contains(ds.Key); }
            Check(handled,"insufficient balance diagnostic hides the provider response");
        }

        [DllImport("gdi32.dll")] static extern bool PtInRegion(IntPtr region,int x,int y);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);

        static void EdgeTests() {
            foreach(double scale in new[]{1,1.25,1.5,1.75,2}) {
                bool valid=true;
                foreach(int height in new[]{66,116,372,612,687}) {
                    int w=(int)Math.Round((height<500?366:462)*scale),h=(int)Math.Round(height*scale);
                    int radius=(int)Math.Round((height<500?19:24)*scale);
                    IntPtr region=Glass.RoundedRegion(w,h,radius);
                    try {
                        valid&=region!=IntPtr.Zero && PtInRegion(region,w/2,h/2) &&
                            PtInRegion(region,w/2,0) && PtInRegion(region,w-1,h/2) &&
                            !PtInRegion(region,w,h/2) && !PtInRegion(region,w/2,h);
                        for(int y=0;y<radius;y++) for(int x=0;x<radius;x++) {
                            double a=radius-x-.5,b=radius-y-.5;
                            bool inside=a*a+b*b<=radius*radius;
                            valid &= PtInRegion(region,x,y)==inside && PtInRegion(region,w-1-x,y)==inside &&
                                PtInRegion(region,x,h-1-y)==inside && PtInRegion(region,w-1-x,h-1-y)==inside;
                        }
                    } finally { if (region!=IntPtr.Zero) DeleteObject(region); }
                }
                Check(valid,"native blur clipping at all four corners and five heights, scale "+(scale*100)+"%");
            }
        }
        static void ProviderUiTests(bool render) {
            var original=new Options {Key="sk-test_local_000000000",Model="gpt-6-luna"};
            var preferences=new Preferences(original);
            var w=preferences.Window;
            var model=(ComboBox)w.FindName("Model");
            var password=(PasswordBox)w.FindName("ApiKey");
            var address=(TextBox)w.FindName("Address");
            var forget=(Button)w.FindName("Forget");
            var send=(Button)w.FindName("Save");
            Options saved=null;
            preferences.Commit=o=>{saved=o; return false;};
            Action save=()=>send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            password.Password="mock-edited-key";
            ((RadioButton)w.FindName("SelectDeepSeek")).IsChecked=true;
            Check(password.SecurePassword.Length==0 && forget.Visibility==Visibility.Collapsed && model.Text=="deepseek-flash" &&
                model.Items.Count==2 && ((TextBlock)w.FindName("Destination")).Text.Contains("DeepSeek"),"DeepSeek switch clears the key field and offers presets before authentication");
            if (render) Render(w,"deepseek",462);
            save(); Check(saved==null,"no automatic fallback to the OpenAI key");
            password.Password=original.Key; save();
            Check(saved==null && ((TextBlock)w.FindName("Notice")).Text.Contains("其他接口"),"UI blocks accidental credential reuse");
            password.Password="mock-deepseek-credential"; model.SelectedIndex=1; save();
            Check(saved!=null && saved.Service==Provider.DeepSeek && saved.Model=="deepseek-v4-pro" &&
                saved.For(Provider.OpenAI).Key==original.Key,"save provider and model without touching old profile");
            ((RadioButton)w.FindName("SelectCustom")).IsChecked=true;
            Check(password.SecurePassword.Length==0 && model.Items.Count==0 && model.Text=="" &&
                  ((StackPanel)w.FindName("AddressGroup")).Visibility==Visibility.Visible,"custom tab reveals the API address");
            if (render) Render(w,"custom",462);
            address.Text="https://api.example.com/v1"; password.Password="mock-custom-credential";
            model.Text="company/model"; save();
            Check(saved.Service==Provider.Custom && saved.Model==model.Text && saved.Root==address.Text,"save custom provider with a manually entered model ID");
            address.Text="https://other.example.com/v1";
            Check(password.SecurePassword.Length==0 && model.Text=="","editing an endpoint clears the typed custom key and model");
            ((RadioButton)w.FindName("SelectOpenAI")).IsChecked=true;
            Check(model.Text==original.Model && forget.Visibility==Visibility.Visible && password.SecurePassword.Length==0,
                "restore saved OpenAI model without exposing key");
        }
    }
}
