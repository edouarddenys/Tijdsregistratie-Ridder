using ClosedXML.Excel;
using Tijdsregistratie.Core;
using Xunit;

namespace Tijdsregistratie.Core.Tests;

public sealed class FakeClock(DateTime now) : IClock
{
    public DateTime Now { get; set; } = now;
    public void Advance(TimeSpan t) => Now += t;
}

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "tr-test-" + Guid.NewGuid());
    public TempDir() => Directory.CreateDirectory(Path);
    public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
}

public class TimerServiceTests
{
    private static readonly BonInfo BonA = new("PB1001", "Frame A");
    private static readonly BonInfo BonB = new("PB2002", "Kast B");

    [Fact]
    public void Start_pause_records_segment_and_total()
    {
        using var dir = new TempDir();
        var clock = new FakeClock(new DateTime(2026, 12, 9, 8, 0, 0));
        var t = new TimerService(new JsonDayStore(dir.Path), clock);

        t.Start(BonA);
        Assert.True(t.IsRunning);
        clock.Advance(TimeSpan.FromHours(2));
        t.Pause("test");

        Assert.Equal(TimerState.Paused, t.Status);
        Assert.Equal(TimeSpan.FromHours(2), t.TotalToday);
        Assert.Equal(BonA, t.LastBon);
    }

    [Fact]
    public void Switching_bon_closes_previous_segment()
    {
        using var dir = new TempDir();
        var clock = new FakeClock(new DateTime(2026, 12, 9, 8, 0, 0));
        var t = new TimerService(new JsonDayStore(dir.Path), clock);

        t.Start(BonA);
        clock.Advance(TimeSpan.FromHours(1));
        t.Start(BonB);
        clock.Advance(TimeSpan.FromMinutes(30));

        Assert.Equal(2, t.Today.Segments.Count);
        Assert.Equal(BonB, t.CurrentBon);
        Assert.Equal(TimeSpan.FromMinutes(90), t.TotalToday);
        Assert.Equal(BonB, t.RecentBons[0]);
    }

    [Fact]
    public void Pause_at_earlier_moment_excludes_sleep_time()
    {
        using var dir = new TempDir();
        var clock = new FakeClock(new DateTime(2026, 12, 9, 8, 0, 0));
        var t = new TimerService(new JsonDayStore(dir.Path), clock);

        t.Start(BonA);
        var sleepStart = clock.Now.AddHours(1);
        clock.Advance(TimeSpan.FromHours(3)); // pc sliep 2u
        t.Pause("slaapstand", sleepStart);

        Assert.Equal(TimeSpan.FromHours(1), t.TotalToday);
    }

    [Fact]
    public void Tick_detects_gap_and_pauses_at_last_tick()
    {
        using var dir = new TempDir();
        var clock = new FakeClock(new DateTime(2026, 12, 9, 8, 0, 0));
        var t = new TimerService(new JsonDayStore(dir.Path), clock);
        DateTime? gap = null;
        t.GapDetected += d => gap = d;

        t.Start(BonA);
        for (var i = 0; i < 10; i++) { clock.Advance(TimeSpan.FromMinutes(1)); t.Tick(); }
        Assert.True(t.IsRunning);
        clock.Advance(TimeSpan.FromMinutes(45));
        t.Tick();

        Assert.False(t.IsRunning);
        Assert.Equal(new DateTime(2026, 12, 9, 8, 10, 0), gap);
        Assert.Equal(TimeSpan.FromMinutes(10), t.TotalToday);
    }

    [Fact]
    public void Very_short_segment_is_discarded()
    {
        using var dir = new TempDir();
        var clock = new FakeClock(new DateTime(2026, 12, 9, 8, 0, 0));
        var t = new TimerService(new JsonDayStore(dir.Path), clock);
        t.Start(BonA);
        clock.Advance(TimeSpan.FromSeconds(5));
        t.Pause("oeps");
        Assert.Empty(t.Today.Segments);
    }

