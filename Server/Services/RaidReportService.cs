using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// Records each raid when it ends: a note for the player in the active companion's chat, and the
/// facts a companion is later told the visible part of (they were not there).
/// Fed by <see cref="Patches.EndLocalRaidPatch"/>.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class RaidReportService(
    ISptLogger<RaidReportService> logger,
    CompanionStore store,
    CompanionConfig config,
    CharacterCatalog characters,
    PresenceService presence,
    TravelService travel,
    SceneService scenes,
    ItemHelper itemHelper,
    HandbookHelper handbookHelper,
    ProfileHelper profileHelper)
{
    private const int KeepRaids = 20;

    private static readonly Dictionary<string, string> MapNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bigmap"] = "Customs",
        ["factory4_day"] = "Factory",
        ["factory4_night"] = "Factory (night)",
        ["interchange"] = "Interchange",
        ["laboratory"] = "The Lab",
        ["laboratory_dark"] = "The Lab",
        ["icebreaker"] = "the Icebreaker",
        ["terminal"] = "Terminal",
        ["terminal_ui"] = "Terminal",
        ["lighthouse"] = "Lighthouse",
        ["rezervbase"] = "Reserve",
        ["shoreline"] = "Shoreline",
        ["tarkovstreets"] = "Streets of Tarkov",
        ["woods"] = "Woods",
        ["sandbox"] = "Ground Zero",
        ["sandbox_high"] = "Ground Zero",
        ["labyrinth"] = "The Labyrinth",
    };

    private static readonly Dictionary<string, string> RoleNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["assault"] = "Scav",
        ["cursedAssault"] = "Scav",
        ["marksman"] = "Scav sniper",
        ["crazyAssaultEvent"] = "Scav",
        ["pmcBEAR"] = "BEAR PMC",
        ["pmcUSEC"] = "USEC PMC",
        ["pmcBot"] = "Raider",
        ["exUsec"] = "Rogue",
        ["arenaFighter"] = "Arena fighter",
        ["arenaFighterEvent"] = "Bloodhound",
        ["sectantPriest"] = "Cultist priest",
        ["sectantWarrior"] = "Cultist",
        ["bossKilla"] = "Killa",
        ["bossBully"] = "Reshala",
        ["followerBully"] = "Reshala's guard",
        ["bossGluhar"] = "Glukhar",
        ["bossKojaniy"] = "Shturman",
        ["bossSanitar"] = "Sanitar",
        ["bossTagilla"] = "Tagilla",
        ["bossKnight"] = "Knight",
        ["followerBigPipe"] = "Big Pipe",
        ["followerBirdEye"] = "Birdeye",
        ["bossZryachiy"] = "Zryachiy",
        ["bossBoar"] = "Kaban",
        ["bossKolontay"] = "Kollontay",
        ["bossPartisan"] = "Partisan",
        ["bossTagillaAgro"] = "Tagilla",
        ["bossKillaAgro"] = "Killa",
    };

    /// <summary>A location id as the player knows the map ("bigmap" is Customs).</summary>
    public static string MapName(string locationId) =>
        MapNames.GetValueOrDefault(locationId, string.IsNullOrEmpty(locationId) ? "an unknown map" : locationId);

    /// <summary>
    /// Called from the end-of-raid patch. Never throws: a failure here must not break raid end.
    /// <paramref name="along"/>: the story character's part, when she came on this raid.
    /// </summary>
    public void Record(MongoId sessionId, EndLocalRaidRequestData request, RaidAlong? along = null)
    {
        try
        {
            var report = Build(request);
            if (report == null)
            {
                return;
            }

            if (along != null && !report.AsScav)
            {
                report.Along = along;
                report.Headline = $"{report.Headline} {along.Headline}".Trim();
            }

            _ = store.WithProfileAsync(sessionId.ToString(), scope =>
            {
                characters.EnsureSeeded(scope);
                var data = scope.Data;
                data.Raids.Add(report);
                if (data.Raids.Count > KeepRaids)
                {
                    data.Raids.RemoveRange(0, data.Raids.Count - KeepRaids);
                }

                scope.MarkDataDirty();

                // Where the player is now. With travel on, a raid that ends away from home isn't a
                // homecoming any more than a transit is: the trip goes on.
                var trip = travel.RaidEnded(scope, request, report);

                // The clock moves to when the player is home: what happened while they were out comes
                // first, the raid last. A transit to another map isn't home yet.
                if (scope.Find(data.ActiveCompanionId) is { } home)
                {
                    presence.RaidEnded(scope, home, report, trip);
                }

                // A raid that ended away is the player's record only: she hears of it when they're home. Unless
                // she is out with them: then she was there, or waiting nearby, and has her say in person.
                var quiet = trip.Enabled && !trip.Home && !TripState.Together(scope, config.EnableTravel);
                if (report.AsScav && Unknown(scope, data.ActiveCompanionId) is { } card)
                {
                    // She learns about Fence's Scavs at the door, the first time one comes back with the
                    // bag: that scene is her answer. One who never came back she isn't told about.
                    if (scenes.Reached(scope, card, SceneTriggers.FirstMeeting) && report.Ending is RaidEndings.Survived or RaidEndings.RunThrough)
                    {
                        scenes.QueueFor(scope, card, SceneTriggers.ScavRun);
                    }
                    else
                    {
                        report.Hidden = true;
                    }

                    quiet = true;
                }
                else if (report.AsScav && ScavCaseBuilt(scope.ProfileId))
                {
                    // Once there is a Scav case the man drops the bag in it and goes; the first one still called down
                    report.ViaCase = true;
                }

                if (config.PostRaidChatNote && scope.Find(data.ActiveCompanionId) is { } active)
                {
                    var chat = scope.Chat(active.Id);
                    chat.Messages.Add(new ChatMessage
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Role = ChatRoles.Event,
                        Text = report.Headline,
                        CreatedAt = report.EndedAt,
                        Quiet = quiet ? true : null,
                    });
                    scope.MarkChatDirty(active.Id);
                }
            });

            logger.Info($"[Companions] Raid debrief recorded: {report.Headline}");
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not build raid debrief: {ex.Message}");
        }
    }

    /// <summary>The story character's card when the companion is one whose scene about Scav runs hasn't played or been lined up yet.</summary>
    private CharacterCard? Unknown(CompanionStore.ProfileScope scope, string? companionId) =>
        scope.Find(companionId) is { } companion
        && characters.Get(companion.BuiltIn) is { } card
        && card.Scenes.Values.Any(s => s.Trigger.On == SceneTriggers.ScavRun)
        && !scenes.Reached(scope, card, SceneTriggers.ScavRun, finished: false)
            ? card
            : null;

    private bool ScavCaseBuilt(string profileId)
    {
        try
        {
            return (profileHelper.GetPmcProfile(profileId)?.Hideout?.Areas ?? [])
                .Any(a => a.Type == HideoutAreas.ScavCase && (a.Level ?? 0) > 0);
        }
        catch
        {
            return false;
        }
    }

    private RaidReport? Build(EndLocalRaidRequestData request)
    {
        var results = request.Results;
        if (results == null)
        {
            return null;
        }

        // ServerId looks like "bigmap.Pmc.<...>" (see LocationLifecycleService.EndLocalRaidAsync)
        var serverDetails = (request.ServerId ?? "").Split('.');
        var locationId = serverDetails.Length > 0 ? serverDetails[0] : "";
        var asScav = serverDetails.Length > 1 && !serverDetails[1].Contains("pmc", StringComparison.OrdinalIgnoreCase);
        var map = MapNames.GetValueOrDefault(locationId, string.IsNullOrEmpty(locationId) ? "an unknown map" : locationId);

        var exit = string.IsNullOrWhiteSpace(results.ExitName) ? null : results.ExitName;
        var outcome = results.Result switch
        {
            ExitStatus.SURVIVED => exit != null ? $"survived and extracted at {exit}" : "survived and extracted",
            ExitStatus.RUNNER => "extracted, but so fast it counted as a run-through",
            ExitStatus.TRANSIT => exit != null ? $"transited to another map via {exit}" : "transited to another map",
            ExitStatus.KILLED => "was killed in action",
            ExitStatus.MISSINGINACTION => "went missing in action (didn't extract in time)",
            ExitStatus.LEFT => "left the raid early",
            _ => "came back from the raid",
        };

        var stats = results.Profile?.Stats?.Eft;
        var report = new RaidReport
        {
            Id = Guid.NewGuid().ToString("N"),
            EndedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Map = map,
            AsScav = asScav,
            Ending = results.Result switch
            {
                ExitStatus.SURVIVED => RaidEndings.Survived,
                ExitStatus.RUNNER => RaidEndings.RunThrough,
                ExitStatus.TRANSIT => RaidEndings.Transit,
                ExitStatus.KILLED => RaidEndings.Killed,
                ExitStatus.MISSINGINACTION => RaidEndings.Missing,
                ExitStatus.LEFT => RaidEndings.Left,
                _ => "",
            },
            Outcome = outcome,
            ExitName = exit,
            Minutes = (int)Math.Round((results.PlayTime ?? 0) / 60.0),
            Experience = (int)(stats?.TotalSessionExperience ?? 0),
        };

        foreach (var victim in stats?.Victims ?? [])
        {
            var who = RoleNames.GetValueOrDefault(victim.Role ?? "", victim.Role ?? "someone");
            if (who.Contains("PMC") && !string.IsNullOrWhiteSpace(victim.Name))
            {
                who = $"{who} \"{victim.Name}\"";
            }

            var detail = new List<string>();
            var weapon = ItemName(victim.Weapon);
            if (weapon != null)
            {
                detail.Add($"with {weapon}");
            }

            if (!string.IsNullOrWhiteSpace(victim.BodyPart))
            {
                detail.Add($"{victim.BodyPart.ToLowerInvariant()} shot");
            }

            if (victim.Distance is > 0.0)
            {
                detail.Add($"{Math.Round(victim.Distance.Value)} m");
            }

            report.Kills.Add(detail.Count > 0 ? $"{who} ({string.Join(", ", detail)})" : who);
        }

        if (results.Result is ExitStatus.KILLED && stats?.Aggressor is { } aggressor)
        {
            var killer = RoleNames.GetValueOrDefault(aggressor.Role ?? "", aggressor.Role ?? "");
            if (string.IsNullOrWhiteSpace(killer))
            {
                killer = aggressor.Name ?? "an unknown attacker";
            }
            else if (killer.Contains("PMC") && !string.IsNullOrWhiteSpace(aggressor.Name))
            {
                killer = $"{killer} \"{aggressor.Name}\"";
            }

            var weapon = ItemName(aggressor.WeaponName);
            report.KilledBy = weapon != null ? $"{killer} using {weapon}" : killer;
        }

        // Found-in-raid items on the character after extraction = loot that came home.
        if (results.Result is ExitStatus.SURVIVED or ExitStatus.RUNNER or ExitStatus.TRANSIT)
        {
            var loot = (results.Profile?.Inventory?.Items ?? [])
                .Where(i => i.Upd?.SpawnedInSession == true)
                .Select(i =>
                {
                    var count = Math.Max(1, (int)(i.Upd?.StackObjectsCount ?? 1));
                    double price;
                    try
                    {
                        price = handbookHelper.GetTemplatePrice(i.Template);
                    }
                    catch
                    {
                        price = 0;
                    }

                    return (Tpl: i.Template, Count: count, Value: price * count);
                })
                .ToList();

            report.LootValue = (long)loot.Sum(l => l.Value);
            report.Loot = loot
                .GroupBy(l => l.Tpl)
                .Select(g => (Tpl: g.Key, Count: g.Sum(x => x.Count), Value: g.Sum(x => x.Value)))
                .OrderByDescending(g => g.Value)
                .Take(6)
                .Select(g => g.Count > 1 ? $"{SafeItemName(g.Tpl)} x{g.Count}" : SafeItemName(g.Tpl))
                .ToList();
        }

        var headline = $"{(asScav ? "Scav run" : "Raid")} on {map}: {outcome}";
        if (report.Minutes > 0)
        {
            headline += $" ({report.Minutes} min)";
        }

        if (report.Kills.Count > 0)
        {
            headline += $", {report.Kills.Count} kill{(report.Kills.Count == 1 ? "" : "s")}";
        }

        if (report.KilledBy != null)
        {
            headline += $", killed by {report.KilledBy}";
        }

        report.Headline = headline + ".";
        return report;
    }

    /// <summary>Weapon fields may hold a tpl id or a locale key like "&lt;tpl&gt; ShortName".</summary>
    private string? ItemName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var token = raw.Split(' ')[0];
        return MongoId.IsValidMongoId(token) ? SafeItemName(token) : raw;
    }

    private string SafeItemName(MongoId tpl)
    {
        try
        {
            return itemHelper.GetItemName(tpl);
        }
        catch
        {
            return tpl.ToString();
        }
    }
}
