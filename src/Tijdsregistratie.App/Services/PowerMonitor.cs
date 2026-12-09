using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Tijdsregistratie.App.Services;

/// <summary>
/// Meldt wanneer de pc "weggaat" (slaapstand, deksel dicht, vergrendeld, afmelden)
/// en wanneer hij terug is. Events komen op de UI-thread binnen.
/// </summary>
public sealed class PowerMonitor : IDisposable
{
    private const int WM_POWERBROADCAST = 0x0218;
    private const int PBT_POWERSETTINGCHANGE = 0x8013;
    private static Guid GUID_LIDSWITCH_STATE_CHANGE = new("BA3E0F4D-B817-4094-A2D1-D56379E6A0F3");

    private readonly Window _window;
    private readonly bool _pauseOnLock;
    private HwndSource? _source;
    private IntPtr _lidNotification;
    private bool _firstLidMessage = true;

    /// <summary>(reden, tijdstip)</summary>
    public event Action<string, DateTime>? Away;
    /// <summary>(reden)</summary>
    public event Action<string>? Back;

    public PowerMonitor(Window window, bool pauseOnLock)
    {
        _window = window;
        _pauseOnLock = pauseOnLock;

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.SessionEnding += OnSessionEnding;

        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);
        _lidNotification = RegisterPowerSettingNotification(hwnd, ref GUID_LIDSWITCH_STATE_CHANGE, 0);
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        var now = DateTime.Now;
        if (e.Mode == PowerModes.Suspend) Raise(() => Away?.Invoke("slaapstand", now), synchronous: true);
        else if (e.Mode == PowerModes.Resume) Raise(() => Back?.Invoke("slaapstand"));
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        var now = DateTime.Now;
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock when _pauseOnLock:
            case SessionSwitchReason.ConsoleDisconnect when _pauseOnLock:
                Raise(() => Away?.Invoke("vergrendeld", now));
                break;
            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.ConsoleConnect:
                Raise(() => Back?.Invoke("ontgrendeld"));
                break;
        }
    }

    private void OnSessionEnding(object? sender, SessionEndingEventArgs e)
    {
        var now = DateTime.Now;
        Raise(() => Away?.Invoke(e.Reason == SessionEndReasons.Logoff ? "afgemeld" : "pc afgesloten", now), synchronous: true);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_POWERBROADCAST && wParam.ToInt32() == PBT_POWERSETTINGCHANGE && lParam != IntPtr.Zero)
        {
            var setting = Marshal.PtrToStructure<POWERBROADCAST_SETTING>(lParam);
            if (setting.PowerSetting == GUID_LIDSWITCH_STATE_CHANGE)
            {
                // Windows stuurt direct na registratie de huidige toestand: die negeren.
                if (_firstLidMessage) { _firstLidMessage = false; return IntPtr.Zero; }
                if (setting.Data == 0) Away?.Invoke("laptop dichtgeklapt", DateTime.Now);
                else Back?.Invoke("laptop opengeklapt");
            }
        }
        return IntPtr.Zero;
    }

    private void Raise(Action action, bool synchronous = false)
    {
        try
        {
            if (synchronous)
                _window.Dispatcher.Invoke(action, TimeSpan.FromSeconds(5));
            else
                _window.Dispatcher.BeginInvoke(action);
        }
        catch (Exception ex)
        {
            Log.Error("PowerMonitor", ex);
        }
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.SessionEnding -= OnSessionEnding;
        _source?.RemoveHook(WndProc);
        if (_lidNotification != IntPtr.Zero) UnregisterPowerSettingNotification(_lidNotification);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct POWERBROADCAST_SETTING
    {
        public Guid PowerSetting;
        public uint DataLength;
        public byte Data;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid powerSettingGuid, int flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterPowerSettingNotification(IntPtr handle);
}
