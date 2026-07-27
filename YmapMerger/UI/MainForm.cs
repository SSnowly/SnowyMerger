using CodeWalker.GameFiles;
using Ookii.Dialogs.WinForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using YmapMerger.Core;
using YmapMerger.Models;

namespace YmapMerger.UI
{
    internal class ConflictEntry
    {
        public string Name { get; }
        public List<string> Paths { get; }
        public ConflictEntry(string name, List<string> paths) { Name = name; Paths = paths; }
        public override string ToString() => $"{Name}  ({Paths.Count} mods)";
    }

    public class MainForm : Form
    {
        static readonly Color BgDark    = Color.FromArgb(18,  18,  20);
        static readonly Color BgMid     = Color.FromArgb(26,  26,  30);
        static readonly Color BgPanel   = Color.FromArgb(34,  34,  40);
        static readonly Color BgInput   = Color.FromArgb(42,  42,  50);
        static readonly Color AccentBlue= Color.FromArgb(30, 100, 200);   // navy accent
        static readonly Color AccentHover=Color.FromArgb(50, 130, 230);
        static readonly Color TextMain  = Color.FromArgb(225, 225, 230);
        static readonly Color TextMuted = Color.FromArgb(130, 130, 140);
        static readonly Color Teal      = Color.FromArgb(64,  210, 160);
        static readonly Color Orange    = Color.FromArgb(255, 160,  50);
        static readonly Color Red       = Color.FromArgb(255,  80,  80);

        private TextBox txtGta, txtMapsFolder, txtOutput;
        private Button btnGtaAuto, btnGtaBrowse, btnMapsFolder, btnOutput, btnMerge;
        private CheckedListBox lstConflicts;
        private Label lblConflictCount, lblStatus;
        private ProgressBar progressBar;


        private static readonly string CacheDir = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "vanilla_cache");

        private AppSettings _settings = new AppSettings();

        private bool _updatePromptShown = false;
        private bool _updateDeclined = false;
        private string _pendingUpdateTag = string.Empty;
        private string _pendingUpdateUrl = string.Empty;

        public MainForm()
        {
            InitializeForm();
            LoadSettings();
            Load += async (s, e) => await CheckForUpdateAsync();
        }

        private async Task CheckForUpdateAsync()
        {
            try
            {
                var (available, tag, url) = await Updater.CheckAsync();
                if (!available || _updatePromptShown) return;
                _updatePromptShown = true;
                _pendingUpdateTag = tag;
                _pendingUpdateUrl = url;

                var result = MessageBox.Show(
                    $"Snowy Merger {tag} is available (you have v{Updater.CurrentVersion}).\n\nInstall now?",
                    "Update Available",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information);

                if (result != DialogResult.Yes) { _updateDeclined = true; return; }

                await InstallUpdateAsync();
            }
            catch { /* silent — update is best-effort */ }
        }

        private async Task InstallUpdateAsync()
        {
            lblStatus.Text = "Downloading update...";
            SetUiEnabled(false);

            await Updater.DownloadAndInstallAsync(_pendingUpdateUrl, pct =>
            {
                if (InvokeRequired)
                    Invoke(new Action(() => { progressBar.Value = pct; lblStatus.Text = $"Downloading... {pct}%"; }));
                else { progressBar.Value = pct; lblStatus.Text = $"Downloading... {pct}%"; }
            });

            Application.Exit();
        }

