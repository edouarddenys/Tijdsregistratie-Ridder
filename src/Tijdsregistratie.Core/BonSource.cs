using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.Data.SqlClient;

namespace Tijdsregistratie.Core;

/// <summary>Bron van productiebonnen.</summary>
public interface IBonSource
{
    Task<IReadOnlyList<BonInfo>> GetBonsAsync(CancellationToken ct = default);
}

/// <summary>Kolomnamen die herkend worden (kopregel in Excel/CSV of kolomaliassen in de SQL-query).</summary>
internal static class BonColumns
{
    public static readonly string[] Number = { "bonnummer", "bon", "productiebon", "nummer", "nr", "joborder", "jobordernumber" };
    public static readonly string[] Description = { "omschrijving", "description", "beschrijving", "bonomschrijving" };
    public static readonly string[] Customer = { "klant", "klantnaam", "relatie", "relatienaam", "customer", "debiteur" };
    public static readonly string[] Order = { "ordernummer", "order", "verkooporder", "ordernr", "ordernumber" };

    private static string Norm(string s) =>
        new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    /// <summary>Zoekt per veld de kolomindex op basis van de kopnamen. -1 = niet gevonden.</summary>
    public static (int Number, int Description, int Customer, int Order) Map(IReadOnlyList<string> headers)
    {
        var norm = headers.Select(Norm).ToList();
        int Find(string[] names) => names.Select(n => norm.IndexOf(n)).FirstOrDefault(i => i >= 0, -1);
        return (Find(Number), Find(Description), Find(Customer), Find(Order));
    }

    public static bool LooksLikeHeader(IReadOnlyList<string> row)
    {
        var m = Map(row);
        return m.Number >= 0 || m.Description >= 0 || m.Customer >= 0 || m.Order >= 0;
    }

    /// <summary>Zet rijen om naar bonnen. Met kopregel: op naam; zonder: A=bon, B=omschrijving, C=klant, D=order.</summary>
    public static IReadOnlyList<BonInfo> ToBons(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        if (rows.Count == 0) return Array.Empty<BonInfo>();
        var map = (Number: 0, Description: 1, Customer: 2, Order: 3);
        var start = 0;
        if (LooksLikeHeader(rows[0]))
        {
            var m = Map(rows[0]);
            map = (m.Number >= 0 ? m.Number : 0, m.Description, m.Customer, m.Order);
            start = 1;
        }
        string Cell(IReadOnlyList<string> r, int i) => i >= 0 && i < r.Count ? (r[i] ?? "").Trim() : "";

        return rows.Skip(start)
            .Select(r => new BonInfo(Cell(r, map.Number), Cell(r, map.Description), Cell(r, map.Customer), Cell(r, map.Order)))
            .Where(b => b.Number.Length > 0)
            .GroupBy(b => b.Number, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }
}

/// <summary>
/// Leest bonnen uit een Excel- (.xlsx) of CSV-bestand, bv. een export uit Ridder.
/// Met kopregel worden de kolommen op naam herkend (Bonnummer, Omschrijving, Klant, Ordernummer),
/// zonder kopregel geldt A=bonnummer, B=omschrijving, C=klant, D=ordernummer.
/// Werkt ook als het bestand openstaat in Excel.
/// </summary>
public sealed class FileBonSource : IBonSource
{
    private readonly string _path;

    public FileBonSource(string path) => _path = Environment.ExpandEnvironmentVariables(path ?? "");

    public Task<IReadOnlyList<BonInfo>> GetBonsAsync(CancellationToken ct = default) =>
        Task.Run(Read, ct);

    private IReadOnlyList<BonInfo> Read()
    {
        if (string.IsNullOrWhiteSpace(_path))
            throw new BonSourceException("Geen bonnenlijst ingesteld – tik het bonnummer in.");
        if (!File.Exists(_path))
            throw new BonSourceException($"Bonnenlijst niet gevonden ({_path}) – tik het bonnummer in.");

        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var ext = Path.GetExtension(_path).ToLowerInvariant();
        var rows = ext is ".xlsx" or ".xlsm" ? ReadExcel(stream) : ReadCsv(stream);
        return BonColumns.ToBons(rows);
    }

    private static List<IReadOnlyList<string>> ReadExcel(Stream stream)
    {
        using var wb = new XLWorkbook(stream);
        var ws = wb.Worksheets.First();
        var last = ws.LastColumnUsed()?.ColumnNumber() ?? 1;
        return ws.RowsUsed()
            .Select(row => (IReadOnlyList<string>)Enumerable.Range(1, last).Select(c => row.Cell(c).GetFormattedString()).ToList())
            .ToList();
    }

    private static List<IReadOnlyList<string>> ReadCsv(Stream stream)
    {
        using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
        var list = new List<IReadOnlyList<string>>();
        string? line;
        char? sep = null;
        while ((line = reader.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            sep ??= line.Contains(';') ? ';' : line.Contains('\t') ? '\t' : ',';
            list.Add(SplitCsv(line, sep.Value));
        }
        return list;
    }

    /// <summary>Splitst een CSV-regel, met ondersteuning voor "aanhalingstekens; met scheidingsteken".</summary>
    private static List<string> SplitCsv(string line, char sep)
    {
        var result = new List<string>();
        var cur = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (c == sep && !quoted)
            {
                result.Add(cur.ToString().Trim());
                cur.Clear();
            }
            else cur.Append(c);
        }
        result.Add(cur.ToString().Trim());
        return result;
    }
}

/// <summary>
/// Haalt bonnen rechtstreeks uit de SQL Server-database van Ridder iQ met een instelbare SELECT-query.
/// De query moet kolommen met de namen Bonnummer, Omschrijving, Klant en Ordernummer teruggeven.
/// Alleen lezen: er wordt nooit iets in Ridder gewijzigd.
/// </summary>
public sealed class RidderDatabaseBonSource : IBonSource
{
    private readonly RidderDatabaseSettings _settings;

