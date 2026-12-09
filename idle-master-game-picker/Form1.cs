using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32; // for MachineGuid entropy

namespace idle_master_game_picker
{
    public partial class Form1 : Form
    {
        // ---------------- Colors ----------------
        private static readonly Color BgForm = Color.FromArgb(32, 32, 35);
        private static readonly Color BgInput = Color.FromArgb(50, 50, 55);
        private static readonly Color BgList = Color.FromArgb(45, 47, 48);
        private static readonly Color BgButton = Color.FromArgb(70, 72, 75);
        private static readonly Color BorderButton = Color.FromArgb(90, 92, 94);
        private static readonly Color FgText = Color.Gainsboro;
        private static readonly Color FgInput = Color.WhiteSmoke;

        // --- Row 1: credentials ---
        private readonly TextBox txtApiKey = new() { PlaceholderText = "Steam Web API key", Width = 240 };
        private readonly TextBox txtIdentity = new() { PlaceholderText = "SteamID64 / profile URL / vanity name", Width = 320 };
        private readonly Button btnFetch = new() { Text = "Fetch games", AutoSize = true };
        private readonly Button btnForgetTop = new() { Text = "Forget", AutoSize = true };
        private readonly Button btnForgetHelp = new() { Text = "?", Width = 30, Height = 28 };

        // --- Row 2: search and selection ---
        private readonly TextBox txtSearch = new() { PlaceholderText = "Search games...", Width = 260 };
        private readonly Button btnSelectAll = new() { Text = "Select all (visible)", AutoSize = true };
        private readonly Button btnDeselectAll = new() { Text = "Deselect all (visible)", AutoSize = true };
        private readonly Button btnClearAll = new() { Text = "Clear all selections", AutoSize = true };

        // --- Row 3: advanced options ---
        private readonly CheckBox chkMaxCoverage = new()
        {
            Text = "Return ALL owned (incl. F2P you played, free subs/giveaways & unvetted)",
            Checked = true,
            AutoSize = true
        };
        private readonly CheckBox chkIncludePlayedFree = new() { Text = "include_played_free_games", Checked = true, AutoSize = true };
        private readonly CheckBox chkIncludeFreeSub = new() { Text = "include_free_sub", Checked = true, AutoSize = true };
        private readonly CheckBox chkSkipUnvetted = new() { Text = "skip_unvetted_apps (skip)", Checked = false, AutoSize = true };
        private readonly Button btnAdvancedHelp = new() { Text = "?", Width = 30, Height = 28 };

        // --- Row 4: list ---
        private readonly CheckedListBox clbGames = new() { Dock = DockStyle.Fill, CheckOnClick = true };

        // --- Row 5: bottom controls ---
        private readonly Button btnImportCsv = new() { Text = "Import selections (.csv)", AutoSize = true };
        private readonly Button btnImportHelp = new() { Text = "?", Width = 30, Height = 28 };
        private readonly Button btnExport = new() { Text = "Export", AutoSize = true };

        private readonly NumericUpDown nudGroupSize = new()
        {
            Minimum = 1,
            Maximum = 32,
            Value = 30,
            DecimalPlaces = 0,
            Increment = 1,
            Width = 60
        };
        private readonly NumericUpDown nudRunSeconds = new()
        {
            Minimum = 1,
            Maximum = 86400,
            Value = 3600,
            DecimalPlaces = 0,
            Increment = 60,
            Width = 80
        };
        private readonly NumericUpDown nudCooldownSeconds = new()
        {
            Minimum = 0,
            Maximum = 3600,
            Value = 30,
            DecimalPlaces = 0,
            Increment = 5,
            Width = 80
        };

        private readonly CheckBox chkClearAfterRound = new()
        {
            Text = "Clear terminal after each round",
            Checked = true,
            AutoSize = true,
            Margin = new Padding(12, 6, 3, 3)
        };

        // --- Export target: operating system and idling tool ---
        private const int OsWindows = 0;
        private const int OsLinux = 1;
        private const int ToolSteamIdle = 0;
        private const int ToolAsf = 1;

        private readonly ComboBox cboTargetOs = new() { DropDownStyle = ComboBoxStyle.DropDownList, DrawMode = DrawMode.OwnerDrawFixed };
        private readonly ComboBox cboTargetTool = new() { DropDownStyle = ComboBoxStyle.DropDownList, DrawMode = DrawMode.OwnerDrawFixed };
        private readonly Label lblAsfBot = MakeLabel("ASF bot:", 12);
        private readonly TextBox txtAsfBot = new() { Text = "ASF", Width = 100 };

        // --- Status bar ---
        private readonly StatusStrip statusStrip = new();
        private readonly ToolStripStatusLabel lblStatus = new() { Text = "Ready" };

        // --- Tooltips ---
        private readonly ToolTip tip = new()
        {
            AutomaticDelay = 200,
            AutoPopDelay = 20000,
            InitialDelay = 200,
            ReshowDelay = 100
        };

        // --- Search debounce ---
        private readonly System.Windows.Forms.Timer filterTimer = new() { Interval = 250 };

        // --- In-memory state ---
        private List<Game> allGames = new();
        private readonly HashSet<int> selectedAppIds = new(); // persistent selection across filters
        private bool _suppressItemCheck;                      // prevents double-counting on programmatic checks

        // --- Reused HttpClient ---
        private static readonly HttpClient Http = new()
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        public Form1()
        {
            InitializeComponent();

            // Set the font first so all controls are created and measured with it.
            Font = new Font("Segoe UI", 9.5f);
            BackColor = BgForm;
            ForeColor = FgText;

            Text = "Idle Master Game Picker";
            Width = 1100;
            Height = 740;
            MinimumSize = new Size(900, 560);
            StartPosition = FormStartPosition.CenterScreen;

            try { Http.DefaultRequestHeaders.UserAgent.ParseAdd("IdleMasterGamePicker/1.0 (+winforms)"); } catch { }

            BuildLayout();
            InitExportTargets();
            WireEvents();
            SetupTooltips();

            TryLoadSavedCredentials();
            ApplyMaxCoverageMode();

            ApplyTheme(this);
            lblStatus.Text = "Ready";
        }

        // ---------------- Layout ----------------