    [Fact]
    public void Open_segment_is_recovered_after_crash()
    {
        using var dir = new TempDir();
        var clock = new FakeClock(new DateTime(2026, 12, 9, 8, 0, 0));
        var store = new JsonDayStore(dir.Path);
        var t = new TimerService(store, clock);
        t.Start(BonA);
        for (var i = 0; i < 60; i++) { clock.Advance(TimeSpan.FromMinutes(1)); t.Tick(); }
        // "crash": programma 3u later opnieuw gestart
        clock.Advance(TimeSpan.FromHours(3));
        var t2 = new TimerService(store, clock);
        t2.RecoverOpenSegments();

        Assert.False(t2.IsRunning);
        var total = t2.TotalToday;
        Assert.InRange(total.TotalMinutes, 59, 61);
    }

    [Fact]
    public void Day_rollover_pauses_at_midnight()
    {
        using var dir = new TempDir();
        var clock = new FakeClock(new DateTime(2026, 12, 9, 23, 0, 0));
        var store = new JsonDayStore(dir.Path);
        var t = new TimerService(store, clock);
        t.Start(BonA);
        for (var i = 0; i < 90; i++) { clock.Advance(TimeSpan.FromMinutes(1)); t.Tick(); }

        Assert.Equal(new DateOnly(2026, 12, 10), t.Today.Date);
        Assert.False(t.IsRunning);
        var yesterday = store.Load(new DateOnly(2026, 12, 9));
        Assert.InRange(yesterday.Total(clock.Now).TotalMinutes, 59.9, 60.1);
    }

    [Fact]
    public void Marks_are_saved_and_deduplicated()
    {
        using var dir = new TempDir();
        var clock = new FakeClock(new DateTime(2026, 12, 9, 8, 0, 0));
        var store = new JsonDayStore(dir.Path);
        var t = new TimerService(store, clock);
        t.AddMark(new Mark { Time = clock.Now, DrawingNumber = "T-100", FilePath = "a.slddrw" });
        t.AddMark(new Mark { Time = clock.Now.AddSeconds(10), DrawingNumber = "T-100", FilePath = "a.slddrw" });
        Assert.Single(store.Load(t.Today.Date).Marks);
    }
}

public class ScheduleServiceTests
{
    private static AppSettings Settings => new();

    [Fact]
    public void Fires_each_event_once_in_its_window()
    {
        var fired = new List<string>();
        var s = new ScheduleService(Settings, fired);
        var day = new DateTime(2026, 12, 9); // woensdag

        Assert.Empty(s.Tick(day.AddHours(6.5)));
        Assert.Equal(new[] { ScheduleEvent.MorningPrompt }, s.Tick(day.AddHours(7)));
        Assert.Empty(s.Tick(day.AddHours(9)));
        Assert.Equal(new[] { ScheduleEvent.LunchPause }, s.Tick(day.AddHours(12)));
        Assert.Empty(s.Tick(day.AddHours(12.2)));
        Assert.Equal(new[] { ScheduleEvent.LunchPrompt }, s.Tick(day.AddHours(12.5)));
        Assert.Equal(new[] { ScheduleEvent.EndOfDay }, s.Tick(day.AddHours(16.5)));
        Assert.Empty(s.Tick(day.AddHours(17)));
    }

    [Fact]
    public void Missed_lunch_pause_is_not_fired_after_lunch_end()
    {
        var s = new ScheduleService(Settings, new List<string>());
        var day = new DateTime(2026, 12, 9);
        var ev = s.Tick(day.AddHours(12.75)); // pc sliep van 11:30 tot 12:45
        Assert.DoesNotContain(ScheduleEvent.LunchPause, ev);
        Assert.Contains(ScheduleEvent.LunchPrompt, ev);
    }

    [Fact]
    public void Weekend_has_no_events()
    {
        var s = new ScheduleService(Settings, new List<string>());
        Assert.Empty(s.Tick(new DateTime(2026, 12, 12, 12, 0, 0))); // zaterdag
    }

    [Fact]
    public void Fired_keys_survive_restart_and_reset_next_day()
    {
        var fired = new List<string>();
        new ScheduleService(Settings, fired).Tick(new DateTime(2026, 12, 9, 12, 5, 0));
        Assert.Empty(new ScheduleService(Settings, fired).Tick(new DateTime(2026, 12, 9, 12, 10, 0)));
        Assert.Contains(ScheduleEvent.LunchPause, new ScheduleService(Settings, fired).Tick(new DateTime(2026, 12, 10, 12, 5, 0)));
    }
}

