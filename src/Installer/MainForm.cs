using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace VRoidTreesHateYou.Installer
{
    /// <summary>The setup window: pick the game, install/uninstall, and manage avatars.</summary>
    public sealed class MainForm : Form
    {
        private readonly TextBox _gameDir = new TextBox { ReadOnly = true, Dock = DockStyle.Fill };
        private readonly Button _browse = new Button { Text = "Change…", AutoSize = true };
        private readonly Label _gameStatus = new Label { AutoSize = true, Dock = DockStyle.Fill };
        private readonly Label _modStatus = new Label { AutoSize = true, Dock = DockStyle.Fill };
        private readonly Button _install = new Button { Text = "Install", AutoSize = true, MinimumSize = new Size(140, 0) };
        private readonly Button _uninstall = new Button { Text = "Uninstall", AutoSize = true, MinimumSize = new Size(110, 0) };
        private readonly ListBox _avatars = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        private readonly Button _addAvatar = new Button { Text = "Add avatar (.vrm)…", AutoSize = true, Dock = DockStyle.Fill };
        private readonly Button _useAvatar = new Button { Text = "Use selected", AutoSize = true, Dock = DockStyle.Fill };
        private readonly Button _removeAvatar = new Button { Text = "Remove", AutoSize = true, Dock = DockStyle.Fill };
        private readonly Button _openFolder = new Button { Text = "Open folder", AutoSize = true, Dock = DockStyle.Fill };
        private readonly Label _avatarHint = new Label { AutoSize = true, Dock = DockStyle.Fill, ForeColor = SystemColors.GrayText };
        private readonly Label _message = new Label { AutoSize = true, Dock = DockStyle.Fill };
        private GroupBox _avatarGroup;

        private string GameDir => _gameDir.Text;

        public MainForm(string initialGameDir)
        {
            Text = "VRoid Avatar for Trees Hate You – Setup";
            StartPosition = FormStartPosition.CenterScreen;
            AllowDrop = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BuildLayout();

            _browse.Click += (_, __) => ChooseGameFolder();
            _install.Click += (_, __) => Run(DoInstall);
            _uninstall.Click += (_, __) => Run(DoUninstall);
            _addAvatar.Click += (_, __) => ChooseAvatar();
            _useAvatar.Click += (_, __) => Run(UseSelected);
            _removeAvatar.Click += (_, __) => Run(RemoveSelected);
            _openFolder.Click += (_, __) => OpenAvatarsFolder();
            _avatars.DoubleClick += (_, __) => Run(UseSelected);
            _avatars.SelectedIndexChanged += (_, __) => UpdateButtons();
            DragEnter += (_, e) => e.Effect = DraggedVrms(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
            DragDrop += (_, e) => Run(() => AddAvatars(DraggedVrms(e)));

            string dir = InstallerCore.IsGameDir(initialGameDir) ? initialGameDir : InstallerCore.FindGame();
            _gameDir.Text = dir ?? "";
            _gameStatus.Text = dir == null
                ? "Trees Hate You was not found in your Steam libraries. Click \"Change…\" and select the game folder."
                : (InstallerCore.IsGameDir(initialGameDir) ? "Game folder selected." : "Found automatically through Steam.");
            RefreshState();
            Shown += (_, __) => ActiveControl = _install.Enabled ? (Control)_install : _browse;
        }

        // ------------------------------------------------------------------ layout

        private void BuildLayout()
        {
            // Fixed layout in 96-DPI units; Windows scales it for high-DPI screens (AutoScaleMode.Dpi).
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9F);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            ClientSize = new Size(640, 560);

            var title = new Label
            {
                Text = "Play Trees Hate You as your VRoid avatar",
                Font = new Font("Segoe UI", 14F, FontStyle.Bold),
                Bounds = new Rectangle(16, 12, 608, 32),
            };
            var subtitle = new Label
            {
                Text = "Your avatar keeps its own proportions, plays the game's animations and is resized to the game character's height.",
                ForeColor = SystemColors.GrayText,
                Bounds = new Rectangle(18, 46, 604, 36),
            };

            // 1. game folder
            var gameGroup = new GroupBox { Text = "1.  Game folder", Bounds = new Rectangle(16, 86, 608, 88) };
            Place(_gameDir, 12, 26, 474, 24);
            Place(_browse, 494, 24, 102, 28);
            Place(_gameStatus, 12, 56, 584, 22);
            gameGroup.Controls.AddRange(new Control[] { _gameDir, _browse, _gameStatus });

            // 2. install
            var installGroup = new GroupBox { Text = "2.  Install the mod", Bounds = new Rectangle(16, 182, 608, 96) };
            Place(_modStatus, 12, 24, 584, 22);
            Place(_install, 12, 52, 150, 32);
            Place(_uninstall, 170, 52, 110, 32);
            installGroup.Controls.AddRange(new Control[] { _modStatus, _install, _uninstall });

            // 3. avatars
            _avatarGroup = new GroupBox { Text = "3.  Your avatar", Bounds = new Rectangle(16, 286, 608, 214) };
            Place(_avatars, 12, 26, 424, 136);
            int y = 26;
            foreach (var b in new[] { _addAvatar, _useAvatar, _removeAvatar, _openFolder })
            {
                Place(b, 446, y, 150, 30);
                y += 36;
            }
            Place(_avatarHint, 12, 168, 584, 38);
            _avatarGroup.Controls.AddRange(new Control[] { _avatars, _addAvatar, _useAvatar, _removeAvatar, _openFolder, _avatarHint });

            // footer
            Place(_message, 18, 508, 500, 44);
            var close = new Button { Text = "Close", Bounds = new Rectangle(534, 514, 90, 32) };
            close.Click += (_, __) => Close();
            CancelButton = close;

            Controls.AddRange(new Control[] { title, subtitle, gameGroup, installGroup, _avatarGroup, _message, close });
            ResumeLayout(false);
        }

        private static void Place(Control c, int x, int y, int w, int h)
        {
            c.AutoSize = false;
            c.Dock = DockStyle.None;
            c.MinimumSize = Size.Empty;
            c.Bounds = new Rectangle(x, y, w, h);
        }

        // ------------------------------------------------------------------ state

        private void RefreshState()
        {
            bool game = InstallerCore.IsGameDir(GameDir);
            bool mod = game && InstallerCore.IsModInstalled(GameDir);
            string installed = mod ? InstallerCore.InstalledVersion(GameDir) : null;
            string bundled = InstallerCore.BundledVersion;

            if (!game) _modStatus.Text = "Select the game folder first.";
            else if (!mod) _modStatus.Text = "Not installed yet. Click Install (this also installs the BepInEx mod loader).";
            else if (installed != bundled) _modStatus.Text = $"Installed (version {installed}). Click Update to install version {bundled}.";
            else _modStatus.Text = $"Installed and up to date (version {installed}).";
            _install.Text = mod ? (installed != bundled ? "Update" : "Reinstall") : "Install";

            string active = mod ? InstallerCore.GetActiveAvatar(GameDir) : null;
            _avatars.BeginUpdate();
            _avatars.Items.Clear();
            if (mod)
                foreach (var f in InstallerCore.ListAvatars(GameDir))
                {
                    string name = Path.GetFileName(f);
                    _avatars.Items.Add(new AvatarItem(name, string.Equals(name, active, StringComparison.OrdinalIgnoreCase)));
                }
            _avatars.EndUpdate();

            _avatarGroup.Enabled = mod;
            if (!mod) _avatarHint.Text = "Install the mod first, then add the .vrm you exported from VRoid Studio.";
            else if (_avatars.Items.Count == 0) _avatarHint.Text = "No avatar yet: click \"Add avatar\" (or drop a .vrm file on this window). In VRoid Studio use Export → Export as VRM.";
            else _avatarHint.Text = "★ = used in game. Start the game from Steam. In game: F7 avatar on/off, F8 next avatar.";
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            bool game = InstallerCore.IsGameDir(GameDir);
            _install.Enabled = game;
            _uninstall.Enabled = game && (InstallerCore.IsModInstalled(GameDir) || InstallerCore.IsBepInExInstalled(GameDir));
            bool selected = _avatars.SelectedItem != null;
            _useAvatar.Enabled = selected && !((AvatarItem)_avatars.SelectedItem).Active;
            _removeAvatar.Enabled = selected;
        }

        private sealed class AvatarItem
        {
            public readonly string Name;
            public readonly bool Active;
            public AvatarItem(string name, bool active) { Name = name; Active = active; }
            public override string ToString() => (Active ? "★  " : "     ") + Path.GetFileNameWithoutExtension(Name) + (Active ? "   (in use)" : "");
        }

        // ------------------------------------------------------------------ actions

        private void Run(Action action)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                action();
            }
            catch (UnauthorizedAccessException)
            {
                OfferElevation();
            }
            catch (IOException e) when (e.HResult == unchecked((int)0x80070020)) // file in use
            {
                Show("A file is in use. Close Trees Hate You and try again.", true);
            }
            catch (Exception e)
            {
                Show("Something went wrong: " + e.Message, true);
            }
            finally
            {
                Cursor = Cursors.Default;
                RefreshState();
            }
        }

        private void Show(string text, bool error = false)
        {
            _message.ForeColor = error ? Color.Firebrick : Color.DarkGreen;
            _message.Text = text;
        }

        private bool EnsureGameClosed()
        {
            if (!InstallerCore.IsGameRunning(GameDir)) return true;
            MessageBox.Show(this, "Trees Hate You is running. Please close the game first.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        private void DoInstall()
        {
            if (!EnsureGameClosed()) return;
            string result = InstallerCore.Install(GameDir);
            if (InstallerCore.ListAvatars(GameDir).Count == 0)
            {
                Show(result + " Now add your avatar.");
                RefreshState();
                ChooseAvatar();
            }
            else Show(result + " Start the game from Steam.");
        }

        private void DoUninstall()
        {
            if (!EnsureGameClosed()) return;
            if (MessageBox.Show(this, "Remove the VRoid avatar mod from Trees Hate You?\n\nYour .vrm files will be copied to:\n" + InstallerCore.BackupDir,
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Show(InstallerCore.Uninstall(GameDir));
        }

        private void ChooseGameFolder()
        {
            using (var dlg = new FolderBrowserDialog
            {
                Description = "Select the Trees Hate You folder (in Steam: right-click the game → Manage → Browse local files).",
                ShowNewFolderButton = false,
                SelectedPath = Directory.Exists(GameDir) ? GameDir : "",
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                if (!InstallerCore.IsGameDir(dlg.SelectedPath))
                {
                    MessageBox.Show(this, "That doesn't look like the game folder. Pick the folder that contains the game's .exe and a folder ending in \"_Data\".",
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                _gameDir.Text = dlg.SelectedPath;
                _gameStatus.Text = "Game folder selected.";
                Show("");
                RefreshState();
            }
        }

        private void ChooseAvatar()
        {
            using (var ofd = new OpenFileDialog
            {
                Title = "Choose your VRoid avatar",
                Filter = "VRM avatar (*.vrm)|*.vrm|All files (*.*)|*.*",
                Multiselect = true,
            })
            {
                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                Run(() => AddAvatars(ofd.FileNames));
            }
        }

        private void AddAvatars(string[] files)
        {
            if (!InstallerCore.IsModInstalled(GameDir)) InstallerCore.Install(GameDir);
            var bad = files.Where(f => !InstallerCore.LooksLikeVrm(f)).ToArray();
            var good = files.Except(bad).ToArray();
            foreach (var f in good) InstallerCore.AddAvatar(GameDir, f);
            if (bad.Length > 0)
                Show("Not a VRM file: " + string.Join(", ", bad.Select(Path.GetFileName)) + ". Export from VRoid Studio with Export → Export as VRM.", true);
            else if (good.Length > 0)
                Show("Added " + Path.GetFileNameWithoutExtension(good.Last()) + ". It will be used next time you start the game.");
        }

        private void UseSelected()
        {
            if (!(_avatars.SelectedItem is AvatarItem item)) return;
            InstallerCore.SetActiveAvatar(GameDir, item.Name);
            Show(Path.GetFileNameWithoutExtension(item.Name) + " will be used next time you start the game (or press F8 in game).");
        }

        private void RemoveSelected()
        {
            if (!(_avatars.SelectedItem is AvatarItem item)) return;
            if (MessageBox.Show(this, "Remove " + Path.GetFileNameWithoutExtension(item.Name) + " from the game?\n(Your original file is not touched.)",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            InstallerCore.RemoveAvatar(GameDir, item.Name);
            Show("Removed " + Path.GetFileNameWithoutExtension(item.Name) + ".");
        }

        private void OpenAvatarsFolder()
        {
            string dir = InstallerCore.AvatarsDir(GameDir);
            if (Directory.Exists(dir)) Process.Start("explorer.exe", "\"" + dir + "\"");
        }

        private static string[] DraggedVrms(DragEventArgs e)
        {
            if (!(e.Data.GetData(DataFormats.FileDrop) is string[] files)) return new string[0];
            return files.Where(f => f.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase)).ToArray();
        }

        /// <summary>The game folder is write-protected (e.g. under Program Files): restart elevated.</summary>
        private void OfferElevation()
        {
            if (MessageBox.Show(this, "Windows didn't allow changes to the game folder. Restart setup with administrator rights?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            try
            {
                Process.Start(new ProcessStartInfo(Application.ExecutablePath, "\"--game=" + GameDir + "\"") { UseShellExecute = true, Verb = "runas" });
                Close();
            }
            catch (System.ComponentModel.Win32Exception)
            {
                Show("Administrator rights were not granted.", true);
            }
        }
    }
}