        private static FlowLayoutPanel MakeRow()
        {
            return new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                FlowDirection = FlowDirection.LeftToRight,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 6)
            };
        }

        private static Label MakeLabel(string text, int left = 0)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Margin = new Padding(left, 8, 6, 0)
            };
        }

        private void BuildLayout()
        {
            var tlp = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5,
                Padding = new Padding(10)
            };
            tlp.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            tlp.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 0 = credentials
            tlp.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 1 = search
            tlp.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 2 = advanced
            tlp.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // 3 = list
            tlp.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 4 = bottom

            // Row 0: credentials
            txtApiKey.UseSystemPasswordChar = true;
            var rowCreds = MakeRow();
            rowCreds.Controls.Add(MakeLabel("API key:"));
            rowCreds.Controls.Add(txtApiKey);
            rowCreds.Controls.Add(btnForgetTop);
            rowCreds.Controls.Add(btnForgetHelp);
            rowCreds.Controls.Add(MakeLabel("Steam ID / URL / Vanity:", 12));
            rowCreds.Controls.Add(txtIdentity);
            rowCreds.Controls.Add(btnFetch);
            tlp.Controls.Add(rowCreds, 0, 0);

            // Row 1: search and selection buttons
            var rowSearch = MakeRow();
            rowSearch.Controls.Add(txtSearch);
            rowSearch.Controls.Add(btnSelectAll);
            rowSearch.Controls.Add(btnDeselectAll);
            rowSearch.Controls.Add(btnClearAll);
            tlp.Controls.Add(rowSearch, 0, 1);

            // Row 2: advanced options
            var advanced = new GroupBox
            {
                Text = "Advanced (optional)",
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 6)
            };
            var advFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Dock = DockStyle.Fill,
                Padding = new Padding(6)
            };
            advFlow.Controls.Add(chkMaxCoverage);
            advFlow.Controls.Add(chkIncludePlayedFree);
            advFlow.Controls.Add(chkIncludeFreeSub);
            advFlow.Controls.Add(chkSkipUnvetted);
            advFlow.Controls.Add(btnAdvancedHelp);
            advanced.Controls.Add(advFlow);
            tlp.Controls.Add(advanced, 0, 2);

            // Row 3: list
            clbGames.BorderStyle = BorderStyle.None;
            clbGames.IntegralHeight = false;
            clbGames.Margin = new Padding(0, 0, 0, 6);
            tlp.Controls.Add(clbGames, 0, 3);

            // Row 4: bottom controls
            var rowBottom = MakeRow();
            rowBottom.Margin = new Padding(0);
            rowBottom.Controls.Add(btnImportCsv);
            rowBottom.Controls.Add(btnImportHelp);
            rowBottom.Controls.Add(MakeLabel("Games per group:", 12));
            rowBottom.Controls.Add(nudGroupSize);
            rowBottom.Controls.Add(MakeLabel("Run seconds:", 12));
            rowBottom.Controls.Add(nudRunSeconds);
            rowBottom.Controls.Add(MakeLabel("Cooldown seconds:", 12));
            rowBottom.Controls.Add(nudCooldownSeconds);
            rowBottom.Controls.Add(chkClearAfterRound);

            // Export controls in their own panel, so they stay together when the row wraps.
            var exportGroup = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0)
            };
            exportGroup.Controls.Add(MakeLabel("Export for:", 12));
            exportGroup.Controls.Add(cboTargetOs);
            exportGroup.Controls.Add(cboTargetTool);
            exportGroup.Controls.Add(lblAsfBot);
            exportGroup.Controls.Add(txtAsfBot);
            exportGroup.Controls.Add(btnExport);
            rowBottom.Controls.Add(exportGroup);
            tlp.Controls.Add(rowBottom, 0, 4);

            // Status bar. Add the Fill control first and the Bottom control last,
            // so the status bar is docked first and the table fills the remaining space.
            statusStrip.Items.Add(lblStatus);
            Controls.Add(tlp);
            Controls.Add(statusStrip);
        }

        private void SetupTooltips()
        {
            tip.SetToolTip(chkMaxCoverage, "When ON: forces include_played_free_games=1, include_free_sub=1, skip_unvetted_apps=false and locks those options.");
            tip.SetToolTip(chkIncludePlayedFree, "include_played_free_games: include Free-to-Play titles you have played.");
            tip.SetToolTip(chkIncludeFreeSub, "include_free_sub: include games from free subs, giveaways, trials, etc.");
            tip.SetToolTip(chkSkipUnvetted, "skip_unvetted_apps: when checked, skip unvetted apps; unchecked = include all.");
            tip.SetToolTip(btnAdvancedHelp, "What do these advanced options mean?");
            tip.SetToolTip(btnForgetTop, "Delete the locally stored encrypted API key and identity, and clear the text fields.");
            tip.SetToolTip(btnForgetHelp, "What does 'Forget' do?");
            tip.SetToolTip(btnImportCsv, "Import a list of appids from a CSV file and check them in the list.");
            tip.SetToolTip(btnImportHelp, "What does Import (.csv) do?");
            tip.SetToolTip(btnExport, "Creates the idle script(s) and selected_games.csv for the chosen operating system and tool, in a folder you choose.");
            tip.SetToolTip(nudGroupSize, "How many games per category in the exported script (1-32).");
            tip.SetToolTip(cboTargetOs, "Operating system the exported scripts will run on.");
            tip.SetToolTip(cboTargetTool,
                "steam-idle.exe: the original format, Windows only (needs Idle Master Extended's steam-idle.exe and a running Steam client).\n" +
                "ArchiSteamFarm (ASF): idles through ASF, no Steam client needed.\n" +
                "Linux exports always use ASF.");
            tip.SetToolTip(txtAsfBot, "Name of the ASF bot (the config file name without .json). 'ASF' means all bots.");
            tip.SetToolTip(nudRunSeconds, "How long to run each category (in seconds).");
            tip.SetToolTip(nudCooldownSeconds, "Pause between categories (in seconds).");
            tip.SetToolTip(chkClearAfterRound,
                "When ON: the script clears the terminal each time all groups have been idled (one full round).\n" +
                "When OFF: the whole history stays on screen.");
        }

        private void WireEvents()
        {
            btnAdvancedHelp.Click += (_, __) => ShowAdvancedHelp();
            chkMaxCoverage.CheckedChanged += (_, __) => ApplyMaxCoverageMode();
            btnForgetTop.Click += (_, __) => ForgetSavedCredentials();
            btnForgetHelp.Click += (_, __) => ShowForgetHelp();

            btnFetch.Click += async (_, __) => await FetchGamesAsync();
            btnExport.Click += (_, __) => ExportAll();
            btnImportCsv.Click += (_, __) => ImportSelectionsCsv();
            btnImportHelp.Click += (_, __) => ShowImportHelp();
            cboTargetOs.DrawItem += DrawDarkComboItem;
            cboTargetTool.DrawItem += DrawDarkComboItem;
            cboTargetOs.SelectedIndexChanged += (_, __) => UpdateExportTargetUi();
            cboTargetTool.SelectedIndexChanged += (_, __) => UpdateExportTargetUi();

            // Debounced search: the list refreshes 250 ms after the last key press.
            filterTimer.Tick += (_, __) => { filterTimer.Stop(); ApplyFilter(); };
            txtSearch.TextChanged += (_, __) => { filterTimer.Stop(); filterTimer.Start(); };

            btnSelectAll.Click += (_, __) => SelectAllVisible();
            btnDeselectAll.Click += (_, __) => DeselectAllVisible();
            btnClearAll.Click += (_, __) => ClearAllSelections();
            clbGames.ItemCheck += ClbGames_ItemCheck;

            // Save credentials when the window closes (does nothing if both fields are empty,
            // for example right after pressing Forget).
            FormClosing += (_, __) => SaveCurrentCredentialsIfAny();

            txtIdentity.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) btnFetch.PerformClick(); };
            txtApiKey.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) btnFetch.PerformClick(); };
        }

        private void ApplyMaxCoverageMode()
        {
            if (chkMaxCoverage.Checked)
            {
                chkIncludePlayedFree.Checked = true;
                chkIncludeFreeSub.Checked = true;
                chkSkipUnvetted.Checked = false;
            }

            // AutoCheck = false keeps the box readable (not greyed out) but locked.
            bool editable = !chkMaxCoverage.Checked;
            chkIncludePlayedFree.AutoCheck = editable;
            chkIncludeFreeSub.AutoCheck = editable;
            chkSkipUnvetted.AutoCheck = editable;
        }

        // ---------------- Steam API ----------------

        private async Task FetchGamesAsync()
        {
            var key = txtApiKey.Text.Trim();
            var identity = txtIdentity.Text.Trim();

            if (string.IsNullOrWhiteSpace(key))
            {
                MessageBox.Show("Please enter your Steam Web API key.", "Missing API key", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(identity))
            {
                MessageBox.Show("Please enter your SteamID64, vanity name, or profile URL.", "Missing identity", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Save right away so the key is remembered even if the request fails.
            SaveCurrentCredentialsIfAny();

            try
            {
                UseWaitCursor = true;
                btnFetch.Enabled = false;
                lblStatus.Text = "Resolving SteamID...";

                var steamId = await ResolveSteamIdAsync(key, identity);
                if (steamId == null)
                {
                    lblStatus.Text = "Could not resolve SteamID.";
                    return;
                }

                lblStatus.Text = "Fetching games...";

                var baseUrl = "https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/?";
                var qp = new List<string>
                {
                    $"key={Uri.EscapeDataString(key)}",
                    $"steamid={Uri.EscapeDataString(steamId)}",
                    "include_appinfo=1",
                    "language=en"
                };

                bool includePlayedFree = chkMaxCoverage.Checked || chkIncludePlayedFree.Checked;
                bool includeFreeSub = chkMaxCoverage.Checked || chkIncludeFreeSub.Checked;
                bool skipUnvetted = !chkMaxCoverage.Checked && chkSkipUnvetted.Checked;

                qp.Add($"include_played_free_games={(includePlayedFree ? "1" : "0")}");
                qp.Add($"include_free_sub={(includeFreeSub ? "1" : "0")}");
                qp.Add($"skip_unvetted_apps={(skipUnvetted ? "true" : "false")}");

                var url = baseUrl + string.Join("&", qp);

                var json = await Http.GetStringAsync(url);
                var root = JsonSerializer.Deserialize<OwnedGamesRoot>(json);

                if (root?.Response?.Games == null)
                {
                    allGames = new();
                    ApplyFilter();
                    lblStatus.Text = "No games found (is the profile's game list public?).";
                    return;
                }

                allGames = root.Response.Games;

                // Keep earlier selections (for example from an imported CSV),
                // but drop ids that are not in the newly loaded library.
                var validIds = new HashSet<int>(allGames.Select(g => g.AppId));
                selectedAppIds.RemoveWhere(id => !validIds.Contains(id));

                ApplyFilter();
                lblStatus.Text = $"Loaded {allGames.Count} games. Selected {selectedAppIds.Count}.";

                SaveCurrentCredentialsIfAny();
            }
            catch (HttpRequestException ex)
            {
                MessageBox.Show($"HTTP error:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                lblStatus.Text = "Error";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Failed to fetch games:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                lblStatus.Text = "Error";
            }
            finally
            {
                UseWaitCursor = false;
                btnFetch.Enabled = true;
            }
        }

        private static bool LooksLikeSteamId64(string s)
        {
            if (s.Length < 17) return false;
            foreach (char c in s) if (!char.IsDigit(c)) return false;
            return s.StartsWith("765");
        }

        private async Task<string?> ResolveSteamIdAsync(string apiKey, string input)
        {
            var t = input.Trim().TrimEnd('/');

            if (LooksLikeSteamId64(t)) return t;

            if (t.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                t.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var uri = new Uri(t);
                    var segments = uri.AbsolutePath.Trim('/').Split('/');
                    if (segments.Length >= 2)
                    {
                        if (segments[0].Equals("profiles", StringComparison.OrdinalIgnoreCase) && LooksLikeSteamId64(segments[1]))
                            return segments[1];
                        if (segments[0].Equals("id", StringComparison.OrdinalIgnoreCase))
                            return await ResolveVanityAsync(apiKey, segments[1]);
                    }
                }
                catch { }
            }

            return await ResolveVanityAsync(apiKey, t);
        }

        private static async Task<string?> ResolveVanityAsync(string apiKey, string vanity)
        {
            try
            {
                var url = $"https://api.steampowered.com/ISteamUser/ResolveVanityURL/v1/?key={Uri.EscapeDataString(apiKey)}&vanityurl={Uri.EscapeDataString(vanity)}";
                var json = await Http.GetStringAsync(url);
                var data = JsonSerializer.Deserialize<VanityRoot>(json);

                if (data?.Response?.Success == 1 && !string.IsNullOrWhiteSpace(data.Response.SteamId))
                    return data.Response.SteamId;

                MessageBox.Show($"Could not resolve to SteamID64.\nInput: {vanity}", "Resolve failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error resolving vanity/profile.\n{ex.Message}", "Resolve error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return null;
            }
        }

        // ---------------- Filtering ----------------

        private void ApplyFilter()
        {
            var q = txtSearch.Text.Trim();
            IEnumerable<Game> view = allGames;

            if (!string.IsNullOrEmpty(q))
                view = view.Where(g => (g.Name ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);

            var ordered = view.OrderBy(g => g.Name ?? "", StringComparer.CurrentCultureIgnoreCase).ToList();

            _suppressItemCheck = true;
            clbGames.BeginUpdate();
            clbGames.Items.Clear();
            foreach (var g in ordered)
            {
                var item = new GameListItem(g);
                var isChecked = selectedAppIds.Contains(g.AppId);
                clbGames.Items.Add(item, isChecked);
            }
            clbGames.EndUpdate();
            _suppressItemCheck = false;

            lblStatus.Text = string.IsNullOrEmpty(q)
                ? $"Loaded {allGames.Count} games. Selected {selectedAppIds.Count}."
                : $"Showing {clbGames.Items.Count} / {allGames.Count} (filter active). Selected {selectedAppIds.Count}.";
        }

        private void ClbGames_ItemCheck(object? sender, ItemCheckEventArgs e)
        {
            if (_suppressItemCheck) return;
            if (e.Index < 0 || e.Index >= clbGames.Items.Count) return;
            if (clbGames.Items[e.Index] is not GameListItem item) return;

            if (e.NewValue == CheckState.Checked)
                selectedAppIds.Add(item.Game.AppId);
            else
                selectedAppIds.Remove(item.Game.AppId);

            lblStatus.Text = $"Selected: {selectedAppIds.Count}";
        }

        private void SelectAllVisible()
        {
            _suppressItemCheck = true;
            clbGames.BeginUpdate();
            for (int i = 0; i < clbGames.Items.Count; i++)
            {
                if (clbGames.Items[i] is GameListItem item)
                {
                    selectedAppIds.Add(item.Game.AppId);
                    clbGames.SetItemChecked(i, true);
                }
            }
            clbGames.EndUpdate();
            _suppressItemCheck = false;
            lblStatus.Text = $"Selected {clbGames.Items.Count} visible. Total selected: {selectedAppIds.Count}.";
        }

        private void DeselectAllVisible()
        {
            _suppressItemCheck = true;
            clbGames.BeginUpdate();
            for (int i = 0; i < clbGames.Items.Count; i++)
            {
                if (clbGames.Items[i] is GameListItem item)
                {
                    selectedAppIds.Remove(item.Game.AppId);
                    clbGames.SetItemChecked(i, false);
                }
            }
            clbGames.EndUpdate();
            _suppressItemCheck = false;
            lblStatus.Text = $"Deselected visible. Total selected: {selectedAppIds.Count}.";
        }

        private void ClearAllSelections()
        {
            selectedAppIds.Clear();
            _suppressItemCheck = true;
            clbGames.BeginUpdate();
            for (int i = 0; i < clbGames.Items.Count; i++)
                clbGames.SetItemChecked(i, false);
            clbGames.EndUpdate();
            _suppressItemCheck = false;
            lblStatus.Text = "All selections cleared.";
        }

        // ---------------- Export / Import ----------------

        private static string PsSingleQuoted(string? s) => (s ?? "").Replace("'", "''");

        private static string CsvEscape(string? s)
        {
            s ??= "";
            var needsQuotes = s.Contains(',') || s.Contains('"') || s.Contains('\n') || s.Contains('\r');
            if (needsQuotes) return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        private void InitExportTargets()
        {
            cboTargetOs.Items.AddRange(new object[] { "Windows", "Linux" });
            cboTargetTool.Items.AddRange(new object[] { "steam-idle.exe", "ArchiSteamFarm (ASF)" });
            FitComboToItems(cboTargetOs);
            FitComboToItems(cboTargetTool);

            // Running under Wine usually means the user is on Linux, so default to Linux + ASF there.
            if (IsRunningUnderWine())
            {
                cboTargetOs.SelectedIndex = OsLinux;
                cboTargetTool.SelectedIndex = ToolAsf;
            }
            else
            {
                cboTargetOs.SelectedIndex = OsWindows;
                cboTargetTool.SelectedIndex = ToolSteamIdle;
            }
            UpdateExportTargetUi();
        }

        private static bool IsRunningUnderWine()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Wine", false);
                return key != null;
            }
            catch
            {
                return false;
            }
        }

        private void UpdateExportTargetUi()
        {
            // steam-idle.exe is Windows-only, so Linux exports always use ASF.
            bool linux = cboTargetOs.SelectedIndex == OsLinux;
            if (linux && cboTargetTool.SelectedIndex != ToolAsf)
                cboTargetTool.SelectedIndex = ToolAsf;
            cboTargetTool.Enabled = !linux;

            bool asf = cboTargetTool.SelectedIndex == ToolAsf;
            lblAsfBot.Visible = asf;
            txtAsfBot.Visible = asf;
        }

        // Makes a combo box wide enough for its longest item, plus the drop-down arrow.
        private static void FitComboToItems(ComboBox cbo)
        {
            cbo.ItemHeight = cbo.Font.Height + 4;
            int widest = 0;
            foreach (var item in cbo.Items)
                widest = Math.Max(widest, TextRenderer.MeasureText(item?.ToString() ?? "", cbo.Font).Width);
            cbo.Width = widest + SystemInformation.VerticalScrollBarWidth + 16;
            cbo.DropDownWidth = cbo.Width;
        }

        // Draws combo box items in the dark theme. The closed box is drawn without the
        // blue selection highlight; only the hovered row in the open list is highlighted.
        private void DrawDarkComboItem(object? sender, DrawItemEventArgs e)
        {
            if (sender is not ComboBox cbo)
                return;

            bool inDropDownList = (e.State & DrawItemState.ComboBoxEdit) == 0;
            bool highlighted = inDropDownList && (e.State & DrawItemState.Selected) != 0;

            using (var back = new SolidBrush(highlighted ? BgButton : BgInput))
                e.Graphics.FillRectangle(back, e.Bounds);

            if (e.Index < 0)
                return;

            var text = cbo.Items[e.Index]?.ToString() ?? "";
            var fore = cbo.Enabled ? FgInput : Color.FromArgb(150, 150, 150);
            var bounds = new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, text, cbo.Font, bounds, fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private void ExportAll()
        {
            var selected = allGames.Where(g => selectedAppIds.Contains(g.AppId))
                                   .OrderBy(g => g.Name ?? "", StringComparer.CurrentCultureIgnoreCase)
                                   .ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Select at least one game before exporting.", "No selection", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            int groupSize = Math.Max(1, Math.Min(32, (int)nudGroupSize.Value));
            int runSeconds = Math.Max(1, Math.Min(86400, (int)nudRunSeconds.Value));
            int cooldownSeconds = Math.Max(0, Math.Min(3600, (int)nudCooldownSeconds.Value));
            bool clearAfterRound = chkClearAfterRound.Checked;

            // Linux exports always use ASF (steam-idle.exe is Windows-only).
            bool linux = cboTargetOs.SelectedIndex == OsLinux;
            bool asf = linux || cboTargetTool.SelectedIndex == ToolAsf;

            // The bot name is written into the scripts, so only allow safe characters.
            string bot = "ASF";
            if (asf)
            {
                bot = txtAsfBot.Text.Trim();
                if (bot.Length == 0) bot = "ASF";
                if (!Regex.IsMatch(bot, @"^[A-Za-z0-9_.,\-]+$"))
                {
                    MessageBox.Show(
                        "The ASF bot name may only contain letters, numbers and the characters _ . , -\n" +
                        "Use 'ASF' to target all bots.",
                        "Invalid bot name", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            var chunks = Chunk(selected, groupSize).ToList();

            var csv = new StringBuilder();
            csv.Append("appid,name\n");
            foreach (var g in selected)
                csv.Append($"{g.AppId},{CsvEscape(g.Name ?? $"App {g.AppId}")}\n");

            // File name + content. Line endings are normalized per target OS when writing.
            var files = new List<(string Name, string Content)>
            {
                ("selected_games.csv", csv.ToString())
            };

            string nextSteps;
            if (linux)
            {
                files.Add(("idle_asf.sh", FillTemplate(AsfShTemplate, bot, groupSize, runSeconds, cooldownSeconds, clearAfterRound)));
                nextSteps =
                    "Start ASF (./ArchiSteamFarm) and wait until it has logged in, then open a terminal " +
                    "in this folder and run:\n\n" +
                    "  chmod +x idle_asf.sh\n" +
                    "  ./idle_asf.sh\n\n" +
                    "In the ASF bot config, keep GamesPlayedWhileIdle empty and set " +
                    "FarmingPreferences to FarmingPausedByDefault.";
            }
            else if (!asf)
            {
                files.Add(("games.ps1", BuildSteamIdlePs(chunks, runSeconds, cooldownSeconds, clearAfterRound)));
                files.Add(("start.bat", BuildStartBat("games.ps1")));
                nextSteps =
                    "Put these files in the same folder as steam-idle.exe, start Steam, then run start.bat.";
            }
            else
            {
                files.Add(("idle_asf.ps1", FillTemplate(AsfPsTemplate, bot, groupSize, runSeconds, cooldownSeconds, clearAfterRound)));
                files.Add(("start.bat", BuildStartBat("idle_asf.ps1")));
                nextSteps =
                    "Start ArchiSteamFarm.exe and wait until it has logged in, then run start.bat.\n\n" +
                    "In the ASF bot config, keep GamesPlayedWhileIdle empty and set " +
                    "FarmingPreferences to FarmingPausedByDefault.";
            }

            using var fbd = new FolderBrowserDialog
            {
                Description = asf
                    ? "Select the folder where the files will be created (for example the ASF folder)."
                    : "Select the folder where steam-idle.exe is located."
            };
            if (fbd.ShowDialog(this) != DialogResult.OK)
                return;

            var written = new List<string>();
            try
            {
                foreach (var (name, content) in files)
                {
                    var path = Path.Combine(fbd.SelectedPath, name);
                    var text = NormalizeLineEndings(content, linux);

                    // Windows: UTF-8 with BOM so Windows PowerShell 5.1 reads non-ASCII game names
                    // correctly (start.bat stays without BOM, as before). Linux: UTF-8 without BOM.
                    bool bom = !linux && !name.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
                    File.WriteAllText(path, text, new UTF8Encoding(bom));
                    written.Add(path);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Export failed:\n{ex.Message}", "Export error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                lblStatus.Text = "Export failed.";
                return;
            }

            MessageBox.Show(
                $"Created files:\n\n{string.Join("\n", written)}\n\nNext steps:\n{nextSteps}",
                "Export complete",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);

            lblStatus.Text =
                $"Exported {selected.Count} games in {chunks.Count} groups (size {groupSize}) " +
                $"for {cboTargetOs.Text} / {cboTargetTool.Text}. Run {runSeconds}s, cooldown {cooldownSeconds}s.";
        }

        private static string NormalizeLineEndings(string text, bool linux)
        {
            var lf = text.Replace("\r\n", "\n");
            return linux ? lf : lf.Replace("\n", "\r\n");
        }

        private static string BuildStartBat(string scriptName)
        {
            return "@echo off\n" +
                   "title Steam Idle Starter\n" +
                   "chcp 65001 >NUL\n" +
                   "color 0A\n" +
                   "cd /d \"%~dp0\"\n" +
                   "echo Starting PowerShell idle script...\n" +
                   $"powershell -ExecutionPolicy Bypass -NoProfile -File \"%~dp0{scriptName}\"\n" +
                   "echo.\n" +
                   "pause";
        }

        private static string FillTemplate(string template, string bot, int groupSize, int runSeconds, int cooldownSeconds,
                                           bool clearAfterRound)
        {
            return template
                .Replace("@@CLEAR_AFTER_ROUND@@", clearAfterRound ? "1" : "0")
                .Replace("@@BOT@@", bot)
                .Replace("@@GROUP_SIZE@@", groupSize.ToString())
                .Replace("@@RUN_SECONDS@@", runSeconds.ToString())
                .Replace("@@COOLDOWN_SECONDS@@", cooldownSeconds.ToString());
        }

        // Original format: PowerShell script that launches steam-idle.exe for each game.
        private static string BuildSteamIdlePs(List<List<Game>> chunks, int runSeconds, int cooldownSeconds, bool clearAfterRound)
        {
            var ps = new StringBuilder();
            ps.AppendLine("# Auto-generated by Steam Games Picker");
            ps.AppendLine("$gameCategories = @(");

            for (int ci = 0; ci < chunks.Count; ci++)
            {
                var chunk = chunks[ci];
                ps.AppendLine("    @(");
                for (int gi = 0; gi < chunk.Count; gi++)
                {
                    var g = chunk[gi];
                    var safe = PsSingleQuoted(g.Name ?? $"App {g.AppId}");
                    var comma = (gi < chunk.Count - 1) ? "," : "";
                    ps.AppendLine($"        @{{Name='{safe}'; ID={g.AppId}}}{comma}");
                }
                var chunkComma = (ci < chunks.Count - 1) ? "," : "";
                ps.AppendLine($"    ){chunkComma}");
            }
            ps.AppendLine(")");
            ps.AppendLine();

            // Normalize to array-of-arrays (fix single-category/flattened case)
            ps.AppendLine("# --- Normalize to array-of-arrays (fix single-category/flattened case) ---");
            ps.AppendLine("if ($gameCategories.Count -gt 0) {");
            ps.AppendLine("    $first = $gameCategories[0]");
            ps.AppendLine("    if ($first -is [hashtable] -and $first.ContainsKey('ID')) {");
            ps.AppendLine("        $gameCategories = ,@($gameCategories)");
            ps.AppendLine("    }");
            ps.AppendLine("    elseif ($first -is [pscustomobject] -and ($first | Get-Member -Name ID -MemberType NoteProperty)) {");
            ps.AppendLine("        $gameCategories = ,@($gameCategories)");
            ps.AppendLine("    }");
            ps.AppendLine("}");
            ps.AppendLine();

            // Configurable timers
            ps.AppendLine($"$runSeconds = {runSeconds}");
            ps.AppendLine($"$cooldownSeconds = {cooldownSeconds}");
            ps.AppendLine();

            // Robust script directory preamble
            ps.AppendLine("# Resolve script directory robustly");
            ps.AppendLine("$script:Here = $PSScriptRoot");
            ps.AppendLine("if (-not $script:Here -or [string]::IsNullOrWhiteSpace($script:Here)) {");
            ps.AppendLine("    if ($PSCommandPath) { $script:Here = Split-Path -Parent $PSCommandPath }");
            ps.AppendLine("}");
            ps.AppendLine("if (-not $script:Here -or [string]::IsNullOrWhiteSpace($script:Here)) {");
            ps.AppendLine("    $script:Here = (Get-Location).Path");
            ps.AppendLine("}");
            ps.AppendLine();

            // Start-Games: launch ALL games in the category at once
            ps.AppendLine("function Start-Games {");
            ps.AppendLine("    param ($gameList)");
            ps.AppendLine();
            ps.AppendLine("    # Ensure we have a concrete array of games");
            ps.AppendLine("    $list = @($gameList)");
            ps.AppendLine("    Write-Host (\"Items in this category: {0}\" -f $list.Count)");
            ps.AppendLine();
            ps.AppendLine("    $exe  = Join-Path $script:Here 'steam-idle.exe'");
            ps.AppendLine("    if (-not (Test-Path $exe)) {");
            ps.AppendLine("        Write-Error \"steam-idle.exe not found at $exe\"");
            ps.AppendLine("        return");
            ps.AppendLine("    }");
            ps.AppendLine();
            ps.AppendLine("    $launched = @()");
            ps.AppendLine("    foreach ($game in $list) {");
            ps.AppendLine("        Write-Host (\"{0} (ID: {1})...\" -f $game.Name, $game.ID)");
            ps.AppendLine("        $p = Start-Process -FilePath $exe -ArgumentList $game.ID -WindowStyle Minimized -PassThru -ErrorAction SilentlyContinue");
            ps.AppendLine("        if ($p) { $launched += $p }");
            ps.AppendLine("        Start-Sleep -Milliseconds 150  # small gap so process creation won't choke");
            ps.AppendLine("    }");
            ps.AppendLine();
            ps.AppendLine("    if ($launched.Count -gt 0) {");
            ps.AppendLine("        Write-Host (\"Launched in this category: {0}, running now:\" -f $launched.Count)");
            ps.AppendLine("        $launched | ForEach-Object { Write-Host (\" - PID {0}\" -f $_.Id) }");
            ps.AppendLine("    }");
            ps.AppendLine();
            ps.AppendLine("    Start-Timer -timeout $runSeconds");
            ps.AppendLine("}");
            ps.AppendLine();

            ps.AppendLine("function Stop-Games {");
            ps.AppendLine("    Write-Host \"Stopping all steam-idle.exe processes...\"");
            ps.AppendLine("    Get-Process -Name \"steam-idle\" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue");
            ps.AppendLine("    Start-Timer -timeout $cooldownSeconds");
            ps.AppendLine("}");
            ps.AppendLine();

            ps.AppendLine("function Start-Timer {");
            ps.AppendLine("    param ([int]$timeout)");
            ps.AppendLine("    $elapsed = 0");
            ps.AppendLine("    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()");
            ps.AppendLine("    while ($elapsed -lt $timeout) {");
            ps.AppendLine("        Write-Host \"`rTime remaining: $($timeout - $elapsed) seconds. Press 'y' to skip: \" -NoNewline");
            ps.AppendLine("        if ([console]::KeyAvailable) {");
            ps.AppendLine("            $key = [console]::ReadKey($true).KeyChar");
            ps.AppendLine("            if ($key -eq \"y\") {");
            ps.AppendLine("                Write-Host \"Skip accepted. Moving forward.\"");
            ps.AppendLine("                return");
            ps.AppendLine("            }");
            ps.AppendLine("        }");
            ps.AppendLine("        Start-Sleep -Seconds 1");
            ps.AppendLine("        $elapsed = [math]::Round($stopwatch.Elapsed.TotalSeconds)");
            ps.AppendLine("    }");
            ps.AppendLine("    Write-Host \"Proceeding to the next step...\"");
            ps.AppendLine("}");
            ps.AppendLine();

            ps.AppendLine("while ($true) {");
            ps.AppendLine("    foreach ($gameList in $gameCategories) {");
            ps.AppendLine("        Write-Host \"Starting a new game category...\"");
            ps.AppendLine("        Start-Games -gameList $gameList");
            ps.AppendLine("        Stop-Games");
            ps.AppendLine("    }");
            if (clearAfterRound)
                ps.AppendLine("    Clear-Host  # all categories done: clear the window");
            ps.AppendLine("    Write-Host \"Restarting loop...\"");
            ps.AppendLine("}");

            return ps.ToString();
        }

        // ---------------- Script templates ----------------
        // Placeholders: @@BOT@@, @@GROUP_SIZE@@, @@RUN_SECONDS@@, @@COOLDOWN_SECONDS@@,
        // @@CLEAR_AFTER_ROUND@@ (see FillTemplate).
        // Raw string literals: the content starts at column 0, so the closing """ is at column 0 too.

        // Linux + ASF: idle_asf.sh
        private const string AsfShTemplate = """
#!/usr/bin/env bash
# Generated by Idle Master Game Picker (Linux + ArchiSteamFarm).
#
# Reads selected_games.csv and idles the games in groups (max 32) through
# ArchiSteamFarm (ASF): play a group for RUN_SECONDS, stop it, wait
# COOLDOWN_SECONDS, move to the next group, and loop forever.
#
# Requirements:
#   - ASF running on this machine (IPC enabled, default http://localhost:1242)
#   - In the bot config: GamesPlayedWhileIdle empty,
#     FarmingPreferences = FarmingPausedByDefault
#
# Usage:
#   chmod +x idle_asf.sh
#   ./idle_asf.sh [path/to/selected_games.csv]
#
# The defaults below come from the export settings. They can be overridden
# with environment variables, e.g.:
#   BOT=mybot RUN_SECONDS=7200 ./idle_asf.sh
#
# CLEAR_AFTER_ROUND=1 clears the terminal each time all groups have been
# idled (one full round); 0 keeps the whole history on screen.
#
# Optional: ASF_URL=http://localhost:1242, ASF_PASSWORD=... (only if
# IPCPassword is set in ASF.json)

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
CSV="${1:-$SCRIPT_DIR/selected_games.csv}"
ASF_URL="${ASF_URL:-http://localhost:1242}"
ASF_PASSWORD="${ASF_PASSWORD:-}"
BOT="${BOT:-@@BOT@@}"
GROUP_SIZE="${GROUP_SIZE:-@@GROUP_SIZE@@}"
RUN_SECONDS="${RUN_SECONDS:-@@RUN_SECONDS@@}"
COOLDOWN_SECONDS="${COOLDOWN_SECONDS:-@@COOLDOWN_SECONDS@@}"
CLEAR_AFTER_ROUND="${CLEAR_AFTER_ROUND:-@@CLEAR_AFTER_ROUND@@}"

die() { echo "ERROR: $*" >&2; exit 1; }

command -v curl >/dev/null || die "curl is not installed."
[[ -f "$CSV" ]] || die "File not found: $CSV"
[[ "$GROUP_SIZE" =~ ^[0-9]+$ ]] && (( GROUP_SIZE >= 1 && GROUP_SIZE <= 32 )) \
    || die "GROUP_SIZE must be a number between 1 and 32."
[[ "$RUN_SECONDS" =~ ^[0-9]+$ ]] || die "RUN_SECONDS must be a number."
[[ "$COOLDOWN_SECONDS" =~ ^[0-9]+$ ]] || die "COOLDOWN_SECONDS must be a number."
[[ "$CLEAR_AFTER_ROUND" =~ ^[01]$ ]] || die "CLEAR_AFTER_ROUND must be 0 or 1."

# Read "appid,name" rows (skip header, strip BOM and CR).
# The name is everything after the first comma; quoted names
# ("Name, with comma") are unquoted and "" becomes ".
APPIDS=()
NAMES=()
while IFS= read -r line; do
    appid="${line%%,*}"
    [[ "$appid" =~ ^[0-9]+$ ]] || continue
    name=""
    [[ "$line" == *,* ]] && name="${line#*,}"
    if [[ "$name" == \"*\" ]]; then
        name="${name:1:${#name}-2}"
        name="${name//\"\"/\"}"
    fi
    APPIDS+=("$appid")
    NAMES+=("${name:-App $appid}")
done < <(sed '1s/^\xEF\xBB\xBF//' "$CSV" | tr -d '\r' | tail -n +2)
(( ${#APPIDS[@]} > 0 )) || die "No app IDs found in $CSV."

# Send one command to ASF and print its reply.
asf_command() {
    local cmd="$1"
    local auth=()
    [[ -n "$ASF_PASSWORD" ]] && auth=(-H "Authentication: $ASF_PASSWORD")
    local reply
    if ! reply=$(curl -sS --max-time 30 -X POST "$ASF_URL/Api/Command" \
            -H "Content-Type: application/json" "${auth[@]}" \
            -d "{\"Command\": \"$cmd\"}" 2>&1); then
        echo "  Could not reach ASF: $reply" >&2
        return 1
    fi
    # Show only the "Result" text if present, otherwise the raw reply.
    local result
    result=$(printf '%s' "$reply" | sed -n 's/.*"Result":"\([^"]*\)".*/\1/p')
    result="${result:-$reply}"
    # The play reply repeats every app ID; shorten it.
    if [[ "$result" == *"Playing selected"* ]]; then
        result="${result%%Playing*}games started"
    fi
    echo "  ASF: $result"
}

countdown() {
    local seconds="$1" key
    while (( seconds > 0 )); do
        printf '\r  Time remaining: %02d:%02d:%02d  (press y to skip) ' \
            $(( seconds / 3600 )) $(( seconds % 3600 / 60 )) $(( seconds % 60 ))
        if [[ -t 0 ]]; then
            # Interactive terminal: wait 1 second for a key press.
            if read -r -s -n 1 -t 1 key 2>/dev/null && [[ "$key" == "y" ]]; then
                echo; echo "  Skipped."
                return
            fi
        else
            # No terminal (e.g. started in the background): just sleep.
            sleep 1
        fi
        seconds=$(( seconds - 1 ))
    done
    echo
}

cleanup() {
    echo
    echo "Stopping idling..."
    asf_command "reset $BOT" || true
    exit 0
}
trap cleanup INT TERM

# Check that ASF is running before starting.
asf_command "version" >/dev/null \
    || die "ASF is not responding at $ASF_URL. Start ASF first (./ArchiSteamFarm)."

TOTAL_GROUPS=$(( (${#APPIDS[@]} + GROUP_SIZE - 1) / GROUP_SIZE ))
echo "Loaded ${#APPIDS[@]} games from $CSV"
echo "Bot: $BOT | groups: $TOTAL_GROUPS | group size: $GROUP_SIZE | run: ${RUN_SECONDS}s | cooldown: ${COOLDOWN_SECONDS}s"
echo "Press Ctrl+C to stop."

ROUND=1
while true; do
    for (( i = 0; i < ${#APPIDS[@]}; i += GROUP_SIZE )); do
        group=("${APPIDS[@]:i:GROUP_SIZE}")
        ids=$(IFS=,; echo "${group[*]}")
        echo
        echo "[Round $ROUND] Group $(( i / GROUP_SIZE + 1 ))/$TOTAL_GROUPS: ${#group[@]} games"
        for (( j = 0; j < ${#group[@]}; j++ )); do
            printf '  %s (ID: %s)\n' "${NAMES[i + j]}" "${group[j]}"
        done
        asf_command "play $BOT $ids" || true
        countdown "$RUN_SECONDS"

        echo "Stopping group..."
        asf_command "reset $BOT" || true
        countdown "$COOLDOWN_SECONDS"
    done
    # All groups done: optionally clear the terminal (only when output is a terminal).
    if [[ "$CLEAR_AFTER_ROUND" == "1" && -t 1 ]]; then
        printf '\033[2J\033[3J\033[H'
        echo "Round $ROUND complete. Starting round $(( ROUND + 1 ))..."
    fi
    ROUND=$(( ROUND + 1 ))
done
""";

        // Windows + ASF: idle_asf.ps1
        private const string AsfPsTemplate = """
# Generated by Idle Master Game Picker (Windows + ArchiSteamFarm).
#
# Idles the games in selected_games.csv in groups (max 32) through
# ArchiSteamFarm (ASF): play a group for RunSeconds, stop it, wait
# CooldownSeconds, move to the next group, and loop forever.
# Ctrl+C stops idling.
#
# Requirements:
#   - ASF running on this machine (IPC enabled, default http://localhost:1242)
#   - In the bot config: GamesPlayedWhileIdle empty,
#     FarmingPreferences = FarmingPausedByDefault
#
# Usage: double-click start.bat, or
#   powershell -ExecutionPolicy Bypass -File idle_asf.ps1
#   powershell -ExecutionPolicy Bypass -File idle_asf.ps1 -Bot mybot -RunSeconds 7200
# -ClearAfterRound 1 clears the window each time all groups have been idled
# (one full round); 0 keeps the whole history on screen.
# The defaults below come from the export settings.

param(
    [string]$Csv = "",
    [string]$Bot = "@@BOT@@",
    [ValidateRange(1, 32)][int]$GroupSize = @@GROUP_SIZE@@,
    [ValidateRange(1, 604800)][int]$RunSeconds = @@RUN_SECONDS@@,
    [ValidateRange(0, 86400)][int]$CooldownSeconds = @@COOLDOWN_SECONDS@@,
    [ValidateRange(0, 1)][int]$ClearAfterRound = @@CLEAR_AFTER_ROUND@@,
    [string]$AsfUrl = "http://localhost:1242",
    [string]$AsfPassword = ""
)

$ErrorActionPreference = "Stop"

# Resolve the script folder (works in Windows PowerShell 5.1 and PowerShell 7).
$here = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($here)) { $here = (Get-Location).Path }
if ([string]::IsNullOrWhiteSpace($Csv)) { $Csv = Join-Path $here "selected_games.csv" }

if (-not (Test-Path -LiteralPath $Csv)) {
    Write-Host "ERROR: File not found: $Csv" -ForegroundColor Red
    exit 1
}

# Import-Csv handles quoted names, commas inside names and the UTF-8 BOM.
$games = @(
    Import-Csv -LiteralPath $Csv -Encoding UTF8 |
        Where-Object { $_.appid -match '^\d+$' } |
        ForEach-Object {
            $name = if ([string]::IsNullOrWhiteSpace($_.name)) { "App $($_.appid)" } else { $_.name }
            [pscustomobject]@{ ID = $_.appid; Name = $name }
        }
)

if ($games.Count -eq 0) {
    Write-Host "ERROR: No app IDs found in $Csv" -ForegroundColor Red
    exit 1
}

function Invoke-AsfCommand {
    param([string]$Command)

    $headers = @{}
    if ($AsfPassword) { $headers["Authentication"] = $AsfPassword }
    $body = @{ Command = $Command } | ConvertTo-Json -Compress

    try {
        $reply = Invoke-RestMethod -Method Post -Uri "$AsfUrl/Api/Command" `
            -ContentType "application/json" -Headers $headers -Body $body -TimeoutSec 30
    }
    catch {
        Write-Host "  Could not reach ASF: $($_.Exception.Message)" -ForegroundColor Red
        return $false
    }

    $result = [string]$reply.Result
    # The play reply repeats every app ID; shorten it.
    if ($result -like "*Playing selected*") {
        $result = $result.Substring(0, $result.IndexOf("Playing")) + "games started"
    }
    Write-Host "  ASF: $result"
    return $true
}

function Start-Countdown {
    param([int]$Seconds)

    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        $left = $Seconds - [int][math]::Floor($stopwatch.Elapsed.TotalSeconds)
        if ($left -le 0) { break }

        $time = [TimeSpan]::FromSeconds($left).ToString("hh\:mm\:ss")
        Write-Host "`r  Time remaining: $time  (press y to skip) " -NoNewline

        try {
            if ([Console]::KeyAvailable) {
                $key = [Console]::ReadKey($true).KeyChar
                if ($key -eq 'y') {
                    Write-Host ""
                    Write-Host "  Skipped."
                    return
                }
            }
        }
        catch {
            # No interactive console (e.g. output redirected): just wait.
        }
        Start-Sleep -Milliseconds 250
    }
    Write-Host ""
}

# Check that ASF is running before starting.
if (-not (Invoke-AsfCommand "version")) {
    Write-Host "ERROR: ASF is not responding at $AsfUrl. Start ArchiSteamFarm.exe first." -ForegroundColor Red
    exit 1
}

$totalGroups = [math]::Ceiling($games.Count / $GroupSize)
Write-Host "Loaded $($games.Count) games from $Csv"
Write-Host "Bot: $Bot | groups: $totalGroups | group size: $GroupSize | run: ${RunSeconds}s | cooldown: ${CooldownSeconds}s"
Write-Host "Press Ctrl+C to stop."

$round = 1
try {
    while ($true) {
        for ($i = 0; $i -lt $games.Count; $i += $GroupSize) {
            $last = [math]::Min($i + $GroupSize, $games.Count) - 1
            $group = @($games[$i..$last])
            $groupNumber = [math]::Floor($i / $GroupSize) + 1

            Write-Host ""
            Write-Host "[Round $round] Group $groupNumber/${totalGroups}: $($group.Count) games"
            foreach ($game in $group) {
                Write-Host ("  {0} (ID: {1})" -f $game.Name, $game.ID)
            }

            $ids = ($group | ForEach-Object { $_.ID }) -join ","
            [void](Invoke-AsfCommand "play $Bot $ids")
            Start-Countdown $RunSeconds

            Write-Host "Stopping group..."
            [void](Invoke-AsfCommand "reset $Bot")
            Start-Countdown $CooldownSeconds
        }
        # All groups done: optionally clear the window.
        if ($ClearAfterRound -eq 1) {
            Clear-Host
            Write-Host "Round $round complete. Starting round $($round + 1)..."
        }
        $round++
    }
}
finally {
    # Runs also when the user presses Ctrl+C.
    Write-Host ""
    Write-Host "Stopping idling..."
    [void](Invoke-AsfCommand "reset $Bot")
}
""";

        private void ImportSelectionsCsv()
        {
            using var ofd = new OpenFileDialog
            {
                Title = "Import selections CSV",
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                Multiselect = false
            };
            if (ofd.ShowDialog(this) != DialogResult.OK)
                return;

            int imported = 0;
            try
            {
                foreach (var raw in File.ReadLines(ofd.FileName, Encoding.UTF8))
                {
                    var line = raw.Trim().TrimStart('\uFEFF');
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    if (line.StartsWith("appid", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var first = line.Split(',', 2)[0].Trim().Trim('"');
                    if (int.TryParse(first, out int appId))
                    {
                        if (selectedAppIds.Add(appId)) imported++;
                    }
                }

                _suppressItemCheck = true;
                clbGames.BeginUpdate();
                for (int i = 0; i < clbGames.Items.Count; i++)
                {
                    if (clbGames.Items[i] is GameListItem item)
                        clbGames.SetItemChecked(i, selectedAppIds.Contains(item.Game.AppId));
                }
                clbGames.EndUpdate();
                _suppressItemCheck = false;

                lblStatus.Text = $"Imported {imported} appIDs from CSV. Total selected: {selectedAppIds.Count}.";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Import failed:\n{ex.Message}", "CSV import error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ---------------- Encrypted persistence (DPAPI, current user + entropy) ----------------

        private static string GetStoragePath()
        {
            // AppData\Roaming is not cleaned automatically, unlike the TEMP folder.
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "IdleMasterGamePicker");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "idle_master_game_picker.dat");
        }

        private static byte[] GetMachineEntropy()
        {
            try
            {
                using var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Default)
                                           .OpenSubKey(@"SOFTWARE\Microsoft\Cryptography", false);
                var mg = key?.GetValue("MachineGuid") as string;
                if (!string.IsNullOrEmpty(mg))
                    return Encoding.UTF8.GetBytes(mg);
            }
            catch { }

            var fallback = Environment.MachineName + "|" + Environment.ProcessorCount + "|" + Environment.OSVersion.VersionString;
            return Encoding.UTF8.GetBytes(fallback);
        }

        private class PersistedCredentials
        {
            public string? ApiKey { get; set; }
            public string? Identity { get; set; }
        }

        private void SaveCredentialsEncrypted(string apiKey, string identity)
        {
            try
            {
                var creds = new PersistedCredentials { ApiKey = apiKey, Identity = identity };
                var json = JsonSerializer.Serialize(creds);
                var plain = Encoding.UTF8.GetBytes(json);

                var entropy = GetMachineEntropy();
                var encrypted = ProtectedData.Protect(plain, entropy, DataProtectionScope.CurrentUser);
                var b64 = Convert.ToBase64String(encrypted);

                File.WriteAllText(GetStoragePath(), b64, new UTF8Encoding(false));
                lblStatus.Text = "Encrypted settings saved.";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Saving settings failed:\n{ex.Message}", "Save error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                lblStatus.Text = "Save failed.";
            }
        }

        private (string? apiKey, string? identity) LoadCredentialsEncrypted()
        {
            try
            {
                var path = GetStoragePath();
                if (!File.Exists(path)) return (null, null);

                var b64 = File.ReadAllText(path, Encoding.UTF8).Trim().TrimStart('\uFEFF');
                if (string.IsNullOrEmpty(b64)) return (null, null);

                var encrypted = Convert.FromBase64String(b64);
                var entropy = GetMachineEntropy();
                var plain = ProtectedData.Unprotect(encrypted, entropy, DataProtectionScope.CurrentUser);
                var json = Encoding.UTF8.GetString(plain);

                var creds = JsonSerializer.Deserialize<PersistedCredentials>(json);
                lblStatus.Text = "Encrypted settings loaded.";
                return (creds?.ApiKey, creds?.Identity);
            }
            catch (CryptographicException)
            {
                try { File.Delete(GetStoragePath()); } catch { }
                lblStatus.Text = "Saved settings could not be decrypted (different user or machine).";
                return (null, null);
            }
            catch (FormatException)
            {
                try { File.Delete(GetStoragePath()); } catch { }
                lblStatus.Text = "Saved settings file was corrupted and was removed.";
                return (null, null);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Loading settings failed:\n{ex.Message}", "Load error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                lblStatus.Text = "Load failed.";
                return (null, null);
            }
        }

        private void DeleteStoredCredentials()
        {
            try
            {
                var p = GetStoragePath();
                if (File.Exists(p)) File.Delete(p);
                lblStatus.Text = "Saved credentials removed.";
            }
            catch
            {
                lblStatus.Text = "Failed to remove saved credentials.";
            }
        }

        private void TryLoadSavedCredentials()
        {
            var (apiKey, identity) = LoadCredentialsEncrypted();
            if (!string.IsNullOrEmpty(apiKey)) txtApiKey.Text = apiKey;
            if (!string.IsNullOrEmpty(identity)) txtIdentity.Text = identity;
        }

        private void SaveCurrentCredentialsIfAny()
        {
            var key = txtApiKey.Text?.Trim();
            var id = txtIdentity.Text?.Trim();
            if (!string.IsNullOrEmpty(key) || !string.IsNullOrEmpty(id))
            {
                SaveCredentialsEncrypted(key ?? "", id ?? "");
            }
        }

        private void ForgetSavedCredentials()
        {
            DeleteStoredCredentials();
            txtApiKey.Clear();
            txtIdentity.Clear();
            lblStatus.Text = "Saved credentials forgotten.";
        }

        // ---------------- Help dialogs ----------------

        private void ShowForgetHelp()
        {
            var text =
@"About Steam Web API key and 'Forget' option

What is the Steam Web API key?
  The API key is a unique identifier that allows this app to
  request your public Steam data (like your owned games).
  It does NOT give full access to your account or library.

Where can I get it?
  1. Go to https://steamcommunity.com/dev/apikey while logged in.
  2. If you have not created one before, enter any domain name
     (for example 'localhost') and click 'Register'.
  3. Copy the key shown on that page and paste it into the
     'Steam Web API key' field in this app.

What does 'Forget' do?
  - Deletes the local encrypted file that stores your API key and ID
    (saved in %APPDATA%\IdleMasterGamePicker\idle_master_game_picker.dat).
  - Clears the API key and identity fields in this window.
  - Does NOT contact Steam or revoke your key online. It only
    removes local data on this computer.
  - You can always enter your key again later.";
            MessageBox.Show(this, text, "About Steam API key and 'Forget' option", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void ShowImportHelp()
        {
            var text =
@"About 'Import selections (.csv)'

What it does:
  Imports a list of previously saved games from a CSV file
  (for example, one created by this app's Export feature).

How to use it:
  1. Click 'Export' in this app to generate 'selected_games.csv'.
  2. Later, or on another computer, click 'Import selections (.csv)'
     and select that same file.
  3. The app checks those games in the list if they exist in
     your Steam library.

Notes:
  - The first column must be the Steam AppID (header name 'appid').
  - Duplicate entries are ignored automatically.
  - Import only affects the local selection. It does NOT modify
    your Steam account or any external data.";
            MessageBox.Show(this, text, "About Import (.csv)", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void ShowAdvancedHelp()
        {
            var text =
@"Advanced parameters for IPlayerService/GetOwnedGames/v1:

Return ALL owned (master switch)
  When ON (default): forces include_played_free_games=1, include_free_sub=1,
  and skip_unvetted_apps=false, and locks the three options below.

include_played_free_games
  Includes Free-to-Play titles that you have played (claimed/initialized).

include_free_sub
  Includes games tied to free subscriptions, giveaways, trials, or betas.

skip_unvetted_apps
  If true, the API skips unvetted/less-public apps.
  Leave unchecked to include as much as possible.";
            MessageBox.Show(this, text, "About Advanced Options", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ---------------- Helpers ----------------

        private static IEnumerable<List<T>> Chunk<T>(IEnumerable<T> src, int size)
        {
            var bucket = new List<T>(size);
            foreach (var item in src)
            {
                bucket.Add(item);
                if (bucket.Count == size)
                {
                    yield return bucket;
                    bucket = new List<T>(size);
                }
            }
            if (bucket.Count > 0) yield return bucket;
        }

        private class GameListItem
        {
            public Game Game { get; }
            public GameListItem(Game g) => Game = g;
            public override string ToString()
            {
                var name = string.IsNullOrWhiteSpace(Game.Name) ? $"App {Game.AppId}" : Game.Name;
                return $"{name} (ID: {Game.AppId})";
            }
        }

        // ---------------- Dark theme (single pass) ----------------

        private void ApplyTheme(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                switch (c)
                {
                    case TextBox tb:
                        tb.BackColor = BgInput;
                        tb.ForeColor = FgInput;
                        tb.BorderStyle = BorderStyle.FixedSingle;
                        break;
                    case CheckedListBox clb:
                        clb.BackColor = BgList;
                        clb.ForeColor = FgInput;
                        break;
                    case Button btn:
                        btn.FlatStyle = FlatStyle.Flat;
                        btn.FlatAppearance.BorderSize = 1;
                        btn.FlatAppearance.BorderColor = BorderButton;
                        btn.BackColor = BgButton;
                        btn.ForeColor = FgInput;
                        btn.UseVisualStyleBackColor = false;
                        break;
                    case NumericUpDown nud:
                        nud.BackColor = BgInput;
                        nud.ForeColor = FgInput;
                        break;
                    case ComboBox cbo:
                        cbo.FlatStyle = FlatStyle.Flat;
                        cbo.BackColor = BgInput;
                        cbo.ForeColor = FgInput;
                        break;
                    case StatusStrip ss:
                        ss.BackColor = BgForm;
                        ss.ForeColor = FgText;
                        foreach (ToolStripItem item in ss.Items)
                        {
                            item.ForeColor = FgText;
                            item.BackColor = BgForm;
                        }
                        break;
                    case Label:
                    case GroupBox:
                    case CheckBox:
                        c.ForeColor = FgText;
                        break;
                }

                if (c.HasChildren)
                    ApplyTheme(c);
            }
        }

        // ---------------- Designer-style initializer ----------------

        private void InitializeComponent()
        {
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(Form1));
            SuspendLayout();
            //
            // Form1
            //
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(284, 261);
            Icon = (Icon)resources.GetObject("appIcon")!;
            Name = "Form1";
            ResumeLayout(false);
        }
    }

    // ---------------- JSON models ----------------

    public class OwnedGamesRoot
    {
        [JsonPropertyName("response")] public OwnedGamesResponse? Response { get; set; }
    }

    public class OwnedGamesResponse
    {
        [JsonPropertyName("games")] public List<Game>? Games { get; set; }
    }

    public class Game
    {
        [JsonPropertyName("appid")] public int AppId { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
    }

    public class VanityRoot
    {
        [JsonPropertyName("response")] public VanityResponse? Response { get; set; }
    }

    public class VanityResponse
    {
        [JsonPropertyName("success")] public int Success { get; set; }
        [JsonPropertyName("steamid")] public string? SteamId { get; set; }
    }
}
