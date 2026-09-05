using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using YmapMerger.Core;
using YmapMerger.Models;

namespace YmapMerger.UI
{
    public sealed class MainWindow
    {
        // ── Reactive state ────────────────────────────────────────────────────
        private readonly ObservableValue<string> _gtaPath          = new(string.Empty);
        private readonly ObservableValue<string> _outputPath       = new(string.Empty);
        private readonly List<string>            _mapsFolders      = new();
        private StackPanel _folderListPanel = null!;
        private readonly ObservableValue<string> _statusText       = new(string.Empty);
        private readonly ObservableValue<double> _progress         = new(0);
        private readonly ObservableValue<string> _conflictCountText = new("No conflicts found");
        private readonly ObservableValue<bool>   _uiEnabled        = new(true);

        private readonly List<(CheckBox cb, MergeConflictEntry entry)> _conflicts = new();
        private StackPanel  _conflictPanel = null!;
        private Window      _window        = null!;
        private AppSettings _settings      = new();

        private bool   _updatePromptShown;
        private bool   _updateDeclined;
        private string _pendingUpdateTag = string.Empty;
        private string _pendingUpdateUrl = string.Empty;
        private string _whatsNewText     = string.Empty;

        // ── Entry point ───────────────────────────────────────────────────────

        public Window Build()
        {
            _conflictPanel  = new StackPanel().Vertical().Spacing(2).Padding(4, 4);
            _folderListPanel = new StackPanel().Vertical().Spacing(2);

            var icon = IconSource.FromResource<MainWindow>("YmapMerger.Assets.icon.ico");

            _window = new Window()
                .Title("Snowy Merger")
                .Apply(w => w.Icon = icon)
                .Resizable(1020, 740, minWidth: 820, minHeight: 600)
                .OnLoaded(async () =>
                {
                    LoadSettings();
                    await CheckWhatsNewAsync();
                    await CheckForUpdateAsync();
                })
                .Content(BuildShell());

            return _window;
        }

        // ── Shell ─────────────────────────────────────────────────────────────

        private FrameworkElement BuildShell() => new DockPanel()
            .Children(
                TopBar().DockTop(),
                BottomBar().DockBottom(),
                new Grid()
                    .Columns("320,*")
                    .Children(
                        LeftSidebar().Column(0),
                        RightArea().Column(1)
                    )
            );

        // ── Top bar ───────────────────────────────────────────────────────────

        private FrameworkElement TopBar() => new Border()
            .Padding(16, 12)
            .BorderThickness(new Thickness(0, 0, 0, 1))
            .WithTheme((t, c) => c
                .Background(t.Palette.WindowBackground)
                .BorderBrush(t.Palette.ControlBorder))
            .Child(
                new DockPanel()
                    .Children(
                        // Right side: theme picker
                        ThemePicker().DockRight(),

                        // Left side: logo + subtitle
                        new StackPanel()
                            .Horizontal()
                            .Spacing(12)
                            .DockLeft()
                            .Children(
                                new Image()
                                    .Apply(img => img.Source = ImageSource.FromResource<MainWindow>("YmapMerger.Assets.icon.png"))
                                    .Apply(img => img.StretchMode = Stretch.Uniform)
                                    .Height(34)
                                    .CenterVertical(),

                                new StackPanel()
                                    .Vertical()
                                    .CenterVertical()
                                    .Children(
                                        new TextBlock()
                                            .Text("FiveM map conflict resolver")
                                            .FontSize(10)
                                            .WithTheme((t, c) => c.Foreground(t.Palette.DisabledText)),

                                        new TextBlock()
                                            .Text($"v{Updater.CurrentVersion}")
                                            .FontSize(9)
                                            .WithTheme((t, c) => c.Foreground(t.Palette.DisabledText))
                                    )
                            )
                    )
            );

        private FrameworkElement ThemePicker()
        {
            const string grp = "theme";
            return new StackPanel()
                .Horizontal()
                .Spacing(12)
                .CenterVertical()
                .Children(
                    new RadioButton()
                        .Content("System").GroupName(grp).IsChecked()
                        .OnChecked(() => Application.Current.SetThemeMode(ThemeVariant.System))
                        .CenterVertical(),
                    new RadioButton()
                        .Content("Light").GroupName(grp)
                        .OnChecked(() => Application.Current.SetThemeMode(ThemeVariant.Light))
                        .CenterVertical(),
                    new RadioButton()
                        .Content("Dark").GroupName(grp)
                        .OnChecked(() => Application.Current.SetThemeMode(ThemeVariant.Dark))
                        .CenterVertical()
                );
        }

