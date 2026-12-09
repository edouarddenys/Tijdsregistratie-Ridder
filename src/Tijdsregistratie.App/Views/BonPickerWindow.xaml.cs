using System.Windows;
using System.Windows.Input;
using Tijdsregistratie.Core;

namespace Tijdsregistratie.App.Views;

/// <summary>Zoeken en kiezen van een productiebon. Recent gebruikte bonnen staan bovenaan.</summary>
public partial class BonPickerWindow : Window
{
    public sealed record Item(string Prefix, string Number, string Description, bool IsNew = false);

    private IReadOnlyList<BonInfo> _all = Array.Empty<BonInfo>();
    private IReadOnlyList<BonInfo> _recent = Array.Empty<BonInfo>();

    public BonInfo? Result { get; private set; }

    public BonPickerWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            SearchBox.Focus();
            _recent = App.Current.Timer.RecentBons.ToList();
            Filter();
            var (bons, error) = await App.Current.GetBonsAsync();
            _all = bons;
            StatusText.Text = error.Length > 0 ? error : $"{bons.Count} bonnen · ★ = recent gebruikt";
            Filter();
        };
    }

    /// <summary>Toont de kiezer en geeft de gekozen bon terug (of null).</summary>
    public static BonInfo? Pick(Window? owner, string question)
    {
        var w = new BonPickerWindow();
        w.Question.Text = question;
        if (owner is { IsVisible: true }) w.Owner = owner;
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return w.ShowDialog() == true ? w.Result : null;
    }

    private void OnSearchChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => Filter();

    private void Filter()
    {
        var q = SearchBox.Text.Trim();
        bool Match(BonInfo b) => q.Length == 0
            || b.Number.Contains(q, StringComparison.OrdinalIgnoreCase)
            || b.Description.Contains(q, StringComparison.OrdinalIgnoreCase);

        var recentNumbers = _recent.Select(r => r.Number).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Omschrijving uit de actuele lijst halen als die bestaat.
        var items = _recent.Where(Match)
            .Select(r => new Item("★", r.Number,
                _all.FirstOrDefault(a => string.Equals(a.Number, r.Number, StringComparison.OrdinalIgnoreCase))?.Description ?? r.Description))
            .Concat(_all.Where(b => !recentNumbers.Contains(b.Number) && Match(b)).Take(500)
                .Select(b => new Item("", b.Number, b.Description)))
            .ToList();

        var exact = items.Any(i => string.Equals(i.Number, q, StringComparison.OrdinalIgnoreCase));
        if (q.Length > 0 && !exact)
            items.Insert(items.Count == 0 ? 0 : items.Count, new Item("+", q, "nieuw bonnummer gebruiken", IsNew: true));

        List.ItemsSource = items;
        if (items.Count > 0) List.SelectedIndex = 0;
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && List.Items.Count > 0)
        {
            List.SelectedIndex = Math.Min(List.SelectedIndex + 1, List.Items.Count - 1);
            List.ScrollIntoView(List.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && List.Items.Count > 0)
        {
            List.SelectedIndex = Math.Max(List.SelectedIndex - 1, 0);
            List.ScrollIntoView(List.SelectedItem);
            e.Handled = true;
        }
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { OnOk(sender, e); e.Handled = true; }
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not Item item)
        {
            var q = SearchBox.Text.Trim();
            if (q.Length == 0) return;
            item = new Item("+", q, "", IsNew: true);
        }
        Result = new BonInfo(item.Number.Trim(), item.IsNew ? "" : item.Description);
        DialogResult = true;
    }
}
