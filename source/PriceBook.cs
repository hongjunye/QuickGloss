using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using HtmlAgilityPack;

namespace QuickGloss {
    internal sealed class TokenPrice {
        // Per million text tokens. The main rates are standard, uncached
        // and, where applicable, peak. Prices never authorize payment.
        public decimal Input,Output,LowInput,LowOutput;
        internal bool Variable {get {return LowInput>0 && LowOutput>0 && (LowInput<Input || LowOutput<Output);}}
        internal bool Valid {
            get {return Input>0 && Output>0 && Input<100000 && Output<100000 &&
                ((LowInput==0 && LowOutput==0) || (LowInput>0 && LowInput<=Input && LowOutput>0 && LowOutput<=Output));}
        }
        internal static string Number(decimal price) {return price.ToString("0.########",CultureInfo.InvariantCulture);}
        internal string Summary {
            get {return "输入 $"+(Variable?Number(LowInput)+"–":"")+Number(Input)+
                " · 输出 $"+(Variable?Number(LowOutput)+"–":"")+Number(Output)+" / 百万 Tokens";}
        }
    }

    internal sealed class PriceSheet {
        public int Version=2;
        public Provider Service;
        public long Updated;
        public Dictionary<string,TokenPrice> Rates=new Dictionary<string,TokenPrice>(StringComparer.Ordinal);
        public Dictionary<string,TokenPrice> FastRates=new Dictionary<string,TokenPrice>(StringComparer.Ordinal);
        internal DateTime Time {get {return new DateTime(Updated,DateTimeKind.Utc);}}
        internal string Label(bool fast) {
            bool builtin=Updated==0 || (fast && Version==1);
            return (builtin?"内置参考价":Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture)+" 更新")+
                (Service!=Provider.OpenAI?" · 未命中缓存":fast?" · 快速短上下文":" · 标准短上下文");
        }
        internal TokenPrice Find(string model,bool fast=false) {
            TokenPrice rate;
            var rates=fast?FastRates:Rates;
            string key=ModelItem.BaseName((model??"").Trim());
            if(Service==Provider.DeepSeek && (key=="deepseek-v4-flash" || key=="deepseek-v4-flash-vision-exp") && !rates.ContainsKey(key)) key="deepseek-flash";
            return rates.TryGetValue(key,out rate)?rate:null;
        }
        internal void Add(string id,decimal input,decimal output,decimal loIn=0,decimal loOut=0,bool fast=false) {
            var r=new TokenPrice{Input=input,Output=output,LowInput=loIn,LowOutput=loOut};
            var rates=fast?FastRates:Rates;
            if(!r.Valid || !ValidKey(id) || rates.ContainsKey(id)) throw new InvalidDataException();
            rates.Add(id,r);
        }
        bool ValidKey(string name) {
            return Options.ValidModel(name) && (Service==Provider.DeepSeek?name.StartsWith("deepseek-",StringComparison.Ordinal):
                name.StartsWith("gpt-",StringComparison.Ordinal) || Regex.IsMatch(name,@"^o[0-9]"));
        }
        internal bool Check(Provider type) {
            return (Version==1 || Version==2) && Service==type && PriceBook.Supported(type) && Updated>0 &&
                Updated<=DateTime.UtcNow.AddMinutes(5).Ticks && Rates!=null && Rates.Count>0 && Rates.Count<400 &&
                FastRates!=null && FastRates.Count<400 && (type!=Provider.OpenAI?FastRates.Count==0:Version==1 || FastRates.Count>0) &&
                Rates.Concat(FastRates).All(t=>ValidKey(t.Key) && t.Value!=null && t.Value.Valid);
        }
        static decimal Usd(string cell) {
            string value=cell.Trim();
            decimal result;
            if(!Regex.IsMatch(value,@"^\$[0-9]{1,5}(?:\.[0-9]{1,8})?$") ||
               !decimal.TryParse(value.Substring(1),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out result))
                throw new InvalidDataException();
            return result;
        }
        static string[] Cells(string s) {return s.Trim().Trim('|').Split('|').Select(t=>t.Trim()).ToArray();}
        void OpenAI(string md,bool fast) {
            // Named sections only. Batch, cached, long-context and Ultrafast
            // columns must never enter the per-request text estimate.
            string[] lines=md.Replace("\r","").Split('\n');
            int start=Array.FindIndex(lines,s=>s.Trim()==(fast?"### Fast pricing data":"### Standard pricing data"));
            if(start<0 || !lines.Take(start).Any(s=>s.Contains("Prices per 1M tokens"))) throw new InvalidDataException();
            int input=-1,output=-1;
            for(int i=start+1;i<lines.Length;i++) {
                string line=lines[i].Trim();
                if(line.StartsWith("#") || line.StartsWith("<a ") || line=="Fast" || line=="Ultrafast") break;
                if(!line.StartsWith("|")) {input=output=-1;continue;}
                var cells=Cells(line);
                if(cells[0]=="Model") {
                    input=Array.FindIndex(cells,s=>s=="Short context input" || s=="Input");
                    output=Array.FindIndex(cells,s=>s=="Short context output" || s=="Output");
                    if(input<1 || output<1) throw new InvalidDataException();
                } else if(cells[0].StartsWith("---")) continue;
                else if(input>0 && output>0) {
                    string id=Regex.Replace(cells[0],@"\s+\(<[0-9]+K context length\)$","");
                    if(!ValidKey(id)) continue;
                    if(cells.Length<=Math.Max(input,output)) throw new InvalidDataException();
                    Add(id,Usd(cells[input]),Usd(cells[output]),fast:fast);
                }
            }
        }
        static string Plain(HtmlNode node) {
            return Regex.Replace(HtmlEntity.DeEntitize(node.InnerText),@"\s+"," ").Trim();
        }
        void DeepSeek(string html) {
            var doc=new HtmlDocument();
            doc.LoadHtml(html);
            foreach(var sup in doc.DocumentNode.Descendants("sup").ToList()) sup.Remove();
            foreach(var tab in doc.DocumentNode.Descendants("table")) {
                string[] ids=null;
                string section="";
                var columns=new Dictionary<string,decimal[]>();
                foreach(var row in tab.Descendants("tr")) {
                    var cells=row.ChildNodes.Where(n=>n.Name=="td" || n.Name=="th").Select(Plain).ToArray();
                    if(cells.Length<2) continue;
                    if(cells[0]=="MODEL") {
                        ids=cells.Skip(1).ToArray();
                        if(ids.Any(k=>!ValidKey(k))) throw new InvalidDataException();
                        continue;
                    }
                    if(ids==null || cells.Length<=ids.Length) continue;
                    string header=String.Join(" ",cells.Take(cells.Length-ids.Length)).ToUpperInvariant();
                    if(header.Contains("1M INPUT TOKENS")) section=header.Contains("CACHE MISS")?"input":"";
                    else if(header.Contains("1M OUTPUT TOKENS")) section="output";
                    else if(header!="PEAK" && header!="OFF-PEAK") {section="";continue;}
                    if(section=="") continue;
                    string prefix=header.Contains("OFF-PEAK")?"low-":header.Contains("PEAK")?"high-":"fixed-";
                    columns.Add(prefix+section,cells.Skip(cells.Length-ids.Length).Select(Usd).ToArray());
                }
                if(ids==null) continue;
                if(columns.Count==0) continue;
                for(int i=0;i<ids.Length;i++) {
                    if(columns.Count==2 && columns.ContainsKey("fixed-input") && columns.ContainsKey("fixed-output"))
                        Add(ids[i],columns["fixed-input"][i],columns["fixed-output"][i]);
                    else if(columns.Count==4)
                        Add(ids[i],columns["high-input"][i],columns["high-output"][i],
                            columns["low-input"][i],columns["low-output"][i]);
                    else throw new InvalidDataException();
                }
                return;
            }
        }
        internal static PriceSheet Parse(Provider type,string text,DateTime timestamp) {
            if(!PriceBook.Supported(type) || String.IsNullOrWhiteSpace(text) || text.Length>1048576)
                throw new InvalidDataException();
            var table=new PriceSheet{Service=type,Updated=timestamp.Ticks};
            if(type==Provider.OpenAI) {table.OpenAI(text,false);table.OpenAI(text,true);}
            else table.DeepSeek(text);
            if(!table.Check(type)) throw new InvalidDataException();
            return table;
        }
        internal static PriceSheet Bundled(Provider service) {
            var s=new PriceSheet{Service=service};
            // Public standard and peak prices checked on 2026-12-26 CST.
            if(service==Provider.DeepSeek) {
                s.Add("deepseek-flash",.3m,1.2m,.15m,.6m);
                s.Add("deepseek-v4-pro",1.32m,3.96m,.66m,1.98m);
            } else if(service==Provider.OpenAI) {
                s.Add("gpt-6.3-astra",8,40);s.Add("gpt-6.2-sol",2,10);
                s.Add("gpt-6.1-terra",1,5);s.Add("gpt-6-luna",.10m,.50m);
                s.Add("gpt-6.2-astra",8,40);s.Add("gpt-6-astra",10,50);
                s.Add("gpt-6.1-sol",2,10);s.Add("gpt-6-sol",2,10);
                s.Add("gpt-5.6-sol",5,30);s.Add("gpt-5.6-terra",2,12);s.Add("gpt-5.6-luna",.2m,1.2m);
                s.Add("gpt-5.5",5,30);s.Add("gpt-5.5-pro",30,180);
                s.Add("gpt-5.4",2.5m,15);s.Add("gpt-5.4-pro",30,180);
                s.Add("gpt-5.4-mini",.75m,4.5m);s.Add("gpt-5.4-nano",.2m,1.25m);
                s.Add("gpt-5.2",1.75m,14);s.Add("gpt-5.2-pro",21,168);s.Add("gpt-5.1",1.25m,10);
                s.Add("gpt-4.1",2,8);s.Add("gpt-4.1-mini",.4m,1.6m);s.Add("gpt-4o",2.5m,10);s.Add("gpt-4o-mini",.15m,.6m);
                // Separate price table, not a multiplier derived from Standard.
                s.Add("gpt-6.3-astra",16,80,fast:true);s.Add("gpt-6.2-sol",4,20,fast:true);
                s.Add("gpt-6.1-terra",2,10,fast:true);s.Add("gpt-6-luna",.20m,1,fast:true);
                s.Add("gpt-6.2-astra",16,80,fast:true);s.Add("gpt-6-astra",20,100,fast:true);
                s.Add("gpt-6.1-sol",4,20,fast:true);s.Add("gpt-6-sol",4,20,fast:true);
                s.Add("gpt-5.6-sol",10,60,fast:true);s.Add("gpt-5.6-terra",4,24,fast:true);s.Add("gpt-5.6-luna",.4m,2.4m,fast:true);
                s.Add("gpt-5.5",12.5m,75,fast:true);s.Add("gpt-5.4",5,30,fast:true);
                s.Add("gpt-5.4-mini",1.5m,9,fast:true);s.Add("gpt-5.2",3.5m,28,fast:true);s.Add("gpt-5.1",2.5m,20,fast:true);
                s.Add("gpt-4.1",3.5m,14,fast:true);s.Add("gpt-4.1-mini",.7m,2.8m,fast:true);
                s.Add("gpt-4o",4.25m,17,fast:true);s.Add("gpt-4o-mini",.25m,1,fast:true);
            }
            return s;
        }
    }

    internal static class PriceBook {
        internal static bool Supported(Provider type) {return type==Provider.OpenAI || type==Provider.DeepSeek;}
        internal static string Url(Provider type) {
            if(type==Provider.OpenAI) return "https://developers.openai.com/api/docs/pricing.md";
            if(type==Provider.DeepSeek) return "https://api-docs.deepseek.com/quick_start/pricing/";
            throw new ArgumentException("Unsupported provider");
        }
        static string PathFor(Provider type) {
            return Path.Combine(Catalog.Data,"Prices",type.ToString()+".json");
        }
        static readonly object gate=new object();
        static readonly Dictionary<Provider,PriceSheet> latest=new Dictionary<Provider,PriceSheet>();
        static readonly Dictionary<Provider,Task<bool>> running=new Dictionary<Provider,Task<bool>>();
        static readonly Dictionary<Provider,DateTime> retry=new Dictionary<Provider,DateTime>();
        static readonly HttpClient http=new HttpClient(new HttpClientHandler {
            AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate,
            UseCookies=false,UseDefaultCredentials=false,AllowAutoRedirect=false
        }) {MaxResponseContentBufferSize=1048576,Timeout=TimeSpan.FromSeconds(15)};
#if QUICKGLOSS_TEST
        internal static Func<Provider,Task<string>> TestFetch;
        internal static void DropMemory() {lock(gate) {latest.Clear();retry.Clear();}}
#endif
        internal static PriceSheet Get(Provider type) {
            if(!Supported(type)) return PriceSheet.Bundled(type);
            lock(gate) {
                PriceSheet table;
                if(latest.TryGetValue(type,out table)) return table;
                try {
                    var file=new FileInfo(PathFor(type));
                    if(file.Exists && file.Length<=262144) {
                        var saved=new JavaScriptSerializer().Deserialize<PriceSheet>(File.ReadAllText(file.FullName,Encoding.UTF8));
                        if(saved!=null && saved.Check(type)) {
                            if(saved.Version==1 && type==Provider.OpenAI) saved.FastRates=PriceSheet.Bundled(type).FastRates;
                            return latest[type]=saved;
                        }
                    }
                } catch { /* Offline estimates can use the clearly labelled built-in list. */ }
                return latest[type]=PriceSheet.Bundled(type);
            }
        }
        internal static bool AutoDue(Options settings,Provider type,DateTime now) {
            return settings.Local.AutoPrices && Supported(type) && settings.For(type).Configured && Due(type,now);
        }
        internal static bool Due(Provider type,DateTime now) {
            if(!Supported(type)) return false;
            lock(gate) {
                DateTime after;
                var old=Get(type);
                return (!retry.TryGetValue(type,out after) || after<=now) &&
                    (old.Updated==0 || old.Time>now.AddMinutes(5) || now-old.Time>=TimeSpan.FromDays(7));
            }
        }
        // Public price lists use a separate client. No provider credentials,
        // user-specific paths, query parameters or document text are sent.
        internal static async Task<string> Download(Provider type) {
            using(var request=new HttpRequestMessage(HttpMethod.Get,Url(type))) {
                request.Headers.UserAgent.ParseAdd("QuickGloss/2.0 (public API pricing check)");
                request.Headers.AcceptLanguage.ParseAdd("en");
                request.Headers.Accept.ParseAdd(type==Provider.OpenAI?"text/markdown":"text/html");
                using(var response=await http.SendAsync(request).ConfigureAwait(false)) {
                    response.EnsureSuccessStatusCode();
                    return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }
        }
        static async Task<bool> Update(Provider type) {
            try {
                string data;
#if QUICKGLOSS_TEST
                if(TestFetch!=null) data=await TestFetch(type).ConfigureAwait(false);else
#endif
                data=await Download(type).ConfigureAwait(false);
                var sheet=PriceSheet.Parse(type,data,DateTime.UtcNow);
                var previous=Get(type);
                // A missing column, an incomplete response or a product-page
                // redesign must not replace a valid catalog with a partial one.
                if(sheet.Rates.Count<2 || sheet.Rates.Count*2<previous.Rates.Count || !sheet.Rates.Keys.Any(k=>previous.Rates.ContainsKey(k)) ||
                   (type==Provider.OpenAI && (sheet.FastRates.Count*2<previous.FastRates.Count ||
                    !sheet.FastRates.Keys.Any(k=>previous.FastRates.ContainsKey(k)))))
                    throw new InvalidDataException();
                string path=PathFor(type);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp=path+"."+Guid.NewGuid().ToString("N");
                try {
                    File.WriteAllText(tmp,new JavaScriptSerializer().Serialize(sheet),new UTF8Encoding(false));
                    LocalWrite.Commit(tmp,path);
                } finally {if(File.Exists(tmp)) File.Delete(tmp);}
                lock(gate) {latest[type]=sheet;retry.Remove(type);}
                return true;
            } catch {
                lock(gate) retry[type]=DateTime.UtcNow.AddHours(12);
                return false;
            } finally {lock(gate) running.Remove(type);}
        }
        internal static Task<bool> Refresh(Provider type,bool manual) {
            if(!Supported(type)) return Task.FromResult(false);
            lock(gate) {
                Task<bool> work;
                if(running.TryGetValue(type,out work)) return work;
                if(!manual && !Due(type,DateTime.UtcNow)) return Task.FromResult(true);
                return running[type]=Task.Run(()=>Update(type));
            }
        }
    }

    internal static class PricePanel {
        internal static TokenPrice Describe(TextBlock note,ApiProfile profile) {
            var sheet=PriceBook.Get(profile.Service);
            bool fast=profile.FastTier!="";
            var rate=sheet.Find(profile.Model,fast);
            note.Text=(rate==null?"暂无对应档位的官方报价":rate.Summary)+"\n"+sheet.Label(fast)+
                (rate!=null && rate.Variable?" · 低峰至高峰":"");
            note.ToolTip=PriceBook.Url(profile.Service)+"\n参考价按美元计算，账单以实际用量和账户价格为准。";
            return rate;
        }
        internal static async Task Refresh(Button button,TextBlock info,Provider provider,Func<bool> active,Action apply) {
            if(!PriceBook.Supported(provider)) return;
            button.IsEnabled=false;button.Content="更新中…";
            bool ok=await PriceBook.Refresh(provider,true);
            button.IsEnabled=true;button.Content="更新价格";
            if(!active()) return;
            apply();
            info.Text=(ok?"更新成功 · ":"更新失败，已保留原价。\n")+info.Text;
        }
    }

    internal sealed partial class QuickGlossApp {
        readonly System.Windows.Threading.DispatcherTimer priceTimer=new System.Windows.Threading.DispatcherTimer();
        void StartPriceUpdates() {
            priceTimer.Tick+=delegate {
                priceTimer.Interval=TimeSpan.FromHours(1);
                CheckPrices();
            };
            priceTimer.Interval=TimeSpan.FromSeconds(25);
            priceTimer.Start();
        }
        async void CheckPrices() {
            if(quitting || !prefs.Local.AutoPrices || selfTest) return;
            foreach(var type in new[]{Provider.OpenAI,Provider.DeepSeek}) {
                if(quitting || !prefs.Local.AutoPrices) break;
                if(!PriceBook.AutoDue(prefs,type,DateTime.UtcNow)) continue;
                await PriceBook.Refresh(type,false);
            }
        }
    }
}