    public RidderDatabaseBonSource(RidderDatabaseSettings settings) => _settings = settings;

    public async Task<IReadOnlyList<BonInfo>> GetBonsAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_settings.ConnectionString) || string.IsNullOrWhiteSpace(_settings.Query))
            throw new BonSourceException("Ridder-database is niet ingesteld (ConnectionString/Query).");
        if (!IsSelectOnly(_settings.Query))
            throw new BonSourceException("De Ridder-query mag alleen een SELECT zijn.");

        try
        {
            await using var conn = new SqlConnection(_settings.ConnectionString);
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = _settings.Query;
            cmd.CommandTimeout = Math.Max(5, _settings.TimeoutSeconds);
            await using var reader = await cmd.ExecuteReaderAsync(ct);

            var headers = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToList();
            var rows = new List<IReadOnlyList<string>> { headers };
            while (await reader.ReadAsync(ct))
            {
                var row = new string[reader.FieldCount];
                for (var i = 0; i < reader.FieldCount; i++)
                    row[i] = reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture) ?? "";
                rows.Add(row);
            }
            if (BonColumns.Map(headers).Number < 0)
                throw new BonSourceException("De Ridder-query geeft geen kolom 'Bonnummer' terug (gebruik AS Bonnummer).");
            return BonColumns.ToBons(rows);
        }
        catch (SqlException ex)
        {
            throw new BonSourceException("Ridder-database niet bereikbaar of query ongeldig: " + ex.Message, ex);
        }
    }

    /// <summary>Eenvoudige veiligheidscontrole: alleen SELECT/WITH, geen wijzigende opdrachten.</summary>
    public static bool IsSelectOnly(string query)
    {
        // Commentaar en tekst tussen 'aanhalingstekens' weghalen vóór de controle.
        var q = " " + System.Text.RegularExpressions.Regex.Replace(query, @"--[^\n]*|/\*.*?\*/|'(?:[^']|'')*'", " ",
            System.Text.RegularExpressions.RegexOptions.Singleline).ToLowerInvariant() + " ";
        var first = q.TrimStart();
        if (!(first.StartsWith("select") || first.StartsWith("with"))) return false;
        string[] forbidden = { "insert", "update", "delete", "merge", "drop", "alter", "create", "truncate", "exec", "execute", "grant", "into" };
        return !forbidden.Any(w => System.Text.RegularExpressions.Regex.IsMatch(q, $@"\b{w}\b"));
    }
}

public sealed class BonSourceException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Bewaart de laatst opgehaalde lijst op schijf. Is de bron niet bereikbaar (bv. laptop thuis),
/// dan wordt de bewaarde lijst gebruikt.
/// </summary>
public sealed class CachingBonSource : IBonSource
{
    private readonly IBonSource _inner;
    private readonly string _cacheFile;

    public CachingBonSource(IBonSource inner, string cacheFile)
    {
        _inner = inner;
        _cacheFile = cacheFile;
    }

    /// <summary>Waarschuwing bij de laatste oproep (bv. "offline lijst van …"), anders leeg.</summary>
    public string LastWarning { get; private set; } = "";

    public async Task<IReadOnlyList<BonInfo>> GetBonsAsync(CancellationToken ct = default)
    {
        try
        {
            var bons = await _inner.GetBonsAsync(ct);
            LastWarning = "";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_cacheFile)!);
                await File.WriteAllTextAsync(_cacheFile, JsonSerializer.Serialize(bons), ct);
            }
            catch (IOException) { /* cache is optioneel */ }
            return bons;
        }
        catch (Exception ex) when (ex is BonSourceException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (File.Exists(_cacheFile))
            {
                var cached = JsonSerializer.Deserialize<List<BonInfo>>(await File.ReadAllTextAsync(_cacheFile, ct)) ?? new();
                LastWarning = $"Bron niet bereikbaar – lijst van {File.GetLastWriteTime(_cacheFile):dd/MM HH:mm} wordt gebruikt. ({ex.Message})";
                return cached;
            }
            throw ex as BonSourceException ?? new BonSourceException(ex.Message, ex);
        }
    }
}

/// <summary>Zoeken in bonnen op klant, omschrijving, bon- of ordernummer.</summary>
public static class BonSearch
{
    public enum Field { Alles, Klant, Omschrijving, Nummer }

    /// <summary>Alle zoekwoorden moeten voorkomen (in om het even welk gekozen veld).</summary>
    public static bool Matches(BonInfo bon, string query, Field field = Field.Alles)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return true;
        var haystack = field switch
        {
            Field.Klant => bon.Customer,
            Field.Omschrijving => bon.Description,
            Field.Nummer => bon.Number + " " + bon.OrderNumber,
            _ => string.Join(" ", bon.Number, bon.OrderNumber, bon.Customer, bon.Description),
        };
        return words.All(w => haystack.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Beste treffers eerst: exact bonnummer, dan nummer begint met, dan de rest.</summary>
    public static IEnumerable<BonInfo> Filter(IEnumerable<BonInfo> bons, string query, Field field = Field.Alles)
    {
        var q = query.Trim();
        return bons.Where(b => Matches(b, q, field))
            .OrderBy(b => b.SameNumber(q) ? 0 : b.Number.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 1 : 2);
    }
}
