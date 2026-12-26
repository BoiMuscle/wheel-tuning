using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyProduct("Wheel Tuning")]

namespace WheelReleases
{
    internal sealed class Window : Form
    {
        [STAThread]
        internal static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Window(args));
        }
        private readonly TextBox source = new TextBox(), target = new TextBox();
        private readonly Button choose = new Button(), change = new Button(), go = new Button();
        private readonly Label status = new Label(), detail = new Label();
        private readonly CheckBox useGh = new CheckBox();
        private static readonly Color Green = Color.FromArgb(24,91,79);
        private readonly string home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Wheel Tuning", Channel.Hash(Encoding.ASCII.GetBytes(Transport.Resource("release-public.xml"))).Substring(0,16));
        private string settings;
        private bool working;
#if PUBLISHER
        private string remote;
        private Version version;
#endif
        private void Put(Control c, string text, int x, int y, int w, int h)
        {
            c.Text = text;
            c.SetBounds(x,y,w,h);
            Controls.Add(c);
        }
        private void Caption(string text, int top)
        {
            Put(new Label { Font = new Font(Font,FontStyle.Bold) }, text, 26, top, 545, 25);
        }

        private Window(string[] args)
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96,96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            ClientSize = new Size(600,423);
            BackColor = Color.FromArgb(248,247,241);
            ForeColor = Color.FromArgb(26,44,46);
            Font = new Font("Segoe UI",10);
            target.ReadOnly = true;
            target.BackColor = Color.White;
            status.UseMnemonic = detail.UseMnemonic = false;
            status.ForeColor = Green;
            detail.ForeColor = Color.FromArgb(71,92,89);
#if PUBLISHER
            Text = "Publish Wheel Tuning";
            settings = Path.Combine(home,"publish.txt");
            Caption("Local release files",87);
            Caption("GitHub project folder",162);
            source.ReadOnly = true;
            source.BackColor = Color.White;
#else
            Text = "Update Wheel Tuning";
            settings = Path.Combine(home,"update.txt");
            Caption("GitHub project   ·   owner/repository or URL",87);
            Caption("Game folder",162);
#endif
            Put(new Label {Font=new Font("Segoe UI",23,FontStyle.Bold)},Text,22,16,567,51);
            Put(source,"",28,115,425,31);
            Put(choose,"Browse...",462,111,108,35);
            Put(target,"",28,190,425,31);
            Put(change,"Browse...",462,186,108,35);
            Put(status,"",28,270,545,70);
            Put(detail,"",28,229,545,39);
            Put(go,"",337,351,233,48);
            var close = new Button {DialogResult=DialogResult.Cancel};
            Put(close,"Close",222,351,101,48);
            go.FlatStyle = FlatStyle.Flat;
            go.FlatAppearance.BorderSize = 0;
            go.BackColor = Green;
            go.ForeColor = Color.White;
            go.Font = new Font(Font,FontStyle.Bold);
            CancelButton = close;
            AcceptButton = go;
            go.Click += async delegate { await Start(); };
            FormClosing += delegate(object sender,FormClosingEventArgs e) { if (working) e.Cancel=true; };
            string[] old = new string[0];
            try { if (File.Exists(settings)) old = File.ReadAllLines(settings); }
            catch (IOException) { }
            if (old.Length == 3) { source.Text=old[0]; target.Text=old[1]; useGh.Checked=old[2]=="1"; }
#if PUBLISHER
            if (!Directory.Exists(source.Text)) source.Text=AppDomain.CurrentDomain.BaseDirectory;
            choose.Click += delegate { Folder(source); Inspect(); };
            change.Click += delegate { Folder(target); Inspect(); };
            Shown += delegate { Inspect(); };
