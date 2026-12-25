// KC Overlay Native Win7 — experimental rewrite, sincronizar, 2026-12-25.
// Original KC Overlay: jafkc2. GPL-3.0; see LICENSE and NOTICE.md.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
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
            public bool Pending, Running, Manual;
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
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 200 };
        private readonly DataGridView grid = new DataGridView();
        private readonly ComboBox modes = new ComboBox();
        private readonly TextBox nick = new TextBox();
        private readonly Label logStatus = new Label(), status = new Label(), roomStatus = new Label();
        private readonly CheckBox pin = new CheckBox();
        private readonly ToolTip tip = new ToolTip();
        private volatile string selectedPath = "";
        private string currentLog = "", lastEvent = "Nenhum";
        private volatile string logError = "";
        private string lastApi = "";
        private int activeRequests, snapshots, joins, leaves, resets, apiErrors, apiLimited, apiOk;
        private bool completeSnapshot, closing;
        private DateTime lastStart = DateTime.MinValue, pauseUntil = DateTime.MinValue, lastPrune = DateTime.MinValue;
        private readonly Color ink = Color.FromArgb(226, 232, 240), muted = Color.FromArgb(148, 163, 184),
            surface = Color.FromArgb(24, 32, 43), panel = Color.FromArgb(30, 41, 55), line = Color.FromArgb(54, 67, 83),
            accent = Color.FromArgb(83, 214, 180);
        private const int RosterLimit = 200, CacheLimit = 256;

        public MainForm()
        {
            Text = "KC Overlay • Native Win7 | 2.0 alpha";
            Size = new Size(860, 480);
            MinimumSize = new Size(720, 380);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = surface; ForeColor = ink;
            Font = new Font("Segoe UI", 9f);
            TopMost = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            BuildUi();
            ReadPreferences();
            modes.SelectedIndex = 0;
            timer.Tick += (s, e) => TickUi();
            Shown += (s, e) => { timer.Start(); Task.Run((Func<Task>)ReadLogs); };
            FormClosing += (s, e) =>
            {
                closing = true; timer.Stop(); stop.Cancel(); SavePreferences();
            };
            FormClosed += (s, e) => { api.Dispose(); timer.Dispose(); tip.Dispose(); };
        }
        private Label LabelOf(string text, Color color)
        {
            return new Label { Text = text, ForeColor = color, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 5, 8, 3) };
        }
        private Button ButtonOf(string text, Action action, bool primary = false)
        {
            var button = new Button { Text = text, AutoSize = true, MinimumSize = new Size(88, 30), Height = 30, FlatStyle = FlatStyle.Flat,
                BackColor = primary ? accent : panel, ForeColor = primary ? surface : ink, Margin = new Padding(3, 0, 3, 0), Padding = new Padding(4, 0, 4, 0) };
            button.FlatAppearance.BorderColor = primary ? accent : line;
            button.Click += (s, e) => action();
            return button;
        }
        private FlowLayoutPanel Bar()
        {
            return new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, FlowDirection = FlowDirection.LeftToRight,
                BackColor = surface, Margin = new Padding(0) };
        }
        private void BuildUi()
        {
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 5 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            var header = Bar();
            var brand = LabelOf("KC OVERLAY", accent);
            brand.Font = new Font(Font.FontFamily, 13f, FontStyle.Bold);
            header.Controls.Add(brand);
            header.Controls.Add(LabelOf("Win7 nativo · alpha 1", muted));
            pin.Text = "Sempre no topo"; pin.AutoSize = true; pin.Checked = true;
            pin.Margin = new Padding(12, 6, 0, 0);
            pin.CheckedChanged += (s, e) => TopMost = pin.Checked;
            header.Controls.Add(pin);
            root.Controls.Add(header, 0, 0);

            var toolbar = Bar();
            toolbar.Controls.Add(LabelOf("Modo", muted));
            modes.DropDownStyle = ComboBoxStyle.DropDownList; modes.Width = 152;
            modes.Items.AddRange(Mode.All.Cast<object>().ToArray());
            modes.SelectedIndexChanged += (s, e) => RenderAll();
            toolbar.Controls.Add(modes);
            nick.Width = 126; nick.MaxLength = 16; nick.Margin = new Padding(9, 2, 4, 0);
            nick.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Search(); } };
            tip.SetToolTip(nick, "Digite o nick para consultar um jogador.");
            toolbar.Controls.Add(nick);
            toolbar.Controls.Add(ButtonOf("Consultar nick", Search, true));
            toolbar.Controls.Add(ButtonOf("Atualizar stats", RefreshStats));
            toolbar.Controls.Add(ButtonOf("Limpar", () => ClearRoster("Lista limpa")));
            root.Controls.Add(toolbar, 0, 1);

            var source = Bar();
            source.Controls.Add(ButtonOf("Selecionar log", SelectLog));
            source.Controls.Add(ButtonOf("Auto", () => { selectedPath = ""; SavePreferences(); }));
            source.Controls.Add(ButtonOf("Diagnóstico", CopyDiagnostics));
            logStatus.AutoSize = false; logStatus.Size = new Size(265, 27); logStatus.TextAlign = ContentAlignment.MiddleLeft;
            logStatus.ForeColor = muted; logStatus.AutoEllipsis = true; logStatus.Text = "Buscando log…";
            source.Controls.Add(logStatus);
            root.Controls.Add(source, 0, 2);

            grid.Dock = DockStyle.Fill; grid.Margin = new Padding(0, 7, 0, 5);
            grid.BackgroundColor = panel; grid.BorderStyle = BorderStyle.FixedSingle; grid.GridColor = line;
            grid.AllowUserToAddRows = false; grid.AllowUserToDeleteRows = false; grid.AllowUserToResizeRows = false;
            grid.ReadOnly = true; grid.RowHeadersVisible = false; grid.MultiSelect = false; grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None; grid.RowTemplate.Height = 25;
            grid.EnableHeadersVisualStyles = false; grid.ColumnHeadersHeight = 29;
            grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = panel, ForeColor = accent, Font = new Font(Font, FontStyle.Bold), SelectionBackColor = panel };
            grid.DefaultCellStyle = new DataGridViewCellStyle { BackColor = surface, ForeColor = ink, SelectionBackColor = Color.FromArgb(43, 71, 83), SelectionForeColor = Color.White, NullValue = "—" };
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(27, 37, 50);
            AddColumn("name", "Jogador", typeof(string), 112, true);
            AddColumn("level", "LVL", typeof(long), 48);
            AddColumn("ws", "WS", typeof(long), 48);
            AddColumn("wlr", "W/L", typeof(double), 54);
            AddColumn("fkdr", "FKDR", typeof(double), 60);
            AddColumn("kdr", "K/D", typeof(double), 54);
            AddColumn("wins", "Wins", typeof(long), 58);
            AddColumn("losses", "Losses", typeof(long), 62);
            AddColumn("state", "Estado", typeof(string), 150, true);
            grid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) ShowDetails(Convert.ToString(grid.Rows[e.RowIndex].Cells[0].Value)); };
            root.Controls.Add(grid, 0, 3);

            var footer = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            roomStatus.AutoSize = true; roomStatus.ForeColor = ink; roomStatus.Text = "Aguardando lista. Use /block + espaço + TAB.";
            status.AutoSize = true; status.ForeColor = muted; status.Text = "Aguardando consultas…";
            footer.Controls.Add(roomStatus, 0, 0); footer.Controls.Add(status, 0, 1);
            root.Controls.Add(footer, 0, 4);
        }
        private void AddColumn(string name, string header, Type type, int width, bool fill = false)
        {
            var col = new DataGridViewTextBoxColumn {
                Name = name, HeaderText = header, ValueType = type, Width = width, MinimumWidth = width,
                SortMode = DataGridViewColumnSortMode.Automatic,
                AutoSizeMode = fill ? DataGridViewAutoSizeColumnMode.Fill : DataGridViewAutoSizeColumnMode.None,
                FillWeight = name == "state" ? 120 : 100
            };
            if (type == typeof(double)) col.DefaultCellStyle.Format = "0.00";
            grid.Columns.Add(col);
        }
        private void ReadPreferences()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\KCOverlayNativeWin7"))
                {
                    if (key == null) return;
                    selectedPath = key.GetValue("LogPath", "") as string ?? "";
                    pin.Checked = Convert.ToInt32(key.GetValue("TopMost", 1), CultureInfo.InvariantCulture) != 0;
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
                    key.SetValue("TopMost", pin.Checked ? 1 : 0);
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
            if (now >= pauseUntil && activeRequests < 2 && now - lastStart >= TimeSpan.FromMilliseconds(1250))
            {
                Entry next = entries.Values.Where(x => x.Pending && !x.Running).OrderByDescending(x => x.Manual).FirstOrDefault();
                if (next != null) { lastStart = now; StartFetch(next); }
            }
            string source = selectedPath.Length == 0 ? "Auto" : "Manual";
            logStatus.Text = logError.Length > 0 ? logError : currentLog.Length == 0 ? source + " · nenhum log encontrado" : source + " · " + DescribeLog(currentLog);
            string room = completeSnapshot ? "Lista recebida do jogo" : "Lista parcial — use /block + TAB para sincronizar";
            if (entries.Count == 0 && !completeSnapshot) room = "Aguardando jogadores — use /block + espaço + TAB";
            roomStatus.Text = room + "   |   " + entries.Count + " jogador(es)";
            int pending = entries.Values.Count(x => x.Pending || x.Running);
            int waiting = pauseUntil > now ? (int)Math.Min(Int32.MaxValue, Math.Ceiling((pauseUntil - now).TotalSeconds)) : 0;
            status.Text = waiting > 0 ? "Limite da API · pausa de " + waiting + "s · " + pending + " pendentes" :
                pending > 0 ? pending + " consulta(s) pendente(s) · até 2 simultâneas" :
                lastApi.Length > 0 ? "API: " + lastApi : "API aguardando consultas";
            if (lastEvent.Length > 0) status.Text += "   |   Evento: " + lastEvent;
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
                if (manual && !old.Running) { old.Manual = true; old.Pending = true; old.Result = null; cache.Remove(name); Render(old); }
                return;
            }
            if (entries.Count >= RosterLimit) { lastEvent = "Lista limitada a " + RosterLimit; completeSnapshot = false; return; }
            int index = grid.Rows.Add();
            var entry = new Entry { Name = name, Row = grid.Rows[index], Manual = manual, Pending = true };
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
            if (result.Wait > TimeSpan.Zero)
            {
                DateTime until = DateTime.UtcNow.Add(result.Wait);
                if (until > pauseUntil) pauseUntil = until;
            }
            lastApi = result.Status;
            if (result.RateLimited) apiLimited++;
            else if (result.Profile != null) apiOk++;
            else apiErrors++;
            if (result.Cacheable)
            {
                if (cache.Count >= CacheLimit)
                    cache.Remove(cache.OrderBy(x => x.Value.Expires).First().Key);
                cache[e.Name] = new CacheItem { Result = result, Expires = DateTime.UtcNow.AddSeconds(result.Profile == null ? 30 : 120) };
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
            if (modes.SelectedIndex < 0) return;
            grid.Columns["fkdr"].Visible = Mode.All[modes.SelectedIndex].Bedwars;
            foreach (Entry entry in entries.Values) Render(entry);
        }
        private void Render(Entry e)
        {
            int mode = Math.Max(0, modes.SelectedIndex);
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
            string state = e.Running ? "Consultando…" : e.Pending ? "Na fila" : e.Result == null ? "—" :
                s != null ? (s.Any ? "OK" : "Sem dados no modo") : e.Result.Status;
            cells["state"].Value = state;
            cells["state"].Style.ForeColor = state == "OK" ? accent : muted;
        }
        private void ShowDetails(string name)
        {
            Entry e;
            if (!entries.TryGetValue(name, out e) || e.Result == null || e.Result.Profile == null) return;
            Stats s = e.Result.Profile.Modes[Math.Max(0, modes.SelectedIndex)];
            MessageBox.Show(this, "Modo: " + modes.Text + "\nClã: " + (e.Result.Profile.Clan.Length == 0 ? "—" : e.Result.Profile.Clan) +
                "\nKills: " + Display(s.Kills) + "\nDeaths: " + Display(s.Deaths) +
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
            string report = "KC Overlay Native Win7 2.0 alpha 1\r\nWindows: " + Environment.OSVersion.VersionString +
                "\r\nCLR: " + Environment.Version + "\r\nLog: " + (currentLog.Length == 0 ? "não detectado" : DescribeLog(currentLog)) +
                "\r\nSeleção: " + (selectedPath.Length == 0 ? "automática" : "manual") + "\r\nErro de log: " + logError +
                "\r\nListas: " + snapshots + " | Entradas: " + joins + " | Saídas: " + leaves + " | Trocas: " + resets +
                "\r\nAPI OK: " + apiOk + " | Outros resultados: " + apiErrors + " | Limites: " + apiLimited +
                "\r\nÚltimo evento: " + lastEvent + "\r\nÚltima API: " + lastApi + "\r\nJogadores: " + entries.Count;
            try { Clipboard.SetText(report); MessageBox.Show(this, "Diagnóstico copiado. Não inclui nicks nem conteúdo do chat.", "Diagnóstico"); }
            catch { MessageBox.Show(this, report, "Diagnóstico"); }
        }
    }
}
