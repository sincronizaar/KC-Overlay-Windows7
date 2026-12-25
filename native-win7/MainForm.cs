// KC Overlay Native Win7 — experimental rewrite, sincronizar, 2026-12-25. Alpha 2: visual nativo e fila revisados.
// Original KC Overlay: jafkc2. GPL-3.0; see LICENSE and NOTICE.md.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KCNative
{
    internal sealed class MainForm : Form
    {
        private sealed class Entry
        {
            public string Name;
            public DataGridViewRow Row;
            public ApiResult Result;
            public bool Pending, Running, Manual, InRoster;
        }
        private sealed class CacheItem
        {
            public ApiResult Result;
            public DateTime Expires;
        }
        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, CacheItem> cache = new Dictionary<string, CacheItem>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentQueue<LogEvent> events = new ConcurrentQueue<LogEvent>();
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly MushApi api = new MushApi();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 100 };
        private readonly DataGridView grid = new BufferedGrid();
        private readonly RequestBudget budget = new RequestBudget();
        private Button modeButton;
        private ContextMenuStrip menu, modeMenu;
        private Font boldFont;
        private int modeIndex;
        private bool isPinned = true, showExtraCols;
        private readonly Panel progress = new Panel();
        private double progressValue;
        private readonly TextBox nick = new TextBox();
        private readonly Label logStatus = new Label(), status = new Label(), roomStatus = new Label();
        private readonly ToolTip tip = new ToolTip();
        private volatile string selectedPath = "";
        private string currentLog = "", lastEvent = "Nenhum";
        private volatile string logError = "";
        private string lastApi = "";
        private int activeRequests, snapshots, joins, leaves, resets, apiErrors, apiLimited, apiOk;
        private bool completeSnapshot, closing;
        private DateTime lastPrune = DateTime.MinValue;
        private readonly Color ink = Color.FromArgb(231, 233, 238), muted = Color.FromArgb(157, 162, 173),
            surface = Color.FromArgb(23, 25, 30), panel = Color.FromArgb(35, 38, 45), line = Color.FromArgb(46, 50, 59),
            accent = Color.FromArgb(91, 219, 165), yellow = Color.FromArgb(250, 213, 111);
        private const int RosterLimit = 200, CacheLimit = 256;

        private sealed class BufferedGrid : DataGridView
        {
            public BufferedGrid() { DoubleBuffered = true; }
        }
        private sealed class DarkColors : ProfessionalColorTable
        {
            private readonly Color bg = Color.FromArgb(33, 35, 41), hover = Color.FromArgb(47, 53, 61), border = Color.FromArgb(57, 61, 69);
            public override Color ToolStripDropDownBackground { get { return bg; } }
            public override Color ImageMarginGradientBegin { get { return bg; } }
            public override Color ImageMarginGradientMiddle { get { return bg; } }
            public override Color ImageMarginGradientEnd { get { return bg; } }
            public override Color MenuBorder { get { return border; } }
            public override Color MenuItemBorder { get { return hover; } }
            public override Color MenuItemSelected { get { return hover; } }
            public override Color MenuItemSelectedGradientBegin { get { return hover; } }
            public override Color MenuItemSelectedGradientEnd { get { return hover; } }
            public override Color SeparatorDark { get { return border; } }
            public override Color SeparatorLight { get { return border; } }
        }
        [DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, 0xA1, new IntPtr(2), IntPtr.Zero); // WM_NCLBUTTONDOWN, HTCAPTION
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x84 || m.Result.ToInt32() != 1 || WindowState != FormWindowState.Normal) return;
            long packed = m.LParam.ToInt64();
            Point p = PointToClient(new Point(unchecked((short)(packed & 0xFFFF)), unchecked((short)((packed >> 16) & 0xFFFF))));
            const int edge = 5;
            bool left = p.X < edge, right = p.X >= ClientSize.Width - edge;
            bool top = p.Y < edge, bottom = p.Y >= ClientSize.Height - edge;
            if (left && top) m.Result = new IntPtr(13);
            else if (right && top) m.Result = new IntPtr(14);
            else if (left && bottom) m.Result = new IntPtr(16);
            else if (right && bottom) m.Result = new IntPtr(17);
            else if (left) m.Result = new IntPtr(10);
            else if (right) m.Result = new IntPtr(11);
            else if (top) m.Result = new IntPtr(12);
            else if (bottom) m.Result = new IntPtr(15);
        }
        public MainForm()
        {
            Text = "KC Overlay | Windows 7 · 2.0 alpha 2";
            FormBorderStyle = FormBorderStyle.None;
            Size = new Size(748, 410);
            MinimumSize = new Size(650, 305);
            StartPosition = FormStartPosition.CenterScreen;
            Padding = new Padding(5); // exposed edges for native resizing
            BackColor = line; ForeColor = ink;
            Font = new Font("Segoe UI", 9f);
            boldFont = new Font(Font, FontStyle.Bold);
            TopMost = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            BuildUi();
            ReadPreferences();
            SetMode(0);
            timer.Tick += (s, e) => TickUi();
            Shown += (s, e) => { timer.Start(); Task.Run((Func<Task>)ReadLogs); };
            FormClosing += (s, e) =>
            {
                closing = true; timer.Stop(); stop.Cancel(); SavePreferences();
            };
            FormClosed += (s, e) => { api.Dispose(); timer.Dispose(); tip.Dispose(); menu.Dispose(); modeMenu.Dispose(); boldFont.Dispose(); };
        }
        private Label LabelOf(string text, Color color)
        {
            return new Label { Text = text, ForeColor = color, BackColor = Color.Transparent,
                AutoSize = false, AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0) };
        }
        private Button ButtonOf(string text, Action action, int width, bool primary = false, bool title = false)
        {
            var button = new Button { Text = text, Width = width, Height = title ? 30 : 28, FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false, BackColor = primary ? accent : title ? surface : panel,
                ForeColor = primary ? Color.FromArgb(13, 26, 22) : ink, Margin = new Padding(0, 0, 6, 0), Padding = new Padding(0),
                Font = primary ? boldFont : Font, TabStop = true, TextAlign = ContentAlignment.MiddleCenter };
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(129, 232, 189) : Color.FromArgb(49, 54, 64);
            button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(68, 180, 137) : Color.FromArgb(60, 66, 77);
            button.Click += (s, e) => action();
            return button;
        }
        private FlowLayoutPanel Bar()
        {
            return new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = false, WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight, BackColor = surface, Margin = new Padding(0) };
        }
        private ContextMenuStrip DarkMenu()
        {
            return new ContextMenuStrip { BackColor = panel, ForeColor = ink, Font = Font,
                Renderer = new ToolStripProfessionalRenderer(new DarkColors()) { RoundedEdges = false },
                ShowImageMargin = false, ShowCheckMargin = false };
        }
        private ToolStripMenuItem MenuItem(ContextMenuStrip target, string text, Action action)
        {
            var item = new ToolStripMenuItem(text) { ForeColor = ink, BackColor = panel };
            item.Click += (s, e) => action();
            target.Items.Add(item);
            return item;
        }
        private void BuildUi()
        {
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = surface, Padding = new Padding(9, 0, 9, 3),
                ColumnCount = 1, RowCount = 5, Margin = new Padding(0) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            Controls.Add(root);
            // Native, opaque, compact titlebar; no WebView2 or layered window.
            var header = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = surface, ColumnCount = 4, RowCount = 1,
                Margin = new Padding(0), Padding = new Padding(0, 3, 0, 3) };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64));
            header.MouseDown += DragWindow;
            var brand = LabelOf("KC Overlay", ink);
            brand.Font = new Font(Font.FontFamily, 13f, FontStyle.Bold);
            brand.MouseDown += DragWindow;
            var version = LabelOf("WIN7 · 2.0 ALPHA 2", muted);
            version.Font = new Font(Font.FontFamily, 8f, FontStyle.Regular); version.MouseDown += DragWindow;
            header.Controls.Add(brand, 0, 0);
            header.Controls.Add(version, 1, 0);
            menu = DarkMenu();
            var pinItem = MenuItem(menu, "Sempre no topo: ligado", () => { isPinned = !isPinned; TopMost = isPinned; SavePreferences(); });
            var columnsItem = MenuItem(menu, "Mostrar vitórias e derrotas", () => { showExtraCols = !showExtraCols; ApplyColumns(); SavePreferences(); });
            menu.Items.Add(new ToolStripSeparator());
            MenuItem(menu, "Selecionar log do Minecraft…", SelectLog);
            MenuItem(menu, "Detectar log automaticamente", () => { selectedPath = ""; SavePreferences(); });
            MenuItem(menu, "Copiar diagnóstico", CopyDiagnostics);
            MenuItem(menu, "Limpar lista", () => ClearRoster("Lista limpa"));
            menu.Opening += (s, e) => {
                pinItem.Text = "Sempre no topo: " + (isPinned ? "ligado" : "desligado");
                columnsItem.Text = (showExtraCols ? "Ocultar" : "Mostrar") + " vitórias e derrotas";
            };
            Button settings = ButtonOf("Opções  ▾", () => {}, 106, title: true);
            settings.Click += (s, e) => menu.Show(settings, new Point(0, settings.Height));
            settings.Margin = new Padding(0, 0, 6, 0);
            header.Controls.Add(settings, 2, 0);
            var win = Bar();
            Button minimize = ButtonOf("−", () => WindowState = FormWindowState.Minimized, 30, title: true);
            Button close = ButtonOf("×", () => Close(), 30, title: true);
            minimize.Margin = new Padding(0); close.Margin = new Padding(0);
            close.FlatAppearance.MouseOverBackColor = Color.FromArgb(181, 55, 65);
            win.Controls.Add(minimize); win.Controls.Add(close); header.Controls.Add(win, 3, 0);
            root.Controls.Add(header, 0, 0);

            var toolbar = Bar(); toolbar.Padding = new Padding(0, 3, 0, 2);
            modeMenu = DarkMenu();
            for (int i = 0; i < Mode.All.Length; i++)
            {
                int idx = i;
                MenuItem(modeMenu, Mode.All[i].Title, () => SetMode(idx));
            }
            modeMenu.Opening += (s, e) => {
                for (int i = 0; i < Mode.All.Length; i++)
                    modeMenu.Items[i].Text = (i == modeIndex ? "✓  " : "    ") + Mode.All[i].Title;
            };
            modeButton = ButtonOf("BedWars · Geral  ▾", () => {}, 174);
            modeButton.Click += (s, e) => modeMenu.Show(modeButton, new Point(0, modeButton.Height));
            toolbar.Controls.Add(modeButton);
            var search = new Panel { Width = 140, Height = 28, BackColor = panel, Margin = new Padding(0, 0, 5, 0), Padding = new Padding(8, 5, 8, 4) };
            nick.BorderStyle = BorderStyle.None; nick.BackColor = panel; nick.ForeColor = ink;
            nick.Dock = DockStyle.Top; nick.MaxLength = 16;
            nick.HandleCreated += (s, e) => SendMessage(nick.Handle, 0x1501, IntPtr.Zero, "Nick do jogador");
            nick.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Search(); } };
            tip.SetToolTip(nick, "Digite o nick do jogador e pressione Enter.");
            search.Controls.Add(nick);
            toolbar.Controls.Add(search);
            toolbar.Controls.Add(ButtonOf("Consultar", Search, 84, true));
            toolbar.Controls.Add(ButtonOf("Atualizar", RefreshStats, 83));
            root.Controls.Add(toolbar, 0, 1);

            var info = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = surface, Margin = new Padding(0) };
            info.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            info.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            roomStatus.Dock = DockStyle.Fill; roomStatus.ForeColor = ink; roomStatus.Font = boldFont;
            roomStatus.AutoEllipsis = true; roomStatus.TextAlign = ContentAlignment.MiddleLeft;
            roomStatus.Text = "Use /block + espaço + TAB";
            logStatus.Dock = DockStyle.Fill; logStatus.ForeColor = muted; logStatus.TextAlign = ContentAlignment.MiddleRight;
            logStatus.AutoEllipsis = true; logStatus.Text = "Buscando log…";
            info.Controls.Add(roomStatus, 0, 0); info.Controls.Add(logStatus, 1, 0);
            root.Controls.Add(info, 0, 2);

            grid.Dock = DockStyle.Fill; grid.Margin = new Padding(0, 0, 0, 0);
            grid.BackgroundColor = surface; grid.BorderStyle = BorderStyle.None; grid.GridColor = line;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.None;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.AllowUserToAddRows = false; grid.AllowUserToDeleteRows = false; grid.AllowUserToResizeRows = false;
            grid.ReadOnly = true; grid.RowHeadersVisible = false; grid.MultiSelect = false; grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None; grid.RowTemplate.Height = 24;
            grid.EnableHeadersVisualStyles = false; grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersHeight = 27;
            grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle {
                BackColor = panel, ForeColor = muted, Font = boldFont, SelectionBackColor = panel, SelectionForeColor = muted,
                Alignment = DataGridViewContentAlignment.MiddleCenter, Padding = new Padding(0)
            };
            grid.DefaultCellStyle = new DataGridViewCellStyle {
                BackColor = surface, ForeColor = ink, SelectionBackColor = Color.FromArgb(43, 54, 54), SelectionForeColor = ink,
                NullValue = "—", Alignment = DataGridViewContentAlignment.MiddleCenter
            };
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(28, 30, 35);
            AddColumn("name", "Jogador", typeof(string), 150, true);
            AddColumn("level", "LVL", typeof(long), 48);
            AddColumn("ws", "WS", typeof(long), 43);
            AddColumn("wlr", "WLR", typeof(double), 52);
            AddColumn("fkdr", "FKDR", typeof(double), 56);
            AddColumn("kdr", "KDR", typeof(double), 52);
            AddColumn("wins", "Vit.", typeof(long), 53);
            AddColumn("losses", "Der.", typeof(long), 53);
            AddColumn("state", "Status", typeof(string), 96);
            grid.Columns["name"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            grid.Columns["name"].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
            grid.Columns["name"].HeaderCell.Style.Padding = new Padding(7,0,0,0);
            grid.CellPainting += PaintPlayerName;
            grid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) ShowDetails(Convert.ToString(grid.Rows[e.RowIndex].Cells[0].Value)); };
            root.Controls.Add(grid, 0, 3);

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = surface, Margin = new Padding(0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 111));
            status.Dock = DockStyle.Fill; status.ForeColor = muted; status.AutoEllipsis = true; status.TextAlign = ContentAlignment.MiddleLeft;
            status.Text = "Aguardando consultas";
            progress.Dock = DockStyle.Fill; progress.Margin = new Padding(4, 11, 0, 10); progress.BackColor = panel;
            progress.Paint += (s, e) => {
                if (entries.Count == 0 || progressValue <= 0) return;
                using (var brush = new SolidBrush(accent))
                    e.Graphics.FillRectangle(brush, 0, 0, (int)(progress.ClientSize.Width * progressValue), progress.ClientSize.Height);
            };
            footer.Controls.Add(status, 0, 0); footer.Controls.Add(progress, 1, 0);
            root.Controls.Add(footer, 0, 4);
        }
        private void SetMode(int index)
        {
            modeIndex = index;
            modeButton.Text = Mode.All[modeIndex].Title + "  ▾";
            ApplyColumns();
            RenderAll();
        }
        private void ApplyColumns()
        {
            grid.Columns["fkdr"].Visible = Mode.All[modeIndex].Bedwars;
            grid.Columns["wins"].Visible = showExtraCols;
            grid.Columns["losses"].Visible = showExtraCols;
        }
        private void AddColumn(string name, string header, Type type, int width, bool fill = false)
        {
            var col = new DataGridViewTextBoxColumn {
                Name = name, HeaderText = header, ValueType = type, Width = width, MinimumWidth = width,
                SortMode = DataGridViewColumnSortMode.Automatic,
                AutoSizeMode = fill ? DataGridViewAutoSizeColumnMode.Fill : DataGridViewAutoSizeColumnMode.None
            };
            if (type == typeof(double)) col.DefaultCellStyle.Format = "0.00";
            grid.Columns.Add(col);
        }
        private Color ApiColor(string text, Color fallback)
        {
            if (String.IsNullOrEmpty(text) || text.Length != 7 || text[0] != '#') return fallback;
            int rgb;
            if (!Int32.TryParse(text.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb)) return fallback;
            Color c = Color.FromArgb((rgb >> 16)&255, (rgb >> 8)&255, rgb&255);
            // Some Minecraft rank colors are very dark; improve contrast.
            if (c.R * .2126 + c.G * .7152 + c.B * .0722 < 105)
                c = Color.FromArgb((c.R + 255)/2, (c.G + 255)/2, (c.B + 255)/2);
            return c;
        }
        private Color BadgeColor(string format)
        {
            if (String.IsNullOrEmpty(format)) return muted;
            const string codes = "0123456789abcdef";
            string[] colors = { "#000000", "#0000aa", "#00aa00", "#00aaaa", "#aa0000", "#aa00aa", "#ffaa00", "#aaaaaa",
                "#555555", "#5555ff", "#55ff55", "#55ffff", "#ff5555", "#ff55ff", "#ffff55", "#ffffff" };
            int start = format.IndexOf('§');
            if (start < 0) start = format.IndexOf('&');
            if (start >= 0 && start + 1 < format.Length)
            {
                int idx = codes.IndexOf(Char.ToLowerInvariant(format[start+1]));
                if (idx >= 0) return ApiColor(colors[idx], muted);
            }
            return muted;
        }
        private void PaintPlayerName(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != grid.Columns["name"].Index) return;
            string name = Convert.ToString(e.Value, CultureInfo.InvariantCulture);
            if (String.IsNullOrEmpty(name)) return;
            Entry entry;
            if (!entries.TryGetValue(name, out entry)) return;
            Profile profile = entry.Result == null ? null : entry.Result.Profile;
            bool suspected = !entry.Pending && !entry.Running && entry.Result != null && entry.Result.ProfileUnavailable && entry.InRoster;
            Color nameColor = suspected ? yellow : profile != null ? ApiColor(profile.RankColor, ink) : muted;
            e.PaintBackground(e.ClipBounds, true);
            Rectangle bounds = Rectangle.Inflate(e.CellBounds, -7, 0);
            if (bounds.Width <= 0) { e.Handled = true; return; }
            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping;
            int nameWidth = Math.Min(bounds.Width, TextRenderer.MeasureText(e.Graphics, name, boldFont, new Size(Int32.MaxValue, bounds.Height), TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width);
            TextRenderer.DrawText(e.Graphics, name, boldFont, new Rectangle(bounds.X, bounds.Y, nameWidth, bounds.Height), nameColor, flags);
            if (profile != null && !String.IsNullOrWhiteSpace(profile.Clan) && bounds.Width - nameWidth > 18)
                TextRenderer.DrawText(e.Graphics, "[" + profile.Clan + "]", Font, new Rectangle(bounds.X + nameWidth + 2, bounds.Y, bounds.Width - nameWidth - 2, bounds.Height), ApiColor(profile.ClanColor, muted), flags);
            e.Handled = true;
        }
        private Color StatColor(double? value, double a, double b, double c, double d)
        {
            if (!value.HasValue || value.Value < a) return muted;
            if (value.Value < b) return ink;
            if (value.Value < c) return Color.FromArgb(247, 183, 91);
            if (value.Value < d) return Color.FromArgb(255, 108, 117);
            return Color.FromArgb(219, 155, 255);
        }
        private void ReadPreferences()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\KCOverlayNativeWin7"))
                {
                    if (key == null) return;
                    selectedPath = key.GetValue("LogPath", "") as string ?? "";
                    isPinned = Convert.ToInt32(key.GetValue("TopMost", 1), CultureInfo.InvariantCulture) != 0;
                    TopMost = isPinned;
                    showExtraCols = Convert.ToInt32(key.GetValue("ExtraColumns", 0), CultureInfo.InvariantCulture) != 0;
                }
            }
            catch { }
        }
        private void SavePreferences()
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(@"Software\KCOverlayNativeWin7"))
                {
                    key.SetValue("LogPath", selectedPath);
                    key.SetValue("TopMost", isPinned ? 1 : 0);
                    key.SetValue("ExtraColumns", showExtraCols ? 1 : 0);
                }
            }
            catch { }
        }
        private void SelectLog()
        {
            using (var dlg = new OpenFileDialog { Title = "Selecione o log do client Minecraft", Filter = "Logs (*.log;*.txt)|*.log;*.txt|Todos os arquivos|*.*", CheckFileExists = true })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    selectedPath = dlg.FileName;
                    SavePreferences();
                }
            }
        }
        private async Task ReadLogs()
        {
            var tail = new LogTail();
            string active = "", lastSelection = null;
            DateTime lastScan = DateTime.MinValue;
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    string selection = selectedPath;
                    if (selection != lastSelection || DateTime.UtcNow - lastScan > TimeSpan.FromSeconds(3))
                    {
                        active = String.IsNullOrEmpty(selection) ? LogPaths.Latest() : selection;
                        lastSelection = selection; lastScan = DateTime.UtcNow;
                    }
                    if (events.Count < 500)
                        foreach (LogEvent ev in tail.Poll(active)) events.Enqueue(ev);
                    logError = "";
                }
                catch (IOException) { logError = "Log ocupado; tentando novamente"; }
                catch (UnauthorizedAccessException) { logError = "Sem acesso ao log"; }
                catch (Exception) { logError = "Falha ao ler log"; }
                try { await Task.Delay(300, stop.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
        private void TickUi()
        {
            if (closing) return;
            LogEvent ev;
            for (int i = 0; i < 150 && events.TryDequeue(out ev); i++) Apply(ev);
            DateTime now = DateTime.UtcNow;
            if (now - lastPrune > TimeSpan.FromSeconds(30))
            {
                foreach (string k in cache.Where(x => x.Value.Expires <= now).Select(x => x.Key).ToArray()) cache.Remove(k);
                lastPrune = now;
            }
            Entry next = entries.Values.Where(x => x.Pending && !x.Running).OrderByDescending(x => x.Manual).FirstOrDefault();
            if (next != null && budget.TryStart(now, activeRequests)) StartFetch(next);
            string source = selectedPath.Length == 0 ? "Auto" : "Manual";
            string logText = logError.Length > 0 ? logError : currentLog.Length == 0 ? source + " · sem log" : source + " · " + DescribeLog(currentLog);
            if (logStatus.Text != logText) logStatus.Text = logText;
            string room = entries.Count == 0 ? "Use /block + espaço + TAB" : entries.Count + " jogadores" + (completeSnapshot ? "" : " · lista parcial");
            if (roomStatus.Text != room) roomStatus.Text = room;
            int pending = entries.Values.Count(x => x.Pending || x.Running);
            int waiting = (int)Math.Min(Int32.MaxValue, Math.Ceiling(budget.Wait(now).TotalSeconds));
            string apiStatus = waiting > 0 && pending > 0 ? "Limite de consultas · " + waiting + "s · " + pending + " na fila" :
                pending > 0 ? (entries.Count - pending) + "/" + entries.Count + " concluídos · " + pending + " pendentes" :
                entries.Count > 0 ? "Consultas concluídas · " + lastEvent : "Aguardando lista do jogo";
            if (status.Text != apiStatus) status.Text = apiStatus;
            double fraction = entries.Count == 0 ? 0 : (double)(entries.Count - pending) / entries.Count;
            if (Math.Abs(progressValue - fraction) > .0001) { progressValue = fraction; progress.Invalidate(); }
        }
        private void Apply(LogEvent ev)
        {
            switch (ev.Kind)
            {
                case EventKind.Source:
                    currentLog = ev.Detail;
                    tip.SetToolTip(logStatus, currentLog);
                    ClearRoster("Log alterado"); break;
                case EventKind.Clear:
                    resets++; ClearRoster(ev.Detail); break;
                case EventKind.Snapshot:
                    snapshots++;
                    grid.SuspendLayout();
                    try
                    {
                        var desired = new HashSet<string>(ev.Names.Take(RosterLimit), StringComparer.OrdinalIgnoreCase);
                        foreach (string key in entries.Keys.Where(x => !desired.Contains(x)).ToArray()) Remove(key);
                        foreach (string name in ev.Names.Take(RosterLimit)) Add(name, false);
                        completeSnapshot = ev.Names.Length <= RosterLimit;
                        lastEvent = ev.Detail;
                    }
                    finally { grid.ResumeLayout(); }
                    break;
                case EventKind.Join:
                    joins++; Add(ev.Names[0], false); lastEvent = "Entrada"; break;
                case EventKind.Leave:
                    leaves++; Remove(ev.Names[0]); lastEvent = "Saída"; break;
            }
        }
        private void ClearRoster(string reason)
        {
            entries.Clear(); grid.Rows.Clear(); completeSnapshot = false; lastEvent = reason;
            // Requests already running may finish, but their obsolete rows are never repopulated.
        }
        private void Remove(string name)
        {
            Entry old;
            if (entries.TryGetValue(name, out old))
            {
                entries.Remove(name);
                grid.Rows.Remove(old.Row);
            }
        }
        private void Add(string name, bool manual)
        {
            if (!LogParser.ValidNick(name)) return;
            Entry old;
            if (entries.TryGetValue(name, out old))
            {
                if (!manual && !old.InRoster) { old.InRoster = true; Render(old); }
                if (manual && !old.Running) { old.Manual = true; old.Pending = true; old.Result = null; cache.Remove(name); Render(old); }
                return;
            }
            if (entries.Count >= RosterLimit) { lastEvent = "Lista limitada a " + RosterLimit; completeSnapshot = false; return; }
            int index = grid.Rows.Add();
            var entry = new Entry { Name = name, Row = grid.Rows[index], Manual = manual, InRoster = !manual, Pending = true };
            CacheItem found;
            if (!manual && cache.TryGetValue(name, out found) && found.Expires > DateTime.UtcNow)
            { entry.Result = found.Result; entry.Pending = false; }
            entries.Add(name, entry);
            Render(entry);
        }
        private void Search()
        {
            string name = nick.Text.Trim();
            if (!LogParser.ValidNick(name))
            {
                MessageBox.Show(this, "Digite um nick válido do Minecraft.", "Consulta", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Add(name, true);
            Entry entry;
            if (entries.TryGetValue(name, out entry))
            {
                grid.ClearSelection(); entry.Row.Selected = true;
                if (entry.Row.Index >= 0) grid.FirstDisplayedScrollingRowIndex = entry.Row.Index;
            }
        }
        private void RefreshStats()
        {
            foreach (Entry e in entries.Values)
            {
                cache.Remove(e.Name);
                if (e.Running) continue;
                e.Result = null; e.Pending = true; Render(e);
            }
            lastEvent = "Atualização solicitada";
        }
        private async void StartFetch(Entry e)
        {
            e.Pending = false; e.Running = true; activeRequests++; Render(e);
            ApiResult result;
            try { result = await api.Fetch(e.Name, stop.Token); }
            catch (Exception) { result = new ApiResult("Falha na consulta"); }
            finally { activeRequests--; }
            if (closing) return;
            budget.Observe(result, DateTime.UtcNow, activeRequests);
            lastApi = result.Status;
            if (result.RateLimited) apiLimited++;
            else if (result.Profile != null) apiOk++;
            else apiErrors++;
            if (result.Cacheable)
            {
                if (cache.Count >= CacheLimit)
                    cache.Remove(cache.OrderBy(x => x.Value.Expires).First().Key);
                cache[e.Name] = new CacheItem { Result = result, Expires = DateTime.UtcNow.AddSeconds(result.Profile == null ? 30 : 240) };
            }
            Entry current;
            if (!entries.TryGetValue(e.Name, out current) || !Object.ReferenceEquals(current, e)) return;
            e.Running = false;
            e.Result = result;
            e.Pending = result.RateLimited;
            Render(e);
        }
        private void RenderAll()
        {
            ApplyColumns();
            foreach (Entry entry in entries.Values) Render(entry);
        }
        private void Render(Entry e)
        {
            int mode = modeIndex;
            Stats s = e.Result != null && e.Result.Profile != null ? e.Result.Profile.Modes[mode] : null;
            var cells = e.Row.Cells;
            cells["name"].Value = e.Name;
            cells["level"].Value = s == null ? null : (object)s.Level;
            cells["ws"].Value = s == null ? null : (object)s.Winstreak;
            cells["wlr"].Value = s == null ? null : (object)Stats.Ratio(s.Wins, s.Losses);
            cells["fkdr"].Value = s == null ? null : (object)Stats.Ratio(s.FinalKills, s.FinalDeaths);
            cells["kdr"].Value = s == null ? null : (object)Stats.Ratio(s.Kills, s.Deaths);
            cells["wins"].Value = s == null ? null : (object)s.Wins;
            cells["losses"].Value = s == null ? null : (object)s.Losses;
            bool suspect = e.Result != null && e.Result.ProfileUnavailable && e.InRoster;
            string state = e.Running ? "···" : e.Pending ? "Fila" : e.Result == null ? "—" :
                s != null ? (s.Any ? "" : "Sem dados") :
                suspect ? "NICK?" : e.Result.ProfileUnavailable ? "Sem perfil" : e.Result.Status == "Falha de rede/TLS" ? "Rede/TLS" : e.Result.Status;
            cells["state"].Value = state;
            cells["state"].ToolTipText = suspect ? "Possível /nick: nome consta na lista do jogo, mas o perfil público não foi encontrado. Não é confirmação." :
                e.Result == null ? "" : e.Result.Status;
            cells["state"].Style.ForeColor = suspect ? yellow : muted;
            cells["level"].Style.ForeColor = s == null ? muted : BadgeColor(s.LevelFormat);
            cells["ws"].Style.ForeColor = StatColor(s == null ? null : (double?)s.Winstreak, 5, 10, 20, 50);
            cells["wlr"].Style.ForeColor = StatColor(s == null ? null : Stats.Ratio(s.Wins, s.Losses), 1, 2, 3, 5);
            cells["fkdr"].Style.ForeColor = StatColor(s == null ? null : Stats.Ratio(s.FinalKills, s.FinalDeaths), 2, 5, 10, 15);
            cells["kdr"].Style.ForeColor = StatColor(s == null ? null : Stats.Ratio(s.Kills, s.Deaths), 1, 1.5, 2, 3);
            cells["wins"].Style.ForeColor = StatColor(s == null ? null : (double?)s.Wins, 1000, 2000, 5000, 10000);
            cells["losses"].Style.ForeColor = muted;
            if (e.Row.Index >= 0) grid.InvalidateRow(e.Row.Index);
        }
        private void ShowDetails(string name)
        {
            Entry e;
            if (!entries.TryGetValue(name, out e) || e.Result == null) return;
            if (e.Result.Profile == null)
            {
                string explanation = e.Result.ProfileUnavailable && e.InRoster
                    ? "Possível /nick. O nome aparece na lista do jogo, mas o perfil público está indisponível. Isso pode ocorrer por outros motivos."
                    : e.Result.Status;
                MessageBox.Show(this, explanation, name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Stats s = e.Result.Profile.Modes[modeIndex];
            MessageBox.Show(this, "Modo: " + Mode.All[modeIndex].Title + "\nClã: " + (e.Result.Profile.Clan.Length == 0 ? "—" : e.Result.Profile.Clan) +
                "\nVitórias: " + Display(s.Wins) + "\nDerrotas: " + Display(s.Losses) + "\nKills: " + Display(s.Kills) + "\nDeaths: " + Display(s.Deaths) +
                "\nFinal kills: " + Display(s.FinalKills) + "\nFinal deaths: " + Display(s.FinalDeaths),
                name, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        private static string Display(long? n) { return n.HasValue ? n.Value.ToString(CultureInfo.CurrentCulture) : "—"; }
        private static string DescribeLog(string file)
        {
            string path = file.Replace('/', '\\').ToLowerInvariant();
            if (path.Contains(@"\cmlauncher\")) return "CMClient";
            if (path.Contains(@"\.lunarclient\")) return "Lunar";
            if (path.Contains(@"\blclient\")) return "Badlion";
            if (path.Contains(@"\.tlauncher\")) return "TLauncher";
            if (path.Contains(@"\.minecraft\")) return "Minecraft";
            if (path.Contains(@"\silentclient\")) return "Silent Client";
            if (path.Contains(@"\cheatbreaker\")) return "CheatBreaker";
            return Path.GetFileName(file);
        }
        private void CopyDiagnostics()
        {
            string report = "KC Overlay Native Win7 2.0 alpha 2\r\nWindows: " + Environment.OSVersion.VersionString +
                "\r\nCLR: " + Environment.Version + "\r\nLog: " + (currentLog.Length == 0 ? "não detectado" : DescribeLog(currentLog)) +
                "\r\nSeleção: " + (selectedPath.Length == 0 ? "automática" : "manual") + "\r\nErro de log: " + logError +
                "\r\nListas: " + snapshots + " | Entradas: " + joins + " | Saídas: " + leaves + " | Trocas: " + resets +
                "\r\nAPI OK: " + apiOk + " | Outros resultados: " + apiErrors + " | Limites: " + apiLimited +
                "\r\nSaldo API observado: " + (budget.ServerRemaining(DateTime.UtcNow)?.ToString() ?? "não informado") + "\r\nÚltimo evento: " + lastEvent + "\r\nÚltima API: " + lastApi + "\r\nJogadores: " + entries.Count;
            try { Clipboard.SetText(report); MessageBox.Show(this, "Diagnóstico copiado. Não inclui nicks nem conteúdo do chat.", "Diagnóstico"); }
            catch { MessageBox.Show(this, report, "Diagnóstico"); }
        }
    }
}