#else
            choose.Text="Open ZIP...";
            choose.Click += delegate {
                using (var file = new OpenFileDialog {Title="Select a signed Wheel Tuning release",Filter="Update archive|*.zip"})
                    if (file.ShowDialog(this)==DialogResult.OK) source.Text=file.FileName;
            };
            change.Click += delegate { Folder(target); };
            Put(useGh,"Private repository   ·   use my GitHub CLI sign-in",28,226,542,34);
            detail.Visible = false;
            go.Text="Install or update";
            status.Text="Close over the hill. Choose your friend’s GitHub project or open the signed Latest ZIP.";
            bool auto=false;
            if (args.Length > 0)
            {
                try
                {
                    Channel.Require(args.Length >= 2 && args[0] == "--repo", "Expected --repo owner/repository.");
                    source.Text=Transport.Repository(args[1]);
                    useGh.Checked=false;
                    for (int i=2; i<args.Length; i++)
                    {
                        if (args[i]=="--install-latest") auto=true;
                        else if (args[i]=="--private") useGh.Checked=true;
                        else throw new ArgumentException("Unknown option. Check your launch shortcut.");
                    }
                }
                catch (Exception e) { status.Text=e.Message; auto=false; }
            }
            Shown += async delegate {
                if (!Directory.Exists(target.Text))
                    try { target.Text = WheelSetup.SteamGame.Find() ?? ""; } catch { target.Text = ""; }
                if (auto && Directory.Exists(target.Text)) await Start();
            };
#endif
            ResumeLayout(false);
            PerformLayout();
        }

        private void Folder(TextBox field)
        {
            using (var dialog = new FolderBrowserDialog { SelectedPath=field.Text, ShowNewFolderButton=false })
                if (dialog.ShowDialog(this)==DialogResult.OK) field.Text = dialog.SelectedPath;
        }

#if PUBLISHER
        private void Inspect()
        {
            go.Enabled=false;
            go.Text="Publish";
            detail.Text="";
            try
            {
                version = Channel.Newest(source.Text);
                go.Text="Publish " + version;
                remote = Transport.Remote(target.Text);
                detail.Text="Destination: github.com/" + remote;
                status.Text="Sign the player update and open a release pull request into master. Only the three channel files are included.";
                go.Enabled=true;
            }
            catch (Exception e) { status.Text=e.Message; }
        }
#endif
        private async Task Start()
        {
            if (working) return;
            working=true;
            choose.Enabled=source.Enabled=go.Enabled=change.Enabled=useGh.Enabled=false;
            string from=source.Text.Trim(), to=target.Text.Trim();
            bool usePrivate=useGh.Checked;
            IProgress<string> progress=new Progress<string>(s=>status.Text=s);
            status.Text="Checking release...";
            try
            {
                string result = await Task.Run(delegate {
#if PUBLISHER
                    using (var key=Transport.SigningKey())
                        return Transport.PublishGit(to,remote,from,version,key,Transport.Bootstrap(),progress.Report);
#else
                    Channel.Require(Directory.Exists(to),"Choose the folder containing over the hill.exe.");
                    using (var key=Transport.Trusted())
                    {
                        string receipt=Path.Combine(home, Channel.Head);
                        bool local = Path.IsPathRooted(from) && File.Exists(from);
                        progress.Report(local ? "Verifying the signed ZIP..." : "Downloading the latest signed GitHub release...");
                        var release=local ? Channel.Pull(from,key,receipt) : Transport.Download(from,usePrivate,key,receipt);
                        progress.Report("Verified Wheel Tuning " + release.Version + ". Checking the installed mod...");
                        release.Install(to,receipt,progress.Report);
                        return "Wheel Tuning " + release.Version + " is installed and verified. Start the game through Steam.";
                    }
#endif
                });
                status.Text=result;
                try { Channel.Save(settings, Encoding.UTF8.GetBytes(from+"\n"+to+"\n"+(usePrivate?"1":"0")), true); }
                catch (Exception) { status.Text += " Folder preferences could not be saved."; }
            }
            catch (System.Net.WebException) { status.Text="Cannot download the release. Check the project URL, your connection and GitHub access. For private projects, sign in with GitHub CLI."; }
            catch (UnauthorizedAccessException) { status.Text="Windows denied access. Check folder permissions or use the standalone Setup program."; }
            catch (Exception ex) { status.Text=ex.Message; }
            finally { working=false; choose.Enabled=source.Enabled=go.Enabled=change.Enabled=useGh.Enabled=true; }
        }
    }
}
