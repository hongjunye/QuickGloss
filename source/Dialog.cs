using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace QuickGloss {
    internal sealed partial class Panels {
        internal static void SavedPulse(Button button,Window page) {
            var timer=button.Tag as System.Windows.Threading.DispatcherTimer;
            if(timer==null) {
                timer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromMilliseconds(1700)};
                button.Tag=timer;
                timer.Tick+=delegate {timer.Stop();button.Content="保存设置";};
                RoutedEventHandler changed=(sender,e)=>{
                    if(e.Source==button || !timer.IsEnabled) return;
                    timer.Stop();button.Content="保存设置";
                };
                page.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent,changed,true);
                page.AddHandler(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent,
                    new SelectionChangedEventHandler((s,e)=>changed(s,e)),true);
                page.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
                    new TextChangedEventHandler((s,e)=>changed(s,e)),true);
                page.AddHandler(PasswordBox.PasswordChangedEvent,changed,true);
                page.Closed+=delegate {timer.Stop();};
            }
            timer.Stop();button.Content="✓ 已保存";timer.Start();
        }

        internal enum Reply { Cancel, Secondary, Accept }

        #if QUICKGLOSS_TEST
        internal static Action<Window> DialogTest;
        #endif

        void FooterActions(Button primary,Button cancel,Button extra=null) {
            done.Visibility=Visibility.Collapsed;
            primary.Style=(Style)page.FindResource("DialogAction");
            cancel.IsDefault=true;
            page.Loaded+=delegate {Keyboard.Focus(cancel);};
            foreach(var button in new[]{primary,cancel,extra}) {
                if(button==null) continue;
                button.Padding=new Thickness(14,7,14,7);
                button.Margin=new Thickness(6,1,0,1);
                DockPanel.SetDock(button,Dock.Right);
                foot.Children.Insert(foot.Children.Count-1,button);
            }
        }

        // All paths that dismiss the dialog without an explicit choice are
        // cancellation. In particular, Enter on opening must never buy, send,
        // remove or overwrite anything.
        internal static Reply Ask(Window owner,string title,string message,string action,
                                  string secondary=null,string cancel="取消") {
            var p=new Panels(owner,title,448);
            var result=Reply.Cancel;
            var bodyText=p.Text(message,14);
            bodyText.Margin=new Thickness(0,2,4,3);
            bodyText.LineHeight=23;
            p.page.RegisterName("Message",bodyText);
            p.body.Children.Add(bodyText);
            p.scroll.Style=(Style)p.page.FindResource("SlimViewer");
            p.done.Content=action;
            p.done.Style=(Style)p.page.FindResource("DialogAction");
            p.done.Padding=new Thickness(17,7,17,7);
            p.done.IsDefault=cancel==null;
            p.accept=()=>{result=Reply.Accept;return true;};
            p.page.RegisterName("Accept",p.done);
            Button focus=p.done;
            Action<string,string,Reply> add=(name,label,response)=>{
                var button=p.ButtonFor(label,()=>{result=response;p.page.Close();});
                button.MinWidth=74;
                button.Padding=new Thickness(14,7,14,7);
                button.Margin=new Thickness(0,1,7,1);
                button.BorderBrush=Brushes.Bisque;
                button.SetResourceReference(FrameworkElement.StyleProperty,"OrangeAction");
                DockPanel.SetDock(button,Dock.Right);
                p.foot.Children.Insert(p.foot.Children.Count-1,button);
                p.page.RegisterName(name,button);
                if(response==Reply.Cancel) {focus=button;button.IsDefault=true;}
            };
            if(secondary!=null) add("Alternative",secondary,Reply.Secondary);
            if(cancel!=null) add("Cancel",cancel,Reply.Cancel);
            p.page.Loaded+=delegate {Keyboard.Focus(focus);};
            #if QUICKGLOSS_TEST
            if(DialogTest!=null) { DialogTest(p.page);return result; }
            #endif
            p.Show();
            return result;
        }
        internal static bool Confirm(Window owner,string message,string title,string action,string cancel="取消") {
            return Ask(owner,title,message,action,null,cancel)==Reply.Accept;
        }
        internal static void Tell(Window owner,string message,string title="QuickGloss") {
            Ask(owner,title,message,"知道了",null,null);
        }
        // Only a failure to initialize WPF itself needs the native last resort.
        internal static void StartupError(string message) {
            try {Tell(null,message);}
            catch {MessageBox.Show(message,"QuickGloss");}
        }
    }
}
