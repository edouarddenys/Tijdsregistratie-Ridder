using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tijdsregistratie.Core;

namespace Tijdsregistratie.App.Views;

/// <summary>
/// Zoeken en kiezen van een productiebon op klantnaam, omschrijving, bon- of ordernummer.
/// Recent gebruikte bonnen staan bovenaan (★). Klik op een kolomkop om te sorteren.
/// </summary>
public partial class BonPickerWindow : Window
{
    public sealed record Item(string Prefix, BonInfo Bon, bool IsNew = false)
    {
        public string Number => Bon.Number;
        public string OrderNumber => Bon.OrderNumber;
        public string Customer => Bon.Customer;
        public string Description => IsNew ? "nieuw bonnummer gebruiken" : Bon.Description;
    }

    private const int MaxShown = 500;
    private IReadOnlyList<BonInfo> _all = Array.Empty<BonInfo>();
    private IReadOnlyList<BonInfo> _recent = Array.Empty<BonInfo>();
    private string? _sortColumn;
    private bool _sortDescending;

    public BonInfo? Result { get; private set; }

    public BonPickerWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            SearchBox.Focus();
            _recent = App.Current.Timer.RecentBons.ToList();
            Filter();
            await LoadAsync(false);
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

    private async Task LoadAsync(bool force)
    {
        StatusText.Text = "Bonnen ophalen…";
        var (bons, error) = await App.Current.GetBonsAsync(force);
        _all = bons;
        var source = App.Current.Settings.BonSource == BonSourceType.RidderDatabase ? "uit Ridder" : "uit de bonnenlijst";
        StatusText.Text = (bons.Count > 0 ? $"{bons.Count} bonnen {source} · ★ = recent gebruikt" : "")
                          + (error.Length > 0 ? (bons.Count > 0 ? "\n" : "") + error : "");
        if (StatusText.Text.Length == 0) StatusText.Text = "Geen bonnen gevonden – tik het bonnummer in.";
        Filter();
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await LoadAsync(true);

    private BonSearch.Field SelectedField => FieldBox.SelectedIndex switch
    {
        1 => BonSearch.Field.Klant,
        2 => BonSearch.Field.Omschrijving,
        3 => BonSearch.Field.Nummer,
        _ => BonSearch.Field.Alles,
    };

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => Filter();

    private void OnFieldChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) Filter();
        SearchBox.Focus();
    }

    private void Filter()
    {
        var q = SearchBox.Text.Trim();
        var field = SelectedField;

        // Recente bonnen aanvullen met de actuele gegevens uit de lijst (klant, omschrijving, order).
        var byNumber = _all.GroupBy(b => b.Number, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var recent = _recent.Select(r => byNumber.TryGetValue(r.Number, out var full) ? full : r).ToList();
        var recentNumbers = recent.Select(r => r.Number).ToHashSet(StringComparer.OrdinalIgnoreCase);

        IEnumerable<BonInfo> rest = BonSearch.Filter(_all.Where(b => !recentNumbers.Contains(b.Number)), q, field);
        if (_sortColumn != null) rest = Sort(rest);

        var items = BonSearch.Filter(recent, q, field).Select(b => new Item("★", b))
            .Concat(rest.Take(MaxShown).Select(b => new Item("", b)))
            .ToList();

        if (q.Length > 0 && field is BonSearch.Field.Alles or BonSearch.Field.Nummer
            && !items.Any(i => i.Bon.SameNumber(q)) && !q.Contains(' '))
            items.Add(new Item("+", new BonInfo(q, ""), IsNew: true));

        List.ItemsSource = items;
        if (items.Count > 0) List.SelectedIndex = 0;
    }

    private IEnumerable<BonInfo> Sort(IEnumerable<BonInfo> bons)
    {
        Func<BonInfo, string> key = _sortColumn switch
        {
            "Order" => b => b.OrderNumber,
            "Klant" => b => b.Customer,
            "Omschrijving" => b => b.Description,
            _ => b => b.Number,
        };
        return _sortDescending
            ? bons.OrderByDescending(key, StringComparer.CurrentCultureIgnoreCase)
            : bons.OrderBy(key, StringComparer.CurrentCultureIgnoreCase);
    }

    private void OnHeaderClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Column.Header: string name } || name.Length == 0) return;
        _sortDescending = _sortColumn == name && !_sortDescending;
        _sortColumn = name;
        Filter();
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (List.Items.Count == 0) return;
        if (e.Key == Key.Down)
        {
            List.SelectedIndex = Math.Min(List.SelectedIndex + 1, List.Items.Count - 1);
            List.ScrollIntoView(List.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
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
            item = new Item("+", new BonInfo(q, ""), IsNew: true);
        }
        Result = item.IsNew ? new BonInfo(item.Number.Trim(), "") : item.Bon;
        DialogResult = true;
    }
}
