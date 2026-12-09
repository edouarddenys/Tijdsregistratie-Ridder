using ClosedXML.Excel;

namespace Tijdsregistratie.Core;

/// <summary>Bestemming voor een gecontroleerde dag. Nu Excel, later Ridder iQ.</summary>
public interface ITimesheetExporter
{
    /// <summary>Exporteert de dag en geeft een korte omschrijving van waar het terechtkwam.</summary>
    string Export(DayLog day, string employee, DateTime now);
}

public sealed class TimesheetExportException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Schrijft per medewerker per maand één Excel-bestand: Timesheet_{medewerker}_{jjjj-mm}.xlsx.
/// Blad "Uren": één regel per segment/aanvulling. Blad "Per bon": totalen per dag en bon.
/// Een dag opnieuw exporteren vervangt de vorige regels van die dag.
/// </summary>
public sealed class ExcelExporter : ITimesheetExporter
{
    private const string SheetHours = "Uren";
    private const string SheetTotals = "Per bon";
    private static readonly string[] Headers =
        { "Datum", "Medewerker", "Bon", "Omschrijving", "Start", "Einde", "Uren", "Tekeningen", "Opmerking" };

    private readonly string _folder;

    public ExcelExporter(string folder) => _folder = folder;

    public static string FileNameFor(string employee, DateOnly date)
    {
        var safe = string.Concat(employee.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        return $"Timesheet_{safe}_{date:yyyy-MM}.xlsx";
    }

    public string Export(DayLog day, string employee, DateTime now)
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, FileNameFor(employee, day.Date));
        try
        {
            using var wb = File.Exists(path) ? new XLWorkbook(path) : new XLWorkbook();
            var rows = wb.Worksheets.TryGetWorksheet(SheetHours, out var existing) ? ReadRows(existing) : new List<Row>();
            rows = rows.Where(r => !(r.Date == day.Date && r.Employee == employee)).ToList();
            rows.AddRange(RowsFor(day, employee, now));
            rows = rows.OrderBy(r => r.Date).ThenBy(r => r.Start ?? TimeSpan.MaxValue).ToList();

            WriteHours(Recreate(wb, SheetHours, 1), rows);
            WriteTotals(wb, rows);

            wb.SaveAs(path);
            return path;
        }
        catch (IOException ex)
        {
            throw new TimesheetExportException(
                $"Kon '{Path.GetFileName(path)}' niet opslaan. Staat het bestand open in Excel? Sluit het en probeer opnieuw.", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new TimesheetExportException($"Geen schrijfrechten in '{_folder}'.", ex);
        }
    }

    private sealed record Row(DateOnly Date, string Employee, string Bon, string Description,
        TimeSpan? Start, TimeSpan? End, double Hours, string Drawings, string Note);

    private static IEnumerable<Row> RowsFor(DayLog day, string employee, DateTime now)
    {
        foreach (var s in day.Segments.OrderBy(s => s.Start))
        {
            var end = s.End ?? now;
            var drawings = string.Join("; ", day.MarksIn(s, now).Select(m => m.ToString()).Distinct());
            yield return new Row(day.Date, employee, s.BonNumber, s.BonDescription,
                s.Start.TimeOfDay, end.TimeOfDay, Math.Round((end - s.Start).TotalHours, 2), drawings, s.Note);
        }
        foreach (var m in day.ManualEntries)
            yield return new Row(day.Date, employee, m.BonNumber, m.BonDescription, null, null,
                Math.Round(m.Hours, 2), "", string.IsNullOrWhiteSpace(m.Note) ? "aangevuld" : m.Note);
    }

    private static List<Row> ReadRows(IXLWorksheet ws)
    {
        var list = new List<Row>();
        foreach (var r in ws.RowsUsed().Skip(1))
        {
            if (!r.Cell(1).TryGetValue<DateTime>(out var date)) continue;
            list.Add(new Row(
                DateOnly.FromDateTime(date),
                r.Cell(2).GetString(),
                r.Cell(3).GetString(),
                r.Cell(4).GetString(),
                ReadTime(r.Cell(5)),
                ReadTime(r.Cell(6)),
                r.Cell(7).TryGetValue<double>(out var h) ? h : 0,
                r.Cell(8).GetString(),
                r.Cell(9).GetString()));
        }
        return list;
    }

