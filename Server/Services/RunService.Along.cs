using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Bots;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// Taking her along: instead of going out alone she comes on the player's next raid from home, as a
/// friendly bot wearing her own kit. The game client spawns her (Phase 3); here she is asked, her bot
/// profile is made when the raid starts, and what the raid did to her and her kit is applied when it
/// ends. Down means hurt, not dead: she pulls out and is benched, as after a hurt run.
/// </summary>
public partial class RunService
{
    /// <summary>What the game reported about her as the raid ended, by session, until the raid's own end picks it up.</summary>
    private readonly ConcurrentDictionary<string, AlongReportRequest> _alongReports = new();

    /// <summary>The role she is made with: a USEC PMC, every special case keyed on her profile id.</summary>
    private const string AlongRole = "pmcUSEC";

    /// <summary>
    /// The page's view of taking her along, or null when it isn't offered at all: switched off, no rules
    /// for it, no look on her card.
    /// </summary>
    private RunAlongView? AlongView(Run run)
    {
        if (!config.EnableRaidCompanion || run.Rules.Along is not { } along || run.Card.Appearance == null)
        {
            return null;
        }

        var reason = LookMissing(run.Card) ?? AlongLocked(run) ?? (Away(run) ? "She is at the hideout. Ask her when you're home." : null);
        return new RunAlongView { Name = along.Name, Blurb = along.Blurb, Open = reason == null, Reason = reason };
    }

    /// <summary>
    /// Why she doesn't come along yet, or null: she goes out on her own first, until she has done
    /// <c>opensAfter</c> runs or the story reaches <c>orStage</c>, whichever comes first. The reason names no story beat.
    /// </summary>
    private string? AlongLocked(Run run)
    {
        var along = run.Rules.Along;
        if (along == null || config.DebugUnlockRuns || (along.OpensAfter <= 0 && along.OrStage <= 0))
        {
            return null;
        }

        var byRuns = along.OpensAfter > 0 && run.Progress.Count >= along.OpensAfter;
        var byStory = along.OrStage > 0 && run.Companion.StoryStage >= along.OrStage;
        if (byRuns || byStory)
        {
            return null;
        }

        var more = Math.Max(1, along.OpensAfter - run.Progress.Count);
        return along.OpensAfter > 0
            ? $"Not yet: she goes out on her own first. {more} more run{(more == 1 ? "" : "s")}, or further along her story."
            : "Not yet: she goes out on her own first, until further along her story.";
    }

    /// <summary>Asks her to come on the player's next raid. Her answer either way; a refusal changes nothing.</summary>
    private string AskAlong(Run run)
    {
        var view = AlongView(run) ?? throw new ChatException("She doesn't come on raids.", "along_off");
        var kit = kits.Open(run.SessionId, run.Card);
        if (!Unlocked(run) || kit == null)
        {
            throw new ChatException("She isn't going out yet.", "run_locked");
        }

        if (AlongLocked(run) is { } locked)
        {
            throw new ChatException(locked, "along_locked");
        }

        if (!view.Open)
        {
            if (Away(run))
            {
                return run.Rules.Along!.Away;
            }

            throw new ChatException(view.Reason ?? "She can't come.", "along_missing");
        }

        if (Blocker(run, kits.Score(kit, run.Rules)) is { } refusal)
        {
            return refusal;
        }

        SetPending(run, RunKinds.Along, null);
        return Pick(run.Rules.Along!.Ask, Random.Shared);
    }

    /// <summary>
    /// Asked by the game as a raid starts. When she was asked along and can come, her bot: a USEC PMC
    /// made by SPT's own generator, with her name, her look from card.json and her kit under fresh ids.
    /// From then until the raid ends the save knows she is out there.
    /// </summary>
    public Task<AlongProfileResponse> AlongProfileAsync(string sessionId, AlongProfileRequest request) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var card = kits.Owner;
            if (!config.EnableLootRuns || card?.Runs == null)
            {
                return new AlongProfileResponse();
            }