public class SplitServiceTests
{
    private static DayLog Day()
    {
        var d = new DayLog { Date = new DateOnly(2026, 12, 9) };
        d.Segments.Add(new Segment { Start = At(8), End = At(12), BonNumber = "A" });
        d.Marks.Add(new Mark { Time = At(9), DrawingNumber = "T-1" });
        d.Marks.Add(new Mark { Time = At(10.5), DrawingNumber = "T-2" });
        return d;
    }

    private static DateTime At(double h) => new DateTime(2026, 12, 9).AddHours(h);

    [Fact]
    public void Assign_range_between_marks()
    {
        var d = Day();
        SplitService.AssignRange(d, At(9), At(10.5), new BonInfo("B", "andere"));

        Assert.Equal(3, d.Segments.Count);
        Assert.Equal(("A", At(8), At(9)), (d.Segments[0].BonNumber, d.Segments[0].Start, d.Segments[0].End!.Value));
        Assert.Equal(("B", At(9), At(10.5)), (d.Segments[1].BonNumber, d.Segments[1].Start, d.Segments[1].End!.Value));
        Assert.Equal(("A", At(10.5), At(12)), (d.Segments[2].BonNumber, d.Segments[2].Start, d.Segments[2].End!.Value));
        Assert.Equal(TimeSpan.FromHours(4), d.Total(At(13)));
    }

    [Fact]
    public void Assign_to_end_of_segment_when_no_end_given()
    {
        var d = Day();
        SplitService.AssignRange(d, At(10.5), null, new BonInfo("B", ""));
        Assert.Equal(2, d.Segments.Count);
        Assert.Equal("B", d.Segments[1].BonNumber);
        Assert.Equal(At(12), d.Segments[1].End);
    }

    [Fact]
    public void Split_on_open_segment_keeps_it_running()
    {
        var d = new DayLog { Date = new DateOnly(2026, 12, 9) };
        d.Segments.Add(new Segment { Start = At(8), BonNumber = "A" });
        SplitService.AssignRange(d, At(9), null, new BonInfo("B", ""));
        Assert.Equal(2, d.Segments.Count);
        Assert.True(d.Segments[1].IsOpen);
        Assert.Equal("B", d.OpenSegment!.BonNumber);
    }

    [Fact]
    public void Next_mark_and_merge_back()
    {
        var d = Day();
        var next = SplitService.NextMarkInSegment(d, d.Marks[0]);
        Assert.Equal("T-2", next!.DrawingNumber);

        SplitService.AssignRange(d, At(9), At(10.5), new BonInfo("B", ""));
        SplitService.AssignRange(d, At(9), At(10.5), new BonInfo("A", ""));
        Assert.Single(d.Segments);
    }
}

public class ExportAndSourceTests
{
    [Fact]
    public void Excel_export_writes_rows_and_replaces_same_day()
    {
        using var dir = new TempDir();
        var exporter = new ExcelExporter(dir.Path);
        var day = new DayLog { Date = new DateOnly(2026, 12, 9) };
        day.Segments.Add(new Segment { Start = new DateTime(2026, 12, 9, 8, 0, 0), End = new DateTime(2026, 12, 9, 10, 30, 0), Bon = new BonInfo("PB1", "Frame", "Janssens", "VO-1") });
        day.Marks.Add(new Mark { Time = new DateTime(2026, 12, 9, 9, 0, 0), DrawingNumber = "T-1", Description = "Ligger" });
        day.ManualEntries.Add(new ManualEntry { BonNumber = "PB2", Hours = 5.5 });

        var path = exporter.Export(day, "jan", DateTime.Now);
        exporter.Export(day, "jan", DateTime.Now); // tweede keer: geen dubbele regels
        var other = new DayLog { Date = new DateOnly(2026, 12, 8) };
        other.ManualEntries.Add(new ManualEntry { BonNumber = "PB1", Hours = 8 });
        exporter.Export(other, "jan", DateTime.Now);

        Assert.EndsWith("Timesheet_jan_2026-12.xlsx", path);
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet("Uren");
        Assert.Equal(4, ws.RowsUsed().Count()); // kop + 3
        Assert.Equal("PB1", ws.Cell(2, 3).GetString()); // 8/12 eerst
        Assert.Equal("VO-1", ws.Cell(3, 4).GetString());
        Assert.Equal("Janssens", ws.Cell(3, 5).GetString());
        Assert.Equal(2.5, ws.Cell(3, 9).GetDouble());
        Assert.Contains("T-1 – Ligger", ws.Cell(3, 10).GetString());
        Assert.Equal(new TimeSpan(8, 0, 0), ws.Cell(3, 7).GetTimeSpan());
        var totals = wb.Worksheet("Per bon");
        Assert.Equal(4, totals.RowsUsed().Count());
    }

