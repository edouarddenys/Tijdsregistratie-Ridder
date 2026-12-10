using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Tijdsregistratie.App.Services;
using Tijdsregistratie.Core;

namespace Tijdsregistratie.App.Views;

/// <summary>Controle van de dag: tijden aanpassen, splitsen op SolidWorks-bestanden, aanvullen en opslaan.</summary>
public partial class DayOverviewWindow : Window
{
    private static App App => App.Current;
    private DayLog _day = new();
    private bool _loading;
    private readonly DispatcherTimer _refreshTimer;

    public DayOverviewWindow()
    {
        InitializeComponent();
        App.Timer.Changed += OnTimerChanged;
        Closed += (_, _) =>
        {
            App.Timer.Changed -= OnTimerChanged;
            _refreshTimer?.Stop();
        };
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _refreshTimer.Tick += (_, _) => UpdateTotals();
        _refreshTimer.Start();
    }

    private bool IsToday => _day.Date == DateOnly.FromDateTime(DateTime.Now);

    public void Load(DateOnly date, bool endOfDay = false)
    {
        _day = App.LoadDay(date);
        _loading = true;
        DatePick.SelectedDate = date.ToDateTime(TimeOnly.MinValue);
        _loading = false;
        DayTitle.Text = date.ToString("dddd d MMMM yyyy", CultureInfo.GetCultureInfo("nl-BE"));

        if (endOfDay)
        {
            Banner.Text = "Einde van de werkdag. Kijk je uren na, splits waar nodig en klik op ‘Controleren en opslaan in Excel’.";
            Banner.Visibility = Visibility.Visible;
        }
        else Banner.Visibility = Visibility.Collapsed;

        Refresh();
    }

    private void OnTimerChanged()
    {
        // Nieuwe markering of start/pauze terwijl het overzicht van vandaag openstaat.
        if (ReferenceEquals(_day, App.Timer.Today) && !IsEditing()) Refresh();
        else if (IsToday && !ReferenceEquals(_day, App.Timer.Today)) Load(_day.Date);
    }

    private bool IsEditing() =>
        SegmentsGrid.IsKeyboardFocusWithin && System.Windows.Input.Keyboard.FocusedElement is TextBox;

    private void Refresh()
    {
        var selected = (SegmentsGrid.SelectedItem as SegmentRow)?.Segment.Id;
        _day.Sort();
        var rows = _day.Segments.Select(s => new SegmentRow(s, _day, OnRowChanged)).ToList();
        SegmentsGrid.ItemsSource = rows;
        if (selected != null) SegmentsGrid.SelectedItem = rows.FirstOrDefault(r => r.Segment.Id == selected);

        MarksList.ItemsSource = _day.Marks.OrderBy(m => m.Time).Select(m => new MarkRow(m, _day)).ToList();
        ManualGrid.ItemsSource = _day.ManualEntries.Select(m => new ManualRow(m)).ToList();
        UpdateTotals();
    }

    private void UpdateTotals()
    {
        var now = DateTime.Now;
        var total = _day.Total(now);
        var min = App.Settings.MinimumHoursPerDay;
        TotalText.Text = $"Totaal: {Fmt(total)}  (doel {HoursDialog.FormatHours(min)})";
        TotalText.Foreground = total.TotalHours + 0.001 < min ? (Brush)FindResource("Warning") : Brushes.DarkGreen;
        ExportedText.Text = _day.ExportedAt is { } at
            ? $"Opgeslagen in Excel op {at:dd/MM HH:mm} – opnieuw opslaan vervangt die regels"
            : "Nog niet opgeslagen";

        var perBon = _day.Segments.Select(s => (s.BonNumber, H: s.Duration(now).TotalHours))
            .Concat(_day.ManualEntries.Select(m => (m.BonNumber, H: m.Hours)))
            .GroupBy(x => x.BonNumber)
            .Select(g => $"{g.Key}: {HoursDialog.FormatHours(g.Sum(x => x.H))}");
        PerBonText.Text = "Per bon – " + string.Join("  ·  ", perBon);
    }

