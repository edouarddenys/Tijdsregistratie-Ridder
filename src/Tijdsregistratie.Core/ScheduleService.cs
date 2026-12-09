using System.Globalization;

namespace Tijdsregistratie.Core;

public enum ScheduleEvent
{
    /// <summary>'s Morgens: vragen om de teller te starten.</summary>
    MorningPrompt,
    /// <summary>12:00: teller pauzeren.</summary>
    LunchPause,
    /// <summary>12:30: vragen om de teller opnieuw te starten.</summary>
    LunchPrompt,
    /// <summary>Einde werkdag: dagoverzicht tonen.</summary>
    EndOfDay,
}

/// <summary>
/// Bepaalt wanneer de vaste momenten van de dag vallen. Elk moment gaat hooguit één keer per dag af,
/// ook als het programma herstart wordt (de lijst met afgevuurde momenten wordt bewaard).
/// </summary>
public sealed class ScheduleService
{
    private readonly AppSettings _settings;
    private readonly List<string> _fired;

    /// <param name="firedKeys">Persistente lijst (wordt aangepast).</param>
    public ScheduleService(AppSettings settings, List<string> firedKeys)
    {
        _settings = settings;
        _fired = firedKeys;
    }

    public IReadOnlyList<ScheduleEvent> Tick(DateTime now)
    {
        var result = new List<ScheduleEvent>();
        var date = DateOnly.FromDateTime(now);
        Cleanup(date);
        if (!_settings.IsWorkDay(date)) return result;

        var t = TimeOnly.FromDateTime(now);

        // Volgorde is belangrijk: als de pc om 12:10 openklapt, eerst de ochtend als gemist beschouwen.
        Check(ScheduleEvent.MorningPrompt, t >= _settings.MorningPromptTime && t < _settings.LunchStart);
        Check(ScheduleEvent.LunchPause, t >= _settings.LunchStart && t < _settings.LunchEnd);
        Check(ScheduleEvent.LunchPrompt, t >= _settings.LunchEnd && t < _settings.LunchEnd.AddHours(2));
        Check(ScheduleEvent.EndOfDay, t >= _settings.EndOfDay);

        return result;

        void Check(ScheduleEvent ev, bool inWindow)
        {
            if (!inWindow) return;
            var key = Key(date, ev);
            if (_fired.Contains(key)) return;
            _fired.Add(key);
            result.Add(ev);
        }
    }

    public bool HasFired(DateOnly date, ScheduleEvent ev) => _fired.Contains(Key(date, ev));

    public void MarkFired(DateOnly date, ScheduleEvent ev)
    {
        var key = Key(date, ev);
        if (!_fired.Contains(key)) _fired.Add(key);
    }

    private static string Key(DateOnly date, ScheduleEvent ev) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ":" + ev;

    private void Cleanup(DateOnly today)
    {
        var prefix = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _fired.RemoveAll(k => !k.StartsWith(prefix, StringComparison.Ordinal));
    }
}
