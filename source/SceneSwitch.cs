using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuickGloss {
    internal sealed class PlanLimit : Problem {
        internal PlanLimit(string message) : base(message) {}
    }
    internal static partial class PlanAccess {
        static readonly HashSet<string> retrying=new HashSet<string>();
        internal static event Action Recovered;
        internal static bool Limited(Options source,Exception error) {
            return source!=null && source.Cloud && source.Subscription &&
                   (error is PlanLimit || (Paused(source.PlanId) && (error is OperationCanceledException ||
                   error is ObjectDisposedException || error is IOException || error is System.Net.Http.HttpRequestException)));
        }
        internal static void Completed(string id) {
            if(!Valid(id)) return;
            Action tell;
            lock(gate) {
                if(!retrying.Remove(id) || paused.Contains(id)) return;
                tell=Recovered;
            }
            if(tell!=null) try {tell();}catch { /* The successful translation takes precedence. */ }
        }
        // An opaque, account-specific marker keeps an exhausted plan paused
        // after restarting. It holds no credential or quota estimate.
        static string PauseFile(string id) {return Path.Combine(Folder,id+".paused");}
        static void MarkLimit(string id,bool hit) {
            if(!Valid(id)) return;
            retrying.Remove(id);
            if(hit) paused.Add(id);else paused.Remove(id);
            try {
                string path=PauseFile(id);
                if(!hit) {if(File.Exists(path)) File.Delete(path);}
                else if(!File.Exists(path)) using(File.Create(path)) {}
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
    }

    internal sealed partial class Panels {
        internal static string Destination(ApiProfile p) {
            string host=p.Service==Provider.Custom?new Uri(p.Root).Host:"";
            return SceneChoice.ServiceName(p.Service)+(host==""?"":" · "+host)+" · "+p.Model+p.SpeedSuffix;
        }
        #if QUICKGLOSS_TEST
        internal static Func<Options,string,bool> TestPaid;
        #endif
        internal static bool ConfirmPaid(Window owner,Options target,string scope) {
            if(!target.Cloud || target.Subscription) return true;
            #if QUICKGLOSS_TEST
            if(TestPaid!=null) return TestPaid(target,scope);
            #endif
            return Confirm(owner,"将使用 "+Destination(target)+" 处理"+scope+"。选文和相关术语会发送至该接口，费用由 API 账户另行承担。\n\n仅用于本次操作，默认设置不变。",
                "确认使用付费 API","确认使用");
        }
        internal static SceneChoice OnLimit(Window owner,Options source,Scene scene,string scope,
                                           Action<Window> capture=null) {
            if(!source.Subscription || !source.Cloud) return null;
            var panel=new Panels(owner,"ChatGPT 订阅用量已达上限",486);
            var p=panel;
            SceneChoice chosen=null;
            p.done.Content="稍后再说";
            p.done.IsCancel=true;
            p.body.Children.Add(p.Text(scope+"已暂停。没有发起付费 API 请求。请选择本次处理方式，默认模型不会改变。",14));
            p.Row(p.Text("本地均衡 · Hy-MT3"+(Catalog.Ready("hy3")?"":"（需安装）")),
                p.ButtonFor("使用均衡",()=>{chosen=SceneChoice.From(source,Tier.Balanced);p.page.Close();}));
            var options=source.AvailableCloud(scene).Where(c=>c.Paid).ToArray();
            foreach(var c in options) {
                var suggested=c;
                var button=p.ButtonFor(scene==Scene.Printing?"预估费用":"确认费用…",()=>{
                    chosen=suggested;p.page.Close();
                });
                p.Row(p.Text(Destination(source.Credentials(suggested))),button);
            }
            p.body.Children.Add(p.Text(options.Length>0?
                "API 按实际用量单独计费。只有下一步明确确认后才会发送原文。":
                "尚未保存可用的 API 密钥。需要时可在设置中选择 API 并保存。"));
            p.Row(p.Text("额度恢复后，在设置中选择 ChatGPT 订阅并点「刷新」。"),
                p.ButtonFor("管理用量 ↗",()=> {
                    try {System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(PlanAccess.Usage){UseShellExecute=true});}
                    catch {p.notice.Text=PlanAccess.Usage;}
                }));
            if(capture!=null) capture(p.page);else p.Show();
            if(chosen==null) return null;
            if(chosen.Paid && scene!=Scene.Printing && !ConfirmPaid(owner,source.Resolve(scene,chosen),scope)) return null;
            if(chosen.Tier==Tier.Balanced && !Ensure(owner,"hy3")) return null;
            return chosen;
        }
        internal static void SceneMenu(ContextMenu menu,Options active,Scene scene,Action<SceneChoice> choose,Action remember) {
            var live=SceneChoice.From(active,active.Local.Tier);
            var candidates=active.AvailableCloud(scene).ToList();
            foreach(var target in candidates) {
                var item=new MenuItem {Header="云端    "+Destination(active.Credentials(target))+(target.Paid?"（另计费）":""),
                    IsChecked=live.Same(target)};
                var pick=target;
                item.Click+=delegate {choose(pick);};
                menu.Items.Add(item);
            }
            if(remember!=null) {
                var saveItem=new MenuItem {Header="设为"+SceneChoice.Title(scene)+"默认模型",ToolTip=live.Label};
                saveItem.Click+=delegate {remember();};
                menu.Items.Add(saveItem);
            }
        }
    }
    internal sealed partial class QuickGlossApp {
        SceneChoice temporaryModel;
        bool choosingModel,cacheOnlyChoice;
        void SubscriptionReady() {
            if(quitting || Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(delegate {
                if(!quitting && tray!=null) tray.ShowBalloonTip(4200,"QuickGloss · ChatGPT",
                    "订阅请求已成功。可以在设置中为其他场景选回 ChatGPT，现有 API 设置未更改。",
                    System.Windows.Forms.ToolTipIcon.Info);
            }));
        }
        void ConfigureScene(Scene target) {
            if(quitting) return;
            var owner=target==Scene.Reading?reader.Window:documents.Window;
            Cancel();
            // Launch directly from the active reader or queue. A main editor
            // that happens to be open is neither created nor reactivated.
            var initial=prefs.Select(prefs.Snapshot());
            initial.FreezeScenes();
            if(settings!=null) settings.IncludeBasicDraft(initial);
            Panels.EditDefaults(owner,initial,api,target,(page,o)=>SavePreferences(o,page,true));
        }
        bool Pin(Window owner,Scene scene,SceneChoice target) {
            if(settings!=null && settings.PinConflict(scene,target)) {
                Panels.Tell(owner,"此场景还有未保存的设置。请先保存或撤销这些改动。","设置默认模型");
                return false;
            }
            if(target.Paid && !Panels.Confirm(owner,"将 "+target.Label+" 设为"+SceneChoice.Title(scene)+"的默认模型？以后此场景的云端翻译将单独计费。",
                "设置默认 API","设为默认")) return false;
            try {
                var next=prefs.WithDefault(scene,target);
                next.Save(Options.Location);
                prefs=next;
                if(settings!=null) settings.SyncPin(next,scene);
                if(reader!=null) reader.UpdateDefaults(prefs,scene==Scene.Reading);
                if(documents!=null && !documents.Running) documents.SetTiers();
                return true;
            } catch(Problem ex) {Panels.Tell(owner,ex.Message);}
            catch {Panels.Tell(owner,"无法保存默认模型，原配置未更改。");}
            return false;
        }
        sealed class SelectionRequest {
            internal Options Profile;
            internal string Key,Cached;
        }
        SelectionRequest LookupSelection(string text,TranslationMode mode,SceneChoice choice,bool wordAction) {
            var o=prefs.Resolve(Scene.Selection,choice);
            o.KeepFastWorker=choice!=null && choice.Tier==Tier.Balanced;
            o.Document=documentId;
            o.Explain=wordAction && !String.IsNullOrWhiteSpace(context);
            o.Context=o.Explain?context:"";
            // Only bypass a definition when translating a word from its card.
            // An ordinary sentence has the same identity on the default and manual paths.
            o.ForceEngine=!o.Explain && (wordAction || (choice!=null && view.HasWord));
            string key=o.CacheId+"|"+o.ForceEngine+"\n"+o.Document+"\n"+
                o.Explain+"|"+o.Context.Length+"\n"+o.Context+text;
            return new SelectionRequest {Profile=o,Key=key,Cached=recent.Get(key,mode,o.Local.Tier)};
        }
        void PickModel(SceneChoice pick,bool confirmed=false) {
            RefreshSelection(currentMode,pick,confirmed);
        }
        void RefreshSelection(TranslationMode mode,SceneChoice pick=null,bool confirmed=false,bool explainWord=false) {
            if(String.IsNullOrEmpty(source) || quitting) return;
            int stamp=revision;
            var target=pick??temporaryModel;
            var request=LookupSelection(source,mode,target,explain || explainWord);
            var o=request.Profile;
            // Displaying a cached cloud answer grants no consent to send a later
            // uncached style or context. Check before replacing the active result.
            bool askPaid=target!=null && target.Paid && (pick==null?cacheOnlyChoice:!confirmed);
            bool askContext=o.Cloud && o.Explain && (pick!=null || explainWord || cacheOnlyChoice);
            if(request.Cached==null && (askPaid || askContext)) {
                choosingModel=true;
                try {
                    if((askPaid && !Panels.ConfirmPaid(view.Window,o,"本次划词")) || stamp!=revision ||
                       (askContext && !Panels.Confirm(view.Window,"将以下上下文发送至 "+o.Name+"？\n\n"+context,
                            "结合原句释义","确认发送"))) {
                        if(stamp==revision && mode!=currentMode) view.SetMode(Language.Style(currentMode,source));
                        return;
                    }
                } finally {choosingModel=false;}
            }
            if(stamp!=revision || String.IsNullOrEmpty(source)) return;
            // Invalidate queued progress even when the replacement is synchronous.
            if(pending!=null) {revision++;pending.Cancel();pending=null;}
            if(pick!=null) {temporaryModel=pick.Copy();temporaryTier=pick.Tier;}
            cacheOnlyChoice=request.Cached!=null && (askPaid || askContext);
            if(explainWord) explain=true;
            Begin(null,source,mode,request);
        }
    }
}
