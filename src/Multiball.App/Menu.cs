namespace Multiball.App;

sealed record MenuItem(Func<string> Label, Action? Run, bool Enabled = true)
{
    public MenuItem(string label, Action? run, bool enabled = true) : this(() => label, run, enabled) { }
    /// <summary>Optional second line under the label, smaller (a button's keys).</summary>
    public Func<string>? Detail { get; init; }
}

/// <summary>A list of choices on the playfield: flippers move, Start chooses, Exit goes back one menu.</summary>
sealed class Menu
{
    public string Title { get; }
    public List<MenuItem> Items { get; }
    public int Selected { get; set; }
    /// <summary>Optional lines shown above the items (status, a question).</summary>
    public List<string> Lines { get; } = new();
    /// <summary>Optional lines worked out each time the menu is drawn (they change while it is open); replaces Lines.</summary>
    public Func<IReadOnlyList<string>>? LiveLines { get; set; }
    public IReadOnlyList<string> CurrentLines => LiveLines?.Invoke() ?? Lines;
    /// <summary>Optional QR code drawn under the lines (true = dark module, quiet zone included).</summary>
    public bool[,]? Qr { get; set; }

    public Menu(string title, IEnumerable<MenuItem> items, int selected = 0)
    {
        Title = title;
        Items = items.ToList();
        Selected = Math.Clamp(selected, 0, Math.Max(0, Items.Count - 1));
        if (Items.Count > 0 && !Items[Selected].Enabled) Move(1);
    }

    public void Move(int d)
    {
        if (Items.Count == 0) return;
        for (int k = 0; k < Items.Count; k++)
        {
            Selected = (Selected + d + Items.Count) % Items.Count;
            if (Items[Selected].Enabled) return;
        }
    }

    public static Menu Confirm(string question, string yes, Action onYes) =>
        new(question, new[] { new MenuItem("No, go back", null), new MenuItem(yes, onYes) });
}
