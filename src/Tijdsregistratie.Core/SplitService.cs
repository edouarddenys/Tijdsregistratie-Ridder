namespace Tijdsregistratie.Core;

/// <summary>Segmenten opsplitsen en (gedeeltelijk) aan een andere bon toewijzen.</summary>
public static class SplitService
{
    /// <summary>Splitst het segment dat <paramref name="at"/> bevat. Geeft het tweede deel terug (of null).</summary>
    public static Segment? SplitAt(DayLog day, DateTime at)
    {
        var seg = day.Segments.FirstOrDefault(s => s.Start < at && (s.End is null || s.End > at));
        if (seg == null) return null;
        var second = seg.Clone();
        second.Start = at;
        second.End = seg.End;
        seg.End = at;
        day.Segments.Insert(day.Segments.IndexOf(seg) + 1, second);
        return second;
    }

    /// <summary>
    /// Wijst alle tijd tussen <paramref name="from"/> en <paramref name="to"/> toe aan <paramref name="bon"/>.
    /// <paramref name="to"/> = null betekent: tot het einde van het segment waarin <paramref name="from"/> valt.
    /// Geeft het aantal toegewezen segmenten terug.
    /// </summary>
    public static int AssignRange(DayLog day, DateTime from, DateTime? to, BonInfo bon)
    {
        day.Sort();
        if (to is null)
        {
            var containing = day.Segments.FirstOrDefault(s => s.Start <= from && (s.End is null || s.End > from));
            if (containing == null) return 0;
            to = containing.End; // kan null blijven (open segment) = tot nu en verder
        }
        if (to <= from) return 0;

        SplitAt(day, from);
        if (to is not null) SplitAt(day, to.Value);

        var count = 0;
        foreach (var s in day.Segments)
        {
            var inside = s.Start >= from && (to is null ? true : s.End is not null && s.End <= to);
            if (!inside) continue;
            s.BonNumber = bon.Number;
            s.BonDescription = bon.Description;
            count++;
        }
        MergeAdjacent(day);
        return count;
    }

    /// <summary>De eerstvolgende markering na <paramref name="time"/> binnen hetzelfde segment, of null.</summary>
    public static Mark? NextMarkInSegment(DayLog day, Mark mark)
    {
        var seg = day.Segments.FirstOrDefault(s => s.Start <= mark.Time && (s.End is null || s.End > mark.Time));
        if (seg == null) return null;
        return day.Marks
            .Where(m => m.Time > mark.Time && (seg.End is null || m.Time < seg.End))
            .OrderBy(m => m.Time)
            .FirstOrDefault();
    }

    /// <summary>Plakt opeenvolgende segmenten op dezelfde bon die naadloos aansluiten terug aan elkaar.</summary>
    public static void MergeAdjacent(DayLog day)
    {
        day.Sort();
        for (var i = day.Segments.Count - 2; i >= 0; i--)
        {
            var a = day.Segments[i];
            var b = day.Segments[i + 1];
            if (a.End == b.Start && a.BonNumber == b.BonNumber && a.Note == b.Note)
            {
                a.End = b.End;
                day.Segments.RemoveAt(i + 1);
            }
        }
    }
}
