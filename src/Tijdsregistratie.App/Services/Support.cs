using System.Reflection;
using Microsoft.Win32;
using Tijdsregistratie.Core;

namespace Tijdsregistratie.App.Services;

public static class Paths
{
    public static string DataFolder => JsonDayStore.DefaultFolder;
    public static string SharedSettings => Path.Combine(AppContext.BaseDirectory, "appsettings.json");
    public static string UserSettings => Path.Combine(DataFolder, "settings.json");
    public static string LogFile => Path.Combine(DataFolder, "log.txt");

    public static string Version =>
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?.Split('+')[0] ?? "?";

    /// <summary>Repository-URL die bij het bouwen werd ingebakken (via de GitHub-workflow).</summary>
    public static string BuiltInRepoUrl =>
        Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateRepoUrl")?.Value ?? "";
}

/// <summary>Eenvoudig logbestand in %APPDATA%\Tijdsregistratie\log.txt.</summary>
public static class Log
{
    private static readonly object Lock = new();

    public static void Info(string message) => Write("INFO", message);
    public static void Error(string message, Exception? ex = null) => Write("FOUT", message + (ex != null ? " – " + ex : ""));

    private static void Write(string level, string message)
    {
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(Paths.DataFolder);
                var fi = new FileInfo(Paths.LogFile);
                if (fi.Exists && fi.Length > 1_000_000)
                    File.Move(Paths.LogFile, Paths.LogFile + ".old", overwrite: true);
                File.AppendAllText(Paths.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Loggen mag nooit het programma doen crashen.
        }
    }
}

/// <summary>Opstarten met Windows via HKCU\...\Run (geen adminrechten nodig).</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Tijdsregistratie";

    /// <summary>
    /// Velopack installeert in %LOCALAPPDATA%\Tijdsregistratie\current\ en zet een vaste starter
    /// in %LOCALAPPDATA%\Tijdsregistratie\. Die starter blijft geldig na updates.
    /// Null als het programma niet via de installer draait (bv. vanuit Visual Studio).
    /// </summary>
    public static string? LauncherPath
    {
        get
        {
            var exe = Environment.ProcessPath;
            if (exe == null) return null;
            var dir = Path.GetDirectoryName(exe);
            if (!string.Equals(Path.GetFileName(dir), "current", StringComparison.OrdinalIgnoreCase)) return null;
            var stub = Path.Combine(Path.GetDirectoryName(dir)!, Path.GetFileName(exe));
            return File.Exists(stub) ? stub : exe;
        }
    }

    public static void Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled && LauncherPath is { } path)
                key.SetValue(ValueName, $"\"{path}\"");
            else if (!enabled)
                key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            Log.Error("Autostart instellen mislukt", ex);
        }
    }

    public static void RefreshIfEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        if (key?.GetValue(ValueName) != null) Set(true);
    }
}
