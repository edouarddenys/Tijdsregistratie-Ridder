using System.Globalization;
using System.Windows;
using Tijdsregistratie.Core;

namespace Tijdsregistratie.App.Views;

public partial class HoursDialog : Window
{
    public double Hours { get; private set; }
    public string Note => NoteBox.Text.Trim();

    public HoursDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => { HoursBox.Focus(); HoursBox.SelectAll(); };
    }

    public static (double Hours, string Note)? Ask(Window owner, BonInfo bon, double suggested)
    {
        var d = new HoursDialog { Owner = owner };
        d.BonText.Text = $"Bon {bon}";
        if (suggested > 0) d.HoursBox.Text = FormatHours(suggested);
        return d.ShowDialog() == true ? (d.Hours, d.Note) : null;
    }

    /// <summary>"1,5" / "1.5" / "1:30" → 1,5 uur.</summary>
    public static bool TryParseHours(string text, out double hours)
    {
        hours = 0;
        text = text.Trim().ToLowerInvariant().TrimEnd('u', 'h').Trim();
        if (text.Contains(':'))
        {
            var p = text.Split(':');
            if (p.Length == 2 && int.TryParse(p[0], out var h) && int.TryParse(p[1], out var m) && m is >= 0 and < 60)
            {
                hours = h + m / 60.0;
                return hours > 0;
            }
            return false;
        }
        return double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out hours) && hours > 0;
    }

    public static string FormatHours(double hours)
    {
        var ts = TimeSpan.FromHours(hours);
        return $"{(int)ts.TotalHours}:{ts.Minutes:00}";
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (!TryParseHours(HoursBox.Text, out var h) || h > 24)
        {
            ErrorText.Text = "Geef een geldig aantal uren in.";
            return;
        }
        Hours = Math.Round(h, 2);
        DialogResult = true;
    }
}
