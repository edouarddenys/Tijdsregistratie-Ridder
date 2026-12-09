using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tijdsregistratie.Core;

/// <summary>
/// Instellingen. Volgorde: standaardwaarden → appsettings.json naast het programma
/// (gedeeld, meegeleverd met de installatie) → settings.json in de gebruikersmap (persoonlijk).
/// </summary>
public sealed class AppSettings
{
    /// <summary>Naam van de medewerker in de export. Leeg = Windows-gebruikersnaam.</summary>
    public string EmployeeName { get; set; } = "";

    /// <summary>Excel- of CSV-bestand met productiebonnen (kolom A = nummer, kolom B = omschrijving).</summary>
    public string BonListPath { get; set; } = "";

    /// <summary>Map waarin de Excel-timesheets komen. Leeg = Documenten\Tijdsregistratie.</summary>
    public string ExportFolder { get; set; } = "";

    public TimeOnly MorningPromptTime { get; set; } = new(7, 0);
    public TimeOnly LunchStart { get; set; } = new(12, 0);
    public TimeOnly LunchEnd { get; set; } = new(12, 30);
    public TimeOnly EndOfDay { get; set; } = new(16, 30);
    public double MinimumHoursPerDay { get; set; } = 8;
    public List<DayOfWeek> WorkDays { get; set; } = new()
    {
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday,
    };

    /// <summary>Teller pauzeren als Windows vergrendeld wordt (Win+L).</summary>
    public bool PauseOnLock { get; set; } = true;

    /// <summary>Na "Later" opnieuw herinneren na zoveel minuten (0 = niet).</summary>
    public int RemindAgainMinutes { get; set; } = 15;

    public bool StartWithWindows { get; set; } = true;

    public SolidWorksSettings SolidWorks { get; set; } = new();

    /// <summary>GitHub-repository voor updates. Leeg = waarde die bij het bouwen werd ingebakken.</summary>
    public string UpdateRepoUrl { get; set; } = "";
    /// <summary>Enkel nodig als de repository privé is (read-only token).</summary>
    public string UpdateToken { get; set; } = "";

    public string ResolvedEmployeeName =>
        string.IsNullOrWhiteSpace(EmployeeName) ? Environment.UserName : EmployeeName;

    public string ResolvedExportFolder =>
        string.IsNullOrWhiteSpace(ExportFolder)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Tijdsregistratie")
            : Environment.ExpandEnvironmentVariables(ExportFolder);

    public bool IsWorkDay(DateOnly d) => WorkDays.Contains(d.DayOfWeek);

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(), new TimeOnlyHmConverter() },
    };

    /// <summary>Laadt instellingen uit één of meer json-bestanden; latere bestanden overschrijven eerdere.</summary>
    public static AppSettings Load(params string[] paths)
    {
        var merged = new System.Text.Json.Nodes.JsonObject();
        foreach (var path in paths)
        {
            if (!File.Exists(path)) continue;
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path),
                documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (node is System.Text.Json.Nodes.JsonObject obj) Merge(merged, obj);
        }
        return merged.Deserialize<AppSettings>(JsonOptions) ?? new AppSettings();
    }

    private static void Merge(System.Text.Json.Nodes.JsonObject target, System.Text.Json.Nodes.JsonObject source)
    {
        foreach (var (key, value) in source)
        {
            var existingKey = target.Select(kv => kv.Key)
                .FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            if (value is System.Text.Json.Nodes.JsonObject srcObj
                && existingKey != null
                && target[existingKey] is System.Text.Json.Nodes.JsonObject tgtObj)
            {
                Merge(tgtObj, srcObj);
            }
            else
            {
                if (existingKey != null) target.Remove(existingKey);
                target[key] = value?.DeepClone();
            }
        }
    }
}

public sealed class SolidWorksSettings
{
    public bool Enabled { get; set; } = true;
    public int PollSeconds { get; set; } = 3;
    /// <summary>Welke bestandstypes een markering geven.</summary>
    public List<string> FileExtensions { get; set; } = new() { ".slddrw" };
    /// <summary>Eigenschap voor het tekeningnummer. Leeg = bestandsnaam zonder extensie.</summary>
    public string DrawingNumberProperty { get; set; } = "";
    public string DescriptionProperty { get; set; } = "Description";
    /// <summary>Ook markeringen opslaan als de teller gepauzeerd is.</summary>
    public bool MarkWhilePaused { get; set; } = false;
}

/// <summary>Leest tijden als "12:00" of "12:00:00".</summary>
public sealed class TimeOnlyHmConverter : JsonConverter<TimeOnly>
{
    public override TimeOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        TimeOnly.Parse(reader.GetString() ?? "00:00", System.Globalization.CultureInfo.InvariantCulture);

    public override void Write(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));
}
