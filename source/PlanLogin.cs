using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace QuickGloss {
    // OpenAI's public, locally hosted sign-in flow. The only callback
    // accepted is a one-use path on an ephemeral IPv4 loopback socket.
    internal static partial class PlanAccess {
        const string callback="/auth/callback";
        static string Encode(byte[] bytes) {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_');
        }
        static byte[] Decode(string encoded) {
            if(encoded.Length>65536 || !Regex.IsMatch(encoded,@"\A[A-Za-z0-9_-]+\z")) throw new InvalidDataException();
            string p=encoded.Replace('-','+').Replace('_','/');
            return Convert.FromBase64String(p.PadRight((p.Length+3)/4*4,'='));
        }
        static string RandomValue() {
            var bytes=new byte[32];
            using(var rnd=RandomNumberGenerator.Create()) rnd.GetBytes(bytes);
            return Encode(bytes);
        }
        static bool Matches(string a,string b) {
            if(String.IsNullOrEmpty(a) || String.IsNullOrEmpty(b) || a.Length!=b.Length) return false;
            int diff=0;
            for(int i=0;i<a.Length;i++) diff|=a[i]^b[i];
            return diff==0;
        }
        static string Challenge(string verifier) {
            using(var hash=SHA256.Create()) return Encode(hash.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
        }
        static string Query(Dictionary<string,string> fields) {
            return String.Join("&",fields.Select(p=>Uri.EscapeDataString(p.Key)+"="+Uri.EscapeDataString(p.Value)));
        }
        static Dictionary<string,string> ParseQuery(string value) {
            var args=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(string item in value.Split('&')) {
                int i=item.IndexOf('=');
                if(i<=0 || args.Count>=40) return null;
                string name=WebUtility.UrlDecode(item.Substring(0,i)),v=WebUtility.UrlDecode(item.Substring(i+1));
                if(args.ContainsKey(name) || Regex.IsMatch(v,@"[\x00-\x1f\x7f]")) return null;
                args.Add(name,v);
            }
            return args;
        }
        static async Task<Dictionary<string,string>> Receive(TcpClient socket,string host,string state,CancellationToken stop) {
            using(var timer=CancellationTokenSource.CreateLinkedTokenSource(stop)) {
                timer.CancelAfter(3500);
                using(timer.Token.Register(()=>socket.Close()))
                using(var stream=socket.GetStream()) {
                    var request=new byte[16384];int length=0;
                    string raw="";
                    while(length<request.Length) {
                        int n=await stream.ReadAsync(request,length,request.Length-length,timer.Token).ConfigureAwait(false);
                        if(n==0) return null;
                        length+=n;
                        raw=Encoding.ASCII.GetString(request,0,length);
                        if(raw.Contains("\r\n\r\n")) break;
                    }
                    var head=raw.Split(new[]{"\r\n"},StringSplitOptions.None);
                    var fields=head[0].Split(' ');
                    var hosts=head.Where(line=>line.StartsWith("Host:",StringComparison.OrdinalIgnoreCase)).ToArray();
                    Dictionary<string,string> values=null;
                    if(raw.EndsWith("\r\n\r\n",StringComparison.Ordinal) && fields.Length==3 &&
                        fields[0]=="GET" && fields[1].StartsWith(callback+"?",StringComparison.Ordinal) &&
                        (fields[2]=="HTTP/1.1" || fields[2]=="HTTP/1.0") && hosts.Length==1 &&
                        hosts[0].Substring(5).Trim()==host) {
                        values=ParseQuery(fields[1].Substring(callback.Length+1));
                        string returned;
                        if(values==null || !values.TryGetValue("state",out returned) || !Matches(returned,state)) values=null;
                    }
                    bool ok=values!=null;
                    string page=ok?"QuickGloss 已收到授权结果。请关闭此页，返回应用查看登录状态。":"此登录链接已失效。请返回 QuickGloss。";
                    var answer=Encoding.UTF8.GetBytes(page);
                    var headers=Encoding.ASCII.GetBytes("HTTP/1.1 "+(ok?"200 OK":"400 Bad Request")+
                        "\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: "+answer.Length+
                        "\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff"+
                        "\r\nContent-Security-Policy: default-src 'none'; frame-ancestors 'none'\r\nConnection: close\r\n\r\n");
                    try {
                        await stream.WriteAsync(headers,0,headers.Length,timer.Token).ConfigureAwait(false);
                        await stream.WriteAsync(answer,0,answer.Length,timer.Token).ConfigureAwait(false);
                    } catch(IOException) { }
                    return values;
                }
            }
        }
        static void OpenBrowser(string url) {
#if QUICKGLOSS_TEST
            if(TestBrowser!=null) {TestBrowser(url);return;}
#endif
            try {Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch {throw new Problem("无法打开系统浏览器，请检查默认浏览器设置。");}
        }
        static async Task<Dictionary<string,string>> Listen(TcpListener listener,string host,string state,CancellationToken stop) {
            using(stop.Register(()=>listener.Stop())) {
                while(true) {
                    stop.ThrowIfCancellationRequested();
                    TcpClient socket;
                    try {socket=await listener.AcceptTcpClientAsync().ConfigureAwait(false);}
                    catch {stop.ThrowIfCancellationRequested();throw new Problem("无法接收本机授权结果。");}
                    using(socket) {
                        try {
                            var values=await Receive(socket,host,state,stop).ConfigureAwait(false);
                            if(values!=null) return values;
                        } catch(Exception ex) {
                            stop.ThrowIfCancellationRequested();
                            if(!(ex is IOException || ex is ObjectDisposedException || ex is OperationCanceledException ||
                                ex is SocketException || ex is ArgumentException)) throw;
                        }
                    }
                }
            }
        }
        static async Task<Dictionary<string,object>> Identity(string token,string client,string nonce,CancellationToken stop) {
            try {
                string[] pieces=token.Split('.');
                if(pieces.Length!=3) throw new InvalidDataException();
                var header=Json(Encoding.UTF8.GetString(Decode(pieces[0])));
                string kid=Field(header,"kid");
                if(Field(header,"alg")!="RS256" || kid.Length==0 || header.ContainsKey("crit")) throw new InvalidDataException();
                using(var response=await AuthClient.GetAsync(keys,stop).ConfigureAwait(false)) {
                    if(!response.IsSuccessStatusCode) throw new InvalidDataException();
                    var list=(IEnumerable)Json(await response.Content.ReadAsStringAsync().ConfigureAwait(false))["keys"];
                    var key=list.OfType<Dictionary<string,object>>().Single(item=>
                        Field(item,"kid")==kid && Field(item,"kty")=="RSA" &&
                        (Field(item,"use")=="" || Field(item,"use")=="sig") &&
                        (Field(item,"alg")=="" || Field(item,"alg")=="RS256"));
                    using(var rsa=new RSACng()) {
                        rsa.ImportParameters(new RSAParameters {Modulus=Decode(Field(key,"n")),Exponent=Decode(Field(key,"e"))});
                        if(rsa.KeySize<2048 || !rsa.VerifyData(Encoding.ASCII.GetBytes(pieces[0]+"."+pieces[1]),
                            Decode(pieces[2]),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1)) throw new InvalidDataException();
                    }
                }
                var id=Json(Encoding.UTF8.GetString(Decode(pieces[1])));
                var aud=id["aud"] is string?new[]{Field(id,"aud")}:((IEnumerable)id["aud"]).Cast<string>().ToArray();
                if(Field(id,"iss")!=issuer || !aud.Contains(client) ||
                    ((aud.Length>1 || id.ContainsKey("azp")) && Field(id,"azp")!=client) ||
                    !Matches(Field(id,"nonce"),nonce) || String.IsNullOrWhiteSpace(Field(id,"sub")) ||
                    Number(id,"exp")<=Now || Number(id,"nbf")>Now+60 || Number(id,"iat")>Now+60) throw new InvalidDataException();
                return id;
            } catch(OperationCanceledException) {throw;}
            catch {throw new Problem("无法验证 OpenAI 登录身份。请核对系统时间和网络后重试。");}
        }
        internal sealed class LoginResult {internal string Id;internal bool Welcome;}
        internal static async Task<LoginResult> SignIn(string savedId,bool consent,CancellationToken stop) {
            string host;Account prior;
            using(await Writer(stop).ConfigureAwait(false)) {
                var db=LoadVault();
                if(!File.Exists(Store)) Persist(db);
                host=db.Host;
                prior=String.IsNullOrEmpty(savedId)?null:db.Accounts.SingleOrDefault(a=>a.Id==savedId);
                if(!String.IsNullOrEmpty(savedId) && prior==null) throw new Problem("账户已更改，请重新打开设置。");
            }
            await Discover(stop).ConfigureAwait(false);
            string state=RandomValue(),nonce=RandomValue(),verifier=RandomValue();
            string client=prior==null?initial:prior.Client;
            var listener=new TcpListener(IPAddress.Loopback,0);
            listener.ExclusiveAddressUse=true;
            string uri;
            Dictionary<string,string> values;
            try {
                listener.Start(6);
                string address="127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);
                uri="http://"+address+callback;
                var query=new Dictionary<string,string> {
                    {"client_id",client},{"ext_agent_host_id",host},{"response_type","code"},
                    {"redirect_uri",uri},{"scope",scopes},{"resource",resource},{"state",state},{"nonce",nonce},
                    {"code_challenge_method","S256"},{"code_challenge",Challenge(verifier)}
                };
                if(prior==null) query.Add("agent_name_hint","QuickGloss");
                else {
                    if(prior.Identity.Length>0) query.Add("id_token_hint",prior.Identity);
                    if(consent) query.Add("prompt","consent");
                }
                stop.ThrowIfCancellationRequested();
                OpenBrowser(issuer+"/api/accounts/authorize?"+Query(query));
                values=await Listen(listener,address,state,stop).ConfigureAwait(false);
            } finally {listener.Stop();}
            if(values.ContainsKey("error")) throw new Problem(values["error"]=="access_denied"?
                "未同意本次授权。已保存的其他账户不受影响。":"未完成 ChatGPT 登录，请返回设置重试。");
            string code,issued;
            values.TryGetValue("client_id",out issued);
            if(prior==null) client=issued;
            if(String.IsNullOrEmpty(client) || client==initial || !Regex.IsMatch(client,@"\A[A-Za-z0-9_.-]{1,300}\z") ||
                prior!=null && issued!=null && issued!=client || !values.TryGetValue("code",out code) || !TokenText(code))
                throw new Problem("登录回调与当前账户不一致，未保存。");
            var form=new Dictionary<string,string>{{"client_id",client},{"grant_type","authorization_code"},
                {"redirect_uri",uri},{"code_verifier",verifier},{"code",code},{"resource",resource}};
            Dictionary<string,object> tokens;
            using(var input=new FormUrlEncodedContent(form))
            using(var response=await AuthClient.PostAsync(exchange,input,stop).ConfigureAwait(false)) {
                var body=await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if(!response.IsSuccessStatusCode) throw Failure(response,body,null);
                tokens=Json(body);
            }
            var identity=await Identity(Field(tokens,"id_token"),client,nonce,stop).ConfigureAwait(false);
            string subject=Field(identity,"sub"),name=Field(identity,"email");
            if(String.IsNullOrWhiteSpace(name)) name=Field(identity,"name");
            name=Regex.Replace(name,@"[\p{Cc}\p{Cf}]","").Trim();
            if(name.Length>95) name=name.Substring(0,95);
            using(await Writer(stop).ConfigureAwait(false)) {
                var db=LoadVault();
                var a=db.Accounts.Find(item=>item.Client==client);
                if(host!=db.Host || a!=null && a.Subject!=subject ||
                    prior!=null && (a==null || a.Id!=prior.Id || a.Subject!=prior.Subject || a.Signed!=prior.Signed))
                    throw new Problem("授权返回的账户与所选账户不一致，未更改已保存的登录。");
                if(a==null) {
                    a=new Account {Id=Guid.NewGuid().ToString("N"),Client=client,Subject=subject};
                    db.Accounts.Add(a);
                }
                a.Name=name;
                Apply(a,tokens,false);
                var result=new LoginResult {Id=a.Id,Welcome=a.Granted && !db.Welcomed};
                if(result.Welcome) db.Welcomed=true;
                stop.ThrowIfCancellationRequested();
                Persist(db);StopSession(a.Id);
                return result;
            }
        }
    }
}
