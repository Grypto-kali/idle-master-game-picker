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
            rowBottom.Controls.Add(btnExport);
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
            tip.SetToolTip(btnExport, "Creates games.ps1, start.bat and selected_games.csv in a folder you choose.");
            tip.SetToolTip(nudGroupSize, "How many games per category in the exported PowerShell script (1-32).");
            tip.SetToolTip(nudRunSeconds, "How long to run each category (in seconds).");
            tip.SetToolTip(nudCooldownSeconds, "Pause between categories (in seconds).");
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

            var ps = new StringBuilder();
            ps.AppendLine("# Auto-generated by Steam Games Picker");
            ps.AppendLine("$gameCategories = @(");

            var chunks = Chunk(selected, groupSize).ToList();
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
            ps.AppendLine("        Clear-Host");
            ps.AppendLine("        Write-Host \"Starting a new game category...\"");
            ps.AppendLine("        Start-Games -gameList $gameList");
            ps.AppendLine("        Stop-Games");
            ps.AppendLine("    }");
            ps.AppendLine("    Write-Host \"Restarting loop...\"");
            ps.AppendLine("}");

            var csv = new StringBuilder();
            csv.AppendLine("appid,name");
            foreach (var g in selected)
                csv.AppendLine($"{g.AppId},{CsvEscape(g.Name ?? $"App {g.AppId}")}");

            using var fbd = new FolderBrowserDialog
            {
                Description = "Select the folder where files will be created."
            };
            if (fbd.ShowDialog(this) != DialogResult.OK)
                return;

            var ps1Path = Path.Combine(fbd.SelectedPath, "games.ps1");
            var batPath = Path.Combine(fbd.SelectedPath, "start.bat");
            var csvPath = Path.Combine(fbd.SelectedPath, "selected_games.csv");

            try
            {
                File.WriteAllText(ps1Path, ps.ToString(), new UTF8Encoding(true));

                var batContent = @"@echo off
title Steam Idle Starter
chcp 65001 >NUL
color 0A
cd /d ""%~dp0""
echo Starting PowerShell idle script...
powershell -ExecutionPolicy Bypass -NoProfile -File ""%~dp0games.ps1""
echo.
pause";
                File.WriteAllText(batPath, batContent, new UTF8Encoding(false));
                File.WriteAllText(csvPath, csv.ToString(), new UTF8Encoding(true));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Export failed:\n{ex.Message}", "Export error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                lblStatus.Text = "Export failed.";
                return;
            }

            MessageBox.Show(
                $"Created files:\n\n{ps1Path}\n{batPath}\n{csvPath}",
                "Export complete",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);

            lblStatus.Text = $"Exported {selected.Count} games in {chunks.Count} groups (size {groupSize}). Run {runSeconds}s, cooldown {cooldownSeconds}s.";
        }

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