        // ── Bottom bar (merge action) ─────────────────────────────────────────

        private FrameworkElement BottomBar() => new Border()
            .Padding(16, 12)
            .BorderThickness(new Thickness(0, 1, 0, 0))
            .WithTheme((t, c) => c
                .Background(t.Palette.WindowBackground)
                .BorderBrush(t.Palette.ControlBorder))
            .Child(
                new DockPanel()
                    .Spacing(12)
                    .Children(
                        // Merge button on the right, sized nicely
                        new Button()
                            .Content("Merge Selected Conflicts")
                            .Apply(b => b.StyleName = BuiltInStyles.AccentButton)
                            .Width(240)
                            .Bold()
                            .DockRight()
                            .BindIsEnabled(_uiEnabled)
                            .OnClick(async () => await OnMergeClickAsync()),

                        // Progress + status on the left/fill
                        new StackPanel()
                            .Vertical()
                            .Spacing(4)
                            .CenterVertical()
                            .Children(
                                new ProgressBar()
                                    .Minimum(0)
                                    .Maximum(100)
                                    .BindValue(_progress)
                                    .Height(4),

                                new TextBlock()
                                    .BindText(_statusText)
                                    .FontSize(9)
                                    .WithTheme((t, c) => c.Foreground(t.Palette.DisabledText))
                            )
                    )
            );

        // ── Left sidebar ──────────────────────────────────────────────────────

        private FrameworkElement LeftSidebar() => new Border()
            .BorderThickness(new Thickness(0, 0, 1, 0))
            .WithTheme((t, c) => c
                .Background(t.Palette.WindowBackground)
                .BorderBrush(t.Palette.ControlBorder))
            .Child(
                new ScrollViewer()
                    .AutoVerticalScroll()
                    .Content(
                        new StackPanel()
                            .Vertical()
                            .Children(
                                SideSection(Card("GTA V Install Folder",
                                    new StackPanel()
                                        .Vertical()
                                        .Spacing(6)
                                        .Children(
                                            new TextBox()
                                                .Placeholder("Path to GTA V install folder...")
                                                .BindText(_gtaPath),

                                            new StackPanel()
                                                .Horizontal()
                                                .Spacing(6)
                                                .Children(
                                                    new Button()
                                                        .Content("Auto-detect")
                                                        .BindIsEnabled(_uiEnabled)
                                                        .OnClick(() => TryAutoDetectGta()),

                                                    new Button()
                                                        .Content("Browse")
                                                        .BindIsEnabled(_uiEnabled)
                                                        .OnClick(() => BrowseFolder(_gtaPath, "Select GTA V install folder"))
                                                )
                                        )
                                )),

                                SideSection(Card("Map Mods Folders",
                                    new StackPanel()
                                        .Vertical()
                                        .Spacing(6)
                                        .Children(
                                            _folderListPanel,
                                            new Button()
                                                .Content("Add Folder")
                                                .BindIsEnabled(_uiEnabled)
                                                .OnClick(() => AddMapsFolder())
                                        )
                                )),

                                SideSection(Card("Output Folder",
                                    new StackPanel()
                                        .Vertical()
                                        .Spacing(6)
                                        .Children(
                                            new TextBox()
                                                .Placeholder("Path to output folder...")
                                                .BindText(_outputPath),

                                            new Button()
                                                .Content("Browse")
                                                .BindIsEnabled(_uiEnabled)
                                                .OnClick(() => BrowseFolder(_outputPath, "Select output folder"))
                                        )
                                )),

                                SideSection(Card("How it works",
                                    new TextBlock()
                                        .FontSize(10)
                                        .TextWrapping(TextWrapping.Wrap)
                                        .WithTheme((t, c) => c.Foreground(t.Palette.DisabledText))
                                        .Text(
                                            "Select your map mods folder.\n\n" +
                                            "Only files that conflict (same filename in 2+ resources) " +
                                            "appear in the list. Unique files stay in their own resource, untouched.\n\n" +
                                            "The output resource loads last on clients and overrides conflicts.")
                                ), last: true)
                            )
                    )
            );

        private static FrameworkElement SideSection(FrameworkElement content, bool last = false)
        {
            var stack = new StackPanel().Vertical().Children(content);
            return new Border()
                .Padding(16, 14)
                .BorderThickness(new Thickness(0, 0, 0, last ? 0 : 1))
                .WithTheme((t, c) => c
                    .Background(t.Palette.WindowBackground)
                    .BorderBrush(t.Palette.ControlBorder))
                .Child(stack);
        }

