using ClosedXML.Excel;

namespace Tijdsregistratie.Core;

/// <summary>Bron van productiebonnen. Later te vervangen door een Ridder-koppeling.</summary>
public interface IBonSource
{
    Task<IReadOnlyList<BonInfo>> GetBonsAsync(CancellationToken ct = default);
}

/// <summary>
/// Leest bonnen uit een Excel- (.xlsx) of CSV-bestand: kolom A = bonnummer, kolom B = omschrijving.
/// Een kopregel wordt automatisch overgeslagen. Werkt ook als het bestand openstaat in Excel.
/// </summary>
public sealed class FileBonSource : IBonSource
{
    private readonly string _path;

    public FileBonSource(string path) => _path = Environment.ExpandEnvironmentVariables(path ?? "");

    public Task<IReadOnlyList<BonInfo>> GetBonsAsync(CancellationToken ct = default) =>
        Task.Run(() => Read(), ct);

    private IReadOnlyList<BonInfo> Read()
    {
        if (string.IsNullOrWhiteSpace(_path) || !File.Exists(_path)) return Array.Empty<BonInfo>();

        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var ext = Path.GetExtension(_path).ToLowerInvariant();
        var rows = ext is ".xlsx" or ".xlsm" ? ReadExcel(stream) : ReadCsv(stream);

        return rows
            .Where(r => !string.IsNullOrWhiteSpace(r.Number))
            .Where((r, i) => i > 0 || !LooksLikeHeader(r))
            .GroupBy(r => r.Number, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    private static bool LooksLikeHeader(BonInfo r)
    {
        var n = r.Number.ToLowerInvariant();
        return n.Contains("bon") || n.Contains("nummer") || n.Contains("nr") || n.Contains("order");
    }

    private static IEnumerable<BonInfo> ReadExcel(Stream stream)
    {
        using var wb = new XLWorkbook(stream);
        var ws = wb.Worksheets.First();
        var list = new List<BonInfo>();
        foreach (var row in ws.RowsUsed())
            list.Add(new BonInfo(row.Cell(1).GetFormattedString().Trim(), row.Cell(2).GetFormattedString().Trim()));
        return list;
    }

    private static IEnumerable<BonInfo> ReadCsv(Stream stream)
    {
        using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
        var list = new List<BonInfo>();
        string? line;
        char? sep = null;
        while ((line = reader.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            sep ??= line.Contains(';') ? ';' : line.Contains('\t') ? '\t' : ',';
            var parts = line.Split(sep.Value, 2);
            list.Add(new BonInfo(Unquote(parts[0]), parts.Length > 1 ? Unquote(parts[1].Split(sep.Value)[0]) : ""));
        }
        return list;
    }

    private static string Unquote(string s) => s.Trim().Trim('"').Trim();
}