    [Fact]
    public async Task Csv_bon_list_with_header_and_semicolons()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "bonnen.csv");
        File.WriteAllLines(path, new[] { "Bonnummer;Omschrijving", "PB1;Frame A", "PB2;\"Kast; groot\"", "", "PB1;dubbel" });
        var bons = await new FileBonSource(path).GetBonsAsync();
        Assert.Equal(2, bons.Count);
        Assert.Equal("Frame A", bons[0].Description);
        Assert.Equal("Kast; groot", bons[1].Description);
    }

    [Fact]
    public async Task Excel_bon_list()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "bonnen.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Bonnen");
            ws.Cell(1, 1).Value = "Bon"; ws.Cell(1, 2).Value = "Omschrijving";
            ws.Cell(2, 1).Value = 24001; ws.Cell(2, 2).Value = "Trap";
            wb.SaveAs(path);
        }
        var bons = await new FileBonSource(path).GetBonsAsync();
        Assert.Equal(new BonInfo("24001", "Trap"), Assert.Single(bons));
    }

    [Fact]
    public void Settings_merge_user_over_shared()
    {
        using var dir = new TempDir();
        var shared = Path.Combine(dir.Path, "a.json");
        var user = Path.Combine(dir.Path, "b.json");
        File.WriteAllText(shared, """{ "EndOfDay": "16:00", "SolidWorks": { "PollSeconds": 5, "DescriptionProperty": "Omschrijving" } }""");
        File.WriteAllText(user, """{ "endofday": "17:15", "SolidWorks": { "PollSeconds": 2 } }""");
        var s = AppSettings.Load(shared, user);
        Assert.Equal(new TimeOnly(17, 15), s.EndOfDay);
        Assert.Equal(2, s.SolidWorks.PollSeconds);
        Assert.Equal("Omschrijving", s.SolidWorks.DescriptionProperty);
        Assert.Equal(new TimeOnly(12, 0), s.LunchStart);
    }

    [Fact]
    public async Task Csv_columns_are_recognised_by_header_name()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "ridder-export.csv");
        File.WriteAllLines(path, new[] { "Ordernummer;Klant;Bonnummer;Omschrijving", "VO-9;Peeters;PB9;Bordes" });
        var bon = Assert.Single(await new FileBonSource(path).GetBonsAsync());
        Assert.Equal(new BonInfo("PB9", "Bordes", "Peeters", "VO-9"), bon);
    }

    [Fact]
    public async Task Csv_without_header_uses_fixed_column_order()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "b.csv");
        File.WriteAllLines(path, new[] { "24001;Trap;Janssens;VO-1" });
        Assert.Equal(new BonInfo("24001", "Trap", "Janssens", "VO-1"), Assert.Single(await new FileBonSource(path).GetBonsAsync()));
    }

    [Fact]
    public async Task Missing_bon_file_throws_friendly_error_and_cache_is_used_afterwards()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "b.csv");
        var cache = Path.Combine(dir.Path, "cache.json");
        File.WriteAllLines(path, new[] { "PB1;Frame;Klant A;VO-1" });
        var source = new CachingBonSource(new FileBonSource(path), cache);
        Assert.Single(await source.GetBonsAsync());
        Assert.Equal("", source.LastWarning);

        File.Delete(path); // bv. netwerk niet bereikbaar
        var cached = await source.GetBonsAsync();
        Assert.Equal("Klant A", Assert.Single(cached).Customer);
        Assert.Contains("niet bereikbaar", source.LastWarning);

        await Assert.ThrowsAsync<BonSourceException>(() =>
            new CachingBonSource(new FileBonSource(path), Path.Combine(dir.Path, "geen.json")).GetBonsAsync());
    }

    [Fact]
    public void Search_on_customer_description_and_numbers()
    {
        var bons = new[]
        {
            new BonInfo("PB1", "Frame transportband", "Janssens Staalbouw", "VO-118"),
            new BonInfo("PB2", "Bordes hal 3", "Peeters", "VO-120"),
            new BonInfo("PB12", "Trap", "Janssens Staalbouw", "VO-121"),
        };
        Assert.Equal(new[] { "PB1", "PB12" }, BonSearch.Filter(bons, "janssens").Select(b => b.Number));
        Assert.Equal(new[] { "PB12" }, BonSearch.Filter(bons, "janssens trap").Select(b => b.Number));
        Assert.Empty(BonSearch.Filter(bons, "janssens", BonSearch.Field.Omschrijving));
        Assert.Equal(new[] { "PB2" }, BonSearch.Filter(bons, "VO-120", BonSearch.Field.Nummer).Select(b => b.Number));
        Assert.Equal("PB1", BonSearch.Filter(bons, "pb1").First().Number); // exacte treffer eerst
    }

    [Theory]
    [InlineData("SELECT a AS Bonnummer FROM R_JOBORDER", true)]
    [InlineData("  -- commentaar\nselect * from x where y = 'update'", true)]
    [InlineData("WITH c AS (SELECT 1 AS Bonnummer) SELECT * FROM c", true)]
    [InlineData("DELETE FROM R_JOBORDER", false)]
    [InlineData("SELECT 1; DROP TABLE x", false)]
    [InlineData("SELECT * INTO kopie FROM x", false)]
    [InlineData("EXEC sp_iets", false)]
    public void Ridder_query_must_be_select_only(string query, bool ok) =>
        Assert.Equal(ok, RidderDatabaseBonSource.IsSelectOnly(query));

    [Fact]
    public void Layered_settings_use_network_file_when_present()
    {
        using var dir = new TempDir();
        var app = Path.Combine(dir.Path, "appsettings.json");
        var shared = Path.Combine(dir.Path, "gedeeld.json");
        var user = Path.Combine(dir.Path, "user.json");
        File.WriteAllText(app, $$"""{ "SharedConfigPath": "{{shared.Replace("\\", "\\\\")}}", "EndOfDay": "16:00" }""");
        File.WriteAllText(shared, """{ "BonSource": "RidderDatabase", "RidderDatabase": { "Query": "SELECT 1 AS Bonnummer" }, "EndOfDay": "16:15" }""");
        File.WriteAllText(user, """{ "EndOfDay": "17:00" }""");

        var s = AppSettings.LoadLayered(app, user);
        Assert.Equal(BonSourceType.RidderDatabase, s.BonSource);
        Assert.Equal("SELECT 1 AS Bonnummer", s.RidderDatabase.Query);
        Assert.Equal(new TimeOnly(17, 0), s.EndOfDay);
        Assert.Contains(".sldprt", s.SolidWorks.FileExtensions);

        File.Delete(shared); // netwerk weg: gewoon verder met lokale instellingen
        Assert.Equal(BonSourceType.Bestand, AppSettings.LoadLayered(app, user).BonSource);
    }

    [Fact]
    public void Excel_export_reads_files_from_older_version()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, ExcelExporter.FileNameFor("jan", new DateOnly(2026, 12, 1)));
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Uren");
            string[] old = { "Datum", "Medewerker", "Bon", "Omschrijving", "Start", "Einde", "Uren", "Tekeningen", "Opmerking" };
            for (var i = 0; i < old.Length; i++) ws.Cell(1, i + 1).Value = old[i];
            ws.Cell(2, 1).Value = new DateTime(2026, 12, 1);
            ws.Cell(2, 2).Value = "jan";
            ws.Cell(2, 3).Value = "PB7";
            ws.Cell(2, 7).Value = 3.25;
            ws.Cell(2, 8).Value = "T-7";
            wb.SaveAs(path);
        }
        var day = new DayLog { Date = new DateOnly(2026, 12, 2) };
        day.ManualEntries.Add(new ManualEntry { Bon = new BonInfo("PB8", "x", "Klant"), Hours = 1 });
        new ExcelExporter(dir.Path).Export(day, "jan", DateTime.Now);

        using var result = new XLWorkbook(path);
        var sheet = result.Worksheet("Uren");
        Assert.Equal("PB7", sheet.Cell(2, 3).GetString());
        Assert.Equal(3.25, sheet.Cell(2, 9).GetDouble());
        Assert.Equal("T-7", sheet.Cell(2, 10).GetString());
        Assert.Equal("Klant", sheet.Cell(3, 5).GetString());
    }
}