        // ── Right area (conflict list) ────────────────────────────────────────

        private FrameworkElement RightArea() => new DockPanel()
            .Children(
                new Border()
                    .Padding(16, 14)
                    .WithTheme((t, c) => c.Background(t.Palette.WindowBackground))
                    .Child(ConflictHeader())
                    .DockTop(),

                new Border()
                    .BorderThickness(new Thickness(0, 1, 0, 0))
                    .WithTheme((t, c) => c
                        .Background(t.Palette.WindowBackground)
                        .BorderBrush(t.Palette.ControlBorder))
                    .Child(
                        new ScrollViewer()
                            .AutoVerticalScroll()
                            .Content(_conflictPanel)
                    )
            );

        private FrameworkElement ConflictHeader() => new DockPanel()
            .Spacing(8)
            .Padding(0, 0, 0, 4)
            .Children(
                // All / None buttons on the right
                new StackPanel()
                    .Horizontal()
                    .Spacing(4)
                    .DockRight()
                    .Children(
                        new Button()
                            .Content("All")
                            .Width(48)
                            .Height(26)
                            .FontSize(9)
                            .OnClick(CheckAll),

                        new Button()
                            .Content("None")
                            .Width(52)
                            .Height(26)
                            .FontSize(9)
                            .OnClick(CheckNone)
                    ),

                // Conflict count label
                new TextBlock()
                    .BindText(_conflictCountText)
                    .Bold()
                    .WithTheme((t, c) => c.Foreground(t.Palette.Accent))
                    .CenterVertical()
            );

        // ── Section helper — flat, separated by a thin top border ─────────────

        private static FrameworkElement Card(string title, FrameworkElement content) =>
            new StackPanel()
                .Vertical()
                .Spacing(8)
                .Children(
                    new TextBlock()
                        .Text(title)
                        .Bold()
                        .FontSize(11)
                        .WithTheme((t, c) => c.Foreground(t.Palette.Accent)),
                    content
                );

        // ── Logic ─────────────────────────────────────────────────────────────

        private void LoadSettings()
        {
            _settings = AppSettings.Load();

            if (!string.IsNullOrEmpty(_settings.GtaPath))
                _gtaPath.Value = _settings.GtaPath;
            else
                TryAutoDetectGta();

            if (_settings.MapsFolders.Count > 0)
            {
                _mapsFolders.AddRange(_settings.MapsFolders.Where(Directory.Exists));
                RebuildFolderList();
                ScanConflicts();
            }

            if (!string.IsNullOrEmpty(_settings.OutputFolder))
                _outputPath.Value = _settings.OutputFolder;
        }

        private void SaveSettings()
        {
            _settings.GtaPath      = _gtaPath.Value;
            _settings.MapsFolders  = new List<string>(_mapsFolders);
            _settings.OutputFolder = _outputPath.Value;
            _settings.Save();
        }

        private void TryAutoDetectGta()
        {
            string? path = VanillaExtractor.TryFindGtaPath();
            if (path != null)
            {
                _gtaPath.Value = path;
                SetStatus($"GTA V detected: {path}");
                SaveSettings();
            }
            else
            {
                SetStatus("GTA V not found — browse manually.");
            }
        }

        private void BrowseFolder(ObservableValue<string> target, string title)
        {
            var folder = FileDialog.SelectFolder(new FolderDialogOptions
            {
                Owner = _window,
                Title = title,
                InitialDirectory = Directory.Exists(target.Value) ? target.Value : null
            });

            if (folder != null)
            {
                target.Value = folder;
                SaveSettings();
            }
        }

        private void AddMapsFolder()
        {
            string? initial = _mapsFolders.LastOrDefault(Directory.Exists);
            var folder = FileDialog.SelectFolder(new FolderDialogOptions
            {
                Owner = _window,
                Title = "Select map mods folder",
                InitialDirectory = initial
            });
            if (folder == null || _mapsFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) return;

            _mapsFolders.Add(folder);
            RebuildFolderList();
            SaveSettings();
            ScanConflicts();
        }

        private void RemoveMapsFolder(string folder)
        {
            _mapsFolders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
            RebuildFolderList();
            SaveSettings();
            ScanConflicts();
        }

