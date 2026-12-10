using System.Text.Json.Serialization;

namespace Tijdsregistratie.Core;

/// <summary>Een productiebon waarop tijd geregistreerd wordt.</summary>
public sealed record BonInfo(string Number, string Description, string Customer = "", string OrderNumber = "")
{
    public override string ToString()
    {
        var text = string.IsNullOrWhiteSpace(Description) ? Number : $"{Number} – {Description}";
        return string.IsNullOrWhiteSpace(Customer) ? text : $"{text} ({Customer})";
    }

    /// <summary>Zelfde bon (op nummer), ongeacht omschrijving/klant.</summary>
    public bool SameNumber(string? number) => string.Equals(Number, number, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Een aaneengesloten periode waarin de teller op één bon liep.</summary>
public sealed class Segment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime Start { get; set; }
    /// <summary>Null zolang de teller loopt.</summary>
    public DateTime? End { get; set; }
    public string BonNumber { get; set; } = "";
    public string BonDescription { get; set; } = "";
    public string BonCustomer { get; set; } = "";
    public string BonOrderNumber { get; set; } = "";
    public string Note { get; set; } = "";

    public bool IsOpen => End is null;

    public TimeSpan Duration(DateTime now) => (End ?? now) - Start;

    [JsonIgnore]
    public BonInfo Bon
    {
        get => new(BonNumber, BonDescription, BonCustomer, BonOrderNumber);
        set
        {
            BonNumber = value.Number;
            BonDescription = value.Description;
            BonCustomer = value.Customer;
            BonOrderNumber = value.OrderNumber;
        }
    }

    public Segment Clone() => new()
    {
        Id = Guid.NewGuid(),
        Start = Start,
        End = End,
        Bon = Bon,
        Note = Note,
    };
}

/// <summary>Markering wanneer een SolidWorks-bestand (tekening, onderdeel, samenstelling) geopend/actief werd.</summary>
public sealed class Mark
{
    public DateTime Time { get; set; }
    public string DrawingNumber { get; set; } = "";
    public string Description { get; set; } = "";
    public string FilePath { get; set; } = "";

    /// <summary>"Tekening", "Onderdeel", "Samenstelling" of "".</summary>
    [JsonIgnore]
    public string Kind => Path.GetExtension(FilePath).ToLowerInvariant() switch
    {
        ".slddrw" => "Tekening",
        ".sldprt" => "Onderdeel",
        ".sldasm" => "Samenstelling",
        _ => "",
    };

    public override string ToString() =>
        string.IsNullOrWhiteSpace(Description) ? DrawingNumber : $"{DrawingNumber} – {Description}";
}

/// <summary>Uren die achteraf aangevuld worden (zonder begin/eindtijd).</summary>
public sealed class ManualEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string BonNumber { get; set; } = "";
    public string BonDescription { get; set; } = "";
    public string BonCustomer { get; set; } = "";
    public string BonOrderNumber { get; set; } = "";
    public double Hours { get; set; }

    [JsonIgnore]
    public BonInfo Bon
    {
        get => new(BonNumber, BonDescription, BonCustomer, BonOrderNumber);
        set
        {
            BonNumber = value.Number;
            BonDescription = value.Description;
            BonCustomer = value.Customer;
            BonOrderNumber = value.OrderNumber;
        }
    }

    public string Note { get; set; } = "";
}

/// <summary>Alle registraties van één dag voor één medewerker.</summary>
public sealed class DayLog
{
    public DateOnly Date { get; set; }
    public List<Segment> Segments { get; set; } = new();
    public List<Mark> Marks { get; set; } = new();
    public List<ManualEntry> ManualEntries { get; set; } = new();
    /// <summary>Tijdstip waarop de dag gecontroleerd en geëxporteerd werd.</summary>
    public DateTime? ExportedAt { get; set; }

    public bool HasData => Segments.Count > 0 || ManualEntries.Count > 0;

    public Segment? OpenSegment => Segments.FirstOrDefault(s => s.IsOpen);

    public TimeSpan Total(DateTime now) =>
        TimeSpan.FromTicks(Segments.Sum(s => s.Duration(now).Ticks))
        + TimeSpan.FromHours(ManualEntries.Sum(m => m.Hours));

    /// <summary>Markeringen die binnen een segment vallen.</summary>
    public IEnumerable<Mark> MarksIn(Segment s, DateTime now) =>
        Marks.Where(m => m.Time >= s.Start && m.Time < (s.End ?? now)).OrderBy(m => m.Time);

    public void Sort() => Segments.Sort((a, b) => a.Start.CompareTo(b.Start));
}
