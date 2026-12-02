using LastChaos_ToolBoxNG.DimensionGate;

namespace LastChaos_ToolBoxNG;

internal sealed class DimensionGateEntrancePage : UserControl
{
    private readonly GateEntranceRepository repository;
    private readonly string? checkout;
    private readonly TextBox left = Field("EntranceLeft"), right = Field("EntranceRight"),
        top = Field("EntranceTop"), bottom = Field("EntranceBottom"), layer = Field("EntranceLayer");
    private readonly Label summary = Caption(""), bounds = Caption(""), status = Caption("");
    private readonly Button save = new() { Text = "Save entrance", AutoSize = true, Name = "SaveEntrance" };
    private readonly Button reload = new() { Text = "Reload entrance", AutoSize = true };
    private readonly TableLayoutPanel fields = new() { AutoSize = true, ColumnCount = 3, Dock = DockStyle.Top };
    private GateEntranceRow? original;
    private bool busy, attempted;

    public DimensionGateEntrancePage(Main host) : this(CraftingMasteryEditor.ConnectionString(host), GateTerrain.CheckoutFor(host)) { }

    internal DimensionGateEntrancePage(string connectionString, string? checkout)
    {
        this.checkout = checkout;
        repository = new(connectionString, checkout);
        Dock = DockStyle.Fill;
        AutoScroll = true;
        Padding = new Padding(12);
        var layout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };
        var title = Caption("Player arrival");
        title.Font = new Font(Font, FontStyle.Bold);
        layout.Controls.Add(title);
        layout.Controls.Add(Caption("Players enter at the centre of this rectangle. For a single point, enter the same value in both bounds of each axis."));
        layout.Controls.Add(bounds);
        fields.Controls.Add(Caption("World axis"), 0, 0);
        fields.Controls.Add(Caption("Minimum"), 1, 0);
        fields.Controls.Add(Caption("Maximum"), 2, 0);
        fields.Controls.Add(Caption("X"), 0, 1);
        fields.Controls.Add(left, 1, 1);
        fields.Controls.Add(right, 2, 1);
        fields.Controls.Add(Caption("Z"), 0, 2);
        fields.Controls.Add(top, 1, 2);
        fields.Controls.Add(bottom, 2, 2);
        fields.Controls.Add(Caption("Map layer"), 0, 3);
        fields.Controls.Add(layer, 1, 3);
        layout.Controls.Add(fields);
        layout.Controls.Add(summary);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        actions.Controls.AddRange([save, reload]);
        layout.Controls.Add(actions);
        layout.Controls.Add(status);
        Controls.Add(layout);
        foreach (var box in new[] { left, right, top, bottom, layer }) box.TextChanged += (_, _) => RefreshPreview();
        save.Click += async (_, _) => await SaveAsync();
        reload.Click += async (_, _) => { if (CanDiscardChanges()) await LoadAsync(); };
        VisibleChanged += async (_, _) => { if (Visible && !attempted && IsHandleCreated) await LoadAsync(); };
        Load += async (_, _) => { if (Visible && !attempted) await LoadAsync(); };
        RefreshPreview();
    }

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(720, 0),
        Margin = new Padding(3, 5, 6, 6), UseMnemonic = false };
    private static TextBox Field(string name) => new() { Name = name, Width = 110 };

    private static decimal Number(TextBox field)
    {
        const NumberStyles style = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite |
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        if (decimal.TryParse(field.Text, style, CultureInfo.CurrentCulture, out var value) ||
            decimal.TryParse(field.Text, style, CultureInfo.InvariantCulture, out value)) return value;
        throw new FormatException("Enter a number in each coordinate field.");
    }

    private GateEntryPosition Edited()
    {
        if (!int.TryParse(layer.Text, out int number)) throw new FormatException("Enter a whole number for the map layer.");
        return new GateEntryPosition(number, Number(left), Number(top), Number(right), Number(bottom));
    }

    private bool Pending()
    {
        if (original is null) return false;
        try { return Edited() != original.Position; }
        catch (FormatException) { return true; }
    }

    public bool CanDiscardChanges() => !busy && (!Pending() || MessageBox.Show(this, "Discard unsaved Gate entrance changes?",
        "Dimension Gate", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes);

    private void RefreshPreview()
    {
        save.Enabled = !busy && Pending();
        reload.Enabled = !busy;
        fields.Enabled = original != null && !busy;
        if (original is null) return;
        try
        {
            var entry = Edited();
            original.WithPosition(entry);
            summary.Text = $"Arrival point   X {entry.X:0.##}    Z {entry.Z:0.##}    Layer {entry.Layer}";
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or OverflowException)
        {
            summary.Text = ex.Message;
            save.Enabled = false;
        }
    }

    private async Task LoadAsync()
    {
        if (busy) return;
        busy = attempted = true;
        RefreshPreview();
        try
        {
            var row = await Task.Run(repository.Load);
            var point = row.Position;
            var terrain = GateTerrain.Open(checkout, row.Width, row.Height, row.Layers, row.Maps);
            original = row;
            left.Text = point.Left.ToString(); right.Text = point.Right.ToString();
            top.Text = point.Top.ToString(); bottom.Text = point.Bottom.ToString();
            layer.Text = point.Layer.ToString();
            bounds.Text = $"Zone 11   ·   {row.Width} × {row.Height} world units   ·   Coordinates in half units";
            status.Text = terrain.Status;
        }
        catch (Exception ex) { status.Text = "Could not load the Gate entrance. " + ex.Message; }
        finally { busy = false; RefreshPreview(); }
    }

    private async Task SaveAsync()
    {
        if (busy || original is null) return;
        busy = true;
        RefreshPreview();
        try
        {
            var entry = Edited();
            var snapshot = original;
            original = await Task.Run(() => repository.Save(snapshot, entry));
            status.Text = "Entrance saved to t_zonedata. Restart GameServer to use the new arrival point.";
        }
        catch (Exception ex) { status.Text = "Entrance was not saved. " + ex.Message; }
        finally { busy = false; RefreshPreview(); }
    }
}
