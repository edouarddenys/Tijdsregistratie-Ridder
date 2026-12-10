using System.Diagnostics;
using System.Runtime.InteropServices;
using Tijdsregistratie.Core;

namespace Tijdsregistratie.App.Services;

/// <summary>
/// Kijkt om de paar seconden welk document (tekening, onderdeel, samenstelling) actief is in een draaiende SolidWorks
/// en meldt een <see cref="Mark"/> als dat een nieuw document is.
/// Gebruikt late binding (COM via dynamic), dus er zijn geen SolidWorks-DLL's nodig
/// en het werkt met elke SolidWorks-versie.
/// </summary>
public sealed class SolidWorksWatcher : IDisposable
{
    private readonly SolidWorksSettings _settings;
    private readonly Timer _timer;
    private int _busy;
    private string? _lastPath;
    private string _currentLabel = "";
    private volatile Mark? _currentMark;

    /// <summary>Markering van het document dat nu actief is in SolidWorks (of null).</summary>
    public Mark? CurrentMark => _currentMark;
    private bool _primed;
    private bool _loggedError;

    /// <summary>Wordt op een achtergrondthread aangeroepen.</summary>
    public event Action<Mark>? DocumentActivated;

    /// <summary>
    /// Er wordt in SolidWorks gewerkt: een ander document werd actief, of SolidWorks staat op de
    /// voorgrond en de gebruiker gebruikt muis/toetsenbord. Argument = naam van het actieve document.
    /// Wordt op een achtergrondthread aangeroepen.
    /// </summary>
    public event Action<string>? Activity;

    public SolidWorksWatcher(SolidWorksSettings settings)
    {
        _settings = settings;
        var period = TimeSpan.FromSeconds(Math.Max(1, settings.PollSeconds));
        _timer = new Timer(_ => Poll(), null, settings.Enabled ? period : Timeout.InfiniteTimeSpan, period);
    }

