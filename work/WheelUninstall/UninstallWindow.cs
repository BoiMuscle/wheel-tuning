using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Wheel Tuning Uninstaller")]
[assembly: AssemblyDescription("Remove Wheel Tuning from over the hill on Windows")]
[assembly: AssemblyProduct("Wheel Tuning")]
[assembly: AssemblyVersion("1.9.2.0")]
[assembly: AssemblyFileVersion("1.9.2.0")]

namespace WheelSetup
{
    internal static class UninstallProgram
    {
        [STAThread]
        private static void Main(string[] args)
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string folder = args.Length == 2 && args[0] == "--folder" ? args[1] : null;
            Application.Run(new UninstallWindow(folder));
        }
    }

    internal sealed class UninstallWindow : Form
    {
        private static readonly Color Ink = Color.FromArgb(26, 44, 46);
        private static readonly Color Muted = Color.FromArgb(71, 92, 89);
        private static readonly Color Rule = Color.FromArgb(209, 215, 205);
        private readonly TextBox path = new TextBox();
        private readonly CheckBox eraseData = new CheckBox();
        private readonly CheckBox eraseLoader = new CheckBox();
        private readonly Button browse = new Button(), retry = new Button(), remove = new Button(), close = new Button();
        private readonly Label note = new Label(), status = new Label();
        private bool scanning, working, adjustSelection, needsAdmin, finished;
        private UninstallCore.Preview preview;

        internal UninstallWindow(string initial)
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Wheel Tuning Uninstaller";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("Segoe UI", 10);
            ForeColor = Ink;
            BackColor = Color.FromArgb(248, 247, 241);
            ClientSize = new Size(594, 476);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            PutText(new Label(), "Uninstall Wheel Tuning", 23, true, 24, 18, 546, 47);
            PutText(new Label(), "over the hill   /   Windows Steam edition", 10, false, 28, 66, 536, 24);
            Line(103);
            PutText(new Label(), "Game folder", 10, true, 28, 118, 300, 24);
            path.SetBounds(29, 145, 435, 27);
            path.ReadOnly = true;
            path.BackColor = Color.White;
            path.BorderStyle = BorderStyle.FixedSingle;
            path.AccessibleName = "Game folder";
            Controls.Add(path);
            ButtonAt(browse, "Browse…", 473, 140, 92, false);
            browse.Click += Browse;

            PutText(new Label(), "Remove the mod and its installer backups.", 11, true, 28, 191, 534, 27);
            CheckAt(eraseData, "Delete all saved wheel setups and the tire traction setting", 224);
            eraseData.Checked = true;
            CheckAt(eraseLoader, "Also remove MelonLoader 0.7.3 and its game-local runtime", 256);
            PutText(note, "", 9, false, 52, 291, 509, 51);
            PutText(status, "", 10, true, 28, 347, 536, 60);
            Line(416);
            ButtonAt(retry, "Refresh", 29, 430, 92, false);
            ButtonAt(close, "Close", 325, 430, 92, false);
            ButtonAt(remove, "Uninstall", 428, 430, 137, true);
            retry.Click += delegate { RefreshPreview(); };
            close.Click += delegate { Close(); };
            remove.Click += RemoveClicked;
            remove.Enabled = eraseLoader.Enabled = eraseData.Enabled = retry.Enabled = browse.Enabled = false;
            eraseData.CheckedChanged += Changed;
            eraseLoader.CheckedChanged += Changed;
            CancelButton = close;
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (working && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            };
            Shown += async delegate {
                status.Text = "Looking for your Steam game folder…";
                string selected = initial;
                if (string.IsNullOrWhiteSpace(selected))
                {
                    try { selected = await Task.Run(() => SteamGame.Find()); }
                    catch { selected = null; }
                }
                if (!IsDisposed) { path.Text = selected ?? ""; RefreshPreview(); }
            };
            ResumeLayout(false);
            PerformLayout();
        }

        private void Line(int y)
        {
            Controls.Add(new Panel { BackColor = Rule, Bounds = new Rectangle(0, y, 594, 1) });
        }

        private void PutText(Label label, string value, float size, bool bold, int x, int y, int w, int h)
        {
            label.Text = value;
            label.Bounds = new Rectangle(x, y, w, h);
            label.ForeColor = bold ? Ink : Muted;
            label.UseMnemonic = false;
            label.Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
            Controls.Add(label);
        }

        private void CheckAt(CheckBox box, string caption, int y)
        {
            box.Text = caption;
            box.SetBounds(30, y, 535, 27);
            Controls.Add(box);
        }

        private void ButtonAt(Button button, string caption, int x, int y, int width, bool primary)
        {
            button.Text = caption;
            button.SetBounds(x, y, width, 34);
            button.FlatStyle = FlatStyle.Flat;
            button.UseVisualStyleBackColor = false;
            button.BackColor = primary ? Color.FromArgb(133, 57, 40) : Color.White;
            button.ForeColor = primary ? Color.White : Ink;
            button.FlatAppearance.BorderColor = primary ? button.BackColor : Rule;
            button.Cursor = Cursors.Hand;
            Controls.Add(button);
        }

        private void Changed(object sender, EventArgs e)
        {
            if (!adjustSelection) RefreshPreview();
        }

        private void SetButtons()
        {
            bool ready = !scanning && !working && !finished;
            browse.Enabled = retry.Enabled = ready;
            eraseData.Enabled = ready && preview != null;
            eraseLoader.Enabled = eraseData.Enabled && preview.CanRemoveLoader;
            remove.Enabled = ready && preview != null && preview.FileCount > 0;
            close.Enabled = !working;
        }

        private async void RefreshPreview()
        {
            if (scanning || working || finished) return;
            preview = null;
            needsAdmin = false;
            remove.Text = "Uninstall";
            scanning = true;
            SetButtons();
            note.Text = "";
            status.Text = "Checking the selected game folder…";
            string game = path.Text;
            bool data = eraseData.Checked, loader = eraseLoader.Checked;
            try
            {
                if (string.IsNullOrWhiteSpace(game))
                    throw new InvalidOperationException("Choose Browse and select over the hill.exe.");
                var result = await Task.Run(() => UninstallCore.Inspect(game, data, loader));
                if (IsDisposed) return;
                preview = result;
                if (!result.CanRemoveLoader && eraseLoader.Checked)
                {
                    adjustSelection = true;
                    try { eraseLoader.Checked = false; } finally { adjustSelection = false; }
                }
                note.Text = result.LoaderNote;
                status.Text = result.Summary;
            }
            catch (Exception ex) { if (!IsDisposed) status.Text = ex.Message; }
            finally { scanning = false; if (!IsDisposed) SetButtons(); }
        }

        private void Browse(object sender, EventArgs e)
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "Choose over the hill.exe";
                dialog.Filter = "over the hill (over the hill.exe)|over the hill.exe";
                if (Directory.Exists(path.Text)) dialog.InitialDirectory = path.Text;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                adjustSelection = true;
                try { eraseLoader.Checked = false; } finally { adjustSelection = false; }
                path.Text = Path.GetDirectoryName(dialog.FileName);
                RefreshPreview();
            }
        }

        private async void RemoveClicked(object sender, EventArgs e)
        {
            if (working || scanning || preview == null || preview.FileCount == 0) return;
            if (needsAdmin) { ReopenElevated(); return; }
            string game = path.Text;
            bool data = eraseData.Checked, loader = eraseLoader.Checked;
            working = true;
            SetButtons();
            try
            {
                status.Text = "Removing the selected files…";
                var progress = new Progress<string>(msg => { if (working) status.Text = msg; });
                await Task.Run(() => UninstallCore.Remove(game, data, loader, ((IProgress<string>)progress).Report));
                status.Text = "Removal complete.";
                finished = true;
                remove.Visible = retry.Visible = false;
                close.SetBounds(remove.Left, remove.Top, remove.Width, remove.Height);
                close.Text = "Done";
            }
            catch (Exception ex)
            {
                if (AccessDenied(ex) && !Elevated())
                {
                    needsAdmin = true;
                    remove.Text = "Continue as admin";
                    status.Text = "Windows requires administrator permission. Reopen the uninstaller and review the selection again.";
                }
                else
                {
                    status.Text = "Removal stopped. Select Refresh to check which files remain.";
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    preview = null;
                }
            }
            finally { working = false; SetButtons(); }
        }

        private static bool Elevated()
        {
            using (var identity = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        private static bool AccessDenied(Exception error)
        {
            for (var cause = error; cause != null; cause = cause.InnerException)
                if (cause is UnauthorizedAccessException || (cause.HResult & 0xffff) == 5) return true;
            return false;
        }

        private void ReopenElevated()
        {
            try
            {
                string selected = Path.GetFullPath(path.Text).TrimEnd('\\');
                Process.Start(new ProcessStartInfo(Application.ExecutablePath) {
                    UseShellExecute = true, Verb = "runas", Arguments = "--folder \"" + selected + "\""
                });
                Close();
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode != 1223)
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }
}
