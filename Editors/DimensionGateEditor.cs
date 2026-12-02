using LastChaos_ToolBoxNG.DimensionGate;

namespace LastChaos_ToolBoxNG;

public sealed partial class DimensionGateEditor : Form
{
    private const string Caption = "Dimension Gate Editor";
    private readonly IGateRepository repository;
    private readonly Func<bool> canDiscardEntrance;
    private GateCatalog? original, draft;
    private bool binding, busy, dirty;

    private readonly TabControl tabs = new() { Name = "GateTabs", Dock = DockStyle.Fill };
    private readonly TabPage entrance = new("Entrance");
    private readonly DataGridView tiers = Grid("GateTiers"), spawns = Grid("GateSpawns"), rewards = Grid("GateRewards");
    private readonly NumericUpDown minLevel = Number("GateMinimumLevel", 1, ushort.MaxValue);
    private readonly NumericUpDown maxLevel = Number("GateMaximumLevel", 0, ushort.MaxValue);
    private readonly NumericUpDown dailyLimit = Number("GateDailyLimit", 1, byte.MaxValue);
    private readonly NumericUpDown previewKills = Number("GatePreviewKills", 0, GateCatalog.KillLimit, 100);
    private readonly Label titleItem = Info(""), map = Info(""), status = Info("Opening the Gate catalog…");
    private readonly Button save = ActionButton("GateSave", "Save balance changes");
    private readonly Button reload = ActionButton("GateReload", "Reload balance data");
    private readonly FlowLayoutPanel commands = Bar();
    private readonly TextBox problems = new() {
        Name = "GateProblems", ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill, Height = 74, Visible = false, AccessibleName = "Validation and database messages"
    };
    private readonly TableLayoutPanel root = Stack();
    private Dictionary<int, GateChoice> monsterById = [];

    public DimensionGateEditor(Main host)
        : this(new GateRepository(CraftingMasteryEditor.ConnectionString(host), host.pSettings.WorkLocale, GateTerrain.CheckoutFor(host)),
            new DimensionGateEntrancePage(host)) { }

    private DimensionGateEditor(IGateRepository repository, DimensionGateEntrancePage entrancePage)
        : this(repository, entrancePage, entrancePage.CanDiscardChanges) { }

    internal DimensionGateEditor(IGateRepository repository, UserControl entrancePage, Func<bool> canDiscardEntrance)
    {
        this.repository = repository;
        this.canDiscardEntrance = canDiscardEntrance;
        Name = "DimensionGateEditor";
        Text = Caption;
        Font = new Font("Segoe UI", 9);
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(810, 555);
        Size = new Size(1040, 740);
        StartPosition = FormStartPosition.CenterParent;

        BuildEncounterPage();
        BuildSpawnPage();
        BuildRewardPage();
        BuildSettingsPage();
        entrancePage.Dock = DockStyle.Fill;
        entrance.Controls.Add(entrancePage);
        tabs.TabPages.Add(entrance);

        save.Click += async (_, _) => await SaveAsync();
        reload.CausesValidation = false;
        reload.Click += async (_, _) => await ReloadAsync(true);
        commands.Controls.AddRange([save, reload]);
        status.Name = "GateStatus";
        status.AutoSize = false;
        status.Dock = DockStyle.Fill;
        status.Height = 25;
        status.TextAlign = ContentAlignment.MiddleLeft;
        root.Padding = new Padding(12);
        AddRow(root, tabs, true);
        AddRow(root, problems);
        AddRow(root, commands);
        AddRow(root, status);
        Controls.Add(root);
        tabs.SelectedIndexChanged += (_, _) => {
            bool balance = tabs.SelectedTab != entrance;
            commands.Visible = status.Visible = balance;
            problems.Visible = balance && problems.TextLength > 0;
        };
        UpdateButtons();
        Shown += async (_, _) => await ReloadAsync(false);
        FormClosing += (_, e) => {
            if (busy || (HasChanges() && !ConfirmDiscard()) || !canDiscardEntrance())
                e.Cancel = true;
        };
    }

    private bool HasChanges()
    {
        // Reading Value commits any in-progress number typed into an entry rule.
        if (draft != null) {
            _ = minLevel.Value;
            _ = maxLevel.Value;
            _ = dailyLimit.Value;
        }
        return dirty || tiers.IsCurrentCellDirty || spawns.IsCurrentCellDirty || rewards.IsCurrentCellDirty;
    }

