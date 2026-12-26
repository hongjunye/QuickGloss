using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace QuickGloss {
    internal sealed partial class Preferences {
        ComboBox accounts;
        Button signIn,signOut,usage;
        TextBlock planMessage;
        bool fillingAccounts,leaving;
        CancellationTokenSource signing;
        PlanChoice Account {get {return accounts.SelectedItem as PlanChoice;}}
        bool PlanTab {get {return service==Provider.ChatGPT;}}
        void BindPlan() {
            accounts=Field<ComboBox>("PlanAccount");
            signIn=Field<Button>("PlanIn");signOut=Field<Button>("PlanOut");
            usage=Field<Button>("ManagePlan");planMessage=Field<TextBlock>("PlanNote");
            Glass.TrimMenu(accounts);
            usage.Click+=delegate {OpenUsage();};
            signIn.Click+=delegate {Authorize();};
            signOut.Click+=delegate {Disconnect();};
            accounts.SelectionChanged+=delegate {
                if(fillingAccounts || !PlanTab || changing) return;
                CancelPlan();
                ShowAccount();
                LoadSavedModels();
            };
            Window.Closed+=delegate {leaving=true;CancelPlan();};
        }
        void OpenUsage() {
            try {System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(PlanAccess.Usage){UseShellExecute=true});}
            catch {Note("请打开 "+PlanAccess.Usage);}
        }
        void CancelPlan() {
            if(signing==null) return;
            var source=signing;signing=null;source.Cancel();
            accounts.IsEnabled=true;signOut.IsEnabled=true;save.IsEnabled=true;
        }
        void SelectAccount(string saved) {
            fillingAccounts=true;
            var items=new List<PlanChoice>();
            try {
                items=PlanAccess.Accounts();
                int i=items.FindIndex(a=>a.Id==saved);
                if(i<0 && String.IsNullOrEmpty(saved) && items.Count==1) i=0;
                items.Add(new PlanChoice {Label="＋ 添加账户或工作区",Id=""});
                accounts.ItemsSource=items;
                accounts.SelectedIndex=i<0?items.Count-1:i;
                accounts.Visibility=items.Count>1?Visibility.Visible:Visibility.Collapsed;
                ShowAccount();
            } catch(Problem ex) {
                accounts.ItemsSource=null;accounts.Visibility=Visibility.Collapsed;
                ShowAccount();planMessage.Text=ex.Message;
            } finally {fillingAccounts=false;}
        }
        void ShowAccount() {
            StopModels();ModelMessage(null);
            model.ItemsSource=null;model.Text="";
            var a=Account;
            bool linked=a!=null && a.Granted;
            Field<TextBlock>("PlanTitle").Text=linked?"使用 ChatGPT 订阅":"ChatGPT 账户";
            signOut.Visibility=a!=null && a.Signed?Visibility.Visible:Visibility.Collapsed;
            signIn.Content="Continue with ChatGPT";
            signIn.Visibility=linked?Visibility.Collapsed:Visibility.Visible;
            planMessage.Text=!linked?(a!=null && a.Signed?
                  "已登录，尚未授权使用订阅。请继续授权或选择其他账户。":
                  "在浏览器授权后使用额度或获准点数。不会自动使用 API 密钥。"):
                a.Paused?"订阅已暂停。可选择本地均衡或已保存的 API。额度恢复后点「刷新」手动重试。":
                "翻译使用此账户的额度或点数。切换账户或模型后，请保存设置。";
            model.IsEnabled=refresh.IsEnabled=linked;
            refresh.ToolTip="刷新此账户可用的 ChatGPT 模型";
            accounts.ToolTip=a==null?null:a.Label;
            if(linked) {
                var active=EditorProfile(Provider.ChatGPT);
                string chosen=a.Id==active.PlanId?active.Model:a.Model;
                if(Options.ValidModel(chosen)) model.Text=chosen;
            }
            ShowSpeed();
        }
        ApiProfile ChosenPlan(bool needModel) {
            var a=Account;
            if(signing!=null || a==null || !a.Granted) throw new Problem("请登录 ChatGPT 并允许使用订阅。");
            var selected=model.SelectedItem as ModelItem;
            if(needModel && selected==null) throw new Problem("请刷新并选择此账户可用的模型。");
            var p=ApiProfile.New(Provider.ChatGPT);
            p.PlanId=a.Id;p.Model=selected==null?"":selected.Name;
            p.FastTier=speed.Selected(p.Service,p.PlanId,p.Model);
            p.Validate(needModel);
            return p;
        }
        void PlanModels(List<ModelItem> items,bool clicked) {
            var a=Account;
            if(a==null || !a.Granted) return;
            if(clicked && items.Count>0) {
                bool wasPaused=PlanAccess.Paused(a.Id);
                PlanAccess.Resume(a.Id);
                planMessage.Text=wasPaused?"模型已刷新。下次翻译可重试订阅，额度以实际请求为准。":"翻译使用此账户的额度或点数，不会自动使用 API 密钥。";
            }
            var previous=model.SelectedItem as ModelItem;
            string chosen=previous==null?model.Text:previous.Name;
            model.ItemsSource=items;
            int i=items.FindIndex(m=>m.Name==chosen);
            if(i<0 && chosen.Length==0 && items.Count>0) i=0;
            model.SelectedIndex=i;
            model.Text=i<0?"":items[i].Display;
            ShowSpeed();
            refresh.ToolTip="已加载 "+items.Count+" 个订阅模型";
            if(items.Count==0) ModelMessage("此账户未返回可选模型。请核对订阅授权。");
            else if(i<0) ModelMessage("之前的模型不可用，请重新选择。");
        }
        async void Authorize() {
            if(signing!=null) {CancelPlan();ShowAccount();LoadSavedModels();return;}
            var a=Account;
            var attempt=new CancellationTokenSource(TimeSpan.FromMinutes(5));
            signing=attempt;
            StopModels();ModelMessage(null);
            accounts.IsEnabled=false;signOut.IsEnabled=false;save.IsEnabled=false;
            signIn.Content="取消登录";
            planMessage.Text="请在系统浏览器完成登录。只在 OpenAI 网站输入账户信息。";
            try {
                var result=await PlanAccess.SignIn(a==null?"":a.Id,a!=null && a.Signed && !a.Granted,attempt.Token);
                if(signing!=attempt || leaving) return;
                signing=null;
                SelectAccount(result.Id);
                LoadSavedModels();
                if(result.Welcome) {
                    if(Panels.Confirm(Window,"云端翻译会将选文和相关术语发送给 OpenAI，使用订阅额度或你允许的点数。\n\n你可以随时在 ChatGPT 设置中查看用量、调整限额或撤销访问。",
                        "已启用 ChatGPT 订阅","管理用量 ↗","知道了")) OpenUsage();
                }
            } catch(Exception ex) {
                if(signing!=attempt || leaving) return;
                ShowAccount();
                planMessage.Text=ex is Problem?ex.Message:ex is OperationCanceledException?
                    "登录超时，请重新开始。":TranslationClient.Describe(ex);
            } finally {
                if(signing==attempt) signing=null;
                if(!leaving && signing==null) {accounts.IsEnabled=true;signOut.IsEnabled=true;save.IsEnabled=true;}
                attempt.Dispose();
            }
        }
        async void Disconnect() {
            var a=Account;
            if(a==null || !a.Signed || signing!=null) return;
            if(!Panels.Confirm(Window,"退出 "+a.Label+" 的 ChatGPT 登录，并停止正在使用此账户的请求？",
                    "退出 ChatGPT","退出登录")) return;
            StopModels();ModelMessage(null);
            accounts.IsEnabled=signOut.IsEnabled=signIn.IsEnabled=save.IsEnabled=refresh.IsEnabled=false;
            try {
                bool revoked=await PlanAccess.SignOut(a.Id);
                if(leaving) return;
                if(PlanTab) SelectAccount(a.Id);
                Note(revoked?"已退出所选账户。其他服务配置未改动。":
                    "已清除本机凭据。未确认远端撤销，请在 ChatGPT 用量设置中检查授权。",revoked);
            } catch(Exception ex) {
                if(!leaving) Note(ex is Problem?ex.Message:"无法退出登录，请检查本机用户目录权限。");
            } finally {
                if(!leaving) accounts.IsEnabled=signOut.IsEnabled=signIn.IsEnabled=save.IsEnabled=true;
            }
        }
        async void StoreModel(ApiProfile p) {
            try {await PlanAccess.RememberModel(p.PlanId,p.Model);} catch { /* Already in preferences. */ }
        }
    }
}
