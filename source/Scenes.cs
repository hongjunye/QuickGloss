using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace QuickGloss {
    internal enum Scene {Selection,Reading,Printing}

    // Routing metadata only. Credentials always come from the central provider
    // profile / account vault at the start of an operation.
    internal sealed class SceneChoice {
        public Tier Tier;
        public Provider Service;
        public string Model="";
        public string PlanId="";
        public string FastTier="";

        internal static SceneChoice From(ApiProfile p,Tier tier) {
            return new SceneChoice {Tier=tier,Service=p.Service,Model=p.Model??"",FastTier=p.FastTier,PlanId=p.Subscription?p.PlanId??"":""};
        }
        internal SceneChoice Copy() {return (SceneChoice)MemberwiseClone();}
        internal SceneChoice At(Tier tier) {var c=Copy();c.Tier=tier;return c;}
        internal bool Same(SceneChoice c) {
            return c!=null && Tier==c.Tier && Service==c.Service && Model==c.Model && PlanId==c.PlanId && FastTier==c.FastTier;
        }
        internal static string Title(Scene scene) {
            return scene==Scene.Reading?"对照阅读":scene==Scene.Printing?"文档翻译":"划词翻译";
        }
        internal static string ServiceName(Provider p) {
            return p==Provider.OpenAI?"OpenAI":p==Provider.ChatGPT?"ChatGPT 订阅":p==Provider.Custom?"自定义 API":"DeepSeek";
        }
        internal string Label {
            get {return Tier==Tier.Cloud?ServiceName(Service)+(String.IsNullOrEmpty(Model)?"":" · "+Model)+(FastTier==""?"":" · 快速")
                      :Tier==Tier.Fast?"极速 · Mozilla":"均衡 · Hy-MT3";}
        }
        internal bool Paid {get {return Tier==Tier.Cloud && Service!=Provider.ChatGPT;}}
        internal void Validate(Options credentials) {
            if(!Enum.IsDefined(typeof(Tier),Tier) || !Enum.IsDefined(typeof(Provider),Service) ||
               !CloudSpeed.Valid(Service,FastTier) || Model==null || PlanId==null || (Model.Length!=0 && (!Options.ValidModel(Model) || credentials.ExposesKey(Model))) ||
               (PlanId.Length!=0 && (Service!=Provider.ChatGPT || !PlanAccess.Valid(PlanId))))
                throw new InvalidDataException("场景配置无效。");
        }
    }

    internal sealed partial class Options {
        // The existing top-level profile remains the selection profile. This
        // also keeps the original beta's settings reader compatible.
        public SceneChoice ReaderDefault,PrintDefault;

        internal SceneChoice Choice(Scene scene) {
            if(scene==Scene.Selection) return SceneChoice.From(this,Local.Tier);
            var c=scene==Scene.Reading?ReaderDefault:PrintDefault;
            var picked=c==null?SceneChoice.From(this,Local.DocumentDefault):c.Copy();
            if(!Local.AllowsDocument(picked.Tier)) picked.Tier=Tier.Balanced;
            return picked;
        }
        internal void FreezeScenes() {
            if(ReaderDefault!=null) ReaderDefault.Validate(this);
            if(PrintDefault!=null) PrintDefault.Validate(this);
            ReaderDefault=Choice(Scene.Reading);
            PrintDefault=Choice(Scene.Printing);
        }
        internal ApiProfile Credentials(SceneChoice choice) {
            var p=For(choice.Service);
            p.Model=choice.Model;p.FastTier=choice.FastTier;
            p.PlanId=p.Subscription?choice.PlanId:"";
            return p;
        }
        internal Options Resolve(Scene scene,SceneChoice choice=null) {
            var target=choice??Choice(scene);
            if(!Enum.IsDefined(typeof(Tier),target.Tier) ||
                (scene!=Scene.Selection && !Local.AllowsDocument(target.Tier)))
                throw new Problem("已禁用极速翻译，请选择均衡或云端。");
            var next=Select(Credentials(target));
            next.Local.Tier=target.Tier;
            return next;
        }
        internal Options WithDefault(Scene scene,SceneChoice choice) {
            choice.Validate(this);
            var copy=Select(Snapshot());
            copy.FreezeScenes();
            var next=copy.Resolve(scene,choice);
            if(next.Cloud) next.Validate(true);
            if(scene==Scene.Selection) return next;
            if(scene==Scene.Reading) copy.ReaderDefault=choice.Copy();
            else copy.PrintDefault=choice.Copy();
            return copy;
        }
        // List saved alternatives for an explicit user action. Never select
        // the first usable provider as a fallback, even if another key exists.
        internal IEnumerable<SceneChoice> AvailableCloud(Scene scene) {
            var seen=new HashSet<string>(StringComparer.Ordinal);
            var choices=new List<SceneChoice>{Choice(scene).At(Tier.Cloud)};
            choices.AddRange(new[]{Scene.Selection,Scene.Reading,Scene.Printing}.Select(s=>Choice(s).At(Tier.Cloud)));
            foreach(Provider service in Enum.GetValues(typeof(Provider)))
                choices.Add(SceneChoice.From(For(service),Tier.Cloud));
            foreach(var c in choices) {
                if(!ValidModel(c.Model) || !seen.Add((int)c.Service+"|"+c.PlanId+"|"+c.Model+"|"+c.FastTier)) continue;
                var p=Credentials(c);
                if(p.Configured && p.HasValidKey()) yield return c;
            }
        }
    }
}