    private static string Fmt(TimeSpan t) => $"{(int)t.TotalHours}:{t.Minutes:00} u";

    private void OnRowChanged()
    {
        _day.ExportedAt = null;
        App.SaveDay(_day);
        Dispatcher.BeginInvoke(Refresh, DispatcherPriority.Background);
    }

    /// <summary>Wijziging bewaren; een gewijzigde dag moet opnieuw opgeslagen worden in Excel.</summary>
    private void Save(bool exported = false)
    {
        if (!exported) _day.ExportedAt = null;
        App.SaveDay(_day);
        Refresh();
    }

    // ---------- Navigatie ----------

    private void OnDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading || DatePick.SelectedDate is not { } d) return;
        Load(DateOnly.FromDateTime(d));
    }

    private void OnPrevDay(object sender, RoutedEventArgs e) => Load(_day.Date.AddDays(-1));
    private void OnNextDay(object sender, RoutedEventArgs e) => Load(_day.Date.AddDays(1));

    // ---------- Registraties ----------

    private IReadOnlyList<SegmentRow> SelectedRows() => SegmentsGrid.SelectedItems.OfType<SegmentRow>().ToList();

    private void OnChangeBon(object sender, RoutedEventArgs e)
    {
        var rows = SelectedRows();
        if (rows.Count == 0) { Info("Selecteer eerst één of meer registraties."); return; }
        var bon = BonPickerWindow.Pick(this, $"Naar welke bon moeten {rows.Count} registratie(s)?");
        if (bon == null) return;
        foreach (var r in rows)
        {
            r.Segment.Bon = bon;
        }
        SplitService.MergeAdjacent(_day);
        Save();
    }

    private void OnSplitAtTime(object sender, RoutedEventArgs e)
    {
        if (SegmentsGrid.SelectedItem is not SegmentRow row) { Info("Selecteer eerst een registratie."); return; }
        var s = row.Segment;
        var text = Microsoft.VisualBasic.Interaction.InputBox(
            $"Registratie {s.Start:HH:mm}–{(s.End?.ToString("HH:mm") ?? "nu")} op bon {s.BonNumber}.\n\n" +
            "Op welk tijdstip splitsen? (uu:mm)\nHet deel ná dit tijdstip kan je dan aan een andere bon geven.",
            "Splitsen", "");
        if (string.IsNullOrWhiteSpace(text)) return;
        if (!TimeOnly.TryParse(text.Trim().Replace('.', ':').Replace('u', ':').TrimEnd(':'), CultureInfo.GetCultureInfo("nl-BE"), out var t))
        {
            Info("Ongeldig tijdstip.");
            return;
        }
        var at = _day.Date.ToDateTime(t);
        if (at <= s.Start || (s.End is { } end && at >= end))
        {
            Info("Dat tijdstip valt niet binnen de geselecteerde registratie.");
            return;
        }
        var bon = BonPickerWindow.Pick(this, $"Bij welke bon hoort de tijd vanaf {at:HH:mm}?");
        if (bon == null) return;
        SplitService.AssignRange(_day, at, s.End, bon);
        Save();
    }

    private void OnDeleteSegment(object sender, RoutedEventArgs e)
    {
        var rows = SelectedRows();
        if (rows.Count == 0) return;
        if (rows.Any(r => r.Segment.IsOpen)) { Info("De teller loopt nog op deze registratie. Pauzeer eerst."); return; }
        if (MessageBox.Show(this, $"{rows.Count} registratie(s) verwijderen?", "Verwijderen",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        foreach (var r in rows) _day.Segments.Remove(r.Segment);
        Save();
    }

    // ---------- Markeringen ----------

    private void OnSplitFromMark(object sender, RoutedEventArgs e)
    {
        if (MarksList.SelectedItem is not MarkRow row) { Info("Selecteer eerst een SolidWorks-bestand in de lijst rechts."); return; }
        var mark = row.Mark;
        var seg = _day.Segments.FirstOrDefault(s => s.Start <= mark.Time && (s.End is null || s.End > mark.Time));
        if (seg == null) { Info("Dit bestand werd geopend toen de teller niet liep: er is geen tijd om toe te wijzen."); return; }

        var bon = BonPickerWindow.Pick(this, $"{(mark.Kind.Length > 0 ? mark.Kind : "Bestand")} {mark} ({mark.Time:HH:mm}) – bij welke bon hoort deze tijd?");
        if (bon == null) return;

        DateTime? to = seg.End;
        var next = SplitService.NextMarkInSegment(_day, mark);
        if (next != null)
        {
            var answer = MessageBox.Show(this,
                $"Welke tijd hoort bij bon {bon.Number}?\n\n" +
                $"Ja  =  van {mark.Time:HH:mm} tot het volgende SolidWorks-bestand ({next.Time:HH:mm}, {next})\n" +
                $"Nee =  van {mark.Time:HH:mm} tot het einde van dit blok ({seg.End?.ToString("HH:mm") ?? "nu, de teller loopt verder op deze bon"})",
                "Tijd toewijzen", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return;
            if (answer == MessageBoxResult.Yes) to = next.Time;
        }
        SplitService.AssignRange(_day, mark.Time, to, bon);
        Save();
    }

    // ---------- Aanvullen ----------

    private void OnAddManual(object sender, RoutedEventArgs e) => AddManual(0);

    private bool AddManual(double suggested)
    {
        var bon = BonPickerWindow.Pick(this, "Op welke bon wil je uren aanvullen?");
        if (bon == null) return false;
        var result = HoursDialog.Ask(this, bon, suggested);
        if (result == null) return false;
        _day.ManualEntries.Add(new ManualEntry
        {
            Bon = bon,
            Hours = result.Value.Hours,
            Note = result.Value.Note,
        });
        Save();
        return true;
    }

    private void OnDeleteManual(object sender, RoutedEventArgs e)
    {
        if (ManualGrid.SelectedItem is not ManualRow row) return;
        _day.ManualEntries.Remove(row.Entry);
        Save();
    }

    // ---------- Opslaan ----------

    private void OnSave(object sender, RoutedEventArgs e)
    {
        SegmentsGrid.CommitEdit(DataGridEditingUnit.Row, true);

        if (ReferenceEquals(_day, App.Timer.Today) && App.Timer.IsRunning)
        {
            if (MessageBox.Show(this, "De teller loopt nog. De teller wordt gestopt en de dag wordt opgeslagen.",
                    "Dag afsluiten", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            App.Timer.Pause("dag afgesloten");
            Refresh();
        }

        if (!_day.HasData)
        {
            Info("Er zijn geen uren voor deze dag.");
            return;
        }

        // Minder dan het minimum? Vragen om aan te vullen (eventueel meerdere keren).
        var min = App.Settings.MinimumHoursPerDay;
        while (true)
        {
            var total = _day.Total(DateTime.Now).TotalHours;
            if (total + 0.001 >= min) break;
            var missing = Math.Round(min - total, 2);
            var answer = MessageBox.Show(this,
                $"Je totaal is {HoursDialog.FormatHours(total)} u, dat is minder dan {HoursDialog.FormatHours(min)} u.\n\n" +
                $"Wil je de ontbrekende {HoursDialog.FormatHours(missing)} u aanvullen?\n\n" +
                "Ja = uren aanvullen  ·  Nee = toch zo opslaan  ·  Annuleren = terug",
                "Uren aanvullen?", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
            if (answer == MessageBoxResult.Cancel) return;
            if (answer == MessageBoxResult.No) break;
            if (!AddManual(missing)) return;
        }

        try
        {
            var path = App.Exporter.Export(_day, App.Settings.ResolvedEmployeeName, DateTime.Now);
            _day.ExportedAt = DateTime.Now;
            Save(exported: true);
            Log.Info($"Dag {_day.Date} opgeslagen in {path}");
            var open = MessageBox.Show(this,
                $"De uren van {_day.Date:dd/MM/yyyy} zijn opgeslagen in:\n{path}\n\nHet bestand openen?",
                "Opgeslagen", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (open == MessageBoxResult.Yes)
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            Close();
        }
        catch (TimesheetExportException ex)
        {
            Log.Error("Export", ex);
            MessageBox.Show(this, ex.Message, "Opslaan mislukt", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void Info(string text) => MessageBox.Show(this, text, "Dagoverzicht", MessageBoxButton.OK, MessageBoxImage.Information);

    // ---------- Rij-modellen ----------

    public sealed class SegmentRow
    {
        private readonly DayLog _day;
        private readonly Action _changed;

        public SegmentRow(Segment s, DayLog day, Action changed)
        {
            Segment = s;
            _day = day;
            _changed = changed;
        }

        public Segment Segment { get; }

        public string StartText
        {
            get => Segment.Start.ToString("HH:mm");
            set
            {
                var t = ParseTime(value);
                if (Segment.End is { } end && t >= end) throw new ArgumentException("Start moet vóór het einde liggen.");
                if (Segment.IsOpen && t > DateTime.Now) throw new ArgumentException("Start kan niet in de toekomst liggen.");
                Segment.Start = t;
                _changed();
            }
        }

        public string EndText
        {
            get => Segment.End?.ToString("HH:mm") ?? "loopt…";
            set
            {
                if (Segment.IsOpen) throw new ArgumentException("De teller loopt nog; pauzeer eerst.");
                var t = ParseTime(value);
                if (t <= Segment.Start) throw new ArgumentException("Einde moet na de start liggen.");
                Segment.End = t;
                _changed();
            }
        }

        public string HoursText => HoursDialog.FormatHours(Segment.Duration(DateTime.Now).TotalHours);
        public string Bon => Segment.BonNumber;
        public string Description => Segment.BonDescription;
        public string Customer => Segment.BonCustomer;
        public string Drawings => string.Join(", ", _day.MarksIn(Segment, DateTime.Now).Select(m => m.DrawingNumber).Distinct());

        public string Note
        {
            get => Segment.Note;
            set
            {
                if (Segment.Note == value) return;
                Segment.Note = value ?? "";
                _changed();
            }
        }

        private DateTime ParseTime(string text)
        {
            text = (text ?? "").Trim().Replace('.', ':').Replace('u', ':').TrimEnd(':');
            if (!text.Contains(':') && text.Length is 3 or 4) text = text.Insert(text.Length - 2, ":");
            if (!TimeOnly.TryParse(text, CultureInfo.GetCultureInfo("nl-BE"), out var t))
                throw new FormatException("Gebruik uu:mm, bv. 08:15.");
            return _day.Date.ToDateTime(t);
        }
    }

    public sealed class MarkRow(Mark mark, DayLog day)
    {
        public Mark Mark { get; } = mark;
        public string TimeText => Mark.Time.ToString("HH:mm");
        public string Number => Mark.DrawingNumber;
        public string Description => Mark.Description;
        public string KindText => Mark.Kind;
        public string BonText
        {
            get
            {
                var seg = day.Segments.FirstOrDefault(s => s.Start <= Mark.Time && (s.End is null || s.End > Mark.Time));
                return seg == null ? "(teller stond stil)" : $"→ bon {seg.BonNumber}";
            }
        }
    }

    public sealed class ManualRow(ManualEntry entry)
    {
        public ManualEntry Entry { get; } = entry;
        public string HoursText => HoursDialog.FormatHours(Entry.Hours);
    }
}
