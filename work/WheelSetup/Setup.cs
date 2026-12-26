using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Wheel Tuning Setup")]
[assembly: AssemblyDescription("Installs Wheel Tuning for over the hill on Windows")]
[assembly: AssemblyProduct("Wheel Tuning")]
[assembly: AssemblyVersion("1.8.0.0")]
[assembly: AssemblyFileVersion("1.8.0.0")]

namespace WheelSetup
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string folder = args.Length == 2 && args[0] == "--folder" ? args[1] : null;
            Application.Run(new SetupWindow(folder));
        }
    }

    internal sealed class SetupWindow : Form
    {
        private static readonly Color Ink = Color.FromArgb(26, 44, 46);
        private static readonly Color Muted = Color.FromArgb(71, 92, 89);
        private static readonly Color Paper = Color.FromArgb(248, 247, 241);
        private static readonly Color Accent = Color.FromArgb(24, 91, 79);
        private static readonly Color Rule = Color.FromArgb(209, 215, 205);
        private readonly TextBox path = new TextBox();
        private readonly Button browse = new Button();
        private readonly Button action = new Button();
        private readonly Button close = new Button();
        private readonly Label status = new Label();
        private readonly Label detail = new Label();
        private readonly ProgressBar progress = new ProgressBar();
        private bool working, complete, needsAdmin;

        internal SetupWindow(string requestedFolder)
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Wheel Tuning Setup";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("Segoe UI", 10);
            ForeColor = Ink;
            BackColor = Paper;
            ClientSize = new Size(582, 391);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AddText("Wheel Tuning", 24, true, Ink, new Rectangle(26, 16, 530, 48));
            AddText("Version 1.8.0 for over the hill", 11, false, Muted, new Rectangle(29, 66, 520, 25));
            AddRule(105);
            AddText("Game folder", 11, true, Ink, new Rectangle(29, 120, 420, 25));
            path.SetBounds(30, 150, 420, 30);
            path.Font = new Font("Segoe UI", 10);
            path.ReadOnly = true;
            path.BackColor = Color.White;
            path.BorderStyle = BorderStyle.FixedSingle;
            path.AccessibleName = "Game folder";
            Controls.Add(path);
            PutButton(browse, "Browse…", new Rectangle(459, 146, 93, 34), false);
            browse.Click += Browse;

            status.SetBounds(29, 195, 523, 59);
            status.Font = new Font("Segoe UI", 10, FontStyle.Bold);
            status.ForeColor = Ink;
            status.UseMnemonic = false;
            Controls.Add(status);
            detail.SetBounds(29, 258, 526, 53);
            detail.Font = new Font("Segoe UI", 10);
            detail.ForeColor = Muted;
            detail.UseMnemonic = false;
            Controls.Add(detail);
            progress.SetBounds(30, 311, 522, 5);
            progress.Style = ProgressBarStyle.Marquee;
            progress.MarqueeAnimationSpeed = 30;
            progress.AccessibleName = "Installing Wheel Tuning";
            progress.Visible = false;
            Controls.Add(progress);
            AddRule(328);
            PutButton(close, "Close", new Rectangle(268, 342, 90, 35), false);
            close.Click += delegate { Close(); };
            PutButton(action, "Install", new Rectangle(368, 342, 184, 35), true);
            action.Enabled = false;
            action.Click += StartInstall;
            CancelButton = close;
            AcceptButton = action;
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (working && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            };
            Shown += delegate { LocateGame(requestedFolder); };
            ResumeLayout(false);
            PerformLayout();
        }

        private void AddText(string value, float size, bool bold, Color color, Rectangle bounds)
        {
            var label = new Label {
                Text = value, Bounds = bounds, ForeColor = color, UseMnemonic = false,
                Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular)
            };
            Controls.Add(label);
        }

        private void AddRule(int y)
        {
            Controls.Add(new Panel { BackColor = Rule, Bounds = new Rectangle(0, y, 582, 1) });
        }

        private void PutButton(Button button, string caption, Rectangle bounds, bool primary)
        {
            button.Text = caption;
            button.Bounds = bounds;
            button.Font = new Font("Segoe UI", 10, primary ? FontStyle.Bold : FontStyle.Regular);
            button.FlatStyle = FlatStyle.Flat;
            button.UseVisualStyleBackColor = false;
            button.ForeColor = primary ? Color.White : Ink;
            button.BackColor = primary ? Accent : Color.White;
            button.FlatAppearance.BorderColor = primary ? Accent : Rule;
            button.Cursor = Cursors.Hand;
            Controls.Add(button);
        }

        private async void LocateGame(string requested)
        {
            string folder = requested;
            if (string.IsNullOrWhiteSpace(folder))
            {
                status.Text = "Looking for over the hill in your Steam libraries…";
                browse.Enabled = false;
                try { folder = await Task.Run(() => SteamGame.Find()); }
                catch { folder = null; } // Manual selection works independently of a damaged Steam manifest.
                if (IsDisposed) return;
                browse.Enabled = true;
            }
            SelectFolder(folder);
        }

        private void SelectFolder(string folder)
        {
            needsAdmin = false;
            detail.Text = "Setup includes MelonLoader and adds a local .NET runtime if needed. Close the game before installing.";
            action.Text = "Install";
            action.Enabled = false;
            path.Text = folder ?? "";
            if (string.IsNullOrWhiteSpace(folder))
            {
                status.Text = "Choose Browse and select over the hill.exe in your Steam game folder.";
                return;
            }
            try
            {
                string reason = InstallCore.ValidateGame(folder);
                if (reason != null) { status.Text = reason; return; }
                status.Text = InstallCore.GetStatus(folder);
                action.Enabled = true;
            }
            catch (Exception e) { status.Text = e.Message; }
        }

        private void Browse(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "Choose over the hill.exe";
                dialog.Filter = "over the hill (over the hill.exe)|over the hill.exe";
                dialog.CheckFileExists = true;
                if (Directory.Exists(path.Text)) dialog.InitialDirectory = path.Text;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    SelectFolder(Path.GetDirectoryName(dialog.FileName));
            }
        }

        private async void StartInstall(object sender, EventArgs e)
        {
            if (working) return;
            if (complete)
            {
                try {
                    Process.Start(new ProcessStartInfo("steam://rungameid/2929250") { UseShellExecute = true });
                    Close();
                }
                catch (Exception) { status.Text = "Wheel Tuning is installed. Open over the hill from your Steam library."; }
                return;
            }
            if (needsAdmin) { ReopenElevated(); return; }
            string game = path.Text;
            working = true;
            progress.Visible = true;
            browse.Enabled = action.Enabled = close.Enabled = false;
            status.Text = "Checking your game folder…";
            try
            {
                var reporter = new Progress<string>(message => { if (working) status.Text = message; });
                await Task.Run(() => InstallCore.Install(game, ((IProgress<string>)reporter).Report));
                complete = true;
                status.Text = "Wheel Tuning 1.8.0 is installed.";
                detail.Text = "Start the game through Steam. For co-op, enable Allow Mods and use Wheel Tuning 1.8.0 on both PCs.";
                action.Text = "Play in Steam";
            }
            catch (Exception error)
            {
                if (PermissionDenied(error) && !IsElevated())
                {
                    needsAdmin = true;
                    status.Text = "Windows requires administrator permission to write to this game folder.";
                    detail.Text = "Choose Continue as admin to reopen setup for this folder.";
                    action.Text = "Continue as admin";
                }
                else
                {
                    status.Text = "Setup could not finish.";
                    MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            finally
            {
                working = false;
                progress.Visible = false;
                browse.Enabled = !complete;
                action.Enabled = close.Enabled = true;
            }
        }

        private static bool PermissionDenied(Exception error)
        {
            for (Exception cause = error; cause != null; cause = cause.InnerException)
                if (cause is UnauthorizedAccessException || (cause.HResult & 0xffff) == 5) return true;
            return false;
        }

        private static bool IsElevated()
        {
            using (var identity = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        private void ReopenElevated()
        {
            try
            {
                string canonical = Path.GetFullPath(path.Text).TrimEnd(Path.DirectorySeparatorChar);
                var start = new ProcessStartInfo(Application.ExecutablePath) {
                    UseShellExecute = true, Verb = "runas", Arguments = "--folder \"" + canonical + "\""
                };
                Process.Start(start);
                Close();
            }
            catch (Win32Exception e)
            {
                if (e.NativeErrorCode != 1223)
                    MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }
}
