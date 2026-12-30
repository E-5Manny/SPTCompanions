using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.InRaid;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>How much time a skip lets pass.</summary>
public static class TimeSkips
{
    public const string Later = "later";
    public const string Evening = "evening";
    public const string Morning = "morning";
}

/// <summary>
/// What the story character is doing at the hideout, which the player sets with buttons (never the
/// model): awake, resting or working at an area. While she rests nothing starts: no scene, no
/// comment of her own. News of what the player did while out (other traders' tasks, hideout work)
/// is held here and comes in one go at the next homecoming: a raid ending, or a time skip. While she
/// works at an area, its crafts run faster (see <see cref="Patches.CraftSpeedPatch"/>).
/// </summary>
[Injectable(InjectionType.Singleton)]
public partial class PresenceService(
    ISptLogger<PresenceService> logger,
    CompanionStore store,
    CompanionConfig config,
    CharacterCatalog characters,
    SceneService scenes,
    CatService cat,
    ProfileHelper profileHelper,
    WeatherHelper weather,
    WardrobeService wardrobe,
    TemplateTable templates)
{
    // profile id -> the area her work speeds up, and by how much; read by the craft patch on every hideout tick
    private readonly ConcurrentDictionary<string, (HideoutAreas Area, double Speed)> _crafting = new();

    private sealed record Here(CompanionStore.ProfileScope Scope, string SessionId, Companion Companion, CharacterCard Card, Presence Presence);

    // ---------- the routes ----------

    // Which of the places asked for in the config (debugHideoutPlace) she is at
    private static int _tour;

    public Task<PresenceResponse> StateAsync(string sessionId, string companionId, bool leftHideout = false)
    {
        if (leftHideout)
        {
            _tour++;
        }

        return With(sessionId, companionId, _ => null);
    }

    public Task<PresenceResponse> RestAsync(string sessionId, string companionId) =>
        With(sessionId, companionId, here =>
        {
            if (here.Presence.State == PresenceStates.Resting)
            {
                return null;
            }

            here.Presence.State = PresenceStates.Resting;
            here.Presence.Area = null;
            here.Presence.ResumeArea = null;
            here.Presence.OwnHours = false;
            here.Presence.Line = "";
            Changed(here);
            return Note(here, $"{FirstName(here)} is asleep.", "{{user}} has let {{char}} get some sleep. {{char}} is asleep now.", quiet: true);
        });

    public Task<PresenceResponse> WakeAsync(string sessionId, string companionId) =>
        With(sessionId, companionId, here =>
        {
            if (here.Presence.State != PresenceStates.Resting)
            {
                return null;
            }

            var night = StoryClock.Asleep(Clock(here.Presence), Window(here.Card, Stage(here))) ? " in the middle of the night" : "";
            WakeUp(here.Card, here.Presence, Stage(here));
            Changed(here);
            return Note(here, $"You woke {FirstName(here)}.", $"{{{{user}}}} has woken {{{{char}}}} up{night}.", quiet: false);
        });

    public Task<PresenceResponse> WorkAsync(string sessionId, string companionId, string area) =>
        With(sessionId, companionId, here =>
        {
            if (!config.EnableHerWork || here.Card.Work == null)
            {
                throw new ChatException("She has no work here.", "work_off");
            }

            if (here.Presence.With != null)
            {
                throw new ChatException($"{FirstName(here)} is out with you, not at the hideout.", "together");
            }

            var view = Areas(here).FirstOrDefault(a => string.Equals(a.Area, area, StringComparison.OrdinalIgnoreCase))
                       ?? throw new ChatException("That isn't somewhere she works.", "work_area");
            if (!view.Open)
            {
                throw new ChatException(view.Reason ?? "She can't work there yet.", "work_closed");
            }

            // Sent to work on a bad day: she goes, and the day passes
            here.Presence.Low = null;
            if (here.Presence.State == PresenceStates.Working && here.Presence.Area == view.Area)
            {
                here.Scope.MarkDataDirty();
                return null;
            }

            here.Presence.State = PresenceStates.Working;
            here.Presence.Area = view.Area;
            here.Presence.ResumeArea = null;
            here.Presence.OwnHours = false;
            Touch(here.Card, here.Presence, Stage(here), force: true);
            Changed(here);
            return Note(here, $"{FirstName(here)} is at the {view.Name}: {here.Presence.Line}.",
                $"{{{{char}}}} has gone to work at the {view.Name}: {here.Presence.Line}.", quiet: true);
        });

    public Task<PresenceResponse> StopWorkAsync(string sessionId, string companionId) =>
        With(sessionId, companionId, here =>
        {
            if (here.Presence.State != PresenceStates.Working)
            {
                return null;
            }

            var name = AreaName(here.Presence.Area);
            StopWork(here.Presence);
            Changed(here);
            return Note(here, $"{FirstName(here)} stopped work.", $"{{{{char}}}} has stopped work at the {name}.", quiet: true);
        });

    /// <summary>
    /// Lets time pass on the story clock: the news the player brought home is told, she keeps her own
    /// hours (asleep if it is the middle of the night, up otherwise), and a scene that was waiting can start.
    /// </summary>
    public Task<PresenceResponse> SkipAsync(string sessionId, string companionId, string kind) =>
        With(sessionId, companionId, here =>
        {
            if (here.Presence.With != null)
            {
                throw new ChatException("Out here, time passes on the road: make camp or find a bed.", "together");
            }

            var now = Clock(here.Presence);

            // Morning is when she is up: later while she is hurt and sleeps more
            var morning = Math.Max(7 * 60, Window(here.Card, Stage(here)).Until);
            var (to, label, about) = kind switch
            {
                TimeSkips.Later => (now + 120, "A while later", "Time passes: an hour or two later. {{char}} has been getting on with things meanwhile."),
                TimeSkips.Evening => (StoryClock.Next(now + 60, 19 * 60), "That evening", "Time passes: it is evening now."),
                TimeSkips.Morning => (StoryClock.Next(now + 60, morning), "The next morning", "The night passes: it is the next morning, and both of them have slept."),
                _ => throw new ChatException("That isn't a way time passes.", "skip_kind"),
            };
            var wasResting = here.Presence.State == PresenceStates.Resting;
            here.Presence.Clock = to;

            // A night in their own bed (at home, off the road): the road's tiredness is gone
            if (kind == TimeSkips.Morning && here.Scope.Data.Travel is { At: null, Road: null } travel)
            {
                travel.Fatigue = 0;
            }

            Arrive(here.Card, here.Presence, Stage(here));
            var resting = here.Presence.State == PresenceStates.Resting;
            about += $" It is now {StoryClock.Words(StoryClock.Part(to))}, {StoryClock.Time(to)}."
                     + (resting ? " {{char}} is asleep." : wasResting ? " {{char}} is awake again." : "");
            var note = Divider(here.Scope, here.Companion, to, label, about, quiet: false);
            Deliver(here.Scope, here.Companion);
            here.Presence.LastRaid = null;
            here.Presence.Trip.Clear();
            here.Presence.Roads.Clear();
            Changed(here);
            return note;
        });

    /// <summary>
    /// The player tells her about the trip home in one go: the raid in brief and every job and piece of
    /// hideout work held since. One card in her chat, which she answers once. No time passes.
    /// </summary>
    public Task<PresenceResponse> DebriefAsync(string sessionId, string companionId) =>
        With(sessionId, companionId, here =>
        {
            var presence = here.Presence;
            if (presence.State == PresenceStates.Resting)
            {
                throw new ChatException($"{FirstName(here)} is asleep.", "resting");
            }

            if (presence.Held.Count == 0 && presence.HeldHideout.Count == 0 && presence.Trip.Count < 2 && presence.Roads.Count == 0)
            {
                throw new ChatException("There is nothing to tell her.", "nothing_to_tell");
            }

            var shown = new List<string>();
            var jobs = new List<string>();
            var work = new List<string>();
            var legs = (presence.Trip.Count > 0 ? presence.Trip : presence.LastRaid != null ? [presence.LastRaid] : [])
                .Select(id => here.Scope.Data.Raids.FirstOrDefault(r => r.Id == id))
                .OfType<RaidReport>()
                .ToList();
            foreach (var leg in legs)
            {
                shown.Add($"{(leg.Map.Length > 0 ? leg.Map : "The raid")}: how it went");
            }

            foreach (var road in presence.Roads)
            {
                shown.Add(road.Shown);
            }

            foreach (var held in presence.Held.OrderBy(n => n.CreatedAt))
            {
                if (TaskLine().Match(held.Text) is { Success: true } task)
                {
                    shown.Add($"{task.Groups[1].Value} — {task.Groups[2].Value}");
                    jobs.Add($"{task.Groups[1].Value}'s \"{task.Groups[2].Value}\"");
                }
                else if (held.Text.StartsWith("Hideout: ", StringComparison.Ordinal))
                {
                    var what = held.Text["Hideout: ".Length..].TrimEnd('.');
                    shown.Add($"Hideout — {what}");
                    work.Add($"the {what}");
                }
                else
                {
                    shown.Add(held.Text.TrimEnd('.'));
                    work.Add(held.Text.TrimEnd('.'));
                }
            }

            var about = "{{user}} sits down and tells {{char}} about the trip.";
            if (legs.Count == 1)
            {
                about += $" The raid, as {{{{user}}}} tells it: {PromptBuilder.Seen(legs[0], told: true)}";
            }
            else if (legs.Count > 1)
            {
                about += $" The trip, raid by raid, as {{{{user}}}} tells it: "
                         + string.Join(" ", legs.Select((leg, i) => $"{i + 1}. {PromptBuilder.Seen(leg, told: true)}"));
            }

            if (presence.Roads.Count > 0)
            {
                about += " On the road between places: " + string.Join(" ", presence.Roads.Select(r => r.Told));
            }

            if (jobs.Count > 0)
            {
                about += $" Jobs settled with the traders on the way home: {string.Join(", ", jobs)}.";
            }

            if (work.Count > 0)
            {
                about += $" Work finished on the hideout: {string.Join(", ", work)}.";
            }

            var note = new ChatMessage
            {
                Id = Guid.NewGuid().ToString("N"),
                Role = ChatRoles.Event,
                Text = "You told her about the trip home.\n" + string.Join("\n", shown),
                About = about,
                Debrief = true,
                CreatedAt = Now(),
            };
            here.Scope.Chat(here.Companion.Id).Messages.Add(note);
            here.Scope.MarkChatDirty(here.Companion.Id);

            presence.Held.Clear();
            QueueScenes(here.Scope, presence, presence.HeldHideout.ToList());
            presence.LastRaid = null;
            presence.Trip.Clear();
            presence.Roads.Clear();
            Changed(here);
            return note;
        });

    // As QuestReportService writes it: "Task completed for <trader>: <task>."
    [GeneratedRegex(@"^Task completed for (.+?): (.+)\.$")]
    private static partial Regex TaskLine();

    // ---------- the story clock ----------

    /// <summary>Where the story clock stands for this character, starting it on a save that has none.</summary>
    public long ClockOf(CompanionStore.ProfileScope scope, Companion companion) =>
        companion.BuiltIn == null ? StoryClock.Start : Clock(Of(scope, companion.BuiltIn));

    /// <summary>Talk takes time: a couple of minutes per exchange. No divider.</summary>
    public void Advance(CompanionStore.ProfileScope scope, Companion companion, int minutes)
    {
        if (companion.BuiltIn == null)
        {
            return;
        }

        var presence = Of(scope, companion.BuiltIn);
        presence.Clock = Clock(presence) + minutes;
        if (characters.Get(companion.BuiltIn) is { } card)
        {
            Touch(card, presence, companion.StoryStage);
        }

        scope.MarkDataDirty();
    }

    /// <summary>
    /// A scene is about to start: the first meeting gets the first page of the diary ("Day 1 · 18:00"),
    /// and a scene set at a time of day ("tonight") waits for it, the clock moving forward with a divider.
    /// </summary>
    public void BeforeScene(CompanionStore.ProfileScope scope, Companion companion, StoryScene scene)
    {
        if (companion.BuiltIn == null || characters.Get(companion.BuiltIn) is not { } card)
        {
            return;
        }

        var presence = Of(scope, companion.BuiltIn);
        var now = Clock(presence);
        if (scene.Trigger.On == SceneTriggers.FirstMeeting && !scope.Chat(companion.Id).Messages.Any(m => m.Divider == true))
        {
            Divider(scope, companion, now, null, $"It is {StoryClock.Words(StoryClock.Part(now))}, {StoryClock.Time(now)}.", quiet: true);
        }

        if (DayParts.IsPart(scene.At) && StoryClock.Into(now, scene.At!) is var then && then != now)
        {
            presence.Clock = then;
            Touch(card, presence, companion.StoryStage);
            Divider(scope, companion, then, null, $"Later: it is now {StoryClock.Words(scene.At!)}, {StoryClock.Time(then)}.", quiet: true);
            scope.MarkDataDirty();
        }
    }

    /// <summary>
    /// The raid that is starting: the game's own time of day in it, which is when the player gets there from
    /// home. Away (travel) the player is already there, so the raid starts as soon as they are ready.
    /// </summary>
    public void RaidStarted(MongoId sessionId, string? location, string? timeVariant, bool away = false)
    {
        try
        {
            var minute = string.Equals(location, "factory4_day", StringComparison.OrdinalIgnoreCase) ? 13 * 60
                : string.Equals(location, "factory4_night", StringComparison.OrdinalIgnoreCase) ? 60
                : InRaidMinute(string.Equals(timeVariant, "PAST", StringComparison.OrdinalIgnoreCase));
            store.WithProfileAsync(sessionId.ToString(), scope =>
            {
                if (scope.Data.Companions.FirstOrDefault(c => c.BuiltIn != null) is { } story)
                {
                    var presence = Of(scope, story.BuiltIn!);
                    presence.RaidAt = minute;
                    presence.RaidAway = away;
                    presence.RaidStartedAt = Now();
                    scope.MarkDataDirty();
                }
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not note the raid's time of day: {ex.Message}");
        }
    }

    /// <summary>
    /// The raid is over: the clock moves to when the player is home (the raid's own time of day, its
    /// length and the way back; for a raid started away from home only its length), the report is dated
    /// by it, and a divider goes in her chat. A raid that doesn't end at home (a transit, or with travel on any raid away) isn't a homecoming: the clock
    /// moves and nothing else. News from before the trip started (the last one's, never told) comes in
    /// now; what the player settled on this trip waits for a debrief.
    /// </summary>
    public void RaidEnded(CompanionStore.ProfileScope scope, Companion companion, RaidReport report, TravelStep trip)
    {
        if (companion.BuiltIn == null || characters.Get(companion.BuiltIn) is not { } card)
        {
            // Any other companion hears everything at once, as it always did
            if (trip.Home)
            {
                Deliver(scope, companion);
            }

            return;
        }

        var presence = Of(scope, companion.BuiltIn);
        SyncTrip(scope, card, presence, companion.StoryStage);
        var now = Clock(presence);
        var minutes = Math.Max(1, report.Minutes);
        var home = presence.RaidAway ? now + 30 + minutes
            : presence.RaidAt is { } at ? StoryClock.Next(now + 30, at) + minutes + 45
            : now + minutes + 120;
        presence.RaidAt = null;
        presence.RaidAway = false;
        presence.Clock = home;
        report.StoryAt = home;
        scope.MarkDataDirty();
        if (!trip.Home)
        {
            // With travel on, the player is away and she keeps her own hours at the hideout meanwhile
            // (asleep in the night, up and at work by day), which is what the radio finds
            if (trip.Enabled)
            {
                Arrive(card, presence, companion.StoryStage);
                Refresh(scope, companion);
            }
            else
            {
                Touch(card, presence, companion.StoryStage);
            }

            return;
        }

        Arrive(card, presence, companion.StoryStage);
        if (report.Along is { Withdrew: false } && report.Ending is RaidEndings.Survived or RaidEndings.RunThrough or RaidEndings.Left)
        {
            // They walked out of the raid and in through the door together
            HomeWithYou(card, presence, companion.StoryStage, report.Map);
        }

        Divider(scope, companion, home, null,
            $"Later: it is now {StoryClock.Words(StoryClock.Part(home))}, {StoryClock.Time(home)}."
            + (presence.State == PresenceStates.Resting ? " {{char}} went to bed while {{user}} was out and is asleep." : ""),
            quiet: true);
        Deliver(scope, companion, before: trip.TripStartedAt ?? presence.RaidStartedAt);

        // A Scav run was one of Fence's men, not the player: nothing of it to tell in a debrief, and a
        // raid of their own still untold stays to be told
        if (!report.AsScav)
        {
            // What she was there for herself (raids she came on, roads walked together) isn't told back to her
            presence.LastRaid = report.Along == null ? report.Id : null;
            presence.Trip = Untold(scope, trip.Legs);
            presence.Roads = trip.Roads.Where(r => r.WithHer != true).ToList();
        }

        Refresh(scope, companion);
    }

    /// <summary>
    /// A road has ended: the clock moves by the walk. Away, she keeps her own hours meanwhile. Home, it is
    /// a homecoming as a raid's is (held news from before the trip, the trip kept for a debrief), with a
    /// note in her chat that the player walked in, which she answers.
    /// </summary>
    public void RoadEnded(CompanionStore.ProfileScope scope, Companion companion, TravelStep trip, int minutes, string fromName)
    {
        if (companion.BuiltIn == null || characters.Get(companion.BuiltIn) is not { } card)
        {
            if (trip.Home)
            {
                Deliver(scope, companion);
            }

            return;
        }

        var presence = Of(scope, companion.BuiltIn);
        SyncTrip(scope, card, presence, companion.StoryStage);
        var home = Clock(presence) + Math.Max(1, minutes);
        presence.Clock = home;
        scope.MarkDataDirty();
        Arrive(card, presence, companion.StoryStage);
        if (!trip.Home)
        {
            Refresh(scope, companion);
            return;
        }

        if (trip.WithHer)
        {
            HomeWithYou(card, presence, companion.StoryStage, fromName);
        }

        Divider(scope, companion, home, null,
            $"Later: it is now {StoryClock.Words(StoryClock.Part(home))}, {StoryClock.Time(home)}."
            + (presence.State == PresenceStates.Resting ? " {{char}} went to bed while {{user}} was out and is asleep." : ""),
            quiet: true);
        Deliver(scope, companion, before: trip.TripStartedAt ?? presence.RaidStartedAt);
        presence.Trip = Untold(scope, trip.Legs);
        presence.LastRaid = presence.Trip.LastOrDefault();
        presence.Roads = trip.Roads.Where(r => r.WithHer != true).ToList();

        var raids = trip.Legs.Count switch { 0 => "", 1 => ", after one raid away", var n => $", after a trip of {n} raids" };
        scope.Chat(companion.Id).Messages.Add(new ChatMessage
        {
            Id = Guid.NewGuid().ToString("N"),
            Role = ChatRoles.Event,
            Text = trip.WithHer ? $"You and {card.Name.Split(' ')[0]} walked home from {fromName}." : $"You walked home from {fromName}.",
            About = trip.WithHer
                ? $"{{{{user}}}} and {{{{char}}}} have just come in through the door together, on foot from {fromName}, at the end of a trip they made side by side{raids}."
                  + " {{char}} walked every road of it and was there for every raid: nothing about it needs telling her, and this is no homecoming to greet. They are home."
                : $"{{{{user}}}} has just walked in through the door, on foot from {fromName}{raids}. Nothing more is known yet: they can tell it in their own time.",
            CreatedAt = Now(),
        });
        scope.MarkChatDirty(companion.Id);
        Refresh(scope, companion);
    }

    // ---------- what the rest of the mod asks ----------

    /// <summary>True while the character is asleep: nothing may start or speak for her.</summary>
    public bool IsResting(CompanionStore.ProfileScope scope, Companion companion) =>
        companion.BuiltIn != null
        && scope.Data.Presence.TryGetValue(companion.BuiltIn, out var presence)
        && presence.State == PresenceStates.Resting;

    /// <summary>
    /// A note about something the player did while out. With a story character it waits for the next
    /// homecoming; with any other companion it goes in the chat at once, as it always did.
    /// </summary>
    public void Hold(CompanionStore.ProfileScope scope, Companion active, ChatMessage note)
    {
        if (active.BuiltIn == null)
        {
            scope.Chat(active.Id).Messages.Add(note);
            scope.MarkChatDirty(active.Id);
            return;
        }

        Of(scope, active.BuiltIn).Held.Add(note);
        scope.MarkDataDirty();
    }

    /// <summary>A hideout level was reached: its scene is lined up with the rest of the news, not now.</summary>
    public void HoldHideout(CompanionStore.ProfileScope scope, HideoutAreas area, int level)
    {
        var story = scope.Data.Companions.FirstOrDefault(c => c.BuiltIn != null);
        if (story == null)
        {
            scenes.QueueForHideout(scope, area, level);
            return;
        }

        Of(scope, story.BuiltIn!).HeldHideout.Add(new HeldUpgrade { Area = area.ToString(), Level = level, At = Now() });
        scope.MarkDataDirty();
    }

    /// <summary>
    /// The player is home: the held notes go into her chat in the order things happened, and the scenes
    /// of the hideout levels reached meanwhile are lined up. Only what happened by <paramref name="before"/>
    /// (real unix time) when it is given. Whether she is awake is her hours' business (<see cref="Arrive"/>).
    /// </summary>
    public void Deliver(CompanionStore.ProfileScope scope, Companion companion, long? before = null)
    {
        if (companion.BuiltIn == null || !scope.Data.Presence.TryGetValue(companion.BuiltIn, out var presence))
        {
            return;
        }

        var notes = presence.Held.Where(n => before == null || n.CreatedAt <= before).OrderBy(n => n.CreatedAt).ToList();
        if (notes.Count > 0)
        {
            scope.Chat(companion.Id).Messages.AddRange(notes);
            scope.MarkChatDirty(companion.Id);
            presence.Held.RemoveAll(notes.Contains);
        }

        QueueScenes(scope, presence, presence.HeldHideout.Where(h => before == null || h.At <= before).ToList());
        scope.MarkDataDirty();
    }

    /// <summary>A scene is about the area as it stands at its own level: one already built past isn't played.</summary>
    private void QueueScenes(CompanionStore.ProfileScope scope, Presence presence, List<HeldUpgrade> upgrades)
    {
        var levels = AreaLevels(scope.ProfileId);
        foreach (var held in upgrades)
        {
            if (Enum.TryParse<HideoutAreas>(held.Area, true, out var area) && levels.GetValueOrDefault(area) == held.Level)
            {
                scenes.QueueForHideout(scope, area, held.Level);
            }
        }

        presence.HeldHideout.RemoveAll(upgrades.Contains);
    }

    /// <summary>
    /// She was asked out on a loot run: she can't be at a workbench and out at once. Returns the area
    /// she left, or null when she wasn't working.
    /// </summary>
    public string? StopForRun(CompanionStore.ProfileScope scope, Companion companion)
    {
        if (companion.BuiltIn == null || !scope.Data.Presence.TryGetValue(companion.BuiltIn, out var presence))
        {
            return null;
        }

        // Asleep on her own hours, she would have gone back to it in the morning: not now
        if (presence.ResumeArea != null)
        {
            var resumed = AreaName(presence.ResumeArea);
            presence.ResumeArea = null;
            scope.MarkDataDirty();
            return resumed;
        }

        if (presence.State != PresenceStates.Working)
        {
            return null;
        }

        var name = AreaName(presence.Area);
        StopWork(presence);
        scope.MarkDataDirty();
        Refresh(scope, companion);
        return name;
    }

    /// <summary>What the model is told about the time of day and what she is doing. Never the day number.</summary>
    public string Describe(CompanionStore.ProfileScope scope, Companion companion, bool radio = false)
    {
        if (companion.BuiltIn == null || characters.Get(companion.BuiltIn) is not { } card)
        {
            return "";
        }

        var presence = Of(scope, companion.BuiltIn);
        SyncTrip(scope, card, presence, companion.StoryStage);
        if (Touch(card, presence, companion.StoryStage))
        {
            scope.MarkDataDirty();
        }

        var now = Clock(presence);
        var time = $"It is {StoryClock.Words(StoryClock.Part(now))}, {StoryClock.Time(now)}.";
        var doing = presence.State switch
        {
            PresenceStates.Resting =>
                "{{char}} is asleep" + (presence.OwnHours ? ", gone to bed for the night" : ": {{user}} let {{char}} sleep") +
                ", and nothing has woken {{char}} since. Whatever {{user}} says or does now, {{char}} does not wake up and does not answer in words: at most {{char}} stirs, mumbles something half-formed, turns over or settles again. Write only that, in a line or two, and never have {{char}} wake.",
            _ when presence.CameHome != null =>
                $"{{{{char}}}} has just come in through the door with {{{{user}}}}, home together from {presence.CameHome}: she was with {{{{user}}}} the whole way and is only now getting her kit off."
                + (presence.State == PresenceStates.Working && presence.Area != null ? $" The {AreaName(presence.Area)} can wait a few minutes." : ""),
            PresenceStates.Working when presence.Area != null =>
                $"{{{{char}}}} is at the {AreaName(presence.Area)}, working: {presence.Line}. {{{{char}}}} can talk while working and keeps at it.",
            _ when presence.With != null =>
                $"{{{{char}}}} is away from the hideout with {{{{user}}}}, {presence.With}, in person: the two of them are together, not on the radio.",
            _ when presence.Line.Length > 0 => radio
                ? $"Until {{{{user}}}} called on the radio, {{{{char}}}} was {presence.Line}."
                : $"Until {{{{user}}}} turned up, {{{{char}}}} was {presence.Line}.",
            _ => "",
        };
        if (Low(scope, companion) is { } low)
        {
            // Told as it looks, never what is behind it: at the first stages the model doesn't know that yet
            doing = (radio ? "Until {{user}} called on the radio" : "Until {{user}} turned up") + $", {{{{char}}}} was {low.Trigger.Line}."
                    + " {{char}} is having a bad day: the last weeks have caught up with her. She hasn't said so and doesn't start on it by herself. It shows: she is slower, quieter, loses the thread, and forgets to be dry about things. If {{user}} notices or is kind about it, she lets them, a little.";
        }

        if (presence.State != PresenceStates.Resting && StoryClock.Asleep(now, Window(card, companion.StoryStage)))
        {
            doing += " At this hour {{char}} would normally be asleep, and it shows.";
        }

        return $"{time} {doing}".Trim();
    }

    /// <summary>How much faster crafts in <paramref name="area"/> run for this profile right now. 1 when she isn't working there.</summary>
    public double CraftSpeed(string profileId, HideoutAreas? area) =>
        area != null && _crafting.TryGetValue(CompanionStore.SafeId(profileId), out var work) && work.Area == area ? work.Speed : 1;

    /// <summary>At game start: what her work speeds up is known before the server catches up the hideout's timers.</summary>
    public void Load(MongoId sessionId)
    {
        try
        {
            store.WithProfileAsync(sessionId.ToString(), scope =>
            {
                characters.EnsureSeeded(scope);
                if (scope.Data.Companions.FirstOrDefault(c => c.BuiltIn != null) is { } story)
                {
                    Refresh(scope, story);
                }
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not read what she is doing: {ex.Message}");
        }
    }

    // ---------- inside ----------

    private Task<PresenceResponse> With(string sessionId, string companionId, Func<Here, ChatMessage?> act) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            // No id: the story character (the game client asks so, for its craft timers)
            var companion = (companionId.Length == 0 ? scope.Data.Companions.FirstOrDefault(c => c.BuiltIn != null) : scope.Find(companionId))
                            ?? throw new CompanionNotFoundException();
            var card = characters.Get(companion.BuiltIn);
            if (card == null)
            {
                return new PresenceResponse();
            }

            var here = new Here(scope, sessionId, companion, card, Of(scope, card.Id));
            SyncTrip(scope, card, here.Presence, companion.StoryStage);
            var message = act(here);
            Refresh(scope, companion);
            return State(here, message);
        });

    private PresenceResponse State(Here here, ChatMessage? message)
    {
        var presence = here.Presence;
        var working = presence.State == PresenceStates.Working && presence.Area != null;
        HideoutAreas? area = working && Enum.TryParse<HideoutAreas>(presence.Area, true, out var parsed) ? parsed : null;
        var speed = CraftSpeed(here.Scope.ProfileId, area);
        if (Touch(here.Card, presence, Stage(here)))
        {
            here.Scope.MarkDataDirty();
        }

        // On a bad day she isn't found at her work (what she has set going there keeps its speed)
        var low = AtHome(here) ? LowToday(here) : null;
        working = working && low == null;
        var now = Clock(presence);
        var window = Window(here.Card, Stage(here));
        return new PresenceResponse
        {
            Available = true,
            Day = StoryClock.DayNumber(now),
            Time = StoryClock.Time(now),
            PartOfDay = StoryClock.Part(now),
            SleepFrom = StoryClock.TimeOfDay(window.From),
            SleepUntil = StoryClock.TimeOfDay(window.Until),
            IdleLine = low?.Trigger.Line ?? (presence.State == PresenceStates.Awake && presence.Line.Length > 0 ? presence.Line : null),
            CatLine = cat.Line(here.Scope, here.Companion, presence),
            State = low != null ? PresenceStates.Awake : presence.State,
            Area = working ? presence.Area : null,
            AreaName = working ? AreaName(presence.Area) : null,
            Line = working ? presence.Line : null,
            Held = presence.Held.Count,
            Debriefable = presence.State != PresenceStates.Resting && (presence.Held.Count > 0 || presence.HeldHideout.Count > 0 || presence.Trip.Count > 1 || presence.Roads.Count > 0),
            Asks = AtHome(here) && presence.State != PresenceStates.Resting
                ? (low == null ? [] : new[] { low }).Concat(scenes.ToAsk(here.Scope, here.Companion)).Select(s => new SceneChoiceView { Id = s.Id, Text = s.Trigger.Label }).ToList()
                : [],
            Evening = AtHome(here) && low == null && Evening(here.Scope, here.Companion) is { } evening
                ? new SceneChoiceView { Id = evening.Id, Text = "Spend the evening with her" }
                : null,
            WorkEnabled = config.EnableHerWork && here.Card.Work is { Areas.Count: > 0 },
            Areas = config.EnableHerWork ? Areas(here) : [],
            CraftArea = speed > 1 && area != null ? (int)area.Value : -1,
            CraftSpeed = speed,
            Body = Body(here),
            Message = message,
        };
    }

    /// <summary>The first stage of her story at which she is on her feet for longer than it takes to change a dressing.</summary>
    private const int OnHerFeet = 1;

    /// <summary>
    /// How she looks in the hideout and where she is, or null when she isn't to be found there. Her own head when it is
    /// installed, otherwise the card's stand-in under its mask; the clothes she has on now.
    /// </summary>
    private HideoutBodyView? Body(Here here)
    {
        if (!config.EnableHideoutRhea || here.Card.Appearance is not { } look
            || (!config.DebugHideoutRhea && (!AtHome(here) || Stage(here) < OnHerFeet)))
        {
            return null;
        }

        // Asleep she is in her bed, once there is one we have a place for; until then she is nowhere to be seen
        var asleep = here.Presence.State == PresenceStates.Resting;
        var stand = here.Card.Work?.StandAt(DoingAt(here), DoingLine(here), asleep, here.Presence.Built);
        if (config.DebugHideoutPlace.Length > 0 && !asleep && here.Card.Work?.Tour(config.DebugHideoutPlace, here.Presence.Built) is { Count: > 0 } tour)
        {
            stand = tour[_tour % tour.Count];
        }

        if (asleep && stand == null)
        {
            if (!config.DebugHideoutRhea)
            {
                return null;
            }

            stand = here.Card.Work?.Usual;
        }

        var own = Known(look.Head);
        var head = own ? look.Head : look.StandIn?.Head;
        var worn = wardrobe.Worn(here.Scope, here.Companion, here.Card);
        var (body, hands, feet) = (worn.Top?.Body ?? look.Body, worn.Top?.Hands ?? look.Hands, worn.Bottom?.Feet ?? look.Feet);
        if (!Known(head) || !Known(body) || !Known(hands) || !Known(feet))
        {
            return null;
        }

        return new HideoutBodyView
        {
            CompanionId = here.Companion.Id,
            Name = here.Companion.Name.Split(' ')[0],
            Trader = here.Card.TraderId ?? "",
            Head = head!,
            Body = body,
            Hands = hands,
            Feet = feet,
            FaceCover = own ? null : Item(look.StandIn?.FaceCover),
            Headwear = own ? null : Item(look.StandIn?.Headwear),
            Stand = stand,
        };
    }

    /// <summary>The hideout area what she is doing belongs to: where she works, or the one her line is about. Null for neither, and on a bad day.</summary>
    private string? DoingAt(Here here)
    {
        var presence = here.Presence;
        if (LowToday(here) != null)
        {
            return null;
        }

        if (presence.State == PresenceStates.Working)
        {
            return presence.Area;
        }

        var part = StoryClock.Part(Clock(presence));
        return here.Card.Work?.Home.FirstOrDefault(h => h.Holds(presence.Built, Stage(here))
            && h.Lines.GetValueOrDefault(part)?.Any(l => l.Trim() == presence.Line) == true)?.Area;
    }

    /// <summary>What the chat bar says she is doing, a bad day's line included. Null while she works (the area says where she is).</summary>
    private string? DoingLine(Here here) =>
        LowToday(here) is { } low ? low.Trigger.Line
        : here.Presence.State == PresenceStates.Working ? null : here.Presence.Line;

    private bool Known(string? part) => MongoId.IsValidMongoId(part ?? "") && templates.Customization.ContainsKey(part!);

    private string? Item(string? tpl) => MongoId.IsValidMongoId(tpl ?? "") && templates.Items.ContainsKey(tpl!) ? tpl : null;

    /// <summary>The evening the player can spend with her now: it is evening, she is up, and they haven't had one today. Null otherwise.</summary>
    public StoryScene? Evening(CompanionStore.ProfileScope scope, Companion companion)
    {
        if (companion.BuiltIn == null)
        {
            return null;
        }

        var presence = Of(scope, companion.BuiltIn);
        var now = Clock(presence);
        return presence.State != PresenceStates.Resting && presence.EveningDay != StoryClock.DayNumber(now)
               && StoryClock.Part(now) is DayParts.Evening or DayParts.LateEvening
            ? scenes.NextEvening(scope, companion, presence.Built)
            : null;
    }

    /// <summary>Days between two bad days (one that belongs to a weekday doesn't wait for it).</summary>
    private const int LowEvery = 4;

    /// <summary>
    /// Whether she is having a bad day at home, asked once a story day: from Day 2 on, some days after the last one. Nobody
    /// is told but by what she is doing. It passes with the day, and is offered again another time if nobody came.
    /// </summary>
    private StoryScene? LowToday(Here here)
    {
        var presence = here.Presence;
        var day = StoryClock.DayNumber(Clock(presence));
        if (presence.State == PresenceStates.Resting || presence.With != null || presence.CameHome != null)
        {
            return null;
        }

        if (presence.LowAsked != day)
        {
            presence.LowAsked = day;
            presence.Low = day < 2 ? null
                : scenes.NextLow(here.Scope, here.Companion, StoryClock.Weekday(Clock(presence)), presence.LowDay is { } last && day - last < LowEvery)?.Id;
            if (presence.Low != null)
            {
                presence.LowDay = day;
            }

            here.Scope.MarkDataDirty();
        }

        return Low(here.Scope, here.Companion);
    }

    /// <summary>The bad day she is having right now, awake and at home; null when she isn't.</summary>
    public StoryScene? Low(CompanionStore.ProfileScope scope, Companion companion)
    {
        if (companion.BuiltIn == null || characters.Get(companion.BuiltIn) is not { } card)
        {
            return null;
        }

        var presence = Of(scope, companion.BuiltIn);
        return presence.Low != null && presence.State != PresenceStates.Resting && presence.With == null
               && presence.LowDay == StoryClock.DayNumber(Clock(presence))
               && scope.Data.Story.GetValueOrDefault(card.Id)?.ActiveScene == null
            ? card.Scenes.GetValueOrDefault(presence.Low)
            : null;
    }

    /// <summary>The player went to her: the bad day has had its company.</summary>
    public void WentToHer(CompanionStore.ProfileScope scope, Companion companion)
    {
        Of(scope, companion.BuiltIn!).Low = null;
        scope.MarkDataDirty();
    }

    /// <summary>They spend this evening together: the next one is another day's.</summary>
    public void SpendEvening(CompanionStore.ProfileScope scope, Companion companion)
    {
        var presence = Of(scope, companion.BuiltIn!);
        presence.EveningDay = StoryClock.DayNumber(Clock(presence));
        scope.MarkDataDirty();
    }

    /// <summary>She has fallen asleep, by herself: up again with the next morning or homecoming, like any night.</summary>
    public void FallAsleep(CompanionStore.ProfileScope scope, Companion companion)
    {
        if (companion.BuiltIn == null)
        {
            return;
        }

        var presence = Of(scope, companion.BuiltIn);
        if (presence.State == PresenceStates.Working)
        {
            presence.ResumeArea = presence.Area;
            presence.Area = null;
        }

        presence.State = PresenceStates.Resting;
        presence.OwnHours = true;
        presence.Line = "";
        presence.Since = Now();
        Refresh(scope, companion);
        scope.MarkDataDirty();
    }

    /// <summary>The two of them are both at the hideout: the player isn't away or on a road, with her or without.</summary>
    private bool AtHome(Here here) =>
        here.Presence.With == null && (!config.EnableTravel || here.Scope.Data.Travel is null or { At: null, Road: null });

    /// <summary>Every area she knows that the story has opened, with how much she speeds it up and whether she can go there now.</summary>
    private List<WorkAreaView> Areas(Here here)
    {
        if (here.Card.Work == null)
        {
            return [];
        }

        var levels = AreaLevels(here.SessionId);
        var running = here.Scope.Data.Runs.GetValueOrDefault(here.Card.Id)?.Pending != null;
        var views = new List<WorkAreaView>();
        foreach (var (name, rules) in here.Card.Work.Areas)
        {
            // An area the story hasn't opened yet isn't mentioned at all
            if (!Enum.TryParse<HideoutAreas>(name, true, out var area)
                || (rules.Needs.Length > 0 && !scenes.IsUnlocked(here.Scope, here.Companion, rules.Needs)))
            {
                continue;
            }

            var reason = levels.GetValueOrDefault(area) < 1 ? "Not built yet"
                : running ? "She's going out on a run"
                : null;
            views.Add(new WorkAreaView
            {
                Area = area.ToString(),
                Name = HideoutReportService.AreaName(area),
                Percent = (int)Math.Round(Reduction(here.Scope, here.Companion, here.Card, area) * 100),
                Open = reason == null,
                Reason = reason,
            });
        }

        return views;
    }

    /// <summary>How much less time a craft takes at <paramref name="area"/> while she works there: its base and the boosts earned, up to the cap.</summary>
    private double Reduction(CompanionStore.ProfileScope scope, Companion companion, CharacterCard card, HideoutAreas area)
    {
        var work = card.Work;
        var rules = work?.Areas.FirstOrDefault(a => string.Equals(a.Key, area.ToString(), StringComparison.OrdinalIgnoreCase)).Value;
        if (work == null || rules == null)
        {
            return 0;
        }

        var boosts = work.Boosts
            .Where(b => string.Equals(b.Area, area.ToString(), StringComparison.OrdinalIgnoreCase) && scenes.IsUnlocked(scope, companion, b.Needs))
            .Sum(b => b.Add);
        return Math.Clamp(rules.Base + boosts, 0, Math.Min(work.Cap, 0.9));
    }

    /// <summary>Works out again what the craft patch should speed up for this profile.</summary>
    private void Refresh(CompanionStore.ProfileScope scope, Companion companion)
    {
        var card = characters.Get(companion.BuiltIn);
        if (config.EnableHerWork
            && card != null
            && scope.Data.Presence.TryGetValue(card.Id, out var presence)
            && presence.State == PresenceStates.Working
            && Enum.TryParse<HideoutAreas>(presence.Area, true, out var area)
            && Reduction(scope, companion, card, area) is var reduction and > 0)
        {
            _crafting[scope.ProfileId] = (area, 1 / (1 - reduction));
            return;
        }

        _crafting.TryRemove(scope.ProfileId, out _);
    }

    private static void Changed(Here here)
    {
        here.Presence.CameHome = null;
        here.Presence.Since = Now();
        here.Scope.MarkDataDirty();
    }

    private static void StopWork(Presence presence)
    {
        presence.State = PresenceStates.Awake;
        presence.Area = null;
        presence.Line = "";
        presence.Since = Now();
    }

    /// <summary>A note in her chat: <paramref name="shown"/> for the player, <paramref name="about"/> for the model.</summary>
    private static ChatMessage Note(Here here, string shown, string about, bool quiet)
    {
        var note = new ChatMessage
        {
            Id = Guid.NewGuid().ToString("N"),
            Role = ChatRoles.Event,
            Text = shown,
            About = about,
            Quiet = quiet ? true : null,
            CreatedAt = Now(),
        };
        here.Scope.Chat(here.Companion.Id).Messages.Add(note);
        here.Scope.MarkChatDirty(here.Companion.Id);
        return note;
    }

    /// <summary>The raids of a trip she wasn't on (report ids, in order): those are for the debrief.</summary>
    private static List<string> Untold(CompanionStore.ProfileScope scope, List<string> legs) =>
        legs.Where(id => scope.Data.Raids.FirstOrDefault(r => r.Id == id) is not { Along: not null }).ToList();

    /// <summary>
    /// Keeps <see cref="Presence.With"/> in step with the trip: out with the player (travel on, asked along and
    /// out of the door, the player away or on a road), she stops her hideout work (kept to resume) and is with
    /// them; home again, she goes back to it, and her own hours apply from the next homecoming on.
    /// </summary>
    private void SyncTrip(CompanionStore.ProfileScope scope, CharacterCard card, Presence presence, int stage)
    {
        string? with = null;
        if (TripState.Together(scope, config.EnableTravel, card.Id) && scope.Data.Travel is { } travel)
        {
            string Name(string? place) =>
                place != null && card.Travel?.Places.TryGetValue(place, out var known) == true && known.Name.Length > 0 ? known.Name
                : place ?? "home";
            with = travel.Road is { } road && road.To != road.From ? $"on the road to {Name(road.To)}"
                : travel.Road is { } camp ? $"camped at {Name(camp.To)}"
                : $"at {Name(travel.At)}";
        }

        if (with == presence.With)
        {
            return;
        }

        if (with != null && presence.With == null)
        {
            if (presence.State == PresenceStates.Working)
            {
                presence.ResumeArea = presence.Area;
            }

            presence.State = PresenceStates.Awake;
            presence.Area = null;
            presence.OwnHours = false;
            presence.Since = Now();
        }
        else if (with == null)
        {
            presence.State = presence.ResumeArea != null ? PresenceStates.Working : PresenceStates.Awake;
            presence.Area = presence.ResumeArea;
            presence.ResumeArea = null;
            presence.OwnHours = false;
            presence.Since = Now();
        }

        presence.With = with;
        Touch(card, presence, stage, force: true);
        scope.MarkDataDirty();
    }

    /// <summary>
    /// Picks what she is doing for the part of the day the clock is in: at work, a line of her area's;
    /// otherwise one of her routine's. Only when the part of the day has changed, or <paramref name="force"/>.
    /// Returns true when it picked.
    /// </summary>
    private static bool Touch(CharacterCard card, Presence presence, int stage, bool force = false)
    {
        var part = StoryClock.Part(Clock(presence));

        // A new part of the day, or a new stage of her story (on her feet now), is a new line
        var key = presence.With != null ? $"{part}@{stage}@{presence.With}" : $"{part}@{stage}";
        if (!force && presence.LinePart == key && (presence.Line.Length > 0 || presence.State == PresenceStates.Resting))
        {
            return false;
        }

        presence.LinePart = key;
        presence.CameHome = null;
        if (presence.With != null)
        {
            presence.Line = presence.State == PresenceStates.Resting ? "" : $"with you {presence.With}";
            return true;
        }

        presence.Line = presence.State switch
        {
            PresenceStates.Working => Pick(AreaLines(card, presence.Area, part), presence.Line) ?? "busy",
            PresenceStates.Awake => Pick([.. card.Work?.RoutineAt(stage)?.Lines.GetValueOrDefault(part) ?? [],
                .. (card.Work?.Home ?? []).Where(h => h.Holds(presence.Built, stage)).SelectMany(h => h.Lines.GetValueOrDefault(part) ?? []),
                .. card.Outfits.Where(o => o.Has(presence.Unlocks)).SelectMany(o => o.Lines.GetValueOrDefault(part) ?? [])], presence.Line) ?? "",
            _ => "",
        };
        return true;
    }

    /// <summary>When she sleeps on her own at <paramref name="stage"/> of her story.</summary>
    private static (int From, int Until) Window(CharacterCard card, int stage) =>
        StoryClock.SleepWindow(card.Work?.RoutineAt(stage)?.Sleep);

    private static int Stage(Here here) => here.Companion.StoryStage;

    private static List<string> AreaLines(CharacterCard card, string? area, string part)
    {
        var rules = card.Work?.Areas.FirstOrDefault(a => string.Equals(a.Key, area, StringComparison.OrdinalIgnoreCase)).Value;
        return rules == null ? []
            : rules.At.GetValueOrDefault(part) is { Count: > 0 } atThisHour ? atThisHour
            : rules.Lines;
    }

    /// <summary>One of <paramref name="lines"/>, a different one from <paramref name="not"/> when there is a choice. Null when there are none.</summary>
    private static string? Pick(List<string> lines, string not)
    {
        var usable = lines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToList();
        var choice = usable.Where(l => l != not).ToList();
        return choice.Count > 0 ? choice[Random.Shared.Next(choice.Count)] : usable.FirstOrDefault();
    }

    /// <summary>
    /// The player is home, or time has passed: she keeps her own hours. In the middle of the night she
    /// is asleep (her work waits for the morning); outside it, if she was asleep on her own or because
    /// she was let sleep, she is up, and back at her work if she had some.
    /// </summary>
    private static void Arrive(CharacterCard card, Presence presence, int stage)
    {
        if (presence.With != null)
        {
            // Out with the player: she sleeps when they do, not by her own hours
            Touch(card, presence, stage);
            return;
        }

        if (StoryClock.Asleep(Clock(presence), Window(card, stage)))
        {
            if (presence.State == PresenceStates.Working)
            {
                presence.ResumeArea = presence.Area;
                presence.Area = null;
            }

            if (presence.State != PresenceStates.Resting)
            {
                presence.State = PresenceStates.Resting;
                presence.Since = Now();
            }

            presence.OwnHours = true;
            presence.Line = "";
        }
        else if (presence.State == PresenceStates.Resting)
        {
            WakeUp(card, presence, stage);
        }

        Touch(card, presence, stage);
    }

    /// <summary>
    /// Home with the player: they came in together, so she isn't found asleep or at something she has been
    /// at for hours; she is getting her kit off by the door, until the part of the day changes.
    /// </summary>
    private static void HomeWithYou(CharacterCard card, Presence presence, int stage, string from)
    {
        if (presence.State == PresenceStates.Resting)
        {
            WakeUp(card, presence, stage);
        }

        presence.CameHome = from;
        presence.Line = "just home with you, getting her kit off by the door";
    }

    private static void WakeUp(CharacterCard card, Presence presence, int stage)
    {
        presence.State = presence.ResumeArea != null ? PresenceStates.Working : PresenceStates.Awake;
        presence.Area = presence.ResumeArea;
        presence.ResumeArea = null;
        presence.OwnHours = false;
        presence.Since = Now();
        Touch(card, presence, stage, force: true);
    }

    /// <summary>A rule across her chat with the day and the time, for the player; the time of day only, for the model.</summary>
    private static ChatMessage Divider(CompanionStore.ProfileScope scope, Companion companion, long clock, string? label, string about, bool quiet)
    {
        var note = new ChatMessage
        {
            Id = Guid.NewGuid().ToString("N"),
            Role = ChatRoles.Event,
            Text = $"Day {StoryClock.DayNumber(clock)} · {StoryClock.Time(clock)}" + (label != null ? $" · {label}" : ""),
            About = about,
            Quiet = quiet ? true : null,
            Divider = true,
            CreatedAt = Now(),
        };
        scope.Chat(companion.Id).Messages.Add(note);
        scope.MarkChatDirty(companion.Id);
        return note;
    }

    /// <summary>The game's time of day in a raid starting now, minutes after midnight (the other side of the clock for a "past" raid).</summary>
    private int InRaidMinute(bool past)
    {
        var time = weather.GetInRaidTime();
        var minute = time.Hour * 60 + time.Minute;
        return past ? (minute + 12 * 60) % StoryClock.Day : minute;
    }

    private static long Clock(Presence presence)
    {
        presence.ClockFrom ??= Now();
        return presence.Clock ??= StoryClock.Start;
    }

    private Dictionary<HideoutAreas, int> AreaLevels(string sessionId)
    {
        try
        {
            return (profileHelper.GetPmcProfile(sessionId)?.Hideout?.Areas ?? [])
                .GroupBy(a => a.Type)
                .ToDictionary(g => g.Key, g => g.Max(a => a.Level ?? 0));
        }
        catch
        {
            return [];
        }
    }

    private Presence Of(CompanionStore.ProfileScope scope, string cardId)
    {
        if (!scope.Data.Presence.TryGetValue(cardId, out var presence))
        {
            scope.Data.Presence[cardId] = presence = new Presence();
        }

        presence.Unlocks = scope.Data.Story.GetValueOrDefault(cardId)?.Unlocks ?? [];
        presence.Built = AreaLevels(scope.ProfileId).ToDictionary(a => a.Key.ToString(), a => a.Value, StringComparer.OrdinalIgnoreCase);
        return presence;
    }

    private static string AreaName(string? area) =>
        Enum.TryParse<HideoutAreas>(area, true, out var parsed) ? HideoutReportService.AreaName(parsed) : area ?? "";

    private static string FirstName(Here here) =>
        (here.Companion.Name ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "She";

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
}
