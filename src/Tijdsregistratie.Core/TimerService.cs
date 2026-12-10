namespace Tijdsregistratie.Core;

public enum TimerState { Idle, Running, Paused }

/// <summary>
/// De teller: houdt bij op welke bon er gewerkt wordt en schrijft segmenten weg.
/// Alle tijden komen van <see cref="IClock"/> zodat dit zonder Windows getest kan worden.
/// </summary>
public sealed class TimerService
{
    /// <summary>Langer dan dit geen tick gezien terwijl de teller liep = pc sliep zonder melding.</summary>
    public static readonly TimeSpan GapThreshold = TimeSpan.FromMinutes(2);
    private const int MaxRecentBons = 10;

    private readonly IDayStore _store;
    private readonly IClock _clock;
    private readonly RuntimeState _state;
    private DateTime _lastTick;

    public TimerService(IDayStore store, IClock clock)
    {
        _store = store;
        _clock = clock;
        _state = store.LoadState();
        _lastTick = clock.Now;
        Today = store.Load(DateOnly.FromDateTime(clock.Now));
    }

    public DayLog Today { get; private set; }
    public RuntimeState State => _state;
    public string PauseReason { get; private set; } = "";

    /// <summary>Wanneer er (in deze sessie van het programma) laatst gepauzeerd werd.</summary>
    public DateTime? PausedAt { get; private set; }

    public event Action? Changed;
    /// <summary>De pc was een tijd "weg" terwijl de teller liep (bv. slaapstand die Windows niet meldde).</summary>
    public event Action<DateTime>? GapDetected;
    /// <summary>De datum is veranderd terwijl het programma draaide.</summary>
    public event Action<DateOnly>? DayChanged;

    public TimerState Status =>
        Today.OpenSegment != null ? TimerState.Running
        : Today.Segments.Count > 0 ? TimerState.Paused
        : TimerState.Idle;

    public bool IsRunning => Status == TimerState.Running;

    /// <summary>Bon waarop nu geteld wordt, of null.</summary>
    public BonInfo? CurrentBon => Today.OpenSegment?.Bon;

    /// <summary>Laatst gebruikte bon (om na een pauze snel verder te gaan).</summary>
    public BonInfo? LastBon => CurrentBon ?? _state.RecentBons.FirstOrDefault();

    public IReadOnlyList<BonInfo> RecentBons => _state.RecentBons;

    public TimeSpan TotalToday => Today.Total(_clock.Now);

    /// <summary>
    /// Bij het opstarten: segmenten die nog "open" stonden (crash, stroomuitval, geforceerd afsluiten)
    /// afsluiten op het laatste moment dat het programma zeker draaide.
    /// </summary>
    public void RecoverOpenSegments()
    {
        var lastSeen = _state.LastSeen;
        foreach (var date in _store.ListDays().Where(d => d >= DateOnly.FromDateTime(_clock.Now).AddDays(-14)))
        {
            var day = date == Today.Date ? Today : _store.Load(date);
            var open = day.OpenSegment;
            if (open == null) continue;
            var end = lastSeen ?? open.Start;
            var endOfThatDay = date.ToDateTime(TimeOnly.MaxValue);
            if (end > endOfThatDay) end = endOfThatDay;
            if (end < open.Start) end = open.Start;
            open.End = end;
            _store.Save(day);
        }
        PauseReason = Today.Segments.Count > 0 ? "programma herstart" : "";
        Changed?.Invoke();
    }

    public void Start(BonInfo bon)
    {
        EnsureToday();
        var now = _clock.Now;
        var open = Today.OpenSegment;
        if (open != null)
        {
            if (open.BonNumber == bon.Number) return;
            open.End = now;
        }
        Today.Segments.Add(new Segment { Start = now, Bon = bon });
        PauseReason = "";
        Today.ExportedAt = null; // nieuwe uren na het opslaan: dag moet opnieuw gecontroleerd worden
        RememberBon(bon);
        Save();
    }

    /// <summary>Pauzeert. <paramref name="at"/> = werkelijk tijdstip van de gebeurtenis (bv. begin slaapstand).</summary>
    public void Pause(string reason, DateTime? at = null)
    {
        var open = Today.OpenSegment;
        if (open == null) return;
        var end = at ?? _clock.Now;
        if (end > _clock.Now) end = _clock.Now;
        if (end < open.Start) end = open.Start;
        open.End = end;
        // Segmenten van enkele seconden (per ongeluk gestart) weggooien.
        if (open.Duration(end) < TimeSpan.FromSeconds(30)) Today.Segments.Remove(open);
        PauseReason = reason;
        PausedAt = _clock.Now;
        Save();
    }

    public void AddMark(Mark mark)
    {
        EnsureToday();
        var last = Today.Marks.LastOrDefault();
        if (last != null && last.FilePath == mark.FilePath && mark.Time - last.Time < TimeSpan.FromMinutes(1)) return;
        Today.Marks.Add(mark);
        Save();
    }

    /// <summary>Elke seconde aanroepen vanuit de UI.</summary>
    public void Tick()
    {
        var now = _clock.Now;
        var previous = _lastTick;
        _lastTick = now;

        if (IsRunning && now - previous > GapThreshold)
        {
            Pause("pc was niet actief", previous);
            GapDetected?.Invoke(previous);
        }

        if (DateOnly.FromDateTime(now) != Today.Date)
        {
            var oldDate = Today.Date;
            if (IsRunning) Pause("einde dag", oldDate.ToDateTime(TimeOnly.MaxValue));
            EnsureToday();
            DayChanged?.Invoke(oldDate);
        }

        // Elke 30 s noteren dat we nog draaien.
        if (_state.LastSeen is null || now - _state.LastSeen > TimeSpan.FromSeconds(30) || now < _state.LastSeen)
        {
            _state.LastSeen = now;
            _store.SaveState(_state);
        }
    }

    /// <summary>Herlaadt de dag van vandaag (na bewerking in het dagoverzicht).</summary>
    public void Reload()
    {
        Today = _store.Load(DateOnly.FromDateTime(_clock.Now));
        Changed?.Invoke();
    }

    public void SaveState() => _store.SaveState(_state);

    public void Save()
    {
        _store.Save(Today);
        _state.LastSeen = _clock.Now;
        _store.SaveState(_state);
        Changed?.Invoke();
    }

    private void EnsureToday()
    {
        var date = DateOnly.FromDateTime(_clock.Now);
        if (Today.Date != date) Today = _store.Load(date);
    }

    private void RememberBon(BonInfo bon)
    {
        _state.RecentBons.RemoveAll(b => b.SameNumber(bon.Number));
        _state.RecentBons.Insert(0, bon);
        if (_state.RecentBons.Count > MaxRecentBons) _state.RecentBons.RemoveRange(MaxRecentBons, _state.RecentBons.Count - MaxRecentBons);
    }
}
