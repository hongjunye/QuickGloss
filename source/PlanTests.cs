using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace QuickGloss {
    internal static partial class Tests {
        // Local-only test double. A synthetic browser talks to the actual
        // loopback listener. All other HTTP resolves in memory; no access
        // to an existing OpenAI account or to the normal credential store.
        sealed class PlanService:HttpMessageHandler {
            readonly RSACng key=new RSACng(2048);
            internal string Mode="",Client="oaiapp_unit_a",Account="synthetic-a",Host="",Address="",Nonce="",Challenge="";
            internal int Refreshes,Revocations,Exchanges,Models,Calls;
            internal bool Unexpected,SmallLifetime,Hold,Aborted;
            internal Dictionary<string,string> Query;
            internal string LastGrant="",CatalogAuth="";
            internal Task Browser;
            internal readonly ManualResetEventSlim Entered=new ManualResetEventSlim(false);
            string Base64(byte[] b) {return Convert.ToBase64String(b).TrimEnd('=').Replace('+','-').Replace('/','_');}
            string Part(object o) {return Base64(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(o)));}
            string Sign() {
                long now=(long)(DateTime.UtcNow-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds;
                var claims=new {iss="https://auth.openai.com",aud=Mode=="audience"?"another":Client,sub=Account,
                    nonce=Mode=="nonce"?"nonce-wrong":Nonce,iat=now,exp=Mode=="expired"?now-90:now+3600,email=Mode=="gallery"?"reader@example.invalid":"one@example.invalid"};
                string data=Part(new {kid="plan-fixture",alg="RS256"})+"."+Part(claims);
                var signature=key.SignData(Encoding.ASCII.GetBytes(data),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
                if(Mode=="signature") signature[0]^=1;
                return data+"."+Base64(signature);
            }
            static Dictionary<string,string> Values(string query) {
                return query.TrimStart('?').Split('&').Select(entry=>entry.Split(new[]{'='},2)).ToDictionary(
                    p=>WebUtility.UrlDecode(p[0]),p=>WebUtility.UrlDecode(p[1]));
            }
            static void Need(bool condition) {if(!condition) throw new InvalidOperationException("Incorrect sign-in request");}
            static void Return(string uri,string query,int status) {
                var u=new Uri(uri);
                Need(u.IsLoopback && u.Host=="127.0.0.1" && u.Scheme=="http" && u.AbsolutePath=="/auth/callback");
                using(var client=new TcpClient(u.Host,u.Port))
                using(var stream=client.GetStream()) {
                    stream.ReadTimeout=4000;
                    string data="GET "+u.AbsolutePath+"?"+query+" HTTP/1.1\r\nHost: "+u.Authority+"\r\nConnection: close\r\n\r\n";
                    var buf=Encoding.ASCII.GetBytes(data);
                    stream.Write(buf,0,buf.Length);
                    string response=new StreamReader(stream,Encoding.UTF8).ReadToEnd();
                    Need(response.StartsWith("HTTP/1.1 "+status+" ") && response.Contains("Cache-Control: no-store") &&
                         !response.Contains("TEST_CODE"));
                }
            }
            internal void Browse(string url) {
                var u=new Uri(url);
                Need(u.GetLeftPart(UriPartial.Path)=="https://auth.openai.com/api/accounts/authorize");
                Query=Values(u.Query);
                string host=Query["ext_agent_host_id"];
                Need(host.StartsWith("urn:uuid:") && (Host.Length==0 || Host==host));
                Host=host;
                Need(Query["nonce"]!=Nonce && Query["code_challenge"]!=Challenge);
                Address=Query["redirect_uri"];Nonce=Query["nonce"];Challenge=Query["code_challenge"];
                Need(Query["code_challenge_method"]=="S256" && Query["scope"].Contains("chatgpt.tokens.use.direct") &&
                    Query["resource"]=="https://api.openai.com/v1" && !Query.ContainsKey("access_token"));
                bool first=Query["client_id"]=="dynamic_agent_client";
                Need(first?Query["agent_name_hint"]=="QuickGloss":Query["client_id"]==Client && !Query.ContainsKey("agent_name_hint"));
                if(Mode=="cancel") return;
                Browser=Task.Run(()=>{
                    Return(Address,"code=TEST_CODE&state=unrelated",400);
                    string state="state="+Query["state"];
                    Return(Address,state+"&"+state+"&code=TEST_CODE",400);
                    Return(Address,state+(Mode=="denied"?"&error=access_denied":"&code=TEST_CODE")+
                        (Mode=="wrong"?"&client_id=wrong":first && Mode!="absent"?"&client_id="+Client:""),200);
                });
            }
            static HttpResponseMessage Reply(object body,int code=200) {
                string text=body as string??new JavaScriptSerializer().Serialize(body);
                return new HttpResponseMessage((HttpStatusCode)code) {Content=new StringContent(text,Encoding.UTF8,"application/json")};
            }
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken token) {
                var u=message.RequestUri;
                string auth=message.Headers.Authorization==null?"":message.Headers.Authorization.Parameter;
                if(u.Host=="auth.openai.com") {
                    Need(auth=="");
                    if(u.AbsolutePath=="/.well-known/openid-configuration")
                        return Reply(new { issuer="https://auth.openai.com",jwks_uri="https://auth.openai.com/.well-known/jwks.json",
                            authorization_endpoint="https://auth.openai.com/api/accounts/authorize",
                            token_endpoint="https://auth.openai.com/api/accounts/oauth/token",
                            revocation_endpoint="https://auth.openai.com/api/accounts/oauth/revoke"});
                    if(u.AbsolutePath=="/.well-known/jwks.json") {
                        var pub=key.ExportParameters(false);
                        return Reply(new {keys=new[]{new {kid="plan-fixture",kty="RSA",alg="RS256",n=Base64(pub.Modulus),e=Base64(pub.Exponent)}}});
                    }
                    var fields=Values(await message.Content.ReadAsStringAsync().ConfigureAwait(false));
                    Need(fields["client_id"]==Client && !fields.ContainsKey("client_secret"));
                    if(u.AbsolutePath=="/api/accounts/oauth/revoke") {
                        Need(fields["token"].StartsWith("FAKE_REFRESH_") && fields["token_type_hint"]=="refresh_token");
                        Revocations++;return Reply("");
                    }
                    Need(u.AbsolutePath=="/api/accounts/oauth/token" && fields["resource"]=="https://api.openai.com/v1");
                    if(fields["grant_type"]=="refresh_token") {
                        Need(fields["refresh_token"].StartsWith("FAKE_REFRESH_") && !fields.ContainsKey("scope"));
                        Refreshes++;
                        await Task.Delay(40,token).ConfigureAwait(false);
                        if(Mode=="revoked") return Reply(new{error="invalid_grant"},400);
                        if(Mode=="network") return Reply(new{detail="temporary"},503);
                        return Reply(new {access_token="FAKE_RENEWED_"+Account,refresh_token="FAKE_REFRESH_NEXT",expires_in=3600,token_type="Bearer"});
                    }
                    Need(fields["code"]=="TEST_CODE" && fields["redirect_uri"]==Address && fields["grant_type"]=="authorization_code");
                    using(var sha=SHA256.Create()) Need(Base64(sha.ComputeHash(Encoding.ASCII.GetBytes(fields["code_verifier"])))==Challenge);
                    Exchanges++;LastGrant=Account;
                    return Reply(new {token_type="Bearer",access_token="FAKE_ACCESS_"+Account,refresh_token="FAKE_REFRESH_"+Account,
                        id_token=Sign(),expires_in=SmallLifetime?80:3600,scope=Mode=="identity"?"openid email profile":Query["scope"]});
                }
                if(u.Host=="api.openai.com" && auth=="sk-test_local_00000000" && u.AbsolutePath=="/v1/models")
                    return Reply(new {data=new[]{new{id="gpt-6-luna"}}});
                if(u.Host=="api.openai.com" && auth.StartsWith("FAKE_")) {
                    if(u.AbsolutePath=="/v1/models") {
                        Models++;CatalogAuth=auth;
                    if(Mode=="gallery") return Reply(new {models=new object[]{
                        new {slug="gpt-6.3-astra",display_name="GPT-6.3-Astra",visibility="list",additional_speed_tiers=new[]{"fast"}}}});
                        return Reply(new {models=new object[]{
                            new {slug="model-2",display_name="Model Two",visibility="list",additional_speed_tiers=new[]{"fast"}},
                            new {slug="model-1",display_name="Hidden",visibility="hide"},
                            new {slug="model-3",display_name="Model Three",visibility="list",service_tiers=new[]{new {id="priority"},new {id="ultrafast"}}},
                            new {slug="model-2",display_name="Duplicate",visibility="list"}}});
                    }
                    Need(u.AbsolutePath=="/v1/responses");Calls++;
                    var raw=await message.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var data=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(raw);
                    Need(data.Count==5 && (string)data["model"]=="model-3" && (bool)data["stream"] && !(bool)data["store"] &&
                        data["instructions"] is string && raw.Contains("\"input\":[{\"role\":\"user\"") &&
                        !raw.Contains("TEST_CODE") && !raw.Contains("FAKE_") && !raw.Contains("sk-test"));
                    if(Hold) {
                        Entered.Set();
                        try {await Task.Delay(30000,token).ConfigureAwait(false);}
                        catch(OperationCanceledException) {Aborted=true;throw;}
                    }
                    if(Mode=="quota") return Reply(new {error=new {code="subscription_sharing_usage_limit_exceeded"}},429);
                    string output="data: {\"type\":\"response.output_text.delta\",\"delta\":\"示例\"}\n\n";
                    if(Mode!="partial") output+="data: {\"type\":\"response.completed\"}\n\n";
                    return Reply(output);
                }
                Unexpected=true;throw new InvalidOperationException("Unexpected test route");
            }
        }
        static async Task PlanReject(Func<Task> action,string title) {
            try {await action().ConfigureAwait(false);}
            catch(Problem) {Check(true,title);return;}
            throw new Exception("FAILED "+title);
        }
        static Options planOptions;
        static async Task TestProtocol(PlanService backend,TranslationClient api,CancellationToken stop) {
            Func<string,Task<PlanAccess.LoginResult>> login=async id=>{
                try {return await PlanAccess.SignIn(id,backend.Mode=="enable",stop).ConfigureAwait(false);}
                finally {if(backend.Browser!=null) backend.Browser.GetAwaiter().GetResult();}
            };
            foreach(string mode in new[]{"denied","absent","nonce","audience","expired","signature"}) {
                backend.Mode=mode;
                await PlanReject(()=>login(""),"reject "+mode+" without touching any saved account");
            }
            Check(PlanAccess.Accounts().Count==0 && backend.Exchanges==4,"declined and incomplete callbacks never exchange a code");
            backend.Mode="cancel";
            bool cancelled=false;
            using(var lifetime=new CancellationTokenSource(240)) {
                try {await PlanAccess.SignIn("",false,lifetime.Token);}
                catch(OperationCanceledException) {cancelled=true;}
            }
            Check(cancelled && PlanAccess.Accounts().Count==0,"cancel closes the listener without registration");
            backend.Mode="identity";
            var a=await login("");
            Check(!a.Welcome && !PlanAccess.Linked(a.Id) && PlanAccess.Accounts()[0].Signed,"identity alone cannot send a model request");
            await PlanReject(async ()=>{using(await PlanAccess.Open(a.Id,stop)) {}},"require ChatGPT plan scope");
            backend.Mode="enable";backend.SmallLifetime=true;
            var authorized=await login(a.Id);
            Check(authorized.Id==a.Id && authorized.Welcome && backend.Query["prompt"]=="consent" &&
                  backend.Query.ContainsKey("id_token_hint"),"explicit reconsent reuses the client and shows welcome once");
            var profile=ApiProfile.New(Provider.ChatGPT);
            profile.PlanId=a.Id;profile.Model="model-3";
            var old=new Options {Key="sk-test_local_00000000",Model="gpt-6-luna"};
            planOptions=old.Select(profile);
            planOptions.Local.Tier=Tier.Cloud;
            var list=await Task.WhenAll(Enumerable.Range(0,5).Select(i=>api.ListModels(profile,stop)));
            Check(backend.Refreshes==1 && backend.Models==5 && backend.CatalogAuth.StartsWith("FAKE_RENEWED_"),
                "concurrent requests use one rotating refresh and the new access token");
            Check(list.All(l=>l.Count==2 && l[0].Name=="model-2" && l[1].Display=="Model Three"),
                "picker preserves account order, hides unlisted models and separates display name from slug");
            Func<Task<string>> run=()=>api.Generate(planOptions,"example","translate",s=>{},stop);
            Check(await run()=="示例" && backend.Calls==1,"subscription-only Responses payload, streaming to completion");
            backend.Mode="partial";await PlanReject(()=>run(),"reject incomplete streams");
            backend.Mode="quota";await PlanReject(()=>run(),"surface subscription usage limit");
            int calls=backend.Calls;
            await PlanReject(()=>run(),"do not retry an exhausted subscription using a paid key");
            Check(backend.Calls==calls,"quota pauses new requests");
            PlanAccess.Resume(a.Id);
            backend.Mode="wrong";
            await PlanReject(()=>login(a.Id),"reject another registration on return");
            backend.Mode="";backend.Account="other";backend.SmallLifetime=false;
            await PlanReject(()=>login(a.Id),"reject another identity on return");
            Check(PlanAccess.Linked(a.Id),"failed sign-in keeps previous credentials");
            backend.Client="oaiapp_unit_b";
            var b=await login("");
            var accounts=PlanAccess.Accounts();
            Check(!b.Welcome && accounts.Count==2 && b.Id!=a.Id && accounts[0].Label!=accounts[1].Label,
                "same email, separate registrations and one welcome");
            var another=planOptions.Select(profile);another.PlanId=b.Id;
            Check(planOptions.CacheId!=another.CacheId,"account switch isolates translation caches");
            var saved=planOptions.Select(planOptions.For(Provider.OpenAI));
            string path=Path.Combine(PlanAccess.TestRoot,"synthetic-options.dat");
            saved.Save(path);
            var again=Options.Read(path);
            var restored=again.For(Provider.ChatGPT);
            Check(restored.PlanId==a.Id && restored.Key=="" && again.Key==old.Key && restored.Model=="model-3",
                "switching back to API preserves both profiles");
            Check(!new JavaScriptSerializer().Serialize(again).Contains("FAKE_") &&
                !Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(PlanAccess.TestRoot,"sessions.dat"))).Contains("FAKE_"),
                "no plan credentials in settings or plaintext storage");
            backend.Hold=true;
            Task<string> pending=api.Generate(another,"text","translate",s=>{},stop);
            Check(backend.Entered.Wait(3000),"selected session owns the pending request");
            bool signedOut=await PlanAccess.SignOut(b.Id);
            try {await pending;} catch(OperationCanceledException) {}
            Check(signedOut && backend.Aborted && backend.Revocations==1 && !PlanAccess.Linked(b.Id) &&
                PlanAccess.Linked(a.Id) && Options.Read(path).Key==old.Key,"sign-out interrupts only that account and revokes its refresh token");
            backend.Hold=false;
            backend.SmallLifetime=true;
            await login(b.Id);
            Check(!backend.Query.ContainsKey("id_token_hint") && !backend.Query.ContainsKey("prompt"),
                "return after logout reuses registration without the previous token");
            backend.Mode="network";
            await PlanReject(()=>api.ListModels(another,stop),"temporary failures do not trigger a login loop");
            Check(PlanAccess.Linked(b.Id),"temporary service failure preserves credentials");
            backend.Mode="revoked";
            await PlanReject(()=>api.ListModels(another,stop),"revoked token requires explicit login");
            Check(!PlanAccess.Linked(b.Id) && PlanAccess.Linked(a.Id) && !backend.Unexpected,"invalid refresh clears only that account");
            backend.Mode="";
        }
        static int PlanChecks() {
            QuietTests.Verify();
            Catalog.Root=Path.GetFullPath(Path.Combine(Environment.GetEnvironmentVariable("QG_TEST_ROOT"),"Resources"));
            PlanAccess.TestRoot=Path.Combine(Catalog.Data,"synthetic-plan");
            var backend=new PlanService();
            var api=new TranslationClient(backend);
            PlanAccess.TestClient=new HttpClient(backend);
            PlanAccess.TestBrowser=backend.Browse;
            using(var timeout=new CancellationTokenSource(40000))
                Task.Run(()=>TestProtocol(backend,api,timeout.Token)).GetAwaiter().GetResult();
            var app=new QuickGlossApp(api);
            app.DispatcherUnhandledException+=(sender,error)=>Console.WriteLine("dispatcher: "+error.Exception);
            AppDomain.CurrentDomain.UnhandledException+=(sender,error)=>Console.WriteLine("unhandled: "+error.ExceptionObject);
            // Drive programmatic button events on the normal WPF context,
            // including network continuations after the first window show.
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));

            var pref=new Preferences(planOptions,api);
            var w=pref.Window;
            var choice=(ComboBox)w.FindName("PlanAccount");
            var model=(ComboBox)w.FindName("Model");
            Options committed=null;
            pref.Commit=o=>{committed=o;return false;};
            w.Show();
            Action cycle=()=>{
                var end=DateTime.UtcNow.AddSeconds(3);
                while(DateTime.UtcNow<end) {
                    w.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
                    if(model.Items.Count>0) break;
                    Thread.Sleep(15);
                }
                w.UpdateLayout();
            };
            cycle();
            Check(((FrameworkElement)w.FindName("ApiFields")).Visibility==Visibility.Collapsed &&
                  ((FrameworkElement)w.FindName("PlanPanel")).IsVisible && model.IsReadOnly &&
                  model.Items.Count==2 && model.Text=="Model Three","settings display the selected subscription model and hide the API fields");
            model.SelectedIndex=0;
            ((Button)w.FindName("Save")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(committed!=null && committed.Subscription && committed.PlanId==planOptions.PlanId &&
                committed.Model=="model-2" && committed.For(Provider.OpenAI).Key.Length>0,
                "save a catalog selection as its slug without changing the API credential");
            choice.SelectedIndex=1;
            Check(model.Items.Count==0 && !model.IsEnabled && ((Button)w.FindName("PlanIn")).IsVisible,
                "switching accounts clears the previous model and requests login when needed");
            ((RadioButton)w.FindName("SelectOpenAI")).IsChecked=true;
            Check(!model.IsReadOnly && model.Text=="gpt-6-luna" && ((PasswordBox)w.FindName("ApiKey")).SecurePassword.Length==0,
                "restore editable API model without revealing a secret");
            ((RadioButton)w.FindName("SelectPlan")).IsChecked=true;
            cycle();
            Check(model.Items.Count==2,"returning to the plan refreshes catalog");
            int before=backend.Models;
            Check(Catalog.Ready("mozilla"),"embedded offline tier available for switching");
            ((RadioButton)w.FindName("Tier0")).IsChecked=true;
            Check(!((FrameworkElement)w.FindName("CloudPanel")).IsVisible && backend.Models==before,
                "local tier neither displays nor refreshes the cloud catalog");
            w.Close();
            SceneChecks(api,backend);
   Console.WriteLine("Passed "+count+" isolated subscription checks.");
            return 0;
        }
    }
}
