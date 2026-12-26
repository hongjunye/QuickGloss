using Microsoft.Win32;
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace QuickGloss {
    // A shell request can only enqueue a local PDF. It cannot select a
    // provider, begin a translation, supply a command, or set the destination.
    internal sealed class PdfShell:IDisposable {
        const string verb=@"Software\Classes\SystemFileAssociations\.pdf\shell\QuickGloss.TranslatePdf";
        const string registration="QuickGloss-PDF-1";
        readonly object gate=new object();
        readonly string pipeName;
        NamedPipeServerStream listener;
        volatile bool closed;
        internal static string LocalFile(string value) {
            try {
                if(String.IsNullOrWhiteSpace(value) || value.Length>32767 || value.Length<7 || value[1]!=':' || value[2]!='\\' ||
                    !Char.IsLetter(value[0]) || value.IndexOf(':',2)>=0 || value.IndexOfAny(new[]{'\r','\n','\0','"'})>=0 ||
                    !String.Equals(Path.GetExtension(value),".pdf",StringComparison.OrdinalIgnoreCase)) return null;
                var full=Path.GetFullPath(value);
                var drive=new DriveInfo(Path.GetPathRoot(full));
                if(drive.DriveType==DriveType.Network || !File.Exists(full)) return null;
                return full;
            } catch {return null;}
        }
        internal static string Request(string[] args) {
            return args.Length==2 && args[0]=="--translate-pdf"?LocalFile(args[1]):null;
        }
        internal static string Command(string path) {return "\""+path+"\" --translate-pdf \"%1\"";}
        internal static void Register(bool enabled) {
            string exe=Assembly.GetExecutingAssembly().Location;
            using(var current=Registry.CurrentUser.OpenSubKey(verb)) {
                if(current!=null && !Equals(current.GetValue("Owner"),registration)) throw new IOException("Unknown PDF verb owner");
                if(!enabled && current==null) return;
            }
            if(!enabled) {Registry.CurrentUser.DeleteSubKeyTree(verb,false);return;}
            using(var key=Registry.CurrentUser.CreateSubKey(verb)) {
                key.SetValue("Owner",registration);
                key.SetValue("MUIVerb","用 QuickGloss 翻译");
                key.SetValue("Icon","\""+exe+"\",0");
                key.SetValue("MultiSelectModel","Document");
                using(var command=key.CreateSubKey("command")) command.SetValue("",Command(exe));
            }
        }
        internal PdfShell(string suffix="") {
            using(var proc=Process.GetCurrentProcess())
            using(var id=WindowsIdentity.GetCurrent()) pipeName="QuickGloss.Pdf."+id.User.Value+"."+proc.SessionId+suffix;
        }
        internal bool Send(string file) {
            try {
                using(var pipe=new NamedPipeClientStream(".",pipeName,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)) {
                    pipe.Connect(4000);
                    var data=Encoding.UTF8.GetBytes(file+"\n");
                    // Keep the connection alive until the receiver validates
                    // the path and enqueues it on the UI dispatcher.
                    var deadline=Stopwatch.StartNew();
                    var writing=pipe.WriteAsync(data,0,data.Length);
                    if(!writing.Wait(4000)) return false;
                    var reply=new byte[1];
                    var ack=pipe.ReadAsync(reply,0,1);
                    return ack.Wait(Math.Max(1,4000-(int)deadline.ElapsedMilliseconds)) && ack.Result==1 && reply[0]==1;
                }
            } catch {return false;}
        }
        internal void Listen(Action<string> add) {
            var security=new PipeSecurity();
            using(var id=WindowsIdentity.GetCurrent()) {
                security.SetAccessRuleProtection(true,false);
                security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
                security.AddAccessRule(new PipeAccessRule(id.User,PipeAccessRights.FullControl,AccessControlType.Allow));
            }
            Task.Run(async delegate {
                while(!closed) {
                    bool retry=false;
                    try {
                        using(var server=new NamedPipeServerStream(pipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                            PipeOptions.Asynchronous,4096,4096,security)) {
                            lock(gate) {if(closed) return;listener=server;}
                            await Task.Factory.FromAsync(server.BeginWaitForConnection,server.EndWaitForConnection,null).ConfigureAwait(false);
                            using(var watchdog=new Timer(_=>server.Dispose(),null,4000,Timeout.Infinite))
                            using(var input=new MemoryStream()) {
                                byte[] buffer=new byte[4096];
                                while(input.Length<=131072) {
                                    int n=await server.ReadAsync(buffer,0,buffer.Length).ConfigureAwait(false);
                                    if(n==0) break;
                                    int end=Array.IndexOf(buffer,(byte)10,0,n);
                                    input.Write(buffer,0,end<0?n:end);
                                    if(end<0) continue;
                                    var path=LocalFile(Encoding.UTF8.GetString(input.ToArray()));
                                    if(path!=null && !closed) {
                                        add(path);
                                        await server.WriteAsync(new byte[]{1},0,1).ConfigureAwait(false);
                                        // Wait for the peer to read the acknowledgement
                                        // before reusing the sole instance.
                                        await server.ReadAsync(buffer,0,1).ConfigureAwait(false);
                                    }
                                    break;
                                }
                            }
                        }
                    } catch(UnauthorizedAccessException) {return;}
                    catch {retry=true;}
                    finally {lock(gate) listener=null;}
                    if(!closed && retry) await Task.Delay(200).ConfigureAwait(false);
                }
            });
        }
        public void Dispose() {lock(gate) {closed=true;if(listener!=null) listener.Dispose();}}
    }
    internal sealed partial class QuickGlossApp {
        PdfShell pdfShell;
        DocumentWindow documents;
        void OpenDocuments(string file=null) {
            if(quitting) return;
            Cancel();
            if(documents==null) {
                documents=new DocumentWindow(api,()=>prefs,()=>ConfigureScene(Scene.Printing));
                documents.RememberModel=pick=>Pin(documents.Window,Scene.Printing,pick);
                documents.Notify=message=>{
                    if(tray!=null && !quitting) tray.ShowBalloonTip(3500,"QuickGloss · 文档翻译",message,System.Windows.Forms.ToolTipIcon.Info);
                };
                documents.Window.Closed+=delegate {
                    documents=null;
                    if(settings==null && reader==null && (readerOnly || !prefs.Ready)) Quit();
                };
            }
            if(file!=null) documents.Add(new[]{file});
            documents.Show();
        }
    }
}
