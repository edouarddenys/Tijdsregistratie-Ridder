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
        { "Datum", "Medewerker", "Bon", "Ordernummer", "Klant", "Omschrijving", "Start", "Einde", "Uren", "SolidWorks-bestanden", "Opmerking" };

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

    private sealed record Row(DateOnly Date, string Employee, string Bon, string OrderNumber, string Customer, string Description,
        TimeSpan? Start, TimeSpan? End, double Hours, string Files, string Note);

    private static IEnumerable<Row> RowsFor(DayLog day, string employee, DateTime now)
    {
        foreach (var s in day.Segments.OrderBy(s => s.Start))
        {
            var end = s.End ?? now;
            var files = string.Join("; ", day.MarksIn(s, now).Select(m => m.ToString()).Distinct());
            yield return new Row(day.Date, employee, s.BonNumber, s.BonOrderNumber, s.BonCustomer, s.BonDescription,
                s.Start.TimeOfDay, end.TimeOfDay, Math.Round((end - s.Start).TotalHours, 2), files, s.Note);
        }
        foreach (var m in day.ManualEntries)
            yield return new Row(day.Date, employee, m.BonNumber, m.BonOrderNumber, m.BonCustomer, m.BonDescription, null, null,
                Math.Round(m.Hours, 2), "", string.IsNullOrWhiteSpace(m.Note) ? "aangevuld" : m.Note);
    }

    /// <summary>Leest bestaande regels op basis van de kopnamen (werkt ook met bestanden van oudere versies).</summary>
    private static List<Row> ReadRows(IXLWorksheet ws)
    {
        var header = ws.Row(1);
        var last = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
        var col = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var c = 1; c <= last; c++)
        {
            var name = header.Cell(c).GetString().Trim();
            if (name.Length > 0) col.TryAdd(name, c);
        }
        if (col.TryGetValue("Tekeningen", out var oldFiles)) col.TryAdd("SolidWorks-bestanden", oldFiles);

        IXLCell? Cell(IXLRow r, string name) => col.TryGetValue(name, out var c) ? r.Cell(c) : null;
        string Text(IXLRow r, string name) => Cell(r, name)?.GetString() ?? "";

        var list = new List<Row>();
        foreach (var r in ws.RowsUsed().Skip(1))
        {
            if (Cell(r, "Datum") is not { } dateCell || !dateCell.TryGetValue<DateTime>(out var date)) continue;
            var hours = Cell(r, "Uren") is { } hc && hc.TryGetValue<double>(out var h) ? h : 0;
            list.Add(new Row(
                DateOnly.FromDateTime(date),
                Text(r, "Medewerker"),
                Text(r, "Bon"),
                Text(r, "Ordernummer"),
                Text(r, "Klant"),
                Text(r, "Omschrijving"),
                Cell(r, "Start") is { } sc ? ReadTime(sc) : null,
                Cell(r, "Einde") is { } ec ? ReadTime(ec) : null,
                hours,
                Text(r, "SolidWorks-bestanden"),
                Text(r, "Opmerking")));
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
            ws.Cell(n, 4).Value = r.OrderNumber;
            ws.Cell(n, 5).Value = r.Customer;
            ws.Cell(n, 6).Value = r.Description;
            if (r.Start is { } s) ws.Cell(n, 7).Value = s;
            if (r.End is { } e) ws.Cell(n, 8).Value = e;
            ws.Cell(n, 9).Value = r.Hours;
            ws.Cell(n, 10).Value = r.Files;
            ws.Cell(n, 11).Value = r.Note;
            n++;
        }
        ws.Column(1).Style.DateFormat.Format = "dd/mm/yyyy";
        ws.Column(7).Style.DateFormat.Format = "hh:mm";
        ws.Column(8).Style.DateFormat.Format = "hh:mm";
        ws.Column(9).Style.NumberFormat.Format = "0.00";
        StyleHeader(ws, Headers.Length);
        if (n > 2) ws.Range(1, 1, n - 1, Headers.Length).SetAutoFilter();
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents(1, Math.Min(n, 200), 8, 60);
    }

    private static void WriteTotals(XLWorkbook wb, List<Row> rows)
    {
        var ws = Recreate(wb, SheetTotals, 2);
        string[] headers = { "Datum", "Medewerker", "Bon", "Ordernummer", "Klant", "Omschrijving", "Uren" };
        for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        var n = 2;
        foreach (var g in rows.GroupBy(r => (r.Date, r.Employee, r.Bon)).OrderBy(g => g.Key.Date).ThenBy(g => g.Key.Bon))
        {
            ws.Cell(n, 1).Value = g.Key.Date.ToDateTime(TimeOnly.MinValue);
            ws.Cell(n, 2).Value = g.Key.Employee;
            ws.Cell(n, 3).Value = g.Key.Bon;
            string First(Func<Row, string> f) => g.Select(f).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
            ws.Cell(n, 4).Value = First(r => r.OrderNumber);
            ws.Cell(n, 5).Value = First(r => r.Customer);
            ws.Cell(n, 6).Value = First(r => r.Description);
            ws.Cell(n, 7).Value = Math.Round(g.Sum(r => r.Hours), 2);
            n++;
        }
        ws.Column(1).Style.DateFormat.Format = "dd/mm/yyyy";
        ws.Column(7).Style.NumberFormat.Format = "0.00";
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