            characters.EnsureSeeded(scope);
            var companion = scope.Data.Companions.FirstOrDefault(c => c.BuiltIn == card.Id);
            if (companion == null || !scope.Data.Runs.TryGetValue(card.Id, out var progress) || progress.Pending != RunKinds.Along)
            {
                return new AlongProfileResponse();
            }

            var run = new Run(scope, sessionId, companion, card, Effective(scope, companion, card.Runs), progress);
            var kit = kits.Open(sessionId, card);
            var reason = request.Scav ? "She comes on your own raids, not on a Scav run. She waits for the next one."
                : AlongView(run) is not { } view ? "Taking her along is switched off."
                : !view.Open ? view.Reason
                : RefusedAlong(run, request.Location) is { } refused ? refused
                : kit == null ? "Her kit isn't in this save."
                : Blocker(run, kits.Score(kit, run.Rules));
            if (reason != null)
            {
                logger.Info($"[Companions] {card.Name} isn't coming on this raid: {reason}");
                return new AlongProfileResponse { Reason = reason };
            }

            var raid = new AlongRaid { Map = request.Location ?? "", At = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
            var bot = MakeBot(run, kit!, raid, request.Location);
            progress.Along = raid;
            scope.MarkDataDirty();
            logger.Info($"[Companions] {card.Name} comes on this raid ({RaidReportService.MapName(raid.Map)}) as bot {raid.BotId}, {raid.Ids.Count} item(s) of her kit"
                + (run.Rules.Along?.LimbHealth > 0 ? $", limbs at {run.Rules.Along.LimbHealth}" : "")
                + (run.Rules.Along?.HeadHealth > 0 ? $", head at {run.Rules.Along.HeadHealth}." : (run.Rules.Along?.LimbHealth > 0 ? " (head as the game has it)." : ".")));
            return new AlongProfileResponse
            {
                Along = true,
                BotId = raid.BotId,
                Nickname = bot.Info?.Nickname,
                Profile = JsonNode.Parse(jsonUtil.Serialize(bot) ?? "null"),
            };
        });

    /// <summary>
    /// Away from home, the player sends her back to the bunker: the trip ends for her, she walks home on her
    /// own and is at the hideout again (a note in her chat, her answer as the page's notice).
    /// </summary>
    public Task<RunsStateResponse> SendHomeAsync(string sessionId, string companionId) =>
        With(sessionId, companionId, SendHome);

    private string SendHome(Run run)
    {
        if (!TripState.Together(run.Scope, config.EnableTravel, run.Card.Id))
        {
            throw new ChatException(Away(run) ? "She is at the hideout already." : "You're home: she is here with you.", "not_away");
        }

        var lines = run.Rules.Along ?? new RunAlong();
        SetPending(run, null, null);
        if (lines.SentHome.Length > 0)
        {
            Note(run, lines.SentHome);
        }

        logger.Info($"[Companions] {run.Card.Name} was sent home from the road; she walks back to the bunker.");
        return lines.GoesHome.Count > 0 ? Pick(lines.GoesHome, Random.Shared) : "Heading back.";
    }

    /// <summary>
    /// A raid starts: one she was still out on never ended (the game was closed or crashed in it), so it is
    /// forgotten, her kit as she left with it. Otherwise the end of this raid would count her as having been on it,
    /// even a Scav run. Whether she comes on this one is asked right after. Never throws.
    /// </summary>
    public void AlongRaidStarts(MongoId sessionId)
    {
        try
        {
            _alongReports.TryRemove(sessionId.ToString(), out _);
            store.WithProfileAsync(sessionId.ToString(), scope =>
            {
                foreach (var (card, progress) in scope.Data.Runs)
                {
                    if (progress.Along is { } left)
                    {
                        progress.Along = null;
                        scope.MarkDataDirty();
                        logger.Info($"[Companions] The raid {card} was on ({RaidReportService.MapName(left.Map)}) never ended; it is forgotten, her kit is as she left with it.");
                    }
                }
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not clear her unfinished raid: {ex.Message}");
        }
    }

    /// <summary>
    /// The game's report on her as the raid ends, sent before the raid's own end. Kept until that end
    /// picks it up; nothing is changed yet.
    /// </summary>
    public OkResponse AlongReport(string sessionId, AlongReportRequest request)
    {
        _alongReports[sessionId] = request;
        logger.Info($"[Companions] Report on her raid: {request.Outcome}, {request.Items?.Count ?? 0} item(s), {request.Kills} kill(s).");
        return new OkResponse();
    }

    /// <summary>
    /// Called from the end-of-raid patch, before the raid is recorded. When she was out there: her kit as
    /// the raid left it, an injury if she went down or came out badly hurt, and her part for the raid's
    /// note. Null when she wasn't on this raid. Never throws: a failure here must not break raid end.
    /// </summary>
    public RaidAlong? AlongEnded(MongoId sessionId)
    {
        try
        {
            var card = kits.Owner;
            _alongReports.TryRemove(sessionId.ToString(), out var posted);
            if (!config.EnableLootRuns || card?.Runs == null)
            {
                return null;
            }

            return store.WithProfileAsync(sessionId.ToString(), scope =>
            {
                characters.EnsureSeeded(scope);
                var companion = scope.Data.Companions.FirstOrDefault(c => c.BuiltIn == card.Id);
                if (companion == null || !scope.Data.Runs.TryGetValue(card.Id, out var progress) || progress.Along is not { } along)
                {
                    return null;
                }

                var run = new Run(scope, sessionId.ToString(), companion, card, Effective(scope, companion, card.Runs), progress);
                return ResolveAlong(run, along, posted);
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not bring her back from the raid: {ex.Message}");
            return null;
        }
    }

    private RaidAlong ResolveAlong(Run run, AlongRaid along, AlongReportRequest? posted)
    {
        var rules = run.Rules;
        var progress = run.Progress;
        var lines = rules.Along ?? new RunAlong();
        progress.Along = null;

        var report = new RunReport { Type = RunKinds.Along, Place = along.Map, At = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Outcome = RunOutcomes.Out };
        var kit = kits.Open(run.SessionId, run.Card);
        var kills = 0;
        var health = 1.0;
        var withdrew = false;
        List<Item>? before = null;
        if (posted != null && posted.BotId == along.BotId && kit != null && posted.Items is { } items)
        {
            before = kit.All;
            if (kits.ReplaceFromRaid(kit, items, along.Equipment, along.Ids, along.Mask))
            {
                kits.Compare(before, kit, report);
            }
            else
            {
                before = null;
                logger.Warning($"[Companions] The report on her raid didn't hold her equipment ({along.Equipment}); her kit is as she left with it.");
            }

            kills = Math.Max(0, posted.Kills);
            withdrew = posted.Outcome == RunOutcomes.Withdrew;
            health = Health(posted.Limbs);
        }
        else
        {
            logger.Warning($"[Companions] Nothing came back from the game about her raid (bot {along.BotId}); her kit is as she left with it.");
        }

        var rng = Random.Shared;
        RunInjuryKind? kind = null;
        if (withdrew)
        {
            report.Outcome = RunOutcomes.Withdrew;
            kind = Weighted(rules.Recovery.Injuries, rng);
            if (kit != null)
            {
                kits.Lose(kit, rules, RunOutcomes.Hurt, "", rng, report);
            }
        }
        else if (health < lines.HurtBelow)
        {
            report.Outcome = RunOutcomes.Hurt;
            kind = rules.Recovery.Injuries.FirstOrDefault(k => k.Id == lines.HurtInjury) ?? rules.Recovery.Injuries.OrderBy(k => k.Points).FirstOrDefault();
        }

        if (before != null && kit != null)
        {
            // What came home in her bag that she didn't go out with: what she searched out, what the player gave her
            kits.Gained(before, kit, report);
        }

        if (report.Outcome != RunOutcomes.Out)
        {
            report.Injury = kind?.Name;
            progress.Injury = new RunInjury { Kind = kind?.Id ?? "", Points = kind?.Points ?? 100 };
        }

        // With travel on she stays with the player for the rest of the trip, unless she went down: then she
        // makes her own way home. Where the raid left the player is settled when it is recorded: home, and the
        // trip (and her asking) ends there (TripState.EndAtHome).
        var stays = config.EnableTravel && !withdrew;
        if (stays)
        {
            progress.AlongOut = true;
            run.Scope.MarkDataDirty();
        }
        else
        {
            SetPending(run, null, null);
        }

        report.Line = Pick(lines.Lines.GetValueOrDefault(report.Outcome) ?? [], rng);
        progress.Last = report;
        progress.Count++;
        run.Scope.MarkDataDirty();

        var name = FirstName(run);
        var benched = progress.Injury is { } injury ? RaidsLeft(run, injury) : 0;
        var how = report.Outcome switch
        {
            RunOutcomes.Withdrew => $"{name} went down out there and pulled out ({report.Injury?.ToLowerInvariant()}); she is benched for about {benched} raids.",
            RunOutcomes.Hurt => $"{name} walked out with you, but hurt ({report.Injury?.ToLowerInvariant()}); she is benched for about {benched} raids.",
            _ => $"{name} walked out with you.",
        };
        var headline = how
                       + (kills > 0 ? $" She put down {kills} herself." : "")
                       + (report.Found.Count > 0 ? $" {(stays ? "Picked up for her kit" : "Brought home in her kit")}: {RunItem.Join(report.Found)}." : "")
                       + (report.Used.Count > 0 ? $" Used from her kit: {RunItem.Join(report.Used)}." : "")
                       + (report.Lost.Count > 0 ? $" Lost from her kit: {RunItem.Join(report.Lost)}." : "");
        logger.Info($"[Companions] Along ({RaidReportService.MapName(along.Map)}): {headline}");
        return new RaidAlong
        {
            Withdrew = withdrew,
            Hurt = report.Outcome == RunOutcomes.Hurt,
            Kills = kills,
            Headline = headline,
            Stays = stays ? true : null,
        };
    }

    /// <summary>Her health at the end, 0 to 1, from the limbs the game reported. 1 when it reported none.</summary>
    private static double Health(List<AlongLimb>? limbs)
    {
        var max = limbs?.Sum(l => Math.Max(0, l.Max)) ?? 0;
        return max <= 0 ? 1 : Math.Clamp(limbs!.Sum(l => Math.Clamp(l.Current, 0, Math.Max(0, l.Max))) / max, 0, 1);
    }

    /// <summary>Her bot: SPT's own USEC PMC, then her name, her look and her kit in place of what it was given.</summary>
    private BotBase MakeBot(Run run, RunKitService.Kit kit, AlongRaid raid, string? location)
    {
        var pmc = profileHelper.GetPmcProfile(run.SessionId);
        var details = new BotGenerationDetails
        {
            IsPmc = true,
            Role = AlongRole,
            RoleLowercase = AlongRole.ToLowerInvariant(),
            Side = "Usec",
            PlayerLevel = pmc?.Info?.Level ?? 1,
            PlayerName = pmc?.Info?.Nickname,
            BotRelativeLevelDeltaMax = 0,
            BotRelativeLevelDeltaMin = 0,
            BotCountToGenerate = 1,
            BotDifficulty = run.Rules.Along?.Difficulty ?? "normal",
            IsPlayerScav = false,
            Location = location,
            GameVersion = "standard",
        };
        var bot = botGenerator.PrepareAndGenerateBot(run.SessionId, details);

        var name = FirstName(run);
        bot.Info!.Nickname = name;
        bot.Info.LowerNickname = name.ToLowerInvariant();
        bot.Info.MainProfileNickname = null;

        var look = run.Card.Appearance!;
        var customization = bot.Customization!;
        var masked = !Known(look.Head);
        customization.Head = Look(masked ? look.StandIn?.Head ?? look.Head : look.Head, customization.Head, "head");
        var clothes = wardrobe.Worn(run.Scope, run.Companion, run.Card);
        customization.Body = Look(clothes.Top?.Body ?? look.Body, customization.Body, "body");
        customization.Hands = Look(clothes.Top?.Hands ?? look.Hands, customization.Hands, "hands");
        customization.Feet = Look(clothes.Bottom?.Feet ?? look.Feet, customization.Feet, "feet");
        customization.Voice = Look(look.Voice, customization.Voice, "voice");

        // Tougher than a PMC: every limb, and the head by its own number (so one stray round to it doesn't take her down)
        var limbHealth = run.Rules.Along?.LimbHealth ?? 0;
        var headHealth = run.Rules.Along?.HeadHealth ?? 0;
        if ((limbHealth > 0 || headHealth > 0) && bot.Health?.BodyParts is { } parts)
        {
            foreach (var (part, health) in parts)
            {
                var set = part == "Head" ? headHealth : limbHealth;
                if (set <= 0 || health?.Health is not { } value)
                    continue;
                value.Current = set;
                value.Maximum = set;
            }
        }

        // What the generator gave her goes; her own kit takes its place, under fresh ids
        var inventory = bot.Inventory!;
        var equipment = inventory.Equipment!.Value.ToString();
        var generated = new HashSet<string>();
        var open = new Queue<string>([equipment]);
        while (open.Count > 0)
        {
            var parent = open.Dequeue();
            foreach (var child in inventory.Items!.Where(i => i.ParentId == parent))
            {
                generated.Add(child.Id.ToString());
                open.Enqueue(child.Id.ToString());
            }
        }

        inventory.Items!.RemoveAll(i => generated.Contains(i.Id.ToString()));
        inventory.Items.AddRange(kits.CopyForRaid(kit, equipment, raid.Ids));
        if (masked)
        {
            Mask(inventory.Items, equipment, "FaceCover", look.StandIn?.FaceCover, raid);
            Mask(inventory.Items, equipment, "Headwear", look.StandIn?.Headwear, raid);
        }

        raid.BotId = bot.Id.ToString() ?? "";
        raid.Equipment = equipment;
        return bot;
    }

    /// <summary>
    /// Without her own head (its bundle isn't in the mod's folder), one of the game's is under a mask: what her kit leaves uncovered is covered for
    /// the raid. Noted by id, so it never comes home in her kit.
    /// </summary>
    private void Mask(List<Item> items, string equipment, string slot, string? tpl, AlongRaid raid)
    {
        if (!MongoId.IsValidMongoId(tpl ?? "") || !templates.Items.ContainsKey(tpl!)
            || items.Any(i => i.ParentId == equipment && i.SlotId == slot))
        {
            return;
        }

        var item = new Item { Id = new MongoId(), Template = tpl!, ParentId = equipment, SlotId = slot };
        items.Add(item);
        (raid.Mask ??= []).Add(item.Id.ToString());
    }

    private bool Known(string? id) => MongoId.IsValidMongoId(id ?? "") && templates.Customization.ContainsKey(id!);

    /// <summary>A customization id from her card when the game has it, else what the generator picked (and a line in the log).</summary>
    private MongoId? Look(string id, MongoId? generated, string part)
    {
        if (Known(id))
        {
            return id;
        }

        logger.Warning($"[Companions] Her {part} {id} isn't in the game's customization; she gets a generated one.");
        return generated;
    }

    /// <summary>What she wears on raids and what else she could, for the page. Null when she has no look for a raid.</summary>
    private RunClothesView? ClothesView(Run run)
    {
        if (run.Card.Appearance is not { } look || run.Card.Outfits.Count == 0)
        {
            return null;
        }

        var worn = wardrobe.Worn(run.Scope, run.Companion, run.Card);
        return new RunClothesView
        {
            Wearing = string.Join(", ", new[] { worn.Top?.Name ?? run.Card.Outfits[0].Name, worn.BottomGiven ? worn.Bottom!.Name : null }.OfType<string>()),
            Head = look.Head,
            Tops = Views(wardrobe.TopsFor(run.Scope, run.SessionId, run.Companion, run.Card), worn.Top),
            Bottoms = Views(wardrobe.BottomsFor(run.SessionId, run.Card), worn.Bottom),
        };

        // One she was given and the player no longer has unlocked is still on her, so it is still in the list
        static List<RunGarmentView> Views(List<WardrobeService.Garment> choices, WardrobeService.Garment? on) =>
            (on == null || choices.Any(g => g.Id == on.Id) ? choices : [.. choices, on])
            .Select(g => new RunGarmentView { Id = g.Id, Name = g.Name, Hers = g.Hers, Worn = g.Id == on?.Id, Body = g.Body, Hands = g.Hands, Feet = g.Feet }).ToList();
    }

    /// <summary>Has her wear something else, from the next raid on (her body is made when a raid loads). Null leaves the top or the trousers as they are.</summary>
    public Task<RunsStateResponse> ClothesAsync(string sessionId, string companionId, string? top, string? bottom) =>
        With(sessionId, companionId, run =>
        {
            if ((top != null && wardrobe.TopsFor(run.Scope, run.SessionId, run.Companion, run.Card).All(g => g.Id != top))
                || (bottom != null && wardrobe.BottomsFor(run.SessionId, run.Card).All(g => g.Id != bottom)))
            {
                throw new ChatException("You don't have that to give her.", "run_clothes");
            }

            var before = wardrobe.Portrait(run.Scope, run.SessionId, run.Companion, run.Card)?.Id;
            if (top != null)
            {
                run.Progress.Top = top;
                run.Progress.Outfit = null;
            }

            run.Progress.Bottom = bottom ?? run.Progress.Bottom;
            if (wardrobe.Portrait(run.Scope, run.SessionId, run.Companion, run.Card)?.Id != before)
            {
                // Her portrait goes with what she wears unless one was picked, so the game fetches it again
                run.Companion.PortraitVersion++;
            }

            run.Scope.MarkDataDirty();
            return null;
        });

    /// <summary>Why her look can't be put on a bot: a part the game doesn't have. Null when it can. The voice falls back quietly.</summary>
    private string? LookMissing(CharacterCard card)
    {
        if (card.Appearance is not { } look)
        {
            return "She has no look for a raid.";
        }

        if (!Known(look.Head) && !Known(look.StandIn?.Head))
        {
            return "Her head isn't installed: put this mod's whole folder back in the server's user/mods.";
        }

        foreach (var (part, id) in new[] { ("body", look.Body), ("hands", look.Hands), ("feet", look.Feet) })
        {
            if (!Known(id))
            {
                return $"Her {part} ({id}) isn't in the game.";
            }
        }

        return null;
    }

    /// <summary>
    /// Her refusal of a raid on a map her runs won't go to (Woods). Travelling with the player she waits for them
    /// instead (her <c>waits</c> line), and once the scene named by <c>refusesUntil</c> has played she comes.
    /// </summary>
    private string? RefusedAlong(Run run, string? location)
    {
        if (Refused(run, location) is not { } refused)
        {
            return null;
        }

        var along = run.Rules.Along;
        if (along != null && along.RefusesUntil.Length > 0
            && run.Scope.Data.Story.TryGetValue(run.Card.Id, out var story) && story.Done.Contains(along.RefusesUntil))
        {
            return null;
        }

        return run.Progress.AlongOut && !string.IsNullOrEmpty(along?.Waits) ? along!.Waits : refused;
    }

    /// <summary>Her refusal when the raid is on a map her runs won't go to (Woods): she stays home and waits for the next raid.</summary>
    private static string? Refused(Run run, string? location) =>
        string.IsNullOrEmpty(location) ? null
        : run.Rules.Places.FirstOrDefault(p => p.Refuses.Length > 0
                                             && (string.Equals(p.Id, location, StringComparison.OrdinalIgnoreCase) || p.Maps.Contains(location, StringComparer.OrdinalIgnoreCase)))?.Refuses;

    /// <summary>
    /// True while the player is away from home or on a road and she is at the hideout, so can't join.
    /// False when she set out from home with them (asked along, then a road): she is with them.
    /// </summary>
    private bool Away(Run run) =>
        config.EnableTravel && !run.Progress.AlongOut
        && run.Scope.Data.Travel is { } travel && (travel.At != null || travel.Road != null);
}
