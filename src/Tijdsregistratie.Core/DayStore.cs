using System.Globalization;
using System.Text.Json;

namespace Tijdsregistratie.Core;

/// <summary>Toestand die tussen twee starts van het programma bewaard blijft.</summary>
public sealed class RuntimeState
{
    /// <summary>Laatste moment waarop het programma zeker nog draaide (voor herstel na crash/stroomuitval).</summary>
    public DateTime? LastSeen { get; set; }
    public List<BonInfo> RecentBons { get; set; } = new();
    /// <summary>Al afgevuurde planningsmomenten, bv. "2026-12-09:LunchPause".</summary>
    public List<string> FiredScheduleKeys { get; set; } = new();
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
}

public interface IDayStore
{
    DayLog Load(DateOnly date);
    void Save(DayLog day);
    IReadOnlyList<DateOnly> ListDays();
    RuntimeState LoadState();
    void SaveState(RuntimeState state);
}

/// <summary>Bewaart elke dag als json-bestand (leesbaar, eenvoudig te back-uppen).</summary>
public sealed class JsonDayStore : IDayStore
{
    private readonly string _folder;
    private readonly string _daysFolder;
    private readonly object _lock = new();

    public JsonDayStore(string folder)
    {
        _folder = folder;
        _daysFolder = Path.Combine(folder, "dagen");
        Directory.CreateDirectory(_daysFolder);
    }

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tijdsregistratie");

    private string DayPath(DateOnly d) =>
        Path.Combine(_daysFolder, d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json");

    private string StatePath => Path.Combine(_folder, "state.json");

    public DayLog Load(DateOnly date)
    {
        lock (_lock)
        {
            var path = DayPath(date);
            if (!File.Exists(path)) return new DayLog { Date = date };
            try
            {
                var day = JsonSerializer.Deserialize<DayLog>(File.ReadAllText(path), AppSettings.JsonOptions)
                          ?? new DayLog();
                day.Date = date;
                return day;
            }
            catch (JsonException)
            {
                // Beschadigd bestand: bewaar een kopie en begin opnieuw i.p.v. te crashen.
                File.Copy(path, path + ".beschadigd-" + DateTime.Now.Ticks, overwrite: true);
                return new DayLog { Date = date };
            }
        }
    }

    public void Save(DayLog day)
    {
        lock (_lock)
        {
            day.Sort();
            WriteAtomic(DayPath(day.Date), JsonSerializer.Serialize(day, AppSettings.JsonOptions));
        }
    }

    public IReadOnlyList<DateOnly> ListDays()
    {
        lock (_lock)
        {
            return Directory.EnumerateFiles(_daysFolder, "*.json")
                .Select(f => DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : (DateOnly?)null)
                .Where(d => d.HasValue).Select(d => d!.Value)
                .OrderBy(d => d).ToList();
        }
    }

    public RuntimeState LoadState()
    {
        lock (_lock)
        {
            try
            {
                return File.Exists(StatePath)
                    ? JsonSerializer.Deserialize<RuntimeState>(File.ReadAllText(StatePath), AppSettings.JsonOptions) ?? new()
                    : new RuntimeState();
            }
            catch (JsonException)
            {
                return new RuntimeState();
            }
        }
    }

    public void SaveState(RuntimeState state)
    {
        lock (_lock)
        {
            WriteAtomic(StatePath, JsonSerializer.Serialize(state, AppSettings.JsonOptions));
        }
    }

    private static void WriteAtomic(string path, string content)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, path, overwrite: true);
    }
}
