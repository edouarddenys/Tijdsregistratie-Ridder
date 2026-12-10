using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Tijdsregistratie.App.Services;
using Tijdsregistratie.Core;

namespace Tijdsregistratie.App.Views;

/// <summary>Het kleine venster dat altijd op de voorgrond staat.</summary>
public partial class TimerWindow : Window
{
    private static App App => App.Current;

    public TimerWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => RestorePosition();
    }

    public void Refresh()
    {
        var timer = App.Timer;
        var total = timer.TotalToday;
        TimeText.Text = $"{(int)total.TotalHours:00}:{total.Minutes:00}:{total.Seconds:00}";
        StatusDot.Fill = new SolidColorBrush(TrayIcon.MediaColorFor(timer.Status));

        if (timer.CurrentBon is { } bon)
        {
            BonText.Text = bon.ToString();
            BonText.Foreground = Brushes.Black;
            StartPauseButton.Content = "⏸";
            StartPauseButton.ToolTip = "Pauzeren";
        }
        else
        {
            BonText.Text = timer.Status == TimerState.Idle
                ? "Niet gestart – klik ▶ om te beginnen"
                : "Gepauzeerd" + (string.IsNullOrEmpty(timer.PauseReason) ? "" : $" ({timer.PauseReason})");
            BonText.Foreground = (Brush)FindResource("Muted");
            StartPauseButton.Content = "▶";
            StartPauseButton.ToolTip = "Start";
        }
        MenuButton.Content = App.Updates.ReadyVersion != null ? "☰•" : "☰";
    }

    private void OnStartPause(object sender, RoutedEventArgs e) => App.ToggleStartPause();

    private void OnSwitch(object sender, RoutedEventArgs e) => App.ChooseBonAndStart(this);

    private void OnMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = MenuButton };
        Add(menu, "Dagoverzicht / dag afsluiten…", () => App.ShowOverview(DateOnly.FromDateTime(DateTime.Now)));
        Add(menu, "Vorige dag nakijken…", () => App.ShowOverview(DateOnly.FromDateTime(DateTime.Now).AddDays(-1)));
        menu.Items.Add(new Separator());
        Add(menu, "Map met timesheets openen", App.OpenExportFolder);
        Add(menu, "Persoonlijke instellingen…", App.OpenUserSettings);
        Add(menu, "Bonnen vernieuwen", async () =>
        {
            var (bons, error) = await App.GetBonsAsync(forceRefresh: true);
            MessageBox.Show($"{bons.Count} bonnen beschikbaar." + (error.Length > 0 ? "\n\n" + error : ""), "Bonnen");
        });
        menu.Items.Add(new Separator());
        if (App.Updates.ReadyVersion is { } v)
            Add(menu, $"Update naar versie {v} installeren", () =>
            {
                if (App.Timer.IsRunning) App.Timer.Pause("update");
                App.Updates.ApplyAndRestart();
            }, bold: true);
        Add(menu, "Controleren op updates", async () =>
            MessageBox.Show(await App.Updates.CheckAndDownloadAsync(), "Updates"));
        Add(menu, "Herstarten", App.Restart);
        Add(menu, "Afsluiten", App.RequestExit);
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = $"Versie {Paths.Version}", IsEnabled = false });
        menu.IsOpen = true;
    }

    private static void Add(ContextMenu menu, string header, Action action, bool bold = false)
    {
        var item = new MenuItem { Header = header };
        if (bold) item.FontWeight = FontWeights.Bold;
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null) return;
        DragMove();
        App.Timer.State.WindowLeft = Left;
        App.Timer.State.WindowTop = Top;
        App.Timer.SaveState();
    }

    private void RestorePosition()
    {
        var state = App.Timer.State;
        var area = SystemParameters.WorkArea;
        if (state.WindowLeft is { } l && state.WindowTop is { } t
            && l >= SystemParameters.VirtualScreenLeft
            && t >= SystemParameters.VirtualScreenTop
            && l + 50 <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
            && t + 30 <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight)
        {
            Left = l;
            Top = t;
        }
        else
        {
            Left = area.Right - ActualWidth - 16;
            Top = area.Top + 16;
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Alt+F4 verbergt enkel; afsluiten gebeurt via het menu.
        if (!_shuttingDown)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    private bool _shuttingDown;

    public TimerWindow AllowClose()
    {
        _shuttingDown = true;
        return this;
    }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        while (child != null)
        {
            if (child is T t) return t;
            child = child is Visual ? VisualTreeHelper.GetParent(child) : LogicalTreeHelper.GetParent(child);
        }
        return null;
    }
}