    private void Poll()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return; // vorige poging loopt nog (SolidWorks bezet)
        object? app = null;
        try
        {
            if (Process.GetProcessesByName("SLDWORKS").Length == 0)
            {
                _lastPath = null;
                _currentLabel = "";
                _currentMark = null;
                return;
            }

            // Werkt de gebruiker in SolidWorks? (venster op de voorgrond + recente muis/toetsenbord-invoer)
            var busyInSolidWorks = IsSolidWorksInForeground()
                && MillisecondsSinceLastInput() < (Math.Max(1, _settings.PollSeconds) + 2) * 1000;

            var documentChanged = false;
            try
            {
                app = GetActiveObject("SldWorks.Application");
                if (app != null)
                {
                    var (mark, changed) = ReadActiveDocument(app);
                    // De eerste meting na het opstarten is geen "activiteit": SolidWorks stond al open.
                    documentChanged = changed && _primed;
                    _primed = true;
                    if (mark != null) DocumentActivated?.Invoke(mark);
                }
                _loggedError = false;
            }
            catch (Exception ex)
            {
                // SolidWorks kan tijdelijk geen oproepen aannemen (dialoogvenster open, aan het laden...).
                if (!_loggedError) Log.Error("SolidWorks uitlezen mislukt", ex);
                _loggedError = true;
            }

            if (busyInSolidWorks || documentChanged) Activity?.Invoke(_currentLabel);
        }
        catch (Exception ex)
        {
            Log.Error("SolidWorks-controle", ex);
        }
        finally
        {
            Release(app);
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>Geeft een markering (bij een nieuw, opgeslagen document van een gevolgd type) en of het actieve document wijzigde.</summary>
    private (Mark? Mark, bool Changed) ReadActiveDocument(object application)
    {
        object? doc = null;
        try
        {
            dynamic app = application;
            doc = (object?)app.ActiveDoc;
            if (doc == null) return (null, false);
            dynamic d = doc;
            string path = (string?)d.GetPathName() ?? "";
            if (string.IsNullOrEmpty(path))
            {
                // Nieuw, nog niet opgeslagen document: wel activiteit, geen markering.
                string title = TryGet(() => (string)d.GetTitle()) ?? "";
                var changedNew = !string.Equals(title, _currentLabel, StringComparison.Ordinal);
                _currentLabel = title;
                _lastPath = null;
                _currentMark = null;
                return (null, changedNew);
            }
            if (string.Equals(path, _lastPath, StringComparison.OrdinalIgnoreCase)) return (null, false);
            _lastPath = path;
            _currentLabel = Path.GetFileName(path);
            _currentMark = null;

            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (!_settings.FileExtensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase))) return (null, true);

            var number = string.IsNullOrWhiteSpace(_settings.DrawingNumberProperty)
                ? Path.GetFileNameWithoutExtension(path)
                : FirstNonEmpty(ReadProperty(doc, _settings.DrawingNumberProperty), Path.GetFileNameWithoutExtension(path));
            var description = ReadProperty(doc, _settings.DescriptionProperty);

            var mark = new Mark
            {
                Time = DateTime.Now,
                DrawingNumber = number,
                Description = description,
                FilePath = path,
            };
            _currentLabel = mark.ToString();
            _currentMark = mark;
            return (mark, true);
        }
        finally
        {
            Release(doc);
        }
    }

    /// <summary>
    /// Leest een eigenschap van het document: eerst de algemene eigenschappen, dan die van de actieve
    /// configuratie. Bij een tekening staat de omschrijving vaak in het onderliggende onderdeel/samenstelling:
    /// dan wordt het model van het eerste aanzicht gebruikt.
    /// </summary>
    private static string ReadProperty(object document, string name)
    {
        dynamic doc = document;
        if (string.IsNullOrWhiteSpace(name)) return "";
        var value = Clean(TryGet(() => (string)doc.GetCustomInfoValue("", name)));
        if (value.Length > 0) return value;

        // Onderdeel/samenstelling: eigenschap kan configuratiespecifiek zijn.
        string activeConfig = TryGet(() => (string)doc.ConfigurationManager.ActiveConfiguration.Name) ?? "";
        if (activeConfig.Length > 0)
        {
            value = Clean(TryGet(() => (string)doc.GetCustomInfoValue(activeConfig, name)));
            if (value.Length > 0) return value;
        }

        object? sheetView = null, view = null, model = null;
        try
        {
            sheetView = TryGet(() => (object)doc.GetFirstView());
            if (sheetView == null) return "";
            view = TryGet(() => (object)((dynamic)sheetView).GetNextView());
            if (view == null) return "";
            model = TryGet(() => (object)((dynamic)view).ReferencedDocument);
            if (model == null) return "";
            string config = TryGet(() => (string)((dynamic)view).ReferencedConfiguration) ?? "";
            dynamic m = model;
            value = Clean(TryGet(() => (string)m.GetCustomInfoValue(config, name)));
            if (value.Length == 0) value = Clean(TryGet(() => (string)m.GetCustomInfoValue("", name)));
            return value;
        }
        finally
        {
            Release(model);
            Release(view);
            Release(sheetView);
        }
    }

    private static string Clean(string? value)
    {
        value = value?.Trim() ?? "";
        // Een verwijzing ($PRP:...) is geen bruikbare waarde.
        return value.Contains("$PRP", StringComparison.OrdinalIgnoreCase) ? "" : value;
    }

    private static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    private static T? TryGet<T>(Func<T> f)
    {
        try { return f(); } catch { return default; }
    }

    private static void Release(object? o)
    {
        try
        {
            if (o != null && Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o);
        }
        catch
        {
            // negeren
        }
    }

    private static object? GetActiveObject(string progId)
    {
        if (CLSIDFromProgID(progId, out var clsid) != 0) return null;
        return GetActiveObject(ref clsid, IntPtr.Zero, out var obj) == 0 ? obj : null;
    }

    public void Dispose() => _timer.Dispose();

    private static bool IsSolidWorksInForeground()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return string.Equals(p.ProcessName, "SLDWORKS", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static long MillisecondsSinceLastInput()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return long.MaxValue;
        return unchecked((uint)Environment.TickCount - info.dwTime);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("ole32.dll")]
    private static extern int CLSIDFromProgID([MarshalAs(UnmanagedType.LPWStr)] string progId, out Guid clsid);

    [DllImport("oleaut32.dll")]
    private static extern int GetActiveObject(ref Guid rclsid, IntPtr reserved,
        [MarshalAs(UnmanagedType.IUnknown)] out object ppunk);
}