        private async void PromptUpdateOnError()
        {
            if (!_updateDeclined || string.IsNullOrEmpty(_pendingUpdateUrl)) return;

            var result = MessageBox.Show(
                $"This error might be fixed in Snowy Merger {_pendingUpdateTag}.\n\nInstall the update now?",
                "Update Available",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (result != DialogResult.Yes) { _updateDeclined = true; return; }

            try { await InstallUpdateAsync(); }
            catch { /* silent */ }
        }

        private void InitializeForm()
        {
            Text = "Snowy Merger";
            Size = new Size(980, 760);
            MinimumSize = new Size(800, 650);
            BackColor = BgDark;
            Font = new Font("Segoe UI", 9f);
            ForeColor = TextMain;

            var pnlTitle = Panel(0, 0, 980, 48, BgMid, AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);
            var lblTitle = Lbl("Snowy Merger", 16, 12, 220, 28, TextMain, 14f, FontStyle.Bold);
            lblTitle.Parent = pnlTitle;
            var lblSub = Lbl("FiveM map conflict resolver", 175, 18, 200, 18, TextMuted, 9f, FontStyle.Regular);
            lblSub.Parent = pnlTitle;

            var pnlLeft = Panel(0, 48, 310, 560, BgMid, AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Bottom);

            SectionLabel("GTA V Install Folder", 12, 14).Parent = pnlLeft;
            txtGta = InputBox(12, 36, 286, pnlLeft);
            btnGtaAuto  = SmallBtn("Auto-detect", 12,  64, 134, pnlLeft);
            btnGtaBrowse= SmallBtn("Browse",     152,  64, 146, pnlLeft);
            btnGtaAuto.Click  += (s, e) => { TryAutoDetectGta(); SaveSettings(); };
            btnGtaBrowse.Click += (s, e) => BrowseFolder(txtGta, "Select GTA V install folder");

            Divider(12, 96, 286).Parent = pnlLeft;

            SectionLabel("Map Mods Folder", 12, 108).Parent = pnlLeft;
            txtMapsFolder = InputBox(12, 130, 286, pnlLeft);
            btnMapsFolder = SmallBtn("Browse", 12, 158, 286, pnlLeft);
            btnMapsFolder.Click += (s, e) => { BrowseFolder(txtMapsFolder, "Select map mods folder"); ScanConflicts(); };

            Divider(12, 190, 286).Parent = pnlLeft;

            SectionLabel("Output Folder", 12, 202).Parent = pnlLeft;
            txtOutput = InputBox(12, 224, 286, pnlLeft);
            btnOutput = SmallBtn("Browse", 12, 252, 286, pnlLeft);
            btnOutput.Click += (s, e) => BrowseFolder(txtOutput, "Select output folder");

            Divider(12, 284, 286).Parent = pnlLeft;

            var lblInfoTitle = Lbl("How it works", 12, 296, 286, 16, AccentBlue, 8.5f, FontStyle.Bold);
            lblInfoTitle.Parent = pnlLeft;
            var lblInfo = Lbl(
                "Select your map mods folder.\n" +
                "Only files that conflict (same\n" +
                "filename in 2+ resources) appear\n" +
                "in the list. Unique files stay in\n" +
                "their own resource, untouched.\n\n" +
                "The output resource loads last\n" +
                "on clients and overrides conflicts.",
                12, 316, 286, 130, TextMuted, 8.5f, FontStyle.Regular);
            lblInfo.Parent = pnlLeft;

            Controls.Add(pnlLeft);

            var pnlRight = Panel(310, 48, 670, 560, BgDark, AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom);
            pnlRight.Padding = new Padding(12, 12, 12, 8);

            var pnlListHeader = new Panel
            {
                Left = 0, Top = 0, Height = 36,
                Dock = DockStyle.Top,
                BackColor = Color.Transparent
            };

            lblConflictCount = Lbl("No conflicts found", 0, 8, 360, 20, TextMain, 9f, FontStyle.Regular);
            lblConflictCount.Parent = pnlListHeader;

            var btnAll  = MiniBtn("All",  400, 6, pnlListHeader);
            var btnNone = MiniBtn("None", 444, 6, pnlListHeader);
            btnAll.Click  += (s, e) => { for (int i = 0; i < lstConflicts.Items.Count; i++) lstConflicts.SetItemChecked(i, true); };
            btnNone.Click += (s, e) => { for (int i = 0; i < lstConflicts.Items.Count; i++) lstConflicts.SetItemChecked(i, false); };

            pnlRight.Controls.Add(pnlListHeader);

            lstConflicts = new CheckedListBox
            {
                Dock = DockStyle.Fill,
                BackColor = BgPanel,
                ForeColor = TextMain,
                BorderStyle = BorderStyle.None,
                CheckOnClick = true,
                Font = new Font("Consolas", 9f),
                ItemHeight = 22,
            };

            var pnlListWrap = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(55, 55, 65),
                Padding = new Padding(1),
            };
            pnlListWrap.Controls.Add(lstConflicts);
            pnlRight.Controls.Add(pnlListWrap);

            Controls.Add(pnlRight);

            var pnlBottom = Panel(0, 612, 980, 148, BgMid, AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right);

            btnMerge = new Button
            {
                Text = "Merge Selected Conflicts",
                Left = 12, Top = 10, Width = 956, Height = 38,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = AccentBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                Cursor = Cursors.Hand,
            };
            btnMerge.FlatAppearance.BorderSize = 0;
            btnMerge.MouseEnter += (s, e) => btnMerge.BackColor = AccentHover;
            btnMerge.MouseLeave += (s, e) => btnMerge.BackColor = AccentBlue;
            btnMerge.Click += BtnMerge_Click;
            pnlBottom.Controls.Add(btnMerge);

            progressBar = new ProgressBar
            {
                Left = 12, Top = 54, Width = 956, Height = 6,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Style = System.Windows.Forms.ProgressBarStyle.Continuous,
                BackColor = BgPanel,
                ForeColor = AccentBlue,
            };
            pnlBottom.Controls.Add(progressBar);

            lblStatus = new Label
            {
                Left = 12, Top = 64, Width = 956, Height = 16,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                ForeColor = TextMuted,
                Font = new Font("Segoe UI", 8f),
                BackColor = Color.Transparent,
            };
            pnlBottom.Controls.Add(lblStatus);


            Controls.Add(pnlBottom);
            Controls.Add(pnlTitle);
        }

