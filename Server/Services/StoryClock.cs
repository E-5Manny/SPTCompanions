namespace SPTCompanions.Server.Services;

/// <summary>The parts of the day, as scenes and her lines name them.</summary>
public static class DayParts
{
    public const string Night = "night";
    public const string EarlyMorning = "early-morning";
    public const string Morning = "morning";
    public const string Afternoon = "afternoon";
    public const string Evening = "evening";
    public const string LateEvening = "late-evening";

    /// <summary>In the order of the day, with the minute each starts at.</summary>
    public static readonly (string Part, int From)[] All =
    [
        (Night, 0), (EarlyMorning, 5 * 60), (Morning, 8 * 60), (Afternoon, 12 * 60), (Evening, 17 * 60), (LateEvening, 21 * 60),
    ];

    public static bool IsPart(string? part) => All.Any(p => p.Part == part);
}

/// <summary>
/// The story's clock: minutes since Day 1, 00:00. The server moves it (raids, time skips, talk), never
/// the model. The player sees the day; she is only ever told the time of day, so the clock can't
/// contradict how long the story says things have taken.
/// </summary>
public static class StoryClock
{
    /// <summary>Where a save starts: Day 1, 18:00, the evening they got back after the firefight.</summary>
    public const long Start = 18 * 60;

    public const int Day = 24 * 60;

    /// <summary>She sleeps on her own between these (minutes after midnight).</summary>
    public const int SleepFrom = 30;
    public const int SleepUntil = 6 * 60 + 30;

    public static int DayNumber(long clock) => (int)(clock / Day) + 1;

    /// <summary>The day of the week, in lower case. Day 1, the day of Ground Zero, was a Friday.</summary>
    public static string Weekday(long clock) => ((DayOfWeek)((DayNumber(clock) + 4) % 7)).ToString().ToLowerInvariant();

    public static int MinuteOfDay(long clock) => (int)(((clock % Day) + Day) % Day);

    public static string Time(long clock) => $"{MinuteOfDay(clock) / 60:00}:{MinuteOfDay(clock) % 60:00}";

    public static string Part(long clock)
    {
        var minute = MinuteOfDay(clock);
        return DayParts.All.Last(p => p.From <= minute).Part;
    }

    /// <summary>How she would say it: "late evening", "the middle of the night".</summary>
    public static string Words(string part) => part switch
    {
        DayParts.Night => "the middle of the night",
        DayParts.EarlyMorning => "early morning",
        DayParts.LateEvening => "late evening",
        _ => part,
    };

    public static bool Asleep(long clock) => Asleep(clock, (SleepFrom, SleepUntil));

    /// <summary>Whether the clock is inside a sleep window, which may run past midnight (22:00 to 08:00).</summary>
    public static bool Asleep(long clock, (int From, int Until) window)
    {
        var minute = MinuteOfDay(clock);
        return window.From <= window.Until
            ? minute >= window.From && minute < window.Until
            : minute >= window.From || minute < window.Until;
    }

    /// <summary>A window written "22:00-08:00", or the usual hours when it is empty or can't be read.</summary>
    public static (int From, int Until) SleepWindow(string? text)
    {
        var parts = (text ?? "").Split('-');
        return parts.Length == 2 && Minute(parts[0]) is { } from && Minute(parts[1]) is { } until ? (from, until) : (SleepFrom, SleepUntil);
    }

    public static string TimeOfDay(int minuteOfDay) => $"{minuteOfDay / 60:00}:{minuteOfDay % 60:00}";

    private static int? Minute(string text)
    {
        var bits = text.Trim().Split(':');
        return bits.Length == 2 && int.TryParse(bits[0], out var h) && int.TryParse(bits[1], out var m) && h is >= 0 and < 24 && m is >= 0 and < 60
            ? h * 60 + m
            : null;
    }

    /// <summary>The first moment at or after <paramref name="earliest"/> whose time of day is <paramref name="minuteOfDay"/>.</summary>
    public static long Next(long earliest, int minuteOfDay)
    {
        var at = earliest - MinuteOfDay(earliest) + minuteOfDay;
        return at >= earliest ? at : at + Day;
    }

    /// <summary>The start of the next <paramref name="part"/>, or the clock itself when it is already in it.</summary>
    public static long Into(long clock, string part)
    {
        if (Part(clock) == part)
        {
            return clock;
        }

        var from = DayParts.All.First(p => p.Part == part).From;
        return Next(clock, from);
    }

    /// <summary>How long ago <paramref name="then"/> was, as she would put it: "earlier today", "last night", "3 days ago".</summary>
    public static string Ago(long now, long then)
    {
        var minutes = now - then;
        if (minutes < 60)
        {
            return minutes < 5 ? "Just now" : "Less than an hour ago";
        }

        var thenPart = Part(then);
        var days = DayNumber(now) - DayNumber(then);
        var night = thenPart is DayParts.Night or DayParts.LateEvening;
        return days switch
        {
            0 when thenPart == DayParts.Night => "Last night",
            0 => "Earlier today",
            1 when night && Part(now) is DayParts.EarlyMorning or DayParts.Morning or DayParts.Afternoon => "Last night",
            1 => "Yesterday",
            _ => $"{days} days ago",
        };
    }
}
