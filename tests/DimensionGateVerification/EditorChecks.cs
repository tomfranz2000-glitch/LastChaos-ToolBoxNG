using System.Diagnostics;
using System.Reflection;
using LastChaos_ToolBoxNG;
using LastChaos_ToolBoxNG.DimensionGate;

internal static partial class Program
{
    static void CheckEditor(GateRepository repository)
    {
        var editorType = typeof(DimensionGateEditor);
        var constructor = editorType.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
            [typeof(IGateRepository), typeof(UserControl), typeof(Func<bool>)], null)!;
        using var form = (Form)constructor.Invoke([repository, new UserControl(), (Func<bool>)(() => true)]);
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-16000, -16000);
        form.ShowInTaskbar = false;
        T Find<T>(string name) where T : Control => (T)form.Controls.Find(name, true).Single();
        var tabs = Find<TabControl>("GateTabs");
        var tiers = Find<DataGridView>("GateTiers");
        var spawns = Find<DataGridView>("GateSpawns");
        var rewards = Find<DataGridView>("GateRewards");
        var save = Find<Button>("GateSave");
        var reload = Find<Button>("GateReload");
        var problems = Find<TextBox>("GateProblems");
        form.Show();
        Until(() => save.Enabled && tiers.Rows.Count > 0, "load seeded catalog in offscreen editor", () => problems.Text);

        void SelectPage(Control control)
        {
            Control? page = control;
            while (page is not TabPage && page != null) page = page.Parent;
            tabs.SelectedTab = (TabPage?)page ?? throw new Exception("Missing editor tab for " + control.Name);
            Application.DoEvents();
        }

        var before = repository.Load();
        foreach (var grid in new[] { tiers, spawns, rewards }) SelectPage(grid);
        Check(tiers.Rows.Count == before.Tiers.Count && spawns.Rows.Count == before.Spawns.Count && rewards.Rows.Count == before.Rewards.Count,
            "all waves, spawn slots and reward tiers are reachable from the real form");
        var preview = Find<NumericUpDown>("GatePreviewKills");
        preview.Value = 100;
        var rewardRow = rewards.Rows.Cast<DataGridViewRow>().Single(r => r.DataBoundItem is GateReward { Kills: 101 });
        Check(Equals(rewardRow.Cells["Bonus"].FormattedValue, "Locked"), "preview conceals a stat before its unlock kill");
        preview.Value = 1000;
        var sample = (GateReward)rewardRow.DataBoundItem!;
        Check(Equals(rewardRow.Cells["Bonus"].FormattedValue, $"+{sample.BonusAt(1000):N0}"), "preview displays the cumulative whole bonus at 1,000");
        Check(!form.Text.EndsWith('*'), "browsing pages and previewing rewards leaves authored data clean");

        SelectPage(tiers);
        var timer = tiers.Columns.Cast<DataGridViewColumn>().Single(c => c.DataPropertyName == nameof(GateTier.IntervalSeconds));
        tiers.CurrentCell = tiers.Rows[0].Cells[timer.Index];
        tiers.BeginEdit(true);
        ((TextBox)tiers.EditingControl!).Text = "16";
        save.PerformClick(); // Deliberately leave the timer cell in edit mode.
        Until(() => save.Enabled, "complete timer cell save", () => problems.Text);
        Check(repository.Load().Tiers[0].IntervalSeconds == 16 && problems.Text.Contains(TierTable), "normal Save commits the active timer cell and names its affected table");

        Pick(Find<Button>("GateChooseMonster"), "Gate monster 210");
        SelectPage(spawns);
        spawns.CurrentCell = spawns.Rows[0].Cells["X"];
        var selectedSpawn = (GateSpawn)spawns.CurrentRow!.DataBoundItem!;
        int groupSize = before.Spawns.Count(p => p.Group == selectedSpawn.Group);
        Find<Button>("GateCopyGroup").PerformClick();
        Check(spawns.Rows.Count == before.Spawns.Count + groupSize, "copying a spawn group duplicates every slot");
        Find<Button>("GateRemoveSpawn").PerformClick();
        var groups = spawns.Rows.Cast<DataGridViewRow>().Select(r => (GateSpawn)r.DataBoundItem!).GroupBy(p => p.Group);
        Check(groups.All(g => g.Select(p => p.Slot).Order().SequenceEqual(Enumerable.Range(1, g.Count()))),
            "removing a copied slot keeps the group's slot sequence contiguous");

        SelectPage(rewards);
        rewardRow.Cells["Rate"].Value = 1.50m;

        var minimum = Find<NumericUpDown>("GateMinimumLevel");
        var maximum = Find<NumericUpDown>("GateMaximumLevel");
        SelectPage(maximum);
        maximum.Value = minimum.Value - 1;
        save.PerformClick();
        Check(problems.Visible && problems.Text.Contains("level", StringComparison.OrdinalIgnoreCase) && repository.Load().Settings.MaximumLevel == before.Settings.MaximumLevel,
            "invalid settings give inline feedback and leave the database untouched");
        maximum.Value = minimum.Value + 1;
        Pick(Find<Button>("GateChooseTitle"), "Defender of Iris");
        save.PerformClick();
        Until(() => save.Enabled, "complete corrected access rules save", () => problems.Text);
        Check(repository.Load().Settings.MaximumLevel == minimum.Value + 1 && problems.Text.Contains(SettingsTable), "correcting the draft saves through the same form");
        var written = repository.Load();
        Check(written.Tiers[0].NpcId == 210 && written.Settings.TitleItem == 9350 &&
            written.Rewards.Single(r => r.Kills == 101).Rate == 1.50m && written.Spawns.Count == before.Spawns.Count + groupSize - 1,
            "searched monster/title choices, spawn edits and reward rate persist from the form");
        reload.PerformClick();
        Until(() => save.Enabled, "reload after saving", () => problems.Text);
        Check(maximum.Value == minimum.Value + 1 && !form.Text.EndsWith('*'), "Reload restores saved settings with a clean draft");
        form.Close();
    }

    static void Pick(Button choose, string query)
    {
        using var timer = new System.Windows.Forms.Timer { Interval = 20 };
        timer.Tick += (_, _) => {
            if (Application.OpenForms["GateChoicePicker"] is not Form dialog) return;
            timer.Stop();
            var search = (TextBox)dialog.Controls.Find("GateChoiceSearch", true).Single();
            search.Text = query;
            var accept = (Button)dialog.Controls.Find("GateAcceptChoice", true).Single();
            if (accept.Enabled) accept.PerformClick();
            else dialog.DialogResult = DialogResult.Cancel;
        };
        timer.Start();
        choose.PerformClick();
    }

    static void Until(Func<bool> done, string operation, Func<string> detail)
    {
        var elapsed = Stopwatch.StartNew();
        while (!done())
        {
            Application.DoEvents();
            if (elapsed.Elapsed > TimeSpan.FromSeconds(15)) throw new TimeoutException(operation + ": " + detail());
            Thread.Sleep(10);
        }
    }
}
