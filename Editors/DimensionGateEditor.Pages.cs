using LastChaos_ToolBoxNG.DimensionGate;

namespace LastChaos_ToolBoxNG;

public sealed partial class DimensionGateEditor
{
    private readonly Label terrain = Info("");

    private static DataGridView Grid(string name)
    {
        return new DataGridView {
            Name = name, Dock = DockStyle.Fill, AutoGenerateColumns = false, MultiSelect = false,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = SystemColors.Window, BorderStyle = BorderStyle.FixedSingle,
            RowTemplate = { Height = 27 },
        };
    }

    private static void Column(DataGridView grid, string name, string header, int weight, bool derived = false,
        bool readOnly = false, string? format = null)
    {
        var column = new DataGridViewTextBoxColumn {
            Name = name, HeaderText = header, DataPropertyName = derived ? "" : name,
            ReadOnly = derived || readOnly, FillWeight = weight, SortMode = DataGridViewColumnSortMode.NotSortable
        };
        if (column.ReadOnly) column.DefaultCellStyle.BackColor = SystemColors.ControlLight;
        if (format != null) column.DefaultCellStyle.Format = format;
        grid.Columns.Add(column);
    }

    private void WatchGrid(DataGridView grid)
    {
        grid.CellValueChanged += (_, e) => {
            if (e.RowIndex < 0 || binding || busy || draft == null) return;
            Changed();
            grid.InvalidateRow(e.RowIndex);
        };
        grid.DataError += (_, e) => {
            e.ThrowException = false;
            e.Cancel = true;
            if (binding || e.RowIndex < 0 || e.ColumnIndex < 0) return;
            string column = grid.Columns[e.ColumnIndex].HeaderText;
            ShowProblems($"Check {column} in row {e.RowIndex + 1}.",
                ["Enter a value that fits the column, or press Esc to restore the previous value."]);
        };
    }

