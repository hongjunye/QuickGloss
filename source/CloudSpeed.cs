using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace QuickGloss {
    // Empty means standard. Never use a model name, label or the user's API
    // account to infer a ChatGPT entitlement. An explicit catalog entry is
    // needed to turn Fast on. Do not request Ultrafast or project defaults.
    internal static class CloudSpeed {
        internal static bool Eligible(Provider type) {return type==Provider.OpenAI || type==Provider.ChatGPT;}
        internal static bool Valid(Provider type,string tier) {
            return tier=="" || (Eligible(type) && (tier=="fast" || tier=="priority"));
        }
        internal static string Advertised(Dictionary<string,object> model) {
            string result="";
            foreach(string key in new[]{"service_tiers","additional_speed_tiers"}) {
                object values;
                if(!model.TryGetValue(key,out values) || values is string || !(values is IEnumerable)) continue;
                foreach(object entry in (IEnumerable)values) {
                    var obj=entry as Dictionary<string,object>;
                    object value=entry;
                    if(obj!=null && !obj.TryGetValue("id",out value)) continue;
                    if((value as string)=="fast") return "fast";
                    if((value as string)=="priority") result="priority";
                }
                if(result!="") return result;
            }
            return "";
        }
        // Per-account, memory-only metadata. Replacing a catalog also removes
        // stale models. A previously confirmed setting survives an offline
        // restart, but an explicit withdrawal must stop the next Fast request.
        static readonly object gate=new object();
        static readonly Dictionary<string,Dictionary<string,string>> plans=new Dictionary<string,Dictionary<string,string>>();
        internal static void Catalog(string id,List<ModelItem> models) {
            if(!PlanAccess.Valid(id)) return;
            lock(gate) plans[id]=models.ToDictionary(m=>m.Name,m=>m.FastTier,StringComparer.Ordinal);
        }
        internal static void Forget(string id) {lock(gate) plans.Remove(id);}
        internal static string Available(Provider type,string id,string model) {
            if(!Options.ValidModel(model)) return "";
            if(type==Provider.OpenAI) return PriceBook.Get(type).Find(model,true)==null?"":"fast";
            if(type!=Provider.ChatGPT || String.IsNullOrEmpty(id)) return "";
            lock(gate) {
                Dictionary<string,string> items;string tier;
                if(!plans.TryGetValue(id,out items)) return null;
                return items.TryGetValue(model,out tier)?tier:"";
            }
        }
        internal static void Apply(ApiProfile p,Dictionary<string,object> data) {
            if(!Eligible(p.Service)) return;
            if(p.FastTier=="") {
                // The subscription flow uses the account's normal request
                // shape. For API keys override a possible project-wide Fast.
                if(!p.Subscription) data["service_tier"]="default";
                return;
            }
            var allowed=Available(p.Service,p.PlanId,p.Model);
            if(!Valid(p.Service,p.FastTier) || allowed=="") throw new Problem(Unavailable);
            data["service_tier"]=allowed??p.FastTier;
        }
        internal const string Unavailable="当前账户或模型不支持快速模式。请关闭模型旁的闪电，或刷新后重新选择。";
    }

    // Each home/scene editor owns its own set of draft choices, scoped by
    // provider, account and model. A new choice always starts on standard.
    internal sealed class SpeedPicker {
        readonly Window owner;
        readonly ToggleButton button;
        readonly string scope;
        readonly Dictionary<string,string> choices=new Dictionary<string,string>(StringComparer.Ordinal);
        string key="",available="";
        Provider type;
        static string Key(Provider p,string id,string model) {return p+"|"+id+"|"+model;}
        internal SpeedPicker(Window page,ToggleButton toggle,string scene) {
            owner=page;button=toggle;scope=scene;
            // A confirmation dialog restores focus to the bolt even after a mouse
            // click. Keep Tab/Space accessible without leaving a mouse focus ring.
            button.GotKeyboardFocus+=delegate {
                if(InputManager.Current.MostRecentInputDevice is KeyboardDevice)
                    button.BorderBrush=button.Foreground;
            };
            button.PreviewKeyDown+=delegate {button.BorderBrush=button.Foreground;};
            button.PreviewMouseDown+=delegate {button.ClearValue(ToggleButton.BorderBrushProperty);};
            button.LostKeyboardFocus+=delegate {button.ClearValue(ToggleButton.BorderBrushProperty);};
            button.Click+=delegate {
                if(!button.IsEnabled || key=="") {Paint();return;}
                string active=key;
                if(button.IsChecked==true) {
                    button.IsChecked=false;
                    if(!String.IsNullOrEmpty(available) && Panels.Confirm(owner,
                       "为"+scope+"启用快速模式？"+(type==Provider.ChatGPT?
                       "这会更快消耗 ChatGPT 订阅额度或已授权点数。":"快速请求的单价高于标准模式，费用由 OpenAI 账户单独承担。"),
                       "启用快速模式","确认启用") && active==key && !String.IsNullOrEmpty(available)) choices[active]=available;
                } else choices[active]="";
                Paint();
            };
        }
        internal void Seed(Provider p,string id,string model,string tier) {
            if(CloudSpeed.Eligible(p) && Options.ValidModel(model) && CloudSpeed.Valid(p,tier))
                choices[Key(p,id,model)]=tier;
        }
        internal string Selected(Provider p,string id,string model) {
            string tier;
            return choices.TryGetValue(Key(p,id,model),out tier)?tier:"";
        }
        internal void Update(Provider p,string id,string model,bool visible) {
            type=p;
            key=visible && CloudSpeed.Eligible(p)?Key(p,id,model):"";
            available=key==""?"":CloudSpeed.Available(type,id,model);
            Paint();
        }
        void Paint() {
            string active;
            bool on=key!="" && choices.TryGetValue(key,out active) && !String.IsNullOrEmpty(active);
            button.Visibility=key==""?Visibility.Collapsed:Visibility.Visible;
            button.IsChecked=on;
            button.IsEnabled=on || !String.IsNullOrEmpty(available);
            string state=on?(available==""?"快速模式已不可用，点击关闭":"已选快速模式，点击切回标准模式"):
                available==null?"刷新模型列表以检查订阅是否支持快速模式":
                !button.IsEnabled?"当前模型未提供快速模式":"标准模式，点击启用快速模式";
            button.ToolTip=state;
            AutomationProperties.SetName(button,scope+" · "+state);
        }
    }
}
