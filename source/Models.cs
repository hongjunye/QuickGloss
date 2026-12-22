using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace QuickGloss {
    // The server lists models across modalities. Only text candidates for this
    // translator are shown, with dated snapshots hidden when an alias exists.
    internal sealed class ModelItem {
        public string Name { get; private set; }
        public string Label { get; private set; }
        public override string ToString() { return Name; }
        public int Order { get; private set; }
        static readonly string[] fast={ "gpt-6-luna", "gpt-5.4-nano", "gpt-4.1-nano", "gpt-5.4-mini", "gpt-6.1-terra", "gpt-4.1-mini", "gpt-4o-mini", "gpt-5-nano", "gpt-5-mini" };
        internal ModelItem(string name) {
            Name=name;
            string alias=BaseName(name);
            int rank=Array.IndexOf(fast,alias);
            if(alias=="deepseek-flash" || alias=="deepseek-v4-flash") { Order=0; Label="Fast"; }
            else if (alias=="deepseek-v4-pro") { Order=5; Label="Pro"; }
            else if(rank>=0) { Order=rank; Label=rank<=2?"Fast":"Light"; }
            else if(alias.EndsWith("-luna") || alias.EndsWith("-nano")) { Order=2; Label="Fast"; }
            else if(alias.EndsWith("-mini") || alias.EndsWith("-terra")) { Order=9; Label="Light"; }
            else { Order=20; Label=Effort(alias)=="low"?"Reasoning":"General"; }
        }
        internal static string BaseName(string id) { return Regex.Replace(id,@"-\d{4}-\d{2}-\d{2}$",""); }
        internal static string Effort(string id) {
            string name=BaseName(id);
            if (name.EndsWith("-astra") || Regex.IsMatch(name,@"^gpt-6\.\d+-sol$")) return "low";
            if (Regex.IsMatch(name,@"^gpt-(5\.[1-9]|6)([.-]|$)") && !name.Contains("-pro") && !name.Contains("codex")) return "none";
            if (name=="gpt-5" || name=="gpt-5-mini" || name=="gpt-5-nano") return "minimal";
            if (Regex.IsMatch(name,@"^o(3|4-mini|3-mini)$")) return "low";
            return null;
        }
        internal static List<ModelItem> Defaults(Provider service) {
            if(service!=Provider.DeepSeek) return null;
            return new List<ModelItem> {new ModelItem("deepseek-flash"),new ModelItem("deepseek-v4-pro")};
        }
        internal static List<ModelItem> Filter(string json,Provider service=Provider.OpenAI) {
            var data=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(json);
            object arr;
            if (data==null || !data.TryGetValue("data",out arr) || !(arr is System.Collections.IEnumerable)) throw new Problem("模型列表异常，请手动输入模型 ID。");
            var ids=new HashSet<string>(StringComparer.Ordinal);
            foreach (object obj in (System.Collections.IEnumerable)arr) {
                var entry=obj as Dictionary<string,object>;
                object value;
                if (entry==null || !entry.TryGetValue("id",out value) || !(value is string)) continue;
                var name=(string)value;
                if (!Options.ValidModel(name)) continue;
                if (service==Provider.OpenAI && !Regex.IsMatch(BaseName(name),@"^(?:gpt-(?:4o|4\.1|[56](?:\.\d+)?)(?:-mini|-nano|-luna|-terra|-sol|-astra)?|o3(?:-mini)?|o4-mini)$")) continue;
                if (service==Provider.DeepSeek && !name.StartsWith("deepseek-",StringComparison.OrdinalIgnoreCase)) continue;
                if (service!=Provider.OpenAI && Regex.IsMatch(name,@"(?i)(?:^|[-_./])(?:embeddings?|rerank(?:er)?|tts|audio|speech|whisper|moderation|image|video|ocr)(?:[-_./]|$)")) continue;
                ids.Add(name);
            }
            var result=new List<ModelItem>();
            foreach(string id in ids) {
                string alias=BaseName(id);
                if (service==Provider.DeepSeek && ids.Contains("deepseek-flash") &&
                    (id=="deepseek-v4-flash" || id=="deepseek-v4-flash-vision-exp")) continue;
                if(alias==id || !ids.Contains(alias)) result.Add(new ModelItem(id));
            }
            result.Sort(delegate(ModelItem a, ModelItem b) {
                return a.Order==b.Order ? String.CompareOrdinal(b.Name,a.Name) : a.Order.CompareTo(b.Order);
            });
            return result;
        }
    }
    internal sealed partial class TranslationClient {
        internal async Task<List<ModelItem>> ListModels(ApiProfile profile, CancellationToken stop) {
            profile.Validate(false);
            using (var request=new HttpRequestMessage(HttpMethod.Get,profile.ModelsUrl)) {
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",profile.Key);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                using(var response=await http.SendAsync(request,HttpCompletionOption.ResponseContentRead,stop).ConfigureAwait(false)) {
                    if ((int)response.StatusCode==403) throw new Problem("当前密钥无法获取列表，请手动输入模型 ID。");
                    if (!response.IsSuccessStatusCode) throw new Problem(Error((int)response.StatusCode,""));
                    string json=await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return ModelItem.Filter(json,profile.Service);
                }
            }
        }
    }
}
