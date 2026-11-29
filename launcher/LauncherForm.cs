using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace GTAAdvanceLauncher
{
    internal sealed class LauncherForm : Form
    {
        private static readonly Color Accent = Color.FromArgb(248, 208, 16);
        private static readonly Color Card   = Color.FromArgb(16, 16, 20);
        private static readonly Color Field  = Color.FromArgb(34, 34, 40);
        private static readonly Color Ink    = Color.FromArgb(236, 234, 226);
        private static readonly Color Dim    = Color.FromArgb(160, 160, 152);
        private static readonly Color Good   = Color.FromArgb(120, 210, 110);
        private static readonly Color Bad    = Color.FromArgb(240, 110, 90);

        private readonly float _s;
        private readonly MapScene _scene;
        private readonly Panel _card, _updateBox;
        private readonly Label _romState, _biosState, _versionLabel, _updateState;
        private readonly TextBox _name, _server;
        private readonly ComboBox _screen;
        private readonly CheckBox _smooth;
        private readonly Button _play, _check, _update;
        private readonly ProgressBar _progress;
        private readonly IniFile _online = new IniFile("gta_online.ini");
        private readonly IniFile _pc = new IniFile("gta_pc.ini");
        private Updater.Release _latest;
        private bool _busy;

        private int P(int v) => (int)Math.Round(v * _s);

        public LauncherForm()
        {
            using (var g = CreateGraphics()) _s = g.DpiX / 96f;
            AutoScaleMode = AutoScaleMode.None;
            Text = "GTA Advance Online";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(P(960), P(620));
            BackColor = Color.Black;
            Font = new Font("Segoe UI", 9.75f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            _scene = new MapScene(_s) { Dock = DockStyle.Fill };
            _scene.PaintOver = PaintOver;
            Controls.Add(_scene);

            // ── the settings card ────────────────────────────────────────────
            _card = new Panel { BackColor = Card, Location = new Point(P(28), P(188)), Size = new Size(P(400), P(410)) };
            _card.Paint += (s, e) => { using (var b = new SolidBrush(Accent)) e.Graphics.FillRectangle(b, 0, 0, _card.Width, P(3)); };
            _scene.Controls.Add(_card);

            Header(_card, "GAME FILES", 16);
            Caption(_card, "Cartridge ROM", 44);
            _romState = Caption(_card, "", 44, 128, 150);
            AddButton(_card, "Choose...", new Rectangle(300, 39, 82, 28), (s, e) => PickRom());
            Caption(_card, "GBA BIOS", 78);
            _biosState = Caption(_card, "", 78, 128, 150);
            AddButton(_card, "Choose...", new Rectangle(300, 73, 82, 28), (s, e) => PickBios());

            Header(_card, "ONLINE", 120);
            Caption(_card, "Your name", 148);
            _name = AddText(_card, 144, 15);
            _name.Text = _online.Get("name", "Player");
            Caption(_card, "Room server", 182);
            _server = AddText(_card, 178, 120);
            _server.Text = _online.Get("server", GameFiles.DefaultServer);

            Header(_card, "DISPLAY", 224);
            Caption(_card, "Screen", 252);
            _screen = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Field, ForeColor = Ink,
                Location = new Point(P(128), P(248)), Width = P(254),
            };
            _screen.Items.AddRange(new object[] { "Window", "Borderless fullscreen", "Exclusive fullscreen" });
            _screen.SelectedIndex = Math.Max(0, Math.Min(2, _pc.GetInt("fullscreen", 1)));
            _card.Controls.Add(_screen);
            _smooth = new CheckBox
            {
                Text = "Smooth motion", Checked = _pc.GetInt("smooth_motion", 1) != 0, ForeColor = Ink, BackColor = Card,
                FlatStyle = FlatStyle.Flat, Location = new Point(P(18), P(282)), AutoSize = true,
            };
            _card.Controls.Add(_smooth);
            var note = Caption(_card, "Shows the steps between the game's 15 ticks a second. Turning it off " +
                                      "removes about 1/12 s of delay, which helps online.", 308, 18, 364);
            note.ForeColor = Dim;
            note.Font = new Font("Segoe UI", 8.5f);
            note.Height = P(36);

            _play = AddButton(_card, "PLAY", new Rectangle(18, 350, 364, 46), (s, e) => Play());
            _play.BackColor = Accent;
            _play.ForeColor = Color.Black;
            _play.Font = new Font("Segoe UI", 14f, FontStyle.Bold);
            _play.FlatAppearance.BorderColor = Accent;

            // ── updates ─────────────────────────────────────────────────────
            _updateBox = new Panel { BackColor = Card, Size = new Size(P(340), P(116)) };
            _updateBox.Location = new Point(ClientSize.Width - _updateBox.Width - P(28), ClientSize.Height - _updateBox.Height - P(22));
            _updateBox.Paint += (s, e) => { using (var b = new SolidBrush(Accent)) e.Graphics.FillRectangle(b, 0, 0, _updateBox.Width, P(3)); };
            _scene.Controls.Add(_updateBox);
            string local = Updater.LocalVersion;
            _versionLabel = Caption(_updateBox, local == null ? "Version: own build" : "Version " + local, 14, 16, 310);
            _versionLabel.Font = new Font("Segoe UI Semibold", 10f);
            _updateState = Caption(_updateBox, "", 38, 16, 310);
            _updateState.ForeColor = Dim;
            _updateState.Height = P(36);
            _progress = new ProgressBar { Location = new Point(P(16), P(44)), Size = new Size(P(308), P(16)), Visible = false, Maximum = 1000 };
            _updateBox.Controls.Add(_progress);
            _check  = AddButton(_updateBox, "Check for updates", new Rectangle(16, 76, 150, 28), async (s, e) => await Check(true));
            _update = AddButton(_updateBox, "Update", new Rectangle(174, 76, 150, 28), async (s, e) => await ApplyUpdate());
            _update.Enabled = false;

            RefreshFiles();
            Shown += async (s, e) => { _scene.Start(); await Check(false); };
            FormClosing += (s, e) => SaveSettings();
        }

        // ── small builders ──────────────────────────────────────────────────
        private Label Header(Control parent, string text, int y)
        {
            var l = Caption(parent, text, y);
            l.ForeColor = Accent;
            l.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            return l;
        }

        private Label Caption(Control parent, string text, int y, int x = 18, int w = 110)
        {
            var l = new Label { Text = text, Location = new Point(P(x), P(y)), Size = new Size(P(w), P(22)), ForeColor = Ink, BackColor = parent.BackColor };
            parent.Controls.Add(l);
            return l;
        }

        private TextBox AddText(Control parent, int y, int max)
        {
            var t = new TextBox
            {
                Location = new Point(P(128), P(y)), Width = P(254), MaxLength = max,
                BackColor = Field, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle,
            };
            parent.Controls.Add(t);
            return t;
        }

        private Button AddButton(Control parent, string text, Rectangle at, EventHandler click)
        {
            var b = new Button
            {
                Text = text, Location = new Point(P(at.X), P(at.Y)), Size = new Size(P(at.Width), P(at.Height)),
                FlatStyle = FlatStyle.Flat, BackColor = Field, ForeColor = Ink, UseVisualStyleBackColor = false,
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(80, 80, 86);
            b.Click += click;
            parent.Controls.Add(b);
            return b;
        }

        private void PaintOver(Graphics g)
        {
            if (_scene.Logo != null)
                g.DrawImage(_scene.Logo, new Rectangle(P(40), P(8), P(172), P(176)));
            using (var f = new Font("Segoe UI", 8.5f))
            {
                const string credit = "Map by ste97";
                var size = g.MeasureString(credit, f);
                float x = ClientSize.Width - P(28) - size.Width, y = _updateBox.Top - size.Height - P(6);
                using (var sh = new SolidBrush(Color.FromArgb(200, 0, 0, 0))) g.DrawString(credit, f, sh, x + 1, y + 1);
                using (var b = new SolidBrush(Color.FromArgb(220, 236, 234, 226))) g.DrawString(credit, f, b, x, y);
            }
        }

        // ── ROM and BIOS ───────────────────────────────────────────────────
        private void RefreshFiles()
        {
            bool rom = GameFiles.RomReady(), bios = GameFiles.BiosReady();
            _romState.Text = rom ? "Ready" : "Not chosen yet";
            _romState.ForeColor = rom ? Good : Bad;
            _biosState.Text = bios ? "Ready" : "Not chosen yet";
            _biosState.ForeColor = bios ? Good : Bad;
        }

        private bool PickRom()
        {
            using (var d = new OpenFileDialog
            {
                Title = "Choose your Grand Theft Auto Advance (USA) cartridge dump",
                Filter = "GBA ROM (*.gba;*.zip)|*.gba;*.zip|All files (*.*)|*.*",
            })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return false;
                string err = GameFiles.InstallRom(d.FileName);
                RefreshFiles();
                if (err != null) { MessageBox.Show(this, err, "Cartridge ROM", MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
                return true;
            }
        }

        private bool PickBios()
        {
            using (var d = new OpenFileDialog
            {
                Title = "Choose your GBA BIOS dump (gba_bios.bin)",
                Filter = "GBA BIOS (*.bin)|*.bin|All files (*.*)|*.*",
            })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return false;
                string err = GameFiles.InstallBios(d.FileName);
                RefreshFiles();
                if (err != null) { MessageBox.Show(this, err, "GBA BIOS", MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
                return true;
            }
        }

        // ── settings and play ──────────────────────────────────────────────
        private void SaveSettings()
        {
            string name = new string(_name.Text.Where(c => c >= ' ' && c < 127).ToArray()).Trim();
            _online.Set("name", name.Length > 0 ? name : "Player");
            string server = _server.Text.Trim();
            _online.Set("server", server.Length > 0 ? server : GameFiles.DefaultServer);
            _online.Save();
            _pc.Set("fullscreen", _screen.SelectedIndex.ToString());
            _pc.Set("smooth_motion", _smooth.Checked ? "1" : "0");
            _pc.Save();
        }

        private static bool GameRunning()
        {
            string exe = Path.GetFullPath(Path.Combine(GameFiles.Dir, GameFiles.GameExe));
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(GameFiles.GameExe)))
            {
                try { if (string.Equals(p.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase)) return true; }
                catch { return true; }  // cannot look inside: assume it is ours
            }
            return false;
        }

        private void Play()
        {
            if (_busy) return;
            if (!GameFiles.RomReady() && !PickRom()) return;
            if (!GameFiles.BiosReady() && !PickBios()) return;
            string exe = Path.Combine(GameFiles.Dir, GameFiles.GameExe);
            if (!File.Exists(exe))
            {
                MessageBox.Show(this, "The game is missing from this folder (" + GameFiles.GameExe + "). Press Update to download it.",
                                "GTA Advance", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            SaveSettings();
            try
            {
                Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = GameFiles.Dir, UseShellExecute = false });
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not start the game: " + ex.Message, "GTA Advance", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ── updates ────────────────────────────────────────────────────────
        private async System.Threading.Tasks.Task Check(bool userAsked)
        {
            if (_busy) return;
            _busy = true;
            _check.Enabled = false;
            _updateState.Text = "Checking for updates...";
            try
            {
                _latest = await Updater.LatestAsync();
                if (_latest == null) _updateState.Text = "No builds have been published yet.";
                else if (Updater.IsNewer(_latest))
                {
                    _updateState.Text = (Updater.LocalVersion == null ? "Latest build: " : "Update available: ") + _latest.Tag;
                    _updateState.ForeColor = Accent;
                    _update.Enabled = true;
                    _update.Text = "Update to " + _latest.Tag;
                    _update.BackColor = Accent;
                    _update.ForeColor = Color.Black;
                }
                else
                {
                    _updateState.Text = "Up to date.";
                    _updateState.ForeColor = Dim;
                }
            }
            catch (Exception ex)
            {
                _updateState.Text = "Could not check for updates" + (userAsked ? ": " + ex.Message : ".");
                _updateState.ForeColor = Dim;
            }
            finally
            {
                _busy = false;
                _check.Enabled = true;
            }
        }

        private async System.Threading.Tasks.Task ApplyUpdate()
        {
            if (_busy || _latest == null) return;
            if (GameRunning())
            {
                MessageBox.Show(this, "Close the game first, then press Update again.", "Update", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _busy = true;
            _check.Enabled = _update.Enabled = _play.Enabled = false;
            _updateState.Visible = false;
            _progress.Visible = true;
            _progress.Value = 0;
            try
            {
                var progress = new Progress<double>(v => _progress.Value = (int)(Math.Max(0, Math.Min(1, v)) * 1000));
                bool restart = await Updater.ApplyAsync(_latest, progress);
                SaveSettings();
                if (restart)
                {
                    Process.Start(new ProcessStartInfo(Path.Combine(GameFiles.Dir, Updater.LauncherExe)) { WorkingDirectory = GameFiles.Dir, UseShellExecute = false });
                    Close();
                    return;
                }
                _progress.Visible = false;
                _updateState.Visible = true;
                _versionLabel.Text = "Version " + (Updater.LocalVersion ?? _latest.Tag);
                _updateState.Text = "Updated to " + _latest.Tag + ".";
                _updateState.ForeColor = Good;
                _update.Text = "Update";
                _update.BackColor = Field;
                _update.ForeColor = Ink;
            }
            catch (Exception ex)
            {
                _progress.Visible = false;
                _updateState.Visible = true;
                _updateState.Text = "Update failed: " + ex.Message;
                _updateState.ForeColor = Bad;
                _update.Enabled = true;
            }
            finally
            {
                _busy = false;
                _check.Enabled = _play.Enabled = true;
            }
        }
    }

    /// <summary>The background: ste97's map of the three islands drifting slowly
    /// past under a dark wash.</summary>
    internal sealed class MapScene : Control
    {
        private readonly Timer _timer = new Timer { Interval = 33 };
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Bitmap _map;
        private Bitmap _shade;
        public readonly Image Logo;
        public Action<Graphics> PaintOver;

        public MapScene(float scale)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Black;
            Logo = LoadResource("logo.png");
            using (var src = LoadResource("map.png"))
            {
                // Pixel-art map: scale it whole with nearest neighbour, darkened
                // once here rather than on every frame.
                int k = Math.Max(2, (int)Math.Round(2 * scale));
                _map = new Bitmap(src.Width * k, src.Height * k, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(_map))
                using (var ia = new ImageAttributes())
                {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    var m = new ColorMatrix(new[]
                    {
                        new[] { 0.62f, 0, 0, 0, 0 }, new[] { 0, 0.56f, 0, 0, 0 }, new[] { 0, 0, 0.62f, 0, 0 },
                        new[] { 0, 0, 0, 1f, 0 },    new[] { 0, 0, 0, 0, 1f },
                    });
                    ia.SetColorMatrix(m);
                    g.DrawImage(src, new Rectangle(0, 0, _map.Width, _map.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                }
            }
            _timer.Tick += (s, e) => Invalidate();
        }

        private static Image LoadResource(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                return s == null ? null : new Bitmap(Image.FromStream(s));
        }

        public void Start() { _timer.Start(); }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            _shade?.Dispose();
            _shade = null;
        }

        private Bitmap Shade()
        {
            if (_shade != null || Width <= 0 || Height <= 0) return _shade;
            _shade = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(_shade))
            {
                var r = new Rectangle(0, 0, Width, Height);
                using (var b = new LinearGradientBrush(r, Color.FromArgb(215, 0, 0, 0), Color.FromArgb(40, 0, 0, 0), LinearGradientMode.Horizontal))
                {
                    var blend = new Blend { Positions = new[] { 0f, 0.5f, 1f }, Factors = new[] { 0f, 0.8f, 1f } };
                    b.Blend = blend;
                    g.FillRectangle(b, r);
                }
                using (var b = new LinearGradientBrush(new Rectangle(0, Height / 2, Width, Height / 2 + 1),
                                                       Color.FromArgb(0, 0, 0, 0), Color.FromArgb(150, 0, 0, 0), LinearGradientMode.Vertical))
                    g.FillRectangle(b, 0, Height / 2 + 1, Width, Height / 2);
            }
            return _shade;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.CompositingQuality = CompositingQuality.HighSpeed;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            double t = _clock.Elapsed.TotalSeconds;
            // A slow loop over the whole map: two sines at unrelated rates, so
            // the path takes minutes to repeat.
            double ax = Math.Max(0, _map.Width - Width) / 2.0, ay = Math.Max(0, _map.Height - Height) / 2.0;
            int x = (int)Math.Round(ax + ax * Math.Sin(t * 0.045));
            int y = (int)Math.Round(ay + ay * Math.Sin(t * 0.071 + 1.3));
            g.DrawImageUnscaled(_map, -x, -y);
            var shade = Shade();
            if (shade != null) g.DrawImageUnscaled(shade, 0, 0);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            PaintOver?.Invoke(g);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _timer.Dispose(); _map.Dispose(); _shade?.Dispose(); Logo?.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
