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
    private bool _loggedError;

    /// <summary>Wordt op een achtergrondthread aangeroepen.</summary>
    public event Action<Mark>? DocumentActivated;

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
                return;
            }
            app = GetActiveObject("SldWorks.Application");
            if (app == null) return;

            var mark = ReadActiveDocument(app);
            if (mark != null) DocumentActivated?.Invoke(mark);
            _loggedError = false;
        }
        catch (Exception ex)
        {
            // SolidWorks kan tijdelijk geen oproepen aannemen (dialoogvenster open, aan het laden...).
            if (!_loggedError) Log.Error("SolidWorks uitlezen mislukt", ex);
            _loggedError = true;
        }
        finally
        {
            Release(app);
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private Mark? ReadActiveDocument(object application)
    {
        object? doc = null;
        try
        {
            dynamic app = application;
            doc = (object?)app.ActiveDoc;
            if (doc == null) return null;
            dynamic d = doc;
            string path = (string?)d.GetPathName() ?? "";
            if (string.IsNullOrEmpty(path) || string.Equals(path, _lastPath, StringComparison.OrdinalIgnoreCase)) return null;
            _lastPath = path;

            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (!_settings.FileExtensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase))) return null;

            var number = string.IsNullOrWhiteSpace(_settings.DrawingNumberProperty)
                ? Path.GetFileNameWithoutExtension(path)
                : FirstNonEmpty(ReadProperty(doc, _settings.DrawingNumberProperty), Path.GetFileNameWithoutExtension(path));
            var description = ReadProperty(doc, _settings.DescriptionProperty);

            return new Mark
            {
                Time = DateTime.Now,
                DrawingNumber = number,
                Description = description,
                FilePath = path,
            };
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

    [DllImport("ole32.dll")]
    private static extern int CLSIDFromProgID([MarshalAs(UnmanagedType.LPWStr)] string progId, out Guid clsid);

    [DllImport("oleaut32.dll")]
    private static extern int GetActiveObject(ref Guid rclsid, IntPtr reserved,
        [MarshalAs(UnmanagedType.IUnknown)] out object ppunk);
}