        private void RebuildFolderList()
        {
            _folderListPanel.Clear();
            foreach (var folder in _mapsFolders)
            {
                var captured = folder;
                var row = new DockPanel()
                    .Spacing(6)
                    .Children(
                        new Button()
                            .Content("×")
                            .Width(26)
                            .Height(22)
                            .FontSize(10)
                            .DockRight()
                            .OnClick(() => RemoveMapsFolder(captured)),

                        new TextBlock()
                            .Text(Path.GetFileName(folder.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : folder)
                            .FontSize(10)
                            .CenterVertical()
                    );
                _folderListPanel.Add(row);
            }
        }

        private void ScanConflicts()
        {
            _conflictPanel.Clear();
            _conflicts.Clear();

            if (_mapsFolders.Count == 0) return;

            var fxapFiles = _mapsFolders
                .Where(Directory.Exists)
                .SelectMany(f => Directory.GetFiles(f, "*.ymap", SearchOption.AllDirectories)
                    .Concat(Directory.GetFiles(f, "*.ymap.xml", SearchOption.AllDirectories)))
                .Where(YmapLoader.IsFxapProtected)
                .ToList();

            if (fxapFiles.Count > 0)
            {
                var lines = fxapFiles.Select(p =>
                    $"  • {Path.GetFileName(p)}  (resource: {ResourceWriter.GetResourceName(p)})");
                _ = MessageBox.NotifyAsync(
                    "The following files are FXAP-protected and cannot be merged.\n" +
                    "Ask the creator of each resource for the unlocked version.\n\n" +
                    string.Join("\n", lines),
                    PromptIconKind.Warning,
                    owner: _window);
                foreach (var p in fxapFiles)
                    SetStatus($"[FXAP] {Path.GetFileName(p)} ({ResourceWriter.GetResourceName(p)}) is protected.");
            }

            var rawConflicts = MergeRunner.ScanConflicts(_mapsFolders);
            int total = MergeRunner.CountSupportedFiles(_mapsFolders);

            foreach (var c in rawConflicts)
            {
                var cb = new CheckBox()
                    .Content(new TextBlock().Text($"{c.Name}  ({c.Paths.Count} mods)"))
                    .IsChecked(true)
                    .Padding(8, 4);
                _conflicts.Add((cb, c));
                _conflictPanel.Add(cb);
            }

            _conflictCountText.Value = rawConflicts.Count > 0
                ? $"{rawConflicts.Count} conflict{(rawConflicts.Count != 1 ? "s" : "")} found  ({total} files scanned)"
                : $"No conflicts found  ({total} files scanned)";
        }

        private void CheckAll()
        {
            foreach (var (cb, _) in _conflicts) cb.IsChecked = true;
        }

        private void CheckNone()
        {
            foreach (var (cb, _) in _conflicts) cb.IsChecked = false;
        }

        private async Task OnMergeClickAsync()
        {
            if (!ValidateInputs()) return;

            SetUiEnabled(false);
            _progress.Value = 0;

            try
            {
                var selected = _conflicts
                    .Where(x => x.cb.IsChecked == true)
                    .Select(x => x.entry)
                    .ToList();

                await MergeRunner.RunAsync(
                    _gtaPath.Value,
                    _mapsFolders,
                    _outputPath.Value,
                    selected,
                    msg => Dispatch(() => SetStatus(msg)),
                    msg => Dispatch(() => SetStatus(msg)),
                    pct => Dispatch(() => _progress.Value = pct));

                SaveSettings();

                string outPath = Path.Combine(_outputPath.Value, "snowy_merger");
                SetStatus("Done!  Output: " + outPath);

                if (Directory.Exists(outPath))
                    Process.Start(new ProcessStartInfo("explorer.exe", outPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                SetStatus("ERROR: " + ex.Message);
                await PromptUpdateOnErrorAsync();
            }
            finally
            {
                SetUiEnabled(true);
                _progress.Value = 100;
            }
        }

        private bool ValidateInputs()
        {
            if (!Directory.Exists(_gtaPath.Value))
            { _ = MessageBox.NotifyAsync("GTA V folder not found.", owner: _window); return false; }

            if (!File.Exists(Path.Combine(_gtaPath.Value, "GTA5.exe")) &&
                !File.Exists(Path.Combine(_gtaPath.Value, "PlayGTAV.exe")))
            { _ = MessageBox.NotifyAsync("No GTA5.exe found in that folder.", owner: _window); return false; }

            if (_mapsFolders.Count == 0 || !_mapsFolders.Any(Directory.Exists))
            { _ = MessageBox.NotifyAsync("Add at least one map mods folder.", owner: _window); return false; }

            if (string.IsNullOrWhiteSpace(_outputPath.Value))
            { _ = MessageBox.NotifyAsync("Select an output folder.", owner: _window); return false; }

            if (!_conflicts.Any(x => x.cb.IsChecked == true))
            { _ = MessageBox.NotifyAsync("No conflicts selected.", owner: _window); return false; }

            return true;
        }

        private void SetUiEnabled(bool on) => _uiEnabled.Value = on;
        private void SetStatus(string msg)  => _statusText.Value = msg;
        private void Dispatch(Action action) =>
            Application.Current?.Dispatcher?.BeginInvoke(action);

        // ── Update / What's New ───────────────────────────────────────────────

        private async Task CheckWhatsNewAsync()
        {
            if (_settings.LastSeenVersion == Updater.CurrentVersion) return;

            string fromVersion = _settings.LastSeenVersion;
            _settings.LastSeenVersion = Updater.CurrentVersion;
            _settings.Save();

            string html = await Updater.GetChangelogHtmlAsync(fromVersion, Updater.CurrentVersion);
            if (!string.IsNullOrWhiteSpace(html))
            {
                _whatsNewText = HtmlToPlainText(html);
                ShowWhatsNew();
            }
        }

        private void ShowWhatsNew()
        {
            if (string.IsNullOrWhiteSpace(_whatsNewText)) return;

            new Window()
                .Fixed(460, 300)
                .Title($"What's New in v{Updater.CurrentVersion}")
                .Padding(20)
                .Content(
                    new StackPanel()
                        .Vertical()
                        .Spacing(12)
                        .Children(
                            new TextBlock()
                                .Text($"What's New in v{Updater.CurrentVersion}")
                                .FontSize(15)
                                .Bold()
                                .WithTheme((t, c) => c.Foreground(t.Palette.Accent)),

                            new ScrollViewer()
                                .AutoVerticalScroll()
                                .Content(
                                    new TextBlock()
                                        .Text(_whatsNewText)
                                        .TextWrapping(TextWrapping.Wrap)
                                        .FontSize(10)
                                )
                        )
                )
                .Show();
        }

        private async Task CheckForUpdateAsync()
        {
            try
            {
                var (available, tag, url) = await Updater.CheckAsync();
                if (!available || _updatePromptShown) return;

                _updatePromptShown = true;
                _pendingUpdateTag  = tag;
                _pendingUpdateUrl  = url;

                bool install = await MessageBox.AskYesNoAsync(
                    $"Snowy Merger {tag} is available (you have v{Updater.CurrentVersion}).\n\nInstall now?",
                    owner: _window);

                if (!install) { _updateDeclined = true; return; }
                await InstallUpdateAsync();
            }
            catch { /* best-effort */ }
        }

        private async Task InstallUpdateAsync()
        {
            SetStatus("Downloading update...");
            SetUiEnabled(false);

            await Updater.DownloadAndInstallAsync(_pendingUpdateUrl, pct =>
                Dispatch(() =>
                {
                    _progress.Value = pct;
                    SetStatus($"Downloading... {pct}%");
                }));

            Application.Quit();
        }

        private async Task PromptUpdateOnErrorAsync()
        {
            if (!_updateDeclined || string.IsNullOrEmpty(_pendingUpdateUrl)) return;

            bool install = await MessageBox.AskYesNoAsync(
                $"This error might be fixed in Snowy Merger {_pendingUpdateTag}.\n\nInstall the update now?",
                icon: PromptIconKind.Warning,
                owner: _window);

            if (!install) { _updateDeclined = true; return; }
            try { await InstallUpdateAsync(); } catch { /* silent */ }
        }

        // ── Helpers ───────────────────────────────────────────────────────────

        private static string HtmlToPlainText(string html)
        {
            var items = Regex.Matches(html, @"<li>(.*?)</li>", RegexOptions.Singleline)
                .Select(m => "• " + StripTags(m.Groups[1].Value));
            var result = string.Join("\n", items);
            return string.IsNullOrWhiteSpace(result) ? StripTags(html) : result;
        }

        private static string StripTags(string html) =>
            Regex.Replace(html, "<[^>]+>", "")
                 .Replace("&lt;", "<").Replace("&gt;", ">")
                 .Replace("&amp;", "&").Replace("&quot;", "\"")
                 .Trim();
    }
}
