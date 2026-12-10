using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Tijdsregistratie.Core;

namespace Tijdsregistratie.App.Views;

/// <summary>Melding rechtsonder: "Teller starten?" met snelkeuze voor de laatste bon.</summary>
public partial class PromptWindow : Window
{
    private BonInfo? _lastBon;

    /// <summary>Gebruiker koos "Later".</summary>
    public event Action? Snoozed;

    /// <summary>Gebruiker koos "Vandaag niet meer" (enkel bij vragen vanuit SolidWorks).</summary>
    public event Action? MutedToday;

    public PromptWindow()
    {
        InitializeComponent();
    }

    public void Setup(string message, BonInfo? lastBon, bool showMuteToday = false)
    {
        MuteButton.Visibility = showMuteToday ? Visibility.Visible : Visibility.Collapsed;
        MessageText.Text = message;
        _lastBon = lastBon;
        if (lastBon != null)
        {
            ContinueText.Text = $"▶  Verder op {lastBon}";
            ContinueButton.Visibility = Visibility.Visible;
        }
        else
        {
            ContinueText.Text = "▶  Bon kiezen en starten…";
        }
    }

    public void ShowNearCorner()
    {
        if (!IsVisible) Show();
        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 12;
        Top = area.Bottom - ActualHeight - 12;
        Topmost = false;
        Topmost = true;
        Flash();
    }

    private void OnContinue(object sender, RoutedEventArgs e)
    {
        if (_lastBon != null) App.Current.StartOn(_lastBon);
        else OnOther(sender, e);
    }

    private void OnOther(object sender, RoutedEventArgs e)
    {
        Hide();
        var bon = BonPickerWindow.Pick(null, "Op welke productiebon wil je registreren?");
        if (bon != null) App.Current.StartOn(bon);
        else Show();
    }

    private void OnMuteToday(object sender, RoutedEventArgs e)
    {
        MutedToday?.Invoke();
        Snoozed?.Invoke();
        Close();
    }

    private void OnLater(object sender, RoutedEventArgs e)
    {
        Snoozed?.Invoke();
        Close();
    }

    /// <summary>Taakbalkknop laten knipperen zodat de melding opvalt zonder focus te stelen.</summary>
    private void Flash()
    {
        var info = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = new WindowInteropHelper(this).Handle,
            dwFlags = 3 | 12, // FLASHW_ALL | FLASHW_TIMERNOFG
            uCount = 5,
        };
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [DllImport("user32.dll")]
    private static extern bool FlashWindowEx(ref FLASHWINFO pwfi);
}
