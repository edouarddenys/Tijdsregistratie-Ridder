using System.Diagnostics;
using Tijdsregistratie.App.Services;
using Velopack;

namespace Tijdsregistratie.App;

public static class Program
{
    private const string MutexName = @"Local\Tijdsregistratie-EnkeleInstantie";
    internal const string ShowEventName = @"Local\Tijdsregistratie-Toon";

    /// <summary>Gezet door "Herstarten" in het menu.</summary>
    internal static bool RestartRequested { get; set; }

    [STAThread]
    public static void Main(string[] args)
    {
        // Moet als eerste: Velopack handelt hier installatie/update/verwijderen af en sluit dan meteen af.
        VelopackApp.Build()
            .OnAfterInstallFastCallback(_ => AutoStart.Set(true))
            .OnAfterUpdateFastCallback(_ => AutoStart.RefreshIfEnabled())
            .OnBeforeUninstallFastCallback(_ => AutoStart.Set(false))
            .Run();

        using var mutex = new Mutex(true, MutexName, out var isFirst);
        if (!isFirst)
        {
            // Programma draait al: breng het bestaande venster naar voren.
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { /* negeren */ }
            return;
        }

        var app = new App();
        app.InitializeComponent();
        app.Run();

        mutex.ReleaseMutex();
        if (RestartRequested && Environment.ProcessPath is { } exe)
            Process.Start(new ProcessStartInfo(AutoStart.LauncherPath ?? exe) { UseShellExecute = true });
    }
}