    private bool ConfirmDiscard() => MessageBox.Show(this, "Discard your unsaved Gate balance changes?",
        Caption, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private void UpdateButtons()
    {
        save.Enabled = !busy && draft != null;
        reload.Enabled = !busy;
        foreach (TabPage page in tabs.TabPages)
            if (page != entrance) page.Enabled = !busy && draft != null;
    }

    private void Changed()
    {
        if (binding || busy || draft == null) return;
        dirty = true;
        Text = Caption + " *";
        status.Text = "Unsaved balance changes";
    }

    private void ShowProblems(string message, IEnumerable<string> details)
    {
        status.Text = message;
        problems.Text = string.Join(Environment.NewLine, details);
        problems.Visible = tabs.SelectedTab != entrance && problems.TextLength > 0;
    }

    private async Task ReloadAsync(bool confirm)
    {
        if (busy || (confirm && HasChanges() && !ConfirmDiscard())) return;
        busy = true;
        UpdateButtons();
        UseWaitCursor = true;
        status.Text = "Loading Gate balance data…";
        try {
            var result = await Task.Run(repository.Load);
            binding = true;
            foreach (var grid in new[] { tiers, spawns, rewards }) grid.CancelEdit();
            original = result.Clone();
            draft = result;
            monsterById = result.Monsters.ToDictionary(c => c.Id);
            tiers.DataSource = result.Tiers;
            spawns.DataSource = result.Spawns;
            rewards.DataSource = result.Rewards;
            minLevel.Value = Math.Clamp(result.Settings.MinimumLevel, minLevel.Minimum, minLevel.Maximum);
            maxLevel.Value = Math.Clamp(result.Settings.MaximumLevel, maxLevel.Minimum, maxLevel.Maximum);
            dailyLimit.Value = Math.Clamp(result.Settings.DailyLimit, dailyLimit.Minimum, dailyLimit.Maximum);
            map.Text = $"Zone {result.Settings.Zone}   •   Map dimensions {result.MapWidth} × {result.MapHeight}";
            terrain.Text = repository.TerrainStatus;
            ShowTitle();
            dirty = false;
            Text = Caption;
            ShowProblems("Loaded from the database", []);
        } catch (Exception ex) {
            ShowProblems("Could not load Gate balance data.", [ex.Message]);
        } finally {
            binding = false;
            busy = false;
            UseWaitCursor = false;
            UpdateButtons();
        }
    }

    private bool FinishEditing()
    {
        foreach (var grid in new[] { tiers, spawns, rewards }) {
            if (!grid.EndEdit()) {
                tabs.SelectedTab = grid == tiers ? tabs.TabPages[0] : grid == spawns ? tabs.TabPages[1] : tabs.TabPages[2];
                grid.Focus();
                return false;
            }
            if (grid.DataSource != null)
                BindingContext![grid.DataSource].EndCurrentEdit();
        }
        return true;
    }

    private async Task SaveAsync()
    {
        if (busy || draft == null || original == null || !FinishEditing()) return;
        var errors = draft.Validate();
        if (errors.Count > 0) {
            ShowProblems("Correct these entries before saving.", errors);
            return;
        }
        var basis = original;
        var edited = draft.Clone();
        busy = true;
        UpdateButtons();
        UseWaitCursor = true;
        status.Text = "Saving Gate balance changes…";
        try {
            var changedTables = await Task.Run(() => repository.Save(basis, edited));
            original = edited;
            dirty = false;
            Text = Caption;
            if (changedTables.Count == 0) ShowProblems("Balance data is already up to date.", []);
            else {
                status.Text = "Saved. Restart GameServer to apply the balance and use Record content changes to keep it in Git.";
                problems.Text = "Saved tables: " + string.Join(", ", changedTables);
                problems.Visible = tabs.SelectedTab != entrance;
            }
        } catch (Exception ex) {
            ShowProblems("Save failed. Your balance edits are still open.", [ex.Message]);
        } finally {
            busy = false;
            UseWaitCursor = false;
            UpdateButtons();
        }
    }

    private static NumericUpDown Number(string name, int min, int max, int? initial = null) => new() {
        Name = name, Width = 94, Minimum = min, Maximum = max, Value = initial ?? min, ThousandsSeparator = true
    };

    private static Label Info(string text) => new() {
        Text = text, AutoSize = true, UseMnemonic = false, Margin = new Padding(2, 6, 8, 8)
    };

    private static Button ActionButton(string name, string text) => new() {
        Name = name, Text = text, AutoSize = true, MinimumSize = new Size(90, 30)
    };

    private static FlowLayoutPanel Bar() => new() {
        Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 2)
    };

    private static TableLayoutPanel Stack() => new() {
        Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 0, Margin = Padding.Empty,
        ColumnStyles = { new ColumnStyle(SizeType.Percent, 100) }
    };

    private static void AddRow(TableLayoutPanel panel, Control control, bool fill = false)
    {
        int row = panel.RowCount++;
        panel.RowStyles.Add(new RowStyle(fill ? SizeType.Percent : SizeType.AutoSize, fill ? 100 : 0));
        panel.Controls.Add(control, 0, row);
    }

    private TableLayoutPanel Page(string title)
    {
        var page = new TabPage(title) { Padding = new Padding(10), UseVisualStyleBackColor = true };
        var layout = Stack();
        page.Controls.Add(layout);
        tabs.TabPages.Add(page);
        return layout;
    }
}
