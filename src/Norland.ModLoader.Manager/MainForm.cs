using System.Diagnostics;
using System.Text.Json;
using Norland.ModLoader.Applying;
using Norland.ModLoader.Building;
using Norland.ModLoader.Diagnostics;
using Norland.ModLoader.Game;
using Norland.ModLoader.Loading;
using Norland.ModLoader.Model;

namespace Norland.ModLoader.Manager;

public sealed class MainForm : Form
{
    private readonly TextBox _gamePath = new();
    private readonly ListView _mods = new();
    private readonly TextBox _log = new();
    private readonly Label _status = new();

    public MainForm()
    {
        Text = "Norland Mods";
        Width = 940;
        Height = 680;
        MinimumSize = new Size(780, 560);
        StartPosition = FormStartPosition.CenterScreen;

        BuildLayout();
        LoadSettings();
    }

    private void BuildLayout()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(8),
        };

        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 170));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));

        layout.Controls.Add(BuildPathRow(), 0, 0);
        layout.Controls.Add(BuildModsList(), 0, 1);
        layout.Controls.Add(BuildButtons(), 0, 2);

        _log.Dock = DockStyle.Fill;
        _log.Multiline = true;
        _log.ReadOnly = true;
        _log.ScrollBars = ScrollBars.Vertical;
        _log.Font = new Font("Consolas", 9f);
        _log.BackColor = Color.White;
        layout.Controls.Add(_log, 0, 3);

        _status.Dock = DockStyle.Fill;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.Text = "Choose the game folder.";
        layout.Controls.Add(_status, 0, 4);

        Controls.Add(layout);
    }

    private Control BuildPathRow()
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
        };

        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));

        var label = new Label
        {
            Text = "Game:",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _gamePath.Dock = DockStyle.Fill;
        _gamePath.Margin = new Padding(0, 6, 6, 6);
        _gamePath.Leave += (_, _) =>
        {
            SaveSettings();
            LoadMods();
        };

        var browse = new Button
        {
            Text = "Browse...",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 4, 0, 4),
        };
        browse.Click += (_, _) => BrowseGameFolder();

        row.Controls.Add(label, 0, 0);
        row.Controls.Add(_gamePath, 1, 0);
        row.Controls.Add(browse, 2, 0);
        return row;
    }

    private Control BuildModsList()
    {
        _mods.Dock = DockStyle.Fill;
        _mods.View = View.Details;
        _mods.CheckBoxes = true;
        _mods.FullRowSelect = true;
        _mods.HideSelection = false;
        _mods.MultiSelect = false;
        _mods.ShowItemToolTips = true;

        _mods.Columns.Add("Mod", 320);
        _mods.Columns.Add("Version", 90);
        _mods.Columns.Add("Id", 200);
        _mods.Columns.Add("Author", 160);
        return _mods;
    }

    private Control BuildButtons()
    {
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 6, 0, 0),
        };

        panel.Controls.Add(MakeButton("Up", () => MoveSelected(-1)));
        panel.Controls.Add(MakeButton("Down", () => MoveSelected(1)));
        panel.Controls.Add(MakeButton("Refresh", LoadMods));
        panel.Controls.Add(MakeButton("Apply", ApplyMods));
        panel.Controls.Add(MakeButton("Restore", RestoreMods));
        panel.Controls.Add(MakeButton("Launch game", LaunchGame));
        return panel;
    }

    private static Button MakeButton(string text, Action action)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new Size(90, 30),
            Margin = new Padding(0, 0, 8, 0),
        };

        button.Click += (_, _) => action();
        return button;
    }

    private void BrowseGameFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose the Norland folder, the one with Norland.exe.",
            UseDescriptionForTitle = true,
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _gamePath.Text = dialog.SelectedPath;
        SaveSettings();
        LoadMods();
    }

    private string? GameDirectory
    {
        get
        {
            string text = _gamePath.Text.Trim();

            if (text.Length == 0 || !Directory.Exists(text))
            {
                return null;
            }

            return Path.GetFullPath(text);
        }
    }

    private void LoadMods()
    {
        _mods.Items.Clear();

        string? game = GameDirectory;

        if (game is null)
        {
            SetStatus("Choose the game folder.");
            return;
        }

        string modsDirectory = Path.Combine(game, "mods");

        if (!Directory.Exists(modsDirectory))
        {
            try
            {
                Directory.CreateDirectory(modsDirectory);
                AppendLog($"Created mods folder: {modsDirectory}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppendLog("warning: cannot create the mods folder: " + ex.Message);
            }
        }

        var diagnostics = new DiagnosticBag();
        IReadOnlyList<ModInfo> installed = ModDiscovery.Discover(modsDirectory, diagnostics);

        var activeOrder = new List<string>();
        string configPath = Path.Combine(modsDirectory, "mods_config.json");

        if (File.Exists(configPath))
        {
            ModConfig? config = ModConfigReader.Read(configPath, diagnostics);

            if (config is not null)
            {
                activeOrder.AddRange(config.ActiveMods);
            }
        }

        var remaining = installed.ToDictionary(m => m.Id, m => m, StringComparer.OrdinalIgnoreCase);

        foreach (string id in activeOrder)
        {
            if (remaining.TryGetValue(id, out ModInfo? mod))
            {
                AddModItem(mod, enabled: true);
                remaining.Remove(id);
            }
        }

        foreach (ModInfo mod in remaining.Values.OrderBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            AddModItem(mod, enabled: false);
        }

        AppendDiagnostics(diagnostics);

        string version = GameInfo.ReadVersion(game) ?? "unknown";
        SetStatus($"{installed.Count} mods installed, {activeOrder.Count} active, game {version}");
        UpdateAppliedStatus();
    }

    private void AddModItem(ModInfo mod, bool enabled)
    {
        var item = new ListViewItem(mod.DisplayName)
        {
            Tag = mod,
            Checked = enabled,
            ToolTipText = mod.About.Description ?? "",
        };

        item.SubItems.Add(mod.Version);
        item.SubItems.Add(mod.Id);
        item.SubItems.Add(mod.About.Author ?? "");
        _mods.Items.Add(item);
    }

    private void MoveSelected(int offset)
    {
        if (_mods.SelectedItems.Count != 1)
        {
            return;
        }

        ListViewItem item = _mods.SelectedItems[0];
        int index = item.Index;
        int target = index + offset;

        if (target < 0 || target >= _mods.Items.Count)
        {
            return;
        }

        _mods.BeginUpdate();
        _mods.Items.RemoveAt(index);
        _mods.Items.Insert(target, item);
        _mods.EndUpdate();

        item.Selected = true;
        item.Focused = true;
        _mods.EnsureVisible(target);
    }

    private void ApplyMods()
    {
        string? game = GameDirectory;

        if (game is null)
        {
            Warn("Choose the game folder first.");
            return;
        }

        if (IsGameRunning())
        {
            Warn("Close Norland before applying mods.");
            return;
        }

        var active = _mods.CheckedItems.Cast<ListViewItem>().ToList();

        if (active.Count == 0)
        {
            Warn("Enable at least one mod.");
            return;
        }

        string modsDirectory = Path.Combine(game, "mods");

        try
        {
            Directory.CreateDirectory(modsDirectory);
            SaveConfig(modsDirectory, active);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn($"Cannot write the mod config: {ex.Message}");
            return;
        }

        string temp = Path.Combine(
            Path.GetTempPath(),
            "norland_mods_" + Guid.NewGuid().ToString("N"));

        Cursor = Cursors.WaitCursor;

        try
        {
            var diagnostics = new DiagnosticBag();
            var builder = new ContentBuilder(
                new BuildOptions
                {
                    GameDirectory = game,
                    ModsDirectory = modsDirectory,
                    OutputDirectory = temp,
                    ConfigPath = Path.Combine(modsDirectory, "mods_config.json"),
                    GameVersion = GameInfo.ReadVersion(game),
                },
                diagnostics);

            BuildResult? result = builder.Build();
            AppendDiagnostics(diagnostics);

            if (result is null)
            {
                Warn("Build failed. See the log for details.");
                return;
            }

            var applyDiagnostics = new DiagnosticBag();
            var service = new ApplyService(game, applyDiagnostics);
            ApplyResult? applied = service.Apply(temp);
            AppendDiagnostics(applyDiagnostics);

            if (applied is null)
            {
                Warn("Apply failed. See the log for details.");
                return;
            }

            AppendLog($"Applied {applied.Files.Count} file(s).");
            UpdateAppliedStatus();
            SetStatus($"Applied at {DateTime.Now:HH:mm:ss}.");
        }
        finally
        {
            Cursor = Cursors.Default;

            if (Directory.Exists(temp))
            {
                try
                {
                    Directory.Delete(temp, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private void RestoreMods()
    {
        string? game = GameDirectory;

        if (game is null)
        {
            Warn("Choose the game folder first.");
            return;
        }

        if (IsGameRunning())
        {
            Warn("Close Norland before restoring files.");
            return;
        }

        var diagnostics = new DiagnosticBag();
        var service = new ApplyService(game, diagnostics);
        IReadOnlyList<string>? restored = service.Restore();
        AppendDiagnostics(diagnostics);

        if (restored is null)
        {
            Warn("Nothing to restore, or restore failed. See the log.");
            return;
        }

        AppendLog($"Restored {restored.Count} file(s).");
        UpdateAppliedStatus();
        SetStatus("Original files restored.");
    }

    private void LaunchGame()
    {
        string? game = GameDirectory;

        if (game is null)
        {
            Warn("Choose the game folder first.");
            return;
        }

        string exe = Path.Combine(game, "Norland.exe");

        if (!File.Exists(exe))
        {
            Warn("Norland.exe was not found in the selected folder.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = game,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Warn($"Cannot start the game: {ex.Message}");
        }
    }

    private void UpdateAppliedStatus()
    {
        string? game = GameDirectory;

        if (game is null)
        {
            return;
        }

        var diagnostics = new DiagnosticBag();
        var service = new ApplyService(game, diagnostics);
        ApplyState? state = service.ReadState();

        if (state is null)
        {
            SetStatus("No mods applied.");
        }
        else
        {
            SetStatus($"Applied: {state.Files.Count} file(s), {state.CreatedAt:yyyy-MM-dd HH:mm}.");
        }
    }

    private void SaveConfig(string modsDirectory, IEnumerable<ListViewItem> activeItems)
    {
        var config = new ModConfig
        {
            ActiveMods = activeItems
                .Select(item => ((ModInfo)item.Tag!).Id)
                .ToList(),
        };

        string path = Path.Combine(modsDirectory, "mods_config.json");
        File.WriteAllText(path, JsonSerializer.Serialize(config, JsonFiles.WriterOptions));
    }

    private static bool IsGameRunning()
    {
        return Process.GetProcessesByName("Norland").Length > 0;
    }

    private void AppendDiagnostics(DiagnosticBag diagnostics)
    {
        foreach (Diagnostic diagnostic in diagnostics.Items)
        {
            string prefix = diagnostic.Level switch
            {
                DiagnosticLevel.Error => "error",
                DiagnosticLevel.Warning => "warning",
                _ => "info",
            };

            AppendLog($"{prefix}: [{diagnostic.Code}] {diagnostic.Message}");
        }
    }

    private void AppendLog(string message)
    {
        _log.AppendText(message + Environment.NewLine);
    }

    private void SetStatus(string message)
    {
        _status.Text = message;
    }

    private void Warn(string message)
    {
        AppendLog("warning: " + message);
        MessageBox.Show(this, message, "Norland Mods", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void LoadSettings()
    {
        try
        {
            string path = SettingsPath;

            if (!File.Exists(path))
            {
                return;
            }

            Settings? settings = JsonSerializer.Deserialize<Settings>(
                File.ReadAllText(path),
                JsonFiles.ReaderOptions);

            if (settings?.GameDirectory is not null)
            {
                _gamePath.Text = settings.GameDirectory;
                LoadMods();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            AppendLog("warning: cannot read settings: " + ex.Message);
        }
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(
                SettingsPath,
                JsonSerializer.Serialize(
                    new Settings { GameDirectory = _gamePath.Text.Trim() },
                    JsonFiles.WriterOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppendLog("warning: cannot save settings: " + ex.Message);
        }
    }

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NorlandMods",
        "settings.json");

    private sealed class Settings
    {
        public string? GameDirectory { get; set; }
    }
}
