using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuickGloss {
    // Only this public view is used by settings. The preferences file has
    // a random local reference, never an OAuth token, email, or client ID.
    internal sealed class PlanChoice {
        internal string Id,Label,Model;
        internal bool Signed,Granted,Paused;
        public override string ToString() {return Label;}
    }

    internal static partial class PlanAccess {
        const string issuer="https://auth.openai.com";
        const string resource="https://api.openai.com/v1";
        const string initial="dynamic_agent_client";
        const string permission="chatgpt.tokens.use.direct";
        const string scopes="openid profile email offline_access resource.invoke "+permission;
        const string exchange=issuer+"/api/accounts/oauth/token";
        const string revocation=issuer+"/api/accounts/oauth/revoke";
        const string keys=issuer+"/.well-known/jwks.json";
        internal const string Usage="https://chatgpt.com/settings/usage";
        static readonly HttpClient oauth=new HttpClient(new HttpClientHandler {
            AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.None
        }) {Timeout=TimeSpan.FromSeconds(24),MaxResponseContentBufferSize=524288};
        static string Folder {get {
#if QUICKGLOSS_TEST
            if(TestRoot!=null) return TestRoot;
#endif
            return Path.Combine(Path.GetDirectoryName(Options.Location),"ChatGPT");
        }}
#if QUICKGLOSS_TEST
        internal static string TestRoot;
        internal static HttpClient TestClient;
        internal static Action<string> TestBrowser;
#endif
        static HttpClient AuthClient {get {
#if QUICKGLOSS_TEST
            if(TestClient!=null) return TestClient;
#endif
            return oauth;
        }}
        static readonly DateTime epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        static long Now {get {return (long)(DateTime.UtcNow-epoch).TotalSeconds;}}
        static string Store {get {return Path.Combine(Folder,"sessions.dat");}}
        static string Field(Dictionary<string,object> json,string key) {
            object value;
            return json!=null && json.TryGetValue(key,out value)?value as string??"":"";
        }
        static long Number(Dictionary<string,object> json,string key) {
            object value;long number;
            return json!=null && json.TryGetValue(key,out value) && value!=null &&
                long.TryParse(value.ToString(),out number)?number:0;
        }
        static Dictionary<string,object> Json(string body) {
            try {return new JavaScriptSerializer {MaxJsonLength=4194304,RecursionLimit=40}
                .Deserialize<Dictionary<string,object>>(body);}
            catch {throw new Problem("OpenAI 返回的内容无法识别。请稍后重试。");}
        }
        sealed class Account {
            public string Id="",Client="",Subject="",Name="",Identity="",Access="",Refresh="",Scopes="",Model="";
            public long Expires,After;
            public bool Signed;
            internal bool Granted {get {return Signed && Scopes.Split(' ').Contains(permission) && Access.Length>0;}}
            internal void Erase() {
                Identity=Access=Refresh=Scopes="";
                Signed=false;Expires=After=0;
            }
        }
        sealed class Vault {
            public string Host="urn:uuid:"+Guid.NewGuid().ToString("D");
            public List<Account> Accounts=new List<Account>();
            public bool Welcomed;
        }
        static Vault LoadVault() {
            if(!File.Exists(Store)) return new Vault();
            try {
                byte[] cipher;
                using(var input=new FileStream(Store,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                    if(input.Length<10 || input.Length>4096000) throw new InvalidDataException();
                    using(var reader=new BinaryReader(input)) cipher=reader.ReadBytes((int)input.Length);
                }
                byte[] data=ProtectedData.Unprotect(cipher,null,DataProtectionScope.CurrentUser);
                try {
                    var db=new JavaScriptSerializer().Deserialize<Vault>(Encoding.UTF8.GetString(data));
                    if(db==null || db.Accounts==null || !Regex.IsMatch(db.Host,@"\Aurn:uuid:[0-9a-f-]{36}\z"))
                        throw new InvalidDataException();
                    return db;
                } finally {Array.Clear(data,0,data.Length);}
            } catch {throw new Problem("无法解密本机 ChatGPT 登录记录。请使用保存记录的 Windows 账户。");}
        }
        static void Persist(Vault db) {
            var data=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(db));
            string file=Store,tmp=file+"."+Guid.NewGuid().ToString("N");
            try {
                byte[] cipher=ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser);
                Array.Clear(data,0,data.Length);
                using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    output.Write(cipher,0,cipher.Length);output.Flush(true);
                }
                if(File.Exists(file)) LocalWrite.Retry(()=>File.Replace(tmp,file,null));
                else LocalWrite.Retry(()=>File.Move(tmp,file));
            } catch {throw new Problem("无法加密保存 ChatGPT 账户，请检查本机用户目录权限和可用空间。");}
            finally {Array.Clear(data,0,data.Length);try {if(File.Exists(tmp)) File.Delete(tmp);}catch {}}
        }
        // A refresh rotates the token. Reread the latest record after
        // taking a file lock shared by all local processes and keep it
        // until the replacement is durable, even if the caller cancels.
        static async Task<FileStream> Writer(CancellationToken stop) {
            for(int i=0;;i++) {
                stop.ThrowIfCancellationRequested();
                try {
                    Directory.CreateDirectory(Folder);
                    return new FileStream(Path.Combine(Folder,"session.lock"),FileMode.OpenOrCreate,
                        FileAccess.ReadWrite,FileShare.None);
                } catch(IOException) {
                    if(i>=360) throw new Problem("ChatGPT 账户正由其他窗口更新，请稍后再试。");
                } catch(UnauthorizedAccessException) {throw new Problem("无法写入当前用户的登录目录。");}
                await Task.Delay(100,stop).ConfigureAwait(false);
            }
        }
        static readonly object gate=new object();
        static readonly Dictionary<string,CancellationTokenSource> sessions=new Dictionary<string,CancellationTokenSource>();
        static readonly HashSet<string> paused=new HashSet<string>();
        static void StopSession(string id,bool limit=false) {
            CancellationTokenSource old;
            lock(gate) {
                MarkLimit(id,limit);
                sessions.TryGetValue(id,out old);
                sessions.Remove(id);
            }
            if(!limit) CloudSpeed.Forget(id);
            if(old!=null) {try {old.Cancel();}catch {}}
        }
        internal static bool Paused(string id) {lock(gate) return Valid(id) && (paused.Contains(id) || File.Exists(PauseFile(id)));}
        internal static List<PlanChoice> Accounts() {
            return LoadVault().Accounts.Select((a,i)=>new PlanChoice {Id=a.Id,Model=a.Model,
                Label=(a.Name.Length>0?a.Name:"ChatGPT")+"  ·  "+(i+1),Signed=a.Signed,Granted=a.Granted,Paused=Paused(a.Id)}).ToList();
        }
        internal static bool Linked(string id) {
            if(!Valid(id)) return false;
            try {return LoadVault().Accounts.Any(a=>a.Id==id && a.Granted);}
            catch(Problem) {return false;}
        }
        internal static bool Valid(string id) {return id!=null && Regex.IsMatch(id,@"\A[0-9a-f]{32}\z");}
        internal static async Task RememberModel(string id,string model) {
            if(!Valid(id) || !Options.ValidModel(model)) return;
            try {
                using(await Writer(CancellationToken.None).ConfigureAwait(false)) {
                    var db=LoadVault();
                    var a=db.Accounts.Find(r=>r.Id==id);
                    if(a!=null && a.Granted && a.Model!=model) {a.Model=model;Persist(db);}
                }
            } catch(Problem) { /* The selected model is also stored with the active preferences. */ }
        }
        internal sealed class Ticket : IDisposable {
            internal readonly string Token;
            internal readonly CancellationTokenSource Stop;
            internal Ticket(string token,CancellationToken signout,CancellationToken stop) {
                Token=token;Stop=CancellationTokenSource.CreateLinkedTokenSource(signout,stop);
            }
            public void Dispose() {Stop.Dispose();}
        }
        internal static async Task<Ticket> Open(string id,CancellationToken stop,bool catalog=false) {
            if(!Valid(id)) throw new Problem("请先在设置中登录 ChatGPT。");
            using(await Writer(stop).ConfigureAwait(false)) {
                if(!catalog && Paused(id)) throw new PlanLimit("已暂停使用 ChatGPT 订阅。请在设置中管理用量，额度恢复后手动刷新模型。");
                var db=LoadVault();
                var a=db.Accounts.Find(r=>r.Id==id);
                if(a==null || !a.Signed) throw new Problem("请在设置中重新登录 ChatGPT。");
                if(!a.Granted) throw new Problem("此账户未授权使用 ChatGPT 订阅。请在设置中重新授权。");
                if(a.Expires<=Now+180 && (Now>=a.After || a.Expires<=Now)) {
                    if(a.Refresh.Length==0) {
                        if(a.Expires<=Now+10) throw new Problem("登录已过期，请在设置中重新登录 ChatGPT。");
                    } else {
                        // From the moment OpenAI accepts a refresh, the prior
                        // token may be unusable. Do not abandon an in-flight
                        // exchange merely because the user closed a passage.
                        stop.ThrowIfCancellationRequested();
                        await Refresh(a,db).ConfigureAwait(false);
                    }
                }
                stop.ThrowIfCancellationRequested();
                lock(gate) {
                    CancellationTokenSource state;
                    if(!sessions.TryGetValue(id,out state)) sessions.Add(id,state=new CancellationTokenSource());
                    return new Ticket(a.Access,state.Token,stop);
                }
            }
        }
        static bool TokenText(string value) {
            return !String.IsNullOrEmpty(value) && value.Length<=65536 && Regex.IsMatch(value,@"\A[!-~]+\z");
        }
        static void Apply(Account a,Dictionary<string,object> data,bool renew) {
            if(data==null) throw new Problem("未收到有效的 ChatGPT 授权结果。");
            string token=Field(data,"access_token"),rotated=Field(data,"refresh_token"),scope=Field(data,"scope");
            if(!renew || data.ContainsKey("scope")) a.Scopes=scope;
            if(!renew || data.ContainsKey("id_token")) a.Identity=Field(data,"id_token");
            long lifetime=Number(data,"expires_in");
            if((a.Scopes.Split(' ').Contains(permission) || renew) &&
                (!TokenText(token) || !String.Equals(Field(data,"token_type"),"Bearer",StringComparison.OrdinalIgnoreCase)
                || lifetime<=0 || lifetime>604800 || renew && !TokenText(rotated)))
                throw new Problem("ChatGPT 授权返回的凭据不完整，请重新登录。");
            a.Signed=true;
            a.Access=token;a.Refresh=rotated;a.Expires=Now+Math.Max(0,lifetime);
            long after=Number(data,"earliest_refresh_at");
            a.After=after>Now && after<a.Expires?after:0;
        }
        static async Task Refresh(Account a,Vault db) {
            var form=new Dictionary<string,string> {{"grant_type","refresh_token"},{"client_id",a.Client},
                {"refresh_token",a.Refresh},{"resource",resource}};
            using(var input=new FormUrlEncodedContent(form))
            using(var response=await AuthClient.PostAsync(exchange,input,CancellationToken.None).ConfigureAwait(false)) {
                var body=await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if(!response.IsSuccessStatusCode) {
                    string code=ErrorCode(body);
                    if(new[]{"invalid_grant","invalid_refresh_token","token_expired","refresh_token_expired",
                             "refresh_token_invalidated","refresh_token_reused"}.Contains(code)) {
                        a.Erase();Persist(db);StopSession(a.Id);
                        throw new Problem("ChatGPT 授权已失效，请在设置中重新登录。");
                    }
                    throw Failure(response,body,null);
                }
                var data=Json(body);
                // Do not replace the verified identity on refresh. Retain
                // the original ID token as a hint for reauthorization.
                if(data!=null) data.Remove("id_token");
                Apply(a,data,true);
                Persist(db);
                if(!a.Granted) {StopSession(a.Id);throw new Problem("当前账户未授权使用 ChatGPT 订阅。");}
            }
        }
        internal static async Task<bool> SignOut(string id) {
            if(!Valid(id)) return true;
            StopSession(id);
            using(await Writer(CancellationToken.None).ConfigureAwait(false)) {
                var db=LoadVault();
                var a=db.Accounts.Find(r=>r.Id==id);
                if(a==null) return true;
                bool ended=a.Refresh.Length==0;
                try {
                    if(!ended) {
                        using(var timeout=new CancellationTokenSource(12000)) {
                            var address=await Discover(timeout.Token).ConfigureAwait(false);
                            var fields=new Dictionary<string,string>{{"token",a.Refresh},{"token_type_hint","refresh_token"},{"client_id",a.Client}};
                            using(var form=new FormUrlEncodedContent(fields))
                            using(var reply=await AuthClient.PostAsync(address,form,timeout.Token).ConfigureAwait(false))
                                ended=reply.StatusCode==HttpStatusCode.OK;
                        }
                    }
                } catch(Exception) {ended=false;}
                finally {StopSession(a.Id);a.Erase();Persist(db);}
                return ended;
            }
        }
        internal static void Resume(string id) {lock(gate) {if(!Paused(id)) return; MarkLimit(id,false);retrying.Add(id);}}
        static string ErrorCode(string body) {
            try {
                var data=Json(body);
                object value;
                if(data!=null && data.TryGetValue("response",out value) && value is Dictionary<string,object>)
                    data=(Dictionary<string,object>)value;
                if(data!=null && data.TryGetValue("error",out value)) {
                    if(value is string) return (string)value;
                    if(value is Dictionary<string,object>) data=(Dictionary<string,object>)value;
                }
                return Field(data,"code");
            } catch {return "";}
        }
        static string Safe(string text) {
            return !String.IsNullOrEmpty(text) && Regex.IsMatch(text,@"\A[A-Za-z0-9_.-]{1,96}\z")?text:"";
        }
        internal static Problem Failure(HttpResponseMessage response,string body,string id) {
            int status=response!=null?(int)response.StatusCode:0;
            string code=Safe(ErrorCode(body));
            string message;
            if(code=="subscription_sharing_usage_limit_exceeded") {
                if(Valid(id)) StopSession(id,true);
                message="ChatGPT 订阅用量已达上限。请在设置中管理用量，额度恢复后手动刷新模型。";
            } else if(code=="subscription_sharing_user_not_eligible")
                message="此账户或工作区暂不能使用 ChatGPT 订阅授权。";
            else if(code=="subscription_sharing_unsupported_capability" && body.Contains("\"service_tier\""))
                message=CloudSpeed.Unavailable;
            else if(code=="subscription_sharing_unsupported_capability" || code=="model_not_found")
                message="当前订阅不支持此模型或功能，请刷新模型列表后选择其他模型。";
            else if(code=="invalid_client") message="ChatGPT 客户端注册无效，请检查授权设置。";
            else if(status==401 || code=="subscription_sharing_invalid_user" || code=="invalid_grant" || code=="invalid_token")
                message="ChatGPT 登录或授权已失效，请在设置中重新登录。";
            else if(status==403) message="ChatGPT 拒绝访问，请核对账号、工作区和所在地区的可用性。";
            else if(status==429) message="ChatGPT 请求过于频繁，请稍后再试或在设置中管理用量。";
            else if(status>=500 || code=="subscription_sharing_usage_unavailable")
                message="ChatGPT 服务暂时不可用，请稍后重试。";
            else message="ChatGPT 请求未完成，请检查订阅授权和模型。";
            // Error payloads can contain request text. Keep the diagnostic
            // code and request ID without echoing the provider's body.
            IEnumerable<string> trace;
            string request=response!=null && response.Headers.TryGetValues("x-request-id",out trace)?
                Safe(trace.FirstOrDefault()):"";
            string detail=message+(status>0?"（HTTP "+status+"）":"");
            Problem issue=code=="subscription_sharing_usage_limit_exceeded" ? new PlanLimit(detail) : new Problem(detail);
            issue.Data["status"]=status;issue.Data["code"]=code;issue.Data["request"]=request;
            issue.Data["shape"]=body.Contains("\"detail\"")?"detail":body.Contains("\"error\"")?"error":"other";
            return issue;
        }
        static async Task<string> Discover(CancellationToken stop) {
            using(var response=await AuthClient.GetAsync(issuer+"/.well-known/openid-configuration",stop).ConfigureAwait(false)) {
                if(!response.IsSuccessStatusCode) throw new Problem("无法核实 OpenAI 授权地址。");
                var metadata=Json(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                if(Field(metadata,"issuer")!=issuer || Field(metadata,"jwks_uri")!=keys ||
                    Field(metadata,"authorization_endpoint")!=issuer+"/api/accounts/authorize" ||
                    Field(metadata,"token_endpoint")!=exchange || Field(metadata,"revocation_endpoint")!=revocation)
                    throw new Problem("OpenAI 授权地址与已知配置不一致，已停止登录。");
                return revocation;
            }
        }
    }
}