    private void BuildEncounterPage()
    {
        var page = Page("Encounter tiers");
        AddRow(page, Info("Each monster covers 50 kills. A pack spawns when its timer expires or as soon as the arena is empty."));
        Column(tiers, "Tier", "Tier", 42, readOnly: true);
        Column(tiers, "KillRange", "Kills", 74, derived: true);
        Column(tiers, "NpcId", "NPC ID", 62);
        Column(tiers, "MonsterName", "Monster", 165, derived: true);
        Column(tiers, "MonsterLevel", "Level", 47, derived: true);
        Column(tiers, "PackSize", "Pack size", 65);
        Column(tiers, "IntervalSeconds", "Timer (sec)", 72);
        Column(tiers, "SpawnGroup", "Spawn group", 80);
        tiers.CellFormatting += (_, e) => {
            if (e.RowIndex < 0 || tiers.Rows[e.RowIndex].DataBoundItem is not GateTier tier) return;
            switch (tiers.Columns[e.ColumnIndex].Name) {
                case "KillRange": e.Value = $"{(tier.Tier - 1) * GateCatalog.KillsPerTier + 1}–{tier.Tier * GateCatalog.KillsPerTier}"; break;
                case "MonsterName": e.Value = monsterById.TryGetValue(tier.NpcId, out var npc) ? npc.Name : "Unknown or ineligible"; break;
                case "MonsterLevel": e.Value = monsterById.TryGetValue(tier.NpcId, out var monster) ? monster.Level.ToString() : "—"; break;
                default: return;
            }
            e.FormattingApplied = true;
        };
        tiers.CellDoubleClick += (_, e) => {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && tiers.Columns[e.ColumnIndex].Name == "MonsterName") ChooseMonster();
        };
        WatchGrid(tiers);
        AddRow(page, tiers, true);
        var actions = Bar();
        var choose = ActionButton("GateChooseMonster", "Choose monster…");
        var group = ActionButton("GateViewGroup", "View spawn group");
        choose.Click += (_, _) => ChooseMonster();
        group.Click += (_, _) => {
            if (!FinishEditing() || tiers.CurrentRow?.DataBoundItem is not GateTier tier) return;
            var point = draft?.Spawns.FirstOrDefault(p => p.Group == tier.SpawnGroup);
            if (point == null) {
                ShowProblems("Spawn group is missing.", [$"Create group {tier.SpawnGroup} on the Spawn groups tab or assign an existing group."]);
                return;
            }
            tabs.SelectedIndex = 1;
            SelectSpawn(point);
        };
        actions.Controls.AddRange([choose, group]);
        AddRow(page, actions);
    }

    private void ChooseMonster()
    {
        if (draft == null || !FinishEditing() || tiers.CurrentRow?.DataBoundItem is not GateTier tier) return;
        var choice = PickChoice($"Monster for tier {tier.Tier}", draft.Monsters, tier.NpcId, true);
        if (choice == null || choice.Id == tier.NpcId) return;
        tier.NpcId = choice.Id;
        tiers.Refresh();
        Changed();
    }

    private void BuildSpawnPage()
    {
        var page = Page("Spawn groups");
        AddRow(page, Info("Packs cycle through slots in order. Each group needs at least one slot per monster in its largest pack."));
        AddRow(page, terrain);
        Column(spawns, "Group", "Group", 55);
        Column(spawns, "Slot", "Slot", 50);
        Column(spawns, "X", "World X", 90, format: "0.####");
        Column(spawns, "Z", "World Z", 90, format: "0.####");
        Column(spawns, "Heading", "Heading (degrees)", 110, format: "0.######");
        Column(spawns, "Layer", "Layer", 50);
        WatchGrid(spawns);
        AddRow(page, spawns, true);
        var actions = Bar();
        var add = ActionButton("GateAddSpawn", "Add slot");
        var copy = ActionButton("GateCopyGroup", "Copy group");
        var remove = ActionButton("GateRemoveSpawn", "Remove slot");
        add.Click += (_, _) => AddSpawn();
        copy.Click += (_, _) => CopyGroup();
        remove.Click += (_, _) => RemoveSpawn();
        actions.Controls.AddRange([add, copy, remove]);
        AddRow(page, actions);
    }

    private void SelectSpawn(GateSpawn point)
    {
        foreach (DataGridViewRow row in spawns.Rows) {
            if (ReferenceEquals(row.DataBoundItem, point)) {
                spawns.CurrentCell = row.Cells["X"];
                break;
            }
        }
    }

    private void AddSpawn()
    {
        if (draft == null || !FinishEditing()) return;
        var selected = spawns.CurrentRow?.DataBoundItem as GateSpawn;
        int group = selected?.Group ?? 1;
        var slots = draft.Spawns.Where(s => s.Group == group).Select(s => s.Slot).ToHashSet();
        int slot = Enumerable.Range(1, GateCatalog.KillsPerTier).FirstOrDefault(n => !slots.Contains(n));
        if (slot == 0) {
            ShowProblems($"Group {group} already has 50 slots.", []);
            return;
        }
        // An unchanged copy is caught by duplicate-position validation before saving.
        var point = selected == null ? new GateSpawn { Group = group, Slot = slot } : selected with { Slot = slot };
        draft.Spawns.Add(point);
        SelectSpawn(point);
        Changed();
        status.Text = $"Set the world coordinates for group {group}, slot {slot}.";
    }

    private void CopyGroup()
    {
        if (draft == null || !FinishEditing() || spawns.CurrentRow?.DataBoundItem is not GateSpawn source) return;
        var groups = draft.Spawns.Select(s => s.Group).ToHashSet();
        int newGroup = Enumerable.Range(1, groups.Count + 1).First(n => !groups.Contains(n));
        var copies = draft.Spawns.Where(s => s.Group == source.Group).OrderBy(s => s.Slot)
            .Select(s => new GateSpawn { Group = newGroup, Slot = s.Slot, Layer = s.Layer, X = s.X, Z = s.Z, Heading = s.Heading }).ToList();
        foreach (var point in copies) draft.Spawns.Add(point);
        SelectSpawn(copies[0]);
        Changed();
        status.Text = $"Copied group {source.Group} to {newGroup}. Assign the new group on the Encounter tiers tab.";
    }

    private void RemoveSpawn()
    {
        if (draft == null || !FinishEditing() || spawns.CurrentRow?.DataBoundItem is not GateSpawn selected) return;
        draft.Spawns.Remove(selected);
        foreach (var point in draft.Spawns.Where(s => s.Group == selected.Group && s.Slot > selected.Slot))
            point.Slot--;
        spawns.Refresh();
        Changed();
    }

    private void BuildRewardPage()
    {
        var page = Page("Reward tiers");
        AddRow(page, Info("Each stat starts earning on its unlock kill and keeps growing. The best single run counts. Fractional totals round down."));
        var preview = Bar();
        preview.Controls.AddRange([Info("Preview best run (kills)"), previewKills]);
        previewKills.ValueChanged += (_, _) => rewards.Invalidate();
        AddRow(page, preview);
        Column(rewards, "Kills", "Unlock at kill", 72);
        rewards.Columns.Add(new DataGridViewComboBoxColumn {
            Name = "StatCode", DataPropertyName = "StatCode", HeaderText = "Permanent stat",
            DataSource = GateCatalog.StatNames.ToList(), DisplayMember = "Value", ValueMember = "Key",
            DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton, FillWeight = 130
        });
        Column(rewards, "Rate", "Points per kill", 84, format: "0.##");
        Column(rewards, "Bonus", "Bonus at preview", 100, derived: true);
        rewards.CellFormatting += (_, e) => {
            if (e.RowIndex < 0 || rewards.Columns[e.ColumnIndex].Name != "Bonus" ||
                rewards.Rows[e.RowIndex].DataBoundItem is not GateReward reward) return;
            int best = (int)previewKills.Value;
            if (reward.Kills < 1 || reward.Kills > GateCatalog.KillLimit || reward.Rate < 0.01m || reward.Rate > 100m ||
                decimal.Round(reward.Rate, 2) != reward.Rate)
                e.Value = "Check values";
            else
                e.Value = best < reward.Kills ? "Locked" : $"+{reward.BonusAt(best):N0}";
            e.FormattingApplied = true;
        };
        rewards.CurrentCellDirtyStateChanged += (_, _) => {
            if (rewards.IsCurrentCellDirty && rewards.CurrentCell is DataGridViewComboBoxCell)
                rewards.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        WatchGrid(rewards);
        AddRow(page, rewards, true);
    }

    private void BuildSettingsPage()
    {
        var page = Page("Rules & title");
        var fields = new TableLayoutPanel {
            ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6),
            ColumnStyles = { new ColumnStyle(SizeType.AutoSize), new ColumnStyle(SizeType.Percent, 100) }
        };
        void Field(string label, Control control)
        {
            int row = fields.RowCount++;
            fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            fields.Controls.Add(Info(label), 0, row);
            fields.Controls.Add(control, 1, row);
        }
        Field("Arena", map);
        Field("Minimum entry level", minLevel);
        var upper = Bar();
        upper.Controls.AddRange([maxLevel, Info("0 allows any higher level")]);
        Field("Maximum entry level", upper);
        Field("Entries per character per server day", dailyLimit);
        var item = Bar();
        var choose = ActionButton("GateChooseTitle", "Choose title item…");
        item.Controls.AddRange([choose, titleItem]);
        Field("Title item at 1,000 kills", item);
        choose.Click += (_, _) => {
            if (draft == null) return;
            var choice = PickChoice("Title item at 1,000 kills", draft.TitleItems, draft.Settings.TitleItem, false);
            if (choice == null || choice.Id == draft.Settings.TitleItem) return;
            draft.Settings.TitleItem = choice.Id;
            ShowTitle();
            Changed();
        };
        minLevel.ValueChanged += (_, _) => { if (!binding && draft != null) { draft.Settings.MinimumLevel = (int)minLevel.Value; Changed(); } };
        maxLevel.ValueChanged += (_, _) => { if (!binding && draft != null) { draft.Settings.MaximumLevel = (int)maxLevel.Value; Changed(); } };
        dailyLimit.ValueChanged += (_, _) => { if (!binding && draft != null) { draft.Settings.DailyLimit = (int)dailyLimit.Value; Changed(); } };
        AddRow(page, fields);
    }

    private void ShowTitle()
    {
        if (draft == null) return;
        int id = draft.Settings.TitleItem;
        var item = draft.TitleItems.FirstOrDefault(c => c.Id == id);
        titleItem.Text = item == null ? $"#{id} (unknown or ineligible)" : $"#{id}  {item.Name}";
    }

    private GateChoice? PickChoice(string caption, IReadOnlyList<GateChoice> choices, int current, bool showLevel)
    {
        using var picker = new Form {
            Text = caption, Name = "GateChoicePicker", Font = Font, StartPosition = FormStartPosition.CenterParent,
            AutoScaleMode = AutoScaleMode.Dpi, MinimizeBox = false, ShowInTaskbar = false, MinimumSize = new Size(390, 350), Size = new Size(585, 540)
        };
        var body = Stack();
        body.Padding = new Padding(10);
        var search = new TextBox { Name = "GateChoiceSearch", PlaceholderText = "Search by name or ID", Dock = DockStyle.Fill };
        var options = Grid("GateChoices");
        options.ReadOnly = true;
        Column(options, "Id", "ID", 55);
        Column(options, "Name", showLevel ? "Monster" : "Title item", 190);
        if (showLevel) Column(options, "Level", "Level", 50);
        var accept = ActionButton("GateAcceptChoice", "Choose");
        var cancel = ActionButton("GateCancelChoice", "Cancel");
        accept.DialogResult = DialogResult.OK;
        cancel.DialogResult = DialogResult.Cancel;
        var actions = Bar();
        actions.FlowDirection = FlowDirection.RightToLeft;
        actions.Controls.AddRange([cancel, accept]);
        AddRow(body, search);
        AddRow(body, options, true);
        AddRow(body, actions);
        picker.Controls.Add(body);
        picker.AcceptButton = accept;
        picker.CancelButton = cancel;
        void Filter()
        {
            string term = search.Text.Trim();
            var filtered = choices.Where(c => c.Id.ToString().Contains(term) || c.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase))
                .OrderByDescending(c => c.Id.ToString() == term).ThenBy(c => c.Level).ThenBy(c => c.Id).ToList();
            options.DataSource = filtered;
            accept.Enabled = filtered.Count > 0;
            int index = term.Length == 0 ? filtered.FindIndex(c => c.Id == current) : -1;
            if (index >= 0 && index < options.Rows.Count) options.CurrentCell = options.Rows[index].Cells[0];
        }
        search.TextChanged += (_, _) => Filter();
        options.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) picker.DialogResult = DialogResult.OK; };
        picker.Shown += (_, _) => { Filter(); search.Focus(); };
        return picker.ShowDialog(this) == DialogResult.OK ? options.CurrentRow?.DataBoundItem as GateChoice : null;
    }
}
