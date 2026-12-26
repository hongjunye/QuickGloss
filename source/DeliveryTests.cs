using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Forms=System.Windows.Forms;

namespace QuickGloss {
    // Compiled only in the acceptance runner. Exercise the actual setup form
    // without starting the program, invoking a shell action or opening a file dialog.
    internal static partial class Tests {
        static int InstallerCheck() {
            QuietTests.Verify();
            string path=Path.GetFullPath(Environment.GetEnvironmentVariable("QG_TEST_COMPACT"));
            if(!File.Exists(path) || BabelRuntime.Digest(path)!=File.ReadAllText(path+".sha256").Split(' ')[0]) throw new InvalidDataException();
            Forms.Application.EnableVisualStyles();
            Forms.Application.SetCompatibleTextRenderingDefault(false);
            var constructor=Assembly.LoadFile(path).GetType("QuickGloss.Distribution.Setup",true);
            using(var form=(Forms.Form)Activator.CreateInstance(constructor,true)) {
                form.Show();Forms.Application.DoEvents();
                var panel=form.Controls.OfType<Forms.TableLayoutPanel>().Single();
                var location=panel.Controls.OfType<Forms.TextBox>().Single(t=>t.Name=="destination");
                bool upgrade=path.EndsWith("-Upgrade.exe",StringComparison.OrdinalIgnoreCase);
                if(upgrade) {
                    var previous=panel.Controls.OfType<Forms.TextBox>().Single(t=>t.Name=="source");
                    Check(previous.AllowDrop && panel.Controls.OfType<Forms.Button>().Count(t=>t.Text=="选择…")==2,"source picker and ZIP drop target");
                    previous.Text=@"D:\Apps\QuickGloss-1.30.1-Windows-r15";
                    Check(form.Text.Contains("升级"),"upgrade form identifies differential install");
                }
                Check(location.Text.EndsWith("QuickGloss-2.0.0-beta3") || location.Text.Contains("QuickGloss-2.0.0-beta3 ("),"installer proposes an unused version directory");
                location.Text=@"D:\Apps\QuickGloss-2.0.0-beta3";
                Forms.Application.DoEvents();
                var action=panel.Controls.OfType<Forms.Button>().Single(x=>x.Text=="开始解压");
                foreach(Forms.Control child in panel.Controls) {
                    Check(child.Visible && child.Height>0 && child.Width>0 && panel.ClientRectangle.Contains(child.Bounds),"visible "+child.GetType().Name);
                    foreach(Forms.Control other in panel.Controls)
                        if(other!=child && other.Bounds.IntersectsWith(child.Bounds)) throw new InvalidDataException("Overlapping controls");
                }
                Check(action.Enabled && form.AcceptButton==action && panel.ClientRectangle.Contains(location.Bounds),"default action and path");
                Console.WriteLine("Client {0}x{1} panel {2}x{3}",form.ClientSize.Width,form.ClientSize.Height,panel.Width,panel.Height);
                Check(form.ClientRectangle.Contains(panel.Bounds),"setup fits the window");
                string root=Path.Combine(Environment.GetEnvironmentVariable("QG_TEST_ROOT"),"source","lib","140");
                using(var picture=new Bitmap(form.Width,form.Height)) {
                    form.DrawToBitmap(picture,new Rectangle(Point.Empty,picture.Size));
                    picture.Save(Path.Combine(root,upgrade?"upgrade-preview.png":"setup-preview.png"),System.Drawing.Imaging.ImageFormat.Png);
                }
                form.Close();
            }
            return 0;
        }
    }
}