        private Panel Panel(int x, int y, int w, int h, Color bg, AnchorStyles anchor)
        {
            var p = new Panel { Left = x, Top = y, Width = w, Height = h, BackColor = bg, Anchor = anchor };
            Controls.Add(p);
            return p;
        }
        private Label Lbl(string text, int x, int y, int w, int h, Color fg, float size, FontStyle style)
            => new Label { Text = text, Left = x, Top = y, Width = w, Height = h, ForeColor = fg, BackColor = Color.Transparent, Font = new Font("Segoe UI", size, style), AutoSize = false };
        private Label SectionLabel(string text, int x, int y)
            => Lbl(text.ToUpperInvariant(), x, y, 286, 16, TextMuted, 7.5f, FontStyle.Bold);
        private TextBox InputBox(int x, int y, int w, Panel parent)
        {
            var tb = new TextBox
            {
                Left = x, Top = y, Width = w, BackColor = BgInput, ForeColor = TextMain,
                BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 9f),
            };
            parent.Controls.Add(tb);
            return tb;
        }
        private Button SmallBtn(string text, int x, int y, int w, Panel parent)
        {
            var b = new Button
            {
                Text = text, Left = x, Top = y, Width = w, Height = 24,
                BackColor = BgPanel, ForeColor = TextMain, FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5f), Cursor = Cursors.Hand,
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(60, 60, 72);
            b.FlatAppearance.BorderSize = 1;
            b.MouseEnter += (s, e) => b.BackColor = Color.FromArgb(25, 55, 110);
            b.MouseLeave += (s, e) => b.BackColor = BgPanel;
            parent.Controls.Add(b);
            return b;
        }
        private Button MiniBtn(string text, int x, int y, Panel parent)
        {
            var b = new Button
            {
                Text = text, Left = x, Top = y, Width = 40, Height = 20,
                BackColor = BgPanel, ForeColor = TextMuted, FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 7.5f), Cursor = Cursors.Hand,
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(60, 60, 72);
            b.FlatAppearance.BorderSize = 1;
            parent.Controls.Add(b);
            return b;
        }
        private Panel Divider(int x, int y, int w)
            => new Panel { Left = x, Top = y, Width = w, Height = 1, BackColor = Color.FromArgb(55, 55, 65) };

        private void LoadSettings()
        {
            _settings = AppSettings.Load();

            if (!string.IsNullOrEmpty(_settings.GtaPath))
                txtGta.Text = _settings.GtaPath;
            else
                TryAutoDetectGta();

            if (!string.IsNullOrEmpty(_settings.MapsFolder))
            {
                txtMapsFolder.Text = _settings.MapsFolder;
                ScanConflicts();
            }

            if (!string.IsNullOrEmpty(_settings.OutputFolder))
                txtOutput.Text = _settings.OutputFolder;
        }

        private void SaveSettings()
        {
            _settings.GtaPath = txtGta.Text;
            _settings.MapsFolder = txtMapsFolder.Text;
            _settings.OutputFolder = txtOutput.Text;
            _settings.Save();
        }

        private void TryAutoDetectGta()
        {
            string? path = VanillaExtractor.TryFindGtaPath();
            if (path != null) { txtGta.Text = path; Log($"GTA V detected: {path}", Teal); }
            else Log("GTA V not found. Browse manually.", Orange);
        }

        private void BrowseFolder(TextBox target, string title)
        {
            var dlg = new VistaFolderBrowserDialog { Description = title, UseDescriptionForTitle = true };
            if (!string.IsNullOrEmpty(target.Text)) dlg.SelectedPath = target.Text;
            if (dlg.ShowDialog() == DialogResult.OK) { target.Text = dlg.SelectedPath; SaveSettings(); }
        }

        private void ScanConflicts()
        {
            lstConflicts.Items.Clear();
            string folder = txtMapsFolder.Text;
            if (!Directory.Exists(folder)) return;

            var allYmaps = Directory.GetFiles(folder, "*.ymap", SearchOption.AllDirectories)
                .Concat(Directory.GetFiles(folder, "*.ymap.xml", SearchOption.AllDirectories))
                .ToList();

            var fxapFiles = allYmaps.Where(YmapLoader.IsFxapProtected).ToList();
            if (fxapFiles.Count > 0)
            {
                var lines = fxapFiles.Select(p =>
                    $"  • {Path.GetFileName(p)}  (resource: {ResourceWriter.GetResourceName(p)})");
                MessageBox.Show(
                    "The following files are FXAP-protected and cannot be merged.\n" +
                    "Ask the creator of each resource for the unlocked version.\n\n" +
                    string.Join("\n", lines),
                    "Protected files detected",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                foreach (var p in fxapFiles)
                    Log($"[FXAP] {Path.GetFileName(p)} ({ResourceWriter.GetResourceName(p)}) is protected — ask the creator for the unlocked version.", Red);
            }

            var grouped = allYmaps
                .GroupBy(p => Path.GetFileNameWithoutExtension(p).Replace(".ymap", ""), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .OrderBy(g => g.Key)
                .ToList();

            foreach (var g in grouped)
                lstConflicts.Items.Add(new ConflictEntry(g.Key, g.ToList()), true);

            int total = Directory.GetFiles(folder, "*.ymap", SearchOption.AllDirectories).Length;
            lblConflictCount.Text = grouped.Count > 0
                ? $"{grouped.Count} conflict{(grouped.Count != 1 ? "s" : "")} found  ({total} ymaps scanned)"
                : $"No conflicts found  ({total} ymaps scanned)";

            lblConflictCount.ForeColor = grouped.Count > 0 ? Orange : Teal;
        }

        private async void BtnMerge_Click(object? sender, EventArgs e)
        {
            if (!ValidateInputs()) return;

            SetUiEnabled(false);
            progressBar.Value = 0;

            try
            {
                await RunMerge();
                SaveSettings();
                Log("Done! Output: " + Path.Combine(txtOutput.Text, "snowy_merger"), Teal);
            }
            catch (Exception ex)
            {
                Log("ERROR: " + ex.Message, Red);
                Log(ex.StackTrace ?? "", Red);
                if (ex.InnerException != null)
                    Log("Inner: " + ex.InnerException.Message, Red);
                PromptUpdateOnError();
            }
            finally
            {
                SetUiEnabled(true);
                progressBar.Value = 100;
            }
        }

        private async Task RunMerge()
        {
            string gtaPath  = txtGta.Text;
            string outputDir = txtOutput.Text;
            string modFolder = txtMapsFolder.Text;

            var selected = lstConflicts.CheckedItems.Cast<ConflictEntry>().ToList();
            var allBaseNames = selected.Select(c => c.Name).ToList();

            var allYbns = FindSiblings(modFolder, allBaseNames, ".ybn")
                .GroupBy(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            var allYdrs = FindSiblings(modFolder, allBaseNames, ".ydr")
                .GroupBy(p => Path.GetFileNameWithoutExtension(p), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            var ybnConflicts = allYbns.Where(kv => kv.Value.Count > 1).Select(kv => kv.Key).ToList();
            var ydrConflicts = allYdrs.Where(kv => kv.Value.Count > 1).Select(kv => kv.Key).ToList();
            var needsVanilla = allBaseNames.Select(n => n + ".ymap")
                .Concat(ybnConflicts.Select(n => n + ".ybn"))
                .Concat(ydrConflicts.Select(n => n + ".ydr"))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            Log($"{selected.Count} conflict(s) selected, extracting {needsVanilla.Count} vanilla file(s)...");

            ExtractResult extractResult = new ExtractResult();

            if (needsVanilla.Count > 0)
            {
                await Task.Run(() =>
                {
                    SetStatus("Scanning GTA RPFs...");
                    extractResult = VanillaExtractor.Extract(
                        gtaPath, needsVanilla, CacheDir,
                        msg => SetStatus(msg),
                        err => LogUI("[RPF ERROR] " + err, Red));
                });
                Log($"Extracted {extractResult.Extracted.Count} vanilla file(s).", TextMuted);
            }

            SetProgress(25);

            var finalYmaps = new Dictionary<string, List<CEntityDef>>(StringComparer.OrdinalIgnoreCase);
            await Task.Run(() =>
            {
                foreach (var entry in selected)
                {
                    string name = entry.Name;
                    SetStatus($"Merging {name}...");

                    string? vPath = extractResult.GetPath(name, ".ymap");
                    YmapFile? vanilla = vPath != null ? YmapLoader.Load(vPath) : null;

                    var allDiffs = new List<List<EntityDiff>>();
                    foreach (var path in entry.Paths)
                    {
                        if (YmapLoader.IsFxapProtected(path))
                        {
                            LogUI($"  [{name}] {Path.GetFileName(path)} ({ResourceWriter.GetResourceName(path)}) is FXAP-protected, skipping", Red);
                            continue;
                        }
                        var custom = YmapLoader.Load(path);
                        var diffs = YmapDiffer.Diff(custom, vanilla);
                        allDiffs.Add(diffs);
                        LogUI($"  {name} ({ResourceWriter.GetResourceName(path)}): +{diffs.Count(d => d.Kind == DiffKind.Added)} ~{diffs.Count(d => d.Kind == DiffKind.Modified)} -{diffs.Count(d => d.Kind == DiffKind.Removed)}", TextMuted);
                    }

                    var running = allDiffs[0];
                    for (int i = 1; i < allDiffs.Count; i++)
                    {
                        var r = YmapMergerCore.Merge(running, allDiffs[i], vanilla, name, name);
                        if (r.Conflicts.Count > 0)
                            LogUI($"  [{name}] {r.Conflicts.Count} entity conflict(s), last mod wins", Orange);
                        running = r.Entities.Select(e => { var ec = e; return new EntityDiff(DiffKind.Added, ec, EntityComparer.ComputeHash(ref ec)); }).ToList();
                    }

                    var merged = running.Select(d => d.Entity).ToList();
                    finalYmaps[name] = merged;
                    LogUI($"[ok] {name}: {merged.Count} entities", Teal);
                }
            });

            SetProgress(55);

            var finalYbns = new Dictionary<string, YbnMergeResult>(StringComparer.OrdinalIgnoreCase);
            await Task.Run(() =>
            {
                foreach (var kv in allYbns.Where(kv => kv.Value.Count > 1))
                {
                    string name = kv.Key;
                    SetStatus($"Merging {name}.ybn...");
                    string? vPath = extractResult.GetPath(name, ".ybn");
                    YbnFile? vanilla = vPath != null ? LoadYbn(vPath) : null;

                    var ybnA = LoadYbn(kv.Value[0]);
                    if (ybnA == null) { LogUI($"  [{name}.ybn] load failed, skipped", Red); continue; }
                    var diffsA = YbnDiffer.Diff(ybnA, vanilla);
                    var running = YbnDiffer.Merge(diffsA, new List<BoundChildDiff>(), vanilla);
                    for (int i = 1; i < kv.Value.Count; i++)
                    {
                        var diffsNext = YbnDiffer.Diff(LoadYbn(kv.Value[i])!, vanilla);
                        var tempYbn = new YbnFile();
                        var tempComp = new BoundComposite();
                        tempComp.Children = new ResourcePointerArray64<Bounds>();
                        tempComp.Children.data_items = running.Children.ToArray();
                        tempYbn.Bounds = tempComp;
                        running = YbnDiffer.Merge(YbnDiffer.Diff(tempYbn, vanilla), diffsNext, vanilla);
                        if (running.Conflicts.Count > 0)
                            LogUI($"  [{name}.ybn] {running.Conflicts.Count} bound conflict(s)", Orange);
                    }
                    finalYbns[name] = running;
                    LogUI($"[ok] {name}.ybn: {running.Children.Count} children", Teal);
                }
            });

            SetProgress(70);

            YdrMergeResult finalYdrs = new();
            await Task.Run(() =>
            {
                foreach (var kv in allYdrs.Where(kv => kv.Value.Count > 1))
                {
                    string name = kv.Key;
                    SetStatus($"Merging {name}.ydr...");
                    string? vPath = extractResult.GetPath(name, ".ydr");
                    var diffsA = new List<YdrDiff> { YdrDiffer.Diff(kv.Value[0], vPath) };
                    var diffsB = kv.Value.Skip(1).Select(p => YdrDiffer.Diff(p, vPath)).ToList();
                    var merged = YdrDiffer.Merge(diffsA, diffsB);
                    foreach (var kvw in merged.Winners) finalYdrs.Winners[kvw.Key] = kvw.Value;
                    foreach (var c in merged.Conflicts)
                    {
                        finalYdrs.Conflicts.Add(c);
                        LogUI($"  [{name}.ydr] both mods changed, last wins", Orange);
                    }
                    LogUI($"[ok] {name}.ydr resolved", Teal);
                }
            });

            SetProgress(85);
            SetStatus("Writing resource...");
            await Task.Run(() => ResourceWriter.WriteResource(outputDir, finalYmaps, finalYbns, finalYdrs));
            SetProgress(100);
        }

        private List<string> FindSiblings(string folder, List<string> baseNames, string ext)
        {
            if (!Directory.Exists(folder)) return new List<string>();
            var set = new HashSet<string>(baseNames, StringComparer.OrdinalIgnoreCase);
            return Directory.GetFiles(folder, "*" + ext, SearchOption.AllDirectories)
                .Where(f => set.Contains(Path.GetFileNameWithoutExtension(f)))
                .ToList();
        }

        private YbnFile? LoadYbn(string path)
        {
            try { var ybn = new YbnFile(); ybn.Load(File.ReadAllBytes(path)); return ybn; }
            catch { return null; }
        }

        private bool ValidateInputs()
        {
            if (!Directory.Exists(txtGta.Text))
                { MessageBox.Show("GTA V folder not found.", "Snowy Merger"); return false; }
            if (!File.Exists(Path.Combine(txtGta.Text, "GTA5.exe")) &&
                !File.Exists(Path.Combine(txtGta.Text, "PlayGTAV.exe")))
                { MessageBox.Show("No GTA5.exe found in that folder.", "Snowy Merger"); return false; }
            if (!Directory.Exists(txtMapsFolder.Text))
                { MessageBox.Show("Map mods folder not found.", "Snowy Merger"); return false; }
            if (string.IsNullOrWhiteSpace(txtOutput.Text))
                { MessageBox.Show("Select an output folder.", "Snowy Merger"); return false; }
            if (lstConflicts.CheckedItems.Count == 0)
                { MessageBox.Show("No conflicts selected.", "Snowy Merger"); return false; }
            return true;
        }

        private void SetUiEnabled(bool on)
        {
            if (InvokeRequired) { Invoke(new Action(() => SetUiEnabled(on))); return; }
            btnMerge.Enabled = on;
            btnGtaAuto.Enabled = on;
            btnGtaBrowse.Enabled = on;
            btnMapsFolder.Enabled = on;
            btnOutput.Enabled = on;
        }

        private void SetStatus(string msg)
        {
            if (InvokeRequired) { Invoke(new Action(() => SetStatus(msg))); return; }
            lblStatus.Text = msg;
        }

        private void SetProgress(int val)
        {
            if (InvokeRequired) { Invoke(new Action(() => SetProgress(val))); return; }
            progressBar.Value = Math.Max(0, Math.Min(100, val));
        }

        private void Log(string msg, Color? color = null)
        {
            if (InvokeRequired) { Invoke(new Action(() => Log(msg, color))); return; }
            lblStatus.ForeColor = color ?? TextMuted;
            lblStatus.Text = msg;
        }

        private void LogUI(string msg, Color color) => Log(msg, color);
    }
}
