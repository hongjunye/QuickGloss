using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace QuickGloss {
    internal sealed partial class Preferences {
        readonly SceneChoice[] drafts=new SceneChoice[3];
        bool onlySelection;
        Options original;
        RadioButton[] services;
        bool EditingCloud {get {return local!=null && local.Tier==Tier.Cloud;}}
        void InitScenes(Options o,bool selectionOnly) {
            onlySelection=selectionOnly;
            ResetScenes(o);
            foreach(var tier in Catalog.Tiers) {
                var tab=Field<RadioButton>("Tier"+(int)tier);
                tab.ToolTip=(tier==Tier.Cloud?"使用 ChatGPT 订阅或单独计费的 API":Catalog.Title(Catalog.Engine(tier)))+
                    "\n仅更改划词翻译。其他场景请在「基础设置」中调整。";
                tab.Checked+=delegate {if(!movingTier) ChangeTier(tier);};
            }
            services=new[]{Field<RadioButton>("SelectOpenAI"),Field<RadioButton>("SelectDeepSeek"),
                Field<RadioButton>("SelectCustom"),Field<RadioButton>("SelectPlan")};
            foreach(var tab in services) {
                tab.Checked+=delegate(object sender,RoutedEventArgs args) {
                    if(!changing && EditingCloud) Switch((Provider)Array.IndexOf(services,(RadioButton)sender));
                };
            }
            speed=new SpeedPicker(Window,Field<ToggleButton>("CloudSpeed"),SceneChoice.Title(Scene.Selection));
            SeedSpeed(o);
            model.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler((s,e)=>{
                if(!changing && EditingCloud) ShowSpeed();
            }));
            model.SelectionChanged+=delegate {if(!changing && EditingCloud) ShowSpeed();};
        }
        void ResetScenes(Options o) {
            original=o;
            for(int i=0;i<3;i++) drafts[i]=o.Choice((Scene)i);
        }
        ApiProfile EditorProfile(Provider kind) {
            return drafts[0].Service==kind?current.Credentials(drafts[0]):current.For(kind);
        }
        SpeedPicker speed;
        void SeedSpeed(Options o) {
            foreach(var type in new[]{Provider.ChatGPT,Provider.OpenAI}) {
                var p=o.For(type);
                speed.Seed(type,p.PlanId,p.Model,p.FastTier);
            }
        }
        string EditorModel {
            get {var item=model.SelectedItem as ModelItem;
                 return PlanTab && item!=null?item.Name:model.Text.Trim();}
        }
        string EditorPlan {get {return PlanTab && Account!=null?Account.Id:"";}}
        void ShowSpeed() {
            speed.Update(service,EditorPlan,EditorModel,EditingCloud && (!PlanTab || Account!=null && Account.Granted));
        }
        void ChangeTier(Tier tier) {
            if(local==null || movingTier) return;
            movingTier=true;
            try {
                if(tier!=Tier.Cloud && !Panels.Ensure(Window,Catalog.Engine(tier))) return;
                if(EditingCloud && signing==null) {
                    try {CaptureSelection();} catch(Problem) { /* Incomplete cloud setup never blocks offline mode. */ }
                }
                local.Tier=drafts[0].Tier=tier;
                notice.Visibility=Visibility.Collapsed;
                if(EditingCloud) Switch(drafts[0].Service);
            } finally {movingTier=false;RefreshSceneTier();}
        }
        void RefreshSceneTier() {
            movingTier=true;
            try {
                Field<RadioButton>("Tier"+(int)local.Tier).IsChecked=true;
                drafts[0].Tier=local.Tier;
                for(int i=1;i<3;i++) if(!local.AllowsDocument(drafts[i].Tier)) drafts[i].Tier=Tier.Balanced;
                UpdateTier();
            } finally {movingTier=false;}
        }
        // The home tabs own selection translation. Only the reading and
        // document defaults are editable in the basic settings dialog.
        internal void ShowAdvanced(Action<Window> render=null,Scene focus=Scene.Selection) {
            if(signing!=null) {Note("请先完成或取消登录。");return;}
            try {CaptureSelection();} catch(Problem) { /* Keep the unfinished fields in the main window. */ }
            var staged=local.Copy();
            var edits=onlySelection?null:new Panels.SceneForm(current,drafts,catalog,focus);
            if(!Panels.Advanced(Window,staged,render,edits)) return;
            if(edits!=null) {
                drafts[1]=edits.Values[1].Copy();
                drafts[2]=edits.Values[2].Copy();
            }
            local=staged;
            RefreshSceneTier();
        }
        // Synchronize only the fields shared with the inline basic editor.
        // An unsaved password, service, local tier, or word-card change in
        // the home window must never leak into a scene-only commit.
        internal void IncludeBasicDraft(Options o) {
            o.Local.CopyBasicFrom(local);
            o.ReaderDefault=drafts[1].Copy();o.PrintDefault=drafts[2].Copy();
        }
        internal void SyncBasic(Options o) {
            local.CopyBasicFrom(o.Local);
            current.Local.CopyBasicFrom(o.Local);
            original=o;
            drafts[1]=o.Choice(Scene.Reading);drafts[2]=o.Choice(Scene.Printing);
            current.ReaderDefault=drafts[1].Copy();current.PrintDefault=drafts[2].Copy();
        }
        internal bool PinConflict(Scene scene,SceneChoice choice) {
            if(scene==Scene.Selection) return UnsavedSettings();
            return !local.AllowsDocument(choice.Tier) || !drafts[(int)scene].Same(original.Choice(scene));
        }
        internal void SyncPin(Options o,Scene scene) {
            if(scene==Scene.Selection) {
                local=o.Local.Copy();ResetScenes(o);SeedSpeed(o);
                RefreshSceneTier();Load(o);return;
            }
            original=o;
            var pinned=drafts[(int)scene]=o.Choice(scene);
            if(scene==Scene.Reading) current.ReaderDefault=pinned.Copy();
            else current.PrintDefault=pinned.Copy();
        }
        void CaptureSelection() {
            if(!EditingCloud) return;
            var prev=drafts[0];
            // A temporarily unavailable account must not silently change
            // provider or prevent saving unrelated settings.
            if(PlanTab && service==prev.Service && model.SelectedItem==null &&
                !String.IsNullOrEmpty(prev.PlanId) && prev.Same(original.Choice(Scene.Selection)) &&
                (Account==null || Account.Id==prev.PlanId) && signing==null) {
                // A paused plan cannot fetch a new catalog until a manual
                // refresh, but the user must still be able to turn Fast off.
                if(Account!=null && Account.Id==prev.PlanId && EditorModel==prev.Model)
                    prev.FastTier=speed.Selected(prev.Service,prev.PlanId,prev.Model);
                return;
            }
            if(!PlanTab && service==prev.Service && prev.Same(original.Choice(Scene.Selection)) &&
                !current.For(service).Configured && key.SecurePassword.Length==0 &&
                model.Text.Trim()==prev.Model && address.Text==(current.For(service).BaseUrl??"")) return;
            var p=SelectedProfile(true);
            current=current.Select(p);
            drafts[0]=SceneChoice.From(p,Tier.Cloud);
        }
        Options BuildScenes() {
            CaptureSelection();
            var next=current.Resolve(Scene.Selection,drafts[0]);
            next.Local=local.Copy();
            next.ReaderDefault=drafts[1].Copy();
            next.PrintDefault=drafts[2].Copy();
            try {next.FreezeScenes();} catch(System.IO.InvalidDataException) {throw new Problem("请检查云端模型名称，模型栏不能包含密钥。");}
            return next;
        }
        void RememberPlans(Options next) {
            foreach(Scene value in Enum.GetValues(typeof(Scene))) {
                var c=next.Choice(value);
                if(c.Service==Provider.ChatGPT && c.Tier==Tier.Cloud && !c.Same(original.Choice(value)))
                    StoreModel(next.Credentials(c));
            }
        }
    }

    internal sealed partial class Panels {
        internal static void EditDefaults(Window owner,Options initial,TranslationClient client,Scene target,
                                          Func<Window,Options,bool> save,Action<Window> render=null) {
            var local=initial.Local.Copy();
            var draft=new SceneForm(initial, new[]{initial.Choice(Scene.Selection),initial.Choice(Scene.Reading),
                initial.Choice(Scene.Printing)},client,target);
            Advanced(owner,local,render,draft,window=>{
                var next=initial.Select(initial.Snapshot());
                next.Local=local.Copy();
                next.ReaderDefault=draft.Values[1].Copy();
                next.PrintDefault=draft.Values[2].Copy();
                try {next.FreezeScenes();}
                catch(System.IO.InvalidDataException) {throw new Problem("请检查模型名称。");}
                if(!save(window,next)) return false;
                draft.MarkSaved();
                return true;
            });
        }
        // Credentials are shared and editable on the home Cloud tab only.
        // Scene settings select references to the existing profiles.
        internal sealed class SceneForm {
            readonly Options saved;
            readonly TranslationClient api;

            readonly Scene focus;
            readonly SceneChoice[] original;
            internal readonly SceneChoice[] Values;
            readonly List<RowFields> rows=new List<RowFields>();
            readonly List<CloudSource> sources=new List<CloudSource>();
            Panels ui;
            PreferencesData local;
            sealed class CloudSource {
                internal ApiProfile Profile;
                internal string Title;
                public override string ToString() {return Title;}
            }
            internal SceneForm(Options options,SceneChoice[] initial,TranslationClient client,Scene selected) {
                saved=options;
                api=client;

                focus=selected;
                original=initial;
                Values=initial.Select(x=>x.Copy()).ToArray();
                try {
                    var accounts=PlanAccess.Accounts().Where(a=>a.Granted).ToList();
                    foreach(var account in accounts) {
                        var plan=options.For(Provider.ChatGPT);
                        if(plan.PlanId!=account.Id) {
                            plan.PlanId=account.Id;plan.FastTier="";
                            plan.Model=account.Model??"";
                        }
                        sources.Add(new CloudSource {Profile=plan,Title="ChatGPT 订阅"+(accounts.Count>1?" · "+account.Label:"")});
                    }
                } catch(Problem) { /* A locked vault does not disable local or API options. */ }
                foreach(var type in new[]{Provider.OpenAI,Provider.DeepSeek,Provider.Custom}) {
                    var p=saved.For(type);
                    if(p.Configured && p.HasValidKey()) sources.Add(new CloudSource {Profile=p,Title=SceneChoice.ServiceName(type)});
                }
            }
            internal void Attach(Panels p,PreferencesData prefs) {
                ui=p;
                local=prefs;
                var h=p.Text("场景使用",14);
                h.Foreground=orange;h.FontWeight=FontWeights.SemiBold;
                p.body.Children.Add(h);
                foreach(var scene in new[]{Scene.Reading,Scene.Printing}) rows.Add(new RowFields(this,scene));
                p.body.Children.Add(p.Text("划词翻译使用主界面档位。订阅登录和 API 密钥在主界面「云端」管理。"));
                p.body.Children.Add(new Border {BorderBrush=Brushes.Bisque,BorderThickness=new Thickness(0,1,0,0),Margin=new Thickness(0,8,4,7)});
                p.page.Closed+=delegate {foreach(var row in rows) row.Cancel();};
                p.page.Loaded+=delegate {if(focus!=Scene.Selection) rows[focus==Scene.Printing?1:0].Focus();};
                RefreshFast();
            }
            internal void RefreshFast() {foreach(var row in rows) row.RefreshFast();}
            internal void MarkSaved() {
                for(int i=1;i<3;i++) original[i]=Values[i].Copy();
            }
            internal bool Finish() {
                foreach(var row in rows) if(!row.Validate()) return false;
                return true;
            }
            sealed class RowFields {
                readonly SceneForm form;
                readonly Scene scene;
                readonly SceneChoice value;
                readonly Panels p;
                readonly RadioButton[] tabs=new RadioButton[3];
                readonly StackPanel details=new StackPanel {Margin=new Thickness(83,1,4,4)};
                readonly ComboBox source=new ComboBox {Width=137,HorizontalContentAlignment=HorizontalAlignment.Stretch};
                readonly ComboBox model=new ComboBox();
                readonly Button refresh;
                readonly SpeedPicker speed;
                readonly TextBlock message;
                readonly Dictionary<string,string> remembered=new Dictionary<string,string>();
                CancellationTokenSource loading;
                bool filling;
                CloudSource Current {get {return source.SelectedItem as CloudSource;}}
                static string Key(Provider type,string account) {return type+"|"+account;}
                internal RowFields(SceneForm owner,Scene kind) {
                    form=owner;scene=kind;p=form.ui;value=form.Values[(int)scene];
                    foreach(var other in form.original) {
                        if(other.Tier==Tier.Cloud) remembered[Key(other.Service,other.PlanId)]=other.Model;
                    }
                    remembered[Key(value.Service,value.PlanId)]=value.Model;
                    var title=SceneChoice.Title(scene);
                    var line=new DockPanel {Margin=new Thickness(0,3,4,4)};
                    var label=p.Text(title,14);label.Width=79;line.Children.Add(label);
                    var group=new UniformGrid {Rows=1,Height=30};
                    var band=new Border {CornerRadius=new CornerRadius(13),Background=light,Padding=new Thickness(3),Child=group};
                    line.Children.Add(band);p.body.Children.Add(line);
                    for(int i=0;i<tabs.Length;i++) {
                        var tier=Catalog.Tiers[i];
                        var tab=tabs[i]=new RadioButton {Content=Catalog.TierName(tier),GroupName="SceneTier"+(int)scene,
                            Style=(Style)p.page.FindResource("ServiceTab"),IsChecked=value.Tier==tier,
                            ToolTip=tier==Tier.Cloud?"选择已保存的订阅或 API":tier==Tier.Fast?
                                PreferencesData.FastWarning:Catalog.Title(Catalog.Engine(tier))};
                        System.Windows.Automation.AutomationProperties.SetName(tab,title+" · "+Catalog.TierName(tier));
                        p.page.RegisterName("Tier"+(int)scene+tier,tab);
                        tab.Checked+=delegate {if(!filling) Pick(tier);};
                        group.Children.Add(tab);
                    }
                    p.body.Children.Add(details);
                    var cloud=new DockPanel();
                    details.Children.Add(cloud);
                    refresh=p.ButtonFor("刷新",()=>Load(true));
                    refresh.ToolTip="读取当前账号可用的模型";
                    refresh.Padding=new Thickness(8,5,8,5);
                    DockPanel.SetDock(refresh,Dock.Right);cloud.Children.Add(refresh);
                    var bolt=new ToggleButton {Style=(Style)p.page.FindResource("SpeedBolt"),Margin=new Thickness(2,0,0,0)};
                    DockPanel.SetDock(bolt,Dock.Right);cloud.Children.Add(bolt);
                    p.page.RegisterName("SceneSpeed"+(int)scene,bolt);
                    speed=new SpeedPicker(p.page,bolt,title);
                    speed.Seed(value.Service,value.PlanId,value.Model,value.FastTier);
                    bolt.Click+=delegate {UpdateSpeed();};
                    StyleChoice(source);
                    source.ItemsSource=form.sources;
                    source.Margin=new Thickness(0,0,7,0);
                    source.ItemTemplate=SourceTemplate();
                    cloud.Children.Add(source);
                    model.Template=(ControlTemplate)p.page.FindResource("ModelEditor");
                    model.ItemTemplate=(DataTemplate)p.page.FindResource("ModelContent");
                    model.ItemContainerStyle=(Style)p.page.FindResource("ModelRow");
                    model.FontSize=13;
                    model.IsEditable=true;model.IsTextSearchEnabled=false;
                    model.MaxDropDownHeight=234;model.Height=38;
                    TextSearch.SetTextPath(model,"Name");
                    Glass.TrimMenu(model);
                    cloud.Children.Add(model);
                    message=p.Text("",12);message.Margin=new Thickness(1,3,0,3);details.Children.Add(message);
                    System.Windows.Automation.AutomationProperties.SetName(source,title+"的云端服务");
                    System.Windows.Automation.AutomationProperties.SetName(model,title+"的云端模型");
                    p.page.RegisterName("SceneSource"+(int)scene,source);
                    p.page.RegisterName("SceneModel"+(int)scene,model);
                    p.page.RegisterName("SceneRefresh"+(int)scene,refresh);
                    p.page.RegisterName("SceneStatus"+(int)scene,message);
                    source.SelectedIndex=form.sources.FindIndex(a=>a.Profile.Service==value.Service && a.Profile.PlanId==value.PlanId);
                    source.SelectionChanged+=delegate {
                        if(filling || Current==null) return;
                        Cancel();
                        if(Options.ValidModel(value.Model) && !form.saved.ExposesKey(value.Model))
                            remembered[Key(value.Service,value.PlanId)]=value.Model;
                        var profile=Current.Profile;
                        value.Service=profile.Service;value.PlanId=profile.PlanId;
                        string prior;
                        value.Model=remembered.TryGetValue(Key(profile.Service,profile.PlanId),out prior) &&
                            Options.ValidModel(prior)?prior:profile.Model;
                        ShowModels(null);
                        if(profile.Subscription && !PlanAccess.Paused(profile.PlanId)) Load(false);
                    };
                    model.SelectionChanged+=delegate {
                        if(!filling && model.SelectedItem is ModelItem) {
                            value.Model=((ModelItem)model.SelectedItem).Name;
                            UpdateSpeed();
                        }
                    };
                    model.AddHandler(TextBoxBase.TextChangedEvent,new TextChangedEventHandler((s,e)=>{
                        if(!filling && Current!=null && !Current.Profile.Subscription) {
                            value.Model=model.Text.Trim();
                            UpdateSpeed();
                        }
                    }));
                    model.DropDownOpened+=delegate {
                        if(Current!=null && model.Items.Count<=1 && loading==null &&
                            (!Current.Profile.Subscription || !PlanAccess.Paused(Current.Profile.PlanId))) Load(false);
                    };
                    ShowModels(null);
                    Show();
                }
                void UpdateSpeed() {
                    speed.Update(value.Service,value.PlanId,value.Model,Current!=null);
                    value.FastTier=speed.Selected(value.Service,value.PlanId,value.Model);
                }
                static DataTemplate SourceTemplate() {
                    var text=new FrameworkElementFactory(typeof(TextBlock));
                    text.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding());
                    text.SetBinding(TextBlock.ToolTipProperty,new System.Windows.Data.Binding());
                    text.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);
                    return new DataTemplate {VisualTree=text};
                }
                internal void Focus() {
                    var selected=tabs[Array.IndexOf(Catalog.Tiers,value.Tier)];
                    selected.Focus();selected.BringIntoView();
                }
                internal void RefreshFast() {
                    tabs[0].Visibility=form.local.AllowFastDocuments?Visibility.Visible:Visibility.Collapsed;
                    if(!form.local.AllowFastDocuments && value.Tier==Tier.Fast) tabs[1].IsChecked=true;
                }
                void Pick(Tier tier) {
                    if(!form.local.AllowsDocument(tier)) {
                        tabs[1].IsChecked=true;return;
                    }
                    value.Tier=tier;
                    if(tier!=Tier.Cloud) {
                        Cancel();
                        if(!Options.ValidModel(value.Model) || form.saved.ExposesKey(value.Model)) {
                            value.Model=Current==null?form.original[(int)scene].Model:Current.Profile.Model;
                            ShowModels(null);
                        }
                    } else if(Current==null && form.sources.Count==1 && form.sources[0].Profile.Subscription) {
                        source.SelectedIndex=0;
                    }
                    Show();
                }
                void Show() {
                    details.Visibility=value.Tier==Tier.Cloud?Visibility.Visible:Visibility.Collapsed;
                    p.notice.Text="";
                }
                void ShowModels(List<ModelItem> catalog) {
                    filling=true;
                    try {
                        var selected=Current;
                        bool linked=selected!=null;
                        source.IsEnabled=form.sources.Count>0;
                        source.ToolTip=linked?selected.Title:"选择已保存的云端服务";
                        model.IsEnabled=refresh.IsEnabled=linked;
                        model.IsReadOnly=!linked || selected.Profile.Subscription;
                        var list=catalog??ModelItem.Defaults(value.Service)??new List<ModelItem>();
                        if(catalog==null && Options.ValidModel(value.Model) && !list.Any(t=>t.Name==value.Model))
                            list.Insert(0,ModelItem.Listed(value.Model,value.Model));
                        model.ItemsSource=list;
                        int match=list.FindIndex(t=>t.Name==value.Model);
                        if(catalog!=null && linked && selected.Profile.Subscription && match<0) {
                            if(String.IsNullOrEmpty(value.Model) && list.Count>0) {match=0;value.Model=list[0].Name;}
                            else value.Model="";
                        }
                        model.SelectedIndex=match;
                        model.Text=linked?value.Model:"";
                        UpdateSpeed();
                        message.Text=!linked?(form.sources.Count==0?"请先在主界面「云端」登录或保存 API 密钥。":"请选择已保存的服务，系统不会自动改用其他服务。"):
                            !selected.Profile.Subscription?"API 按用量单独计费，可选择模型或输入模型 ID。":
                            PlanAccess.Paused(value.PlanId)?"订阅已暂停。额度恢复后点「刷新」手动重试。":
                            !Options.ValidModel(value.Model)?"请刷新并选择此账户可用的订阅模型。":"使用订阅额度或已授权点数，用完后暂停。";
                    } finally {filling=false;}
                }
                internal void Cancel() {
                    var previous=loading;loading=null;
                    if(previous!=null) previous.Cancel();
                    refresh.Content="刷新";refresh.IsEnabled=Current!=null;
                }
                async void Load(bool manual) {
                    if(loading!=null || Current==null || value.Tier!=Tier.Cloud) return;
                    var target=Current.Profile.Snapshot();
                    var stop=new CancellationTokenSource(TimeSpan.FromSeconds(14));
                    loading=stop;
                    refresh.Content="…";refresh.IsEnabled=false;
                    try {
                        var list=await (form.api??new TranslationClient()).ListModels(target,stop.Token);
                        if(loading!=stop) return;
                        bool paused=target.Subscription && PlanAccess.Paused(target.PlanId);
                        if(manual && paused && list.Count>0) PlanAccess.Resume(target.PlanId);
                        ShowModels(list);
                        // Both scene rows can use this account. Refresh only the
                        // entitlement, preserving each row's selection and speed.
                        if(target.Subscription) foreach(var row in form.rows)
                            if(row!=this && row.value.Service==target.Service && row.value.PlanId==target.PlanId)
                                row.UpdateSpeed();
                        if(list.Count==0) message.Text="未获取到模型，请检查该账户的授权。";
                        else if(paused && manual) message.Text="下次翻译将重试订阅，实际额度以服务端为准。";
                    } catch(Exception e) {
                        if(loading==stop) message.Text=e is Problem?e.Message:"暂时无法获取模型，保留原选择。";
                    } finally {
                        if(loading==stop) {loading=null;refresh.Content="刷新";refresh.IsEnabled=true;}
                        stop.Dispose();
                    }
                }
                internal bool Validate() {
                    UpdateSpeed();
                    if(value.Tier!=Tier.Cloud) return true;
                    if(value.Same(form.original[(int)scene])) return true;
                    if(Current==null || !Options.ValidModel(value.Model) || form.saved.ExposesKey(value.Model)) {
                        Focus();
                        p.notice.Text="请为"+SceneChoice.Title(scene)+"选择已配置的服务和有效模型，或改用本地档位。";
                        return false;
                    }
                    return true;
                }
            }
        }
    }
}