    private static TimeSpan? ReadTime(IXLCell cell)
    {
        if (cell.IsEmpty()) return null;
        if (cell.TryGetValue<TimeSpan>(out var ts)) return ts;
        if (cell.TryGetValue<double>(out var d)) return TimeSpan.FromDays(d);
        if (cell.TryGetValue<DateTime>(out var dt)) return dt.TimeOfDay;
        return null;
    }

    /// <summary>Blad opnieuw aanmaken (eenvoudiger en betrouwbaarder dan leegmaken met filters/opmaak).</summary>
    private static IXLWorksheet Recreate(XLWorkbook wb, string name, int position)
    {
        if (wb.Worksheets.TryGetWorksheet(name, out var old))
        {
            position = old.Position;
            old.Delete();
        }
        return wb.Worksheets.Add(name, Math.Min(position, wb.Worksheets.Count + 1));
    }

    private static void WriteHours(IXLWorksheet ws, List<Row> rows)
    {
        for (var i = 0; i < Headers.Length; i++) ws.Cell(1, i + 1).Value = Headers[i];
        var n = 2;
        foreach (var r in rows)
        {
            ws.Cell(n, 1).Value = r.Date.ToDateTime(TimeOnly.MinValue);
            ws.Cell(n, 2).Value = r.Employee;
            ws.Cell(n, 3).Value = r.Bon;
            ws.Cell(n, 4).Value = r.Description;
            if (r.Start is { } s) ws.Cell(n, 5).Value = s;
            if (r.End is { } e) ws.Cell(n, 6).Value = e;
            ws.Cell(n, 7).Value = r.Hours;
            ws.Cell(n, 8).Value = r.Drawings;
            ws.Cell(n, 9).Value = r.Note;
            n++;
        }
        ws.Column(1).Style.DateFormat.Format = "dd/mm/yyyy";
        ws.Column(5).Style.DateFormat.Format = "hh:mm";
        ws.Column(6).Style.DateFormat.Format = "hh:mm";
        ws.Column(7).Style.NumberFormat.Format = "0.00";
        StyleHeader(ws, Headers.Length);
        if (n > 2) ws.Range(1, 1, n - 1, Headers.Length).SetAutoFilter();
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents(1, Math.Min(n, 200), 8, 60);
    }

    private static void WriteTotals(XLWorkbook wb, List<Row> rows)
    {
        var ws = Recreate(wb, SheetTotals, 2);
        string[] headers = { "Datum", "Medewerker", "Bon", "Omschrijving", "Uren" };
        for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        var n = 2;
        foreach (var g in rows.GroupBy(r => (r.Date, r.Employee, r.Bon)).OrderBy(g => g.Key.Date).ThenBy(g => g.Key.Bon))
        {
            ws.Cell(n, 1).Value = g.Key.Date.ToDateTime(TimeOnly.MinValue);
            ws.Cell(n, 2).Value = g.Key.Employee;
            ws.Cell(n, 3).Value = g.Key.Bon;
            ws.Cell(n, 4).Value = g.Select(r => r.Description).FirstOrDefault(d => !string.IsNullOrWhiteSpace(d)) ?? "";
            ws.Cell(n, 5).Value = Math.Round(g.Sum(r => r.Hours), 2);
            n++;
        }
        ws.Column(1).Style.DateFormat.Format = "dd/mm/yyyy";
        ws.Column(5).Style.NumberFormat.Format = "0.00";
        StyleHeader(ws, headers.Length);
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents(1, Math.Min(n, 200), 8, 60);
    }

    private static void StyleHeader(IXLWorksheet ws, int columns)
    {
        var header = ws.Range(1, 1, 1, columns);
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#DDEBF7");
    }
}
