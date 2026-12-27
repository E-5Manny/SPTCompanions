using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Generators.Bot;
using SPTarkov.Server.Core.Generators.Loot;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Services;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Items;
using SPTarkov.Server.Core.Utils;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// Loot runs. The player asks a story character to go out and look for something; she leaves when
/// the player's next raid starts and is back when it ends, with a haul, with nothing, or hurt. The
/// outcome is decided here from her kit, her loyalty level and the story stage, by the rules in her
/// runs.json. No model is involved, and nothing here moves the story.
/// </summary>
[Injectable(InjectionType.Singleton)]
public partial class RunService(
    ISptLogger<RunService> logger,
    CompanionStore store,
    CompanionConfig config,
    CharacterCatalog characters,
    SceneService scenes,
    PresenceService presence,
    RunKitService kits,
    HideoutReportService hideout,
    ProfileHelper profileHelper,
    HandbookHelper handbook,
    ItemHelper itemHelper,
    ItemFilterService itemFilter,
    LocationTable locations,
    LocationLootGenerator locationLoot,
    RunItemIndex wishable,
    LootGenerator loot,
    MailSendService mail,
    BotGenerator botGenerator,
    JsonUtil jsonUtil,
    TemplateTable templates,
    WardrobeService wardrobe)
{
    private const long MailKeptSeconds = 7 * 24 * 3600;

    /// <summary>How many things the loot generator is asked for, to choose a haul from.</summary>
    private const int HaulCandidates = 60;

    /// <summary>The game's own way of building one thing out of a map's loot table, with its parts, rounds and size.</summary>
    private static readonly MethodInfo? BuildStaticLoot = typeof(LocationLootGenerator)
        .GetMethod("CreateStaticLootItem", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    // What can be found at a place for a kind of run, with its weights: "<place>/<type>" -> items
    private readonly ConcurrentDictionary<string, List<(MongoId Tpl, double Weight)>> _pools = new();

    // Everything that turns up at a place at all, in a container or lying about
    private readonly ConcurrentDictionary<string, HashSet<MongoId>> _found = new();

    // What can be behind a door, with its weights: key pool id -> items
    private readonly ConcurrentDictionary<string, List<(WishItem Item, double Weight)>> _behindDoors = new();

    /// <summary>How many results an item search gives back.</summary>
    private const int SearchResults = 24;

    /// <summary>One character's runs in one save, for the length of a request.</summary>
    /// <summary>A med listed for the player to hand over: what it is worth to her injury, and its name.</summary>
    private sealed record Offer(double Points, string Name);

    /// <summary>What <see cref="MedsAsync"/> last listed, by session and item id.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Offer> _offered = new();

    private sealed record Run(CompanionStore.ProfileScope Scope, string SessionId, Companion Companion, CharacterCard Card, RunRules Rules, RunProgress Progress);

    // ---------- the page ----------

    /// <summary>The page as it is opened. Whatever she last came back with counts as looked at from here on.</summary>
    public Task<RunsStateResponse> StateAsync(string sessionId, string companionId) =>
        With(sessionId, companionId, run =>
        {
            if (run.Progress.Unseen)
            {
                run.Progress.Unseen = false;
                run.Scope.MarkDataDirty();
            }

            return null;
        });

    /// <summary>
    /// Asks her to go to <paramref name="placeId"/> for <paramref name="typeId"/>. She answers either
    /// way; a refusal changes nothing.
    /// </summary>
    public async Task<RunsStateResponse> StartAsync(string sessionId, string companionId, string typeId, string? placeId)
    {
        string? leftWork = null;
        var state = await With(sessionId, companionId, run =>
        {
            if (typeId == RunKinds.Along)
            {
                var said = AskAlong(run);
                if (run.Progress.Pending == RunKinds.Along)
                {
                    leftWork = presence.StopForRun(run.Scope, run.Companion);
                }

                return said;
            }

            var type = run.Rules.Types.FirstOrDefault(t => t.Id == typeId) ?? throw new ChatException("That isn't a run she does.", "run_type");
            var place = Place(run.Rules, placeId) ?? throw new ChatException("That isn't somewhere she goes.", "run_place");
            var kit = kits.Open(run.SessionId, run.Card);
            if (!Unlocked(run) || kit == null)
            {
                throw new ChatException("She isn't going out yet.", "run_locked");
            }

            if (!InStory(run, place))
            {
                throw new ChatException("That isn't somewhere she goes.", "run_place");
            }

            if (place.Refuses.Length > 0)
            {
                return place.Refuses;
            }

            if (Blocker(run, kits.Score(kit, run.Rules)) is { } refusal)
            {
                return refusal;
            }

            if (!Open(run, place))
            {
                return run.Rules.Lines.NotYet;
            }

            SetPending(run, type.Id, place.Id);

            // She can't be at a workbench and out on a run at once
            leftWork = presence.StopForRun(run.Scope, run.Companion);
            return place.Go.Length > 0 ? place.Go : type.Ask;
        });

        return leftWork == null ? state : state with { Notice = $"She stopped work at the {leftWork} to get ready." };
    }

    public Task<RunsStateResponse> CancelAsync(string sessionId, string companionId) =>
        With(sessionId, companionId, run =>
        {
            // Called off while she is out on the road with the player: that is sending her home
            if (TripState.Together(run.Scope, config.EnableTravel, run.Card.Id))
            {
                return SendHome(run);
            }

            SetPending(run, null, null);
            return null;
        });

    /// <summary>Sets her wish list: up to a few named items she keeps an eye out for on every run.</summary>
    public Task<RunsStateResponse> WishAsync(string sessionId, string companionId, List<string> items) =>
        With(sessionId, companionId, run =>
        {
            run.Progress.Wanted = items
                .Select(wishable.Find)
                .Where(i => i != null)
                .Select(i => i!.Tpl.ToString())
                .Distinct()
                .Take(Math.Max(0, run.Rules.Wish.Max))
                .ToList();
            run.Scope.MarkDataDirty();
            return null;
        });

    /// <summary>Items that can go on a wish list, by name.</summary>
    public RunItemSearchResponse SearchItems(string query) =>
        new() { Items = wishable.Search(query, SearchResults).Select(View).ToList() };

    private static RunWishView View(WishItem item) => new() { Tpl = item.Tpl.ToString(), Name = item.Name, Price = (long)Math.Round(item.Price) };

    /// <summary>
    /// What the player could hand her for her injury, from their stash and from her own kit, and what
    /// each would do. Meds cover only a share of an injury; the rest is time. What is listed here is
    /// what <see cref="TreatAsync"/> will take.
    /// </summary>
    public Task<RunMedsResponse> MedsAsync(string sessionId, string companionId) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            var companion = scope.Find(companionId) ?? throw new CompanionNotFoundException();
            var card = characters.Get(companion.BuiltIn);
            if (!config.EnableLootRuns || card?.Runs == null || card.Id != kits.Owner?.Id)
            {
                return new RunMedsResponse();
            }

            var run = new Run(scope, sessionId, companion, card, Effective(scope, companion, card.Runs), Progress(scope, card));
            var injury = run.Progress.Injury ?? throw new ChatException("She isn't hurt.", "run_not_hurt");
            var left = RaidsLeft(run, injury);
            var room = TreatRoom(run, injury);
            foreach (var key in _offered.Keys.Where(k => k.StartsWith(sessionId + "|", StringComparison.Ordinal)).ToList())
            {
                _offered.TryRemove(key, out _);
            }

            if (room <= 0)
            {
                return new RunMedsResponse { RaidsLeft = left, Said = run.Rules.Lines.TreatedEnough };
            }

            var kit = kits.Open(sessionId, card);
            var meds = kit == null ? [] : kits.Meds(sessionId, kit, run.Rules);
            foreach (var med in meds)
            {
                _offered[$"{sessionId}|{med.Item.Id}"] = new Offer(med.Points, kits.Entry(med.Item).Name);
            }

            return new RunMedsResponse
            {
                RaidsLeft = left,
                RaidsByMeds = left - RaidsAfter(run, injury, room),
                Said = meds.Count == 0 ? run.Rules.Lines.NothingToTreat : null,
                Meds = meds
                    .GroupBy(m => (m.Item.Template, m.Left, m.InKit))
                    .OrderByDescending(g => g.First().Points).ThenBy(g => g.Key.InKit)
                    .Select(g =>
                    {
                        var med = g.First();
                        var after = RaidsAfter(run, injury, Math.Min(med.Points, room));
                        return new RunMedView
                        {
                            Id = med.Item.Id.ToString(),
                            Tpl = med.Item.Template.ToString(),
                            Name = kits.Entry(med.Item).Name,
                            Note = kits.Left(med),
                            InKit = med.InKit,
                            Count = g.Count(),
                            Raids = left - after,
                            Fit = after == 0,
                            Over = med.Points > room + 0.5,
                        };
                    })
                    .ToList(),
            };
        });

    /// <summary>
    /// She uses the med the player handed her. The game client has destroyed the item by then, the way
    /// it destroys anything the player discards, so the game's copy of the inventory and the save
    /// never disagree; here it only has to be one that was offered, and gone.
    /// </summary>
    public async Task<RunsStateResponse> TreatAsync(string sessionId, string companionId, string itemId)
    {
        string? notice = null;
        var state = await With(sessionId, companionId, run =>
        {
            var injury = run.Progress.Injury ?? throw new ChatException("She isn't hurt.", "run_not_hurt");
            var room = TreatRoom(run, injury);
            if (room <= 0)
            {
                return run.Rules.Lines.TreatedEnough;
            }

            if (!_offered.TryGetValue($"{sessionId}|{itemId}", out var offer))
            {
                throw new ChatException("Pick something to give her first.", "run_no_med");
            }

            if (kits.Has(sessionId, itemId))
            {
                throw new ChatException($"The {offer.Name} is still where it was, so she never got it.", "run_med_kept");
            }

            _offered.TryRemove($"{sessionId}|{itemId}", out _);
            var given = Math.Min(offer.Points, room);
            injury.Treated += given;
            injury.Healed += given;
            run.Scope.MarkDataDirty();
            var name = FirstName(run);
            if (Recovered(run))
            {
                notice = $"{name} used the {offer.Name}. She is fit to go out again.";
                return run.Rules.Lines.Healed;
            }

            var left = RaidsLeft(run, injury);
            notice = $"{name} used the {offer.Name}. Fit again in about {left} {(left == 1 ? "raid" : "raids")} of yours."
                     + (TreatRoom(run, injury) <= 0 ? " Meds can do no more for this one." : "");
            return run.Rules.Lines.Treated;
        });
        return state with { Notice = notice };
    }

    /// <summary>
    /// Sets or clears the run she has been asked for. Her portrait goes with it (geared from the
    /// moment she is asked until she is back), so its version moves on and the game fetches it again.
    /// </summary>
    private static void SetPending(Run run, string? type, string? place)
    {
        if ((run.Progress.Pending != null) != (type != null))
        {
            run.Companion.PortraitVersion++;
        }

        run.Progress.Pending = type;
        run.Progress.PendingPlace = place;
        if (type != RunKinds.Along)
        {
            run.Progress.AlongOut = false;
        }

        run.Scope.MarkDataDirty();
    }

    /// <summary>The healing meds can still give this injury: they cover a share of it at most.</summary>
    private static double TreatRoom(Run run, RunInjury injury) =>
        Math.Min(injury.Points * run.Rules.Recovery.TreatShare - injury.Treated, injury.Points - injury.Healed);

    /// <summary>Raids until she is fit once <paramref name="points"/> more have healed: 0 when that heals her.</summary>
    private int RaidsAfter(Run run, RunInjury injury, double points) =>
        injury.Healed + points >= injury.Points ? 0 : RaidsLeft(run, injury with { Healed = injury.Healed + points });

    private Task<RunsStateResponse> With(string sessionId, string companionId, Func<Run, string?>? act) =>
        store.WithProfileAsync(sessionId, scope =>
        {
            // No id: the story character, whose runs these are (the road screen asks so)
            characters.EnsureSeeded(scope);
            var companion = (companionId.Length == 0 ? scope.Data.Companions.FirstOrDefault(c => c.BuiltIn != null && c.BuiltIn == kits.Owner?.Id) : scope.Find(companionId))
                            ?? throw new CompanionNotFoundException();
            var card = characters.Get(companion.BuiltIn);
            if (!config.EnableLootRuns || card?.Runs == null || card.Id != kits.Owner?.Id)
            {
                return new RunsStateResponse();
            }

            var run = new Run(scope, sessionId, companion, card, Effective(scope, companion, card.Runs), Progress(scope, card));
            var said = act?.Invoke(run);
            return State(run, said);
        });

    private RunsStateResponse State(Run run, string? said)
    {
        var unlocked = Unlocked(run);
        var kit = kits.Open(run.SessionId, run.Card);
        if (!unlocked || kit == null)
        {
            return new RunsStateResponse { Available = true, Unlocked = unlocked, KitArea = RunKitService.KitArea, KitReady = kit != null, PortraitVersion = run.Companion.PortraitVersion };
        }

        // Asked along in a save where taking her along isn't open yet (the rule came later): the asking ends
        if (run.Progress.Pending == RunKinds.Along && AlongLocked(run) != null)
        {
            SetPending(run, null, null);
        }

        var score = kits.Score(kit, run.Rules);
        var loyalty = Loyalty(run);
        var progress = run.Progress;
        var wanted = progress.Wanted.Select(wishable.Find).Where(i => i != null).Select(i => i!).ToList();
        var carried = kits.Keys(kit, run.Rules);
        return new RunsStateResponse
        {
            Available = true,
            Unlocked = true,
            PortraitVersion = run.Companion.PortraitVersion,
            KitArea = RunKitService.KitArea,
            KitReady = true,
            Score = (int)Math.Round(score.Total),
            Parts = score.Parts,
            FreeCells = score.FreeCells,
            TopPrice = (long)Math.Round(TopPrice(run, score.Total / 100, loyalty)),
            Types = run.Rules.Types.Select(type => new RunTypeView { Id = type.Id, Name = type.Name, Blurb = type.Blurb }).ToList(),
            Places = Places(run.Rules).Where(place => InStory(run, place)).Select(place => new RunPlaceView
            {
                Id = place.Id,
                Name = place.Name,
                Blurb = place.Blurb,
                Open = Open(run, place),
                RunsToOpen = place.Refuses.Length > 0 || Open(run, place) ? 0 : Math.Max(1, place.OpensAfter - progress.Count),
                Refuses = place.Refuses.Length > 0 ? place.Refuses : null,
                Risk = (int)Math.Round(place.Danger / Places(run.Rules).Where(p => InStory(run, p)).Max(p => p.Danger) * 100),
                Loot = (int)Math.Round(place.Value / Places(run.Rules).Where(p => InStory(run, p)).Max(p => p.Value) * 100),
                Chances = run.Rules.Types.Select(type =>
                {
                    var (hurt, empty) = Chances(run, place, type, score.Total / 100, loyalty, RunKitService.Usable(carried, place.Id).Count > 0);
                    return new RunChanceView
                    {
                        Type = type.Id,
                        HaulChance = (int)Math.Round((1 - hurt) * (1 - empty) * 100),
                        HurtChance = (int)Math.Round(hurt * 100),
                    };
                }).ToList(),
                Keys = run.Rules.Keys.Where(k => k.Place == place.Id)
                    .Select(key =>
                    {
                        var mine = carried.FirstOrDefault(c => c.Key.Tpl == key.Tpl);
                        var missing = string.IsNullOrEmpty(key.Needs) || carried.Any(c => c.Key.Tpl == key.Needs) ? null : KeyName(run.Rules, key.Needs);
                        return new RunKeyView { Tpl = key.Tpl, Name = KeyName(run.Rules, key.Tpl), Carried = mine != null, UsesLeft = mine?.UsesLeft ?? 0, Needs = missing };
                    })
                    .OrderByDescending(k => k.Carried)
                    .ToList(),
                Wishes = wanted.Select(item => new RunWishChanceView
                {
                    Tpl = item.Tpl.ToString(),
                    Chance = place.Refuses.Length > 0 ? 0 : Math.Max(1, (int)Math.Round(WishChance(run, place, item, score.Total / 100, loyalty) * 100)),
                }).ToList(),
            }).ToList(),
            RunsDone = progress.Count,
            Wanted = wanted.Select(View).ToList(),
            WishMax = run.Rules.Wish.Max,
            Perks = Perks(run.Scope, run.Companion, run.Rules).Select(perk => new RunPerkView { Name = perk.Name, Blurb = perk.Blurb }).ToList(),
            Status = progress.Injury != null ? RunStatuses.Benched : progress.Pending != null ? RunStatuses.Asked : RunStatuses.Ready,
            Pending = progress.Pending,
            PendingPlace = progress.Pending is null or RunKinds.Along ? null : (Place(run.Rules, progress.PendingPlace) ?? Places(run.Rules)[0]).Id,
            Blocker = Blocker(run, score),
            Said = said,
            Injury = progress.Injury is { } injury
                ? new RunInjuryView
                {
                    Name = run.Rules.Recovery.Injuries.FirstOrDefault(k => k.Id == injury.Kind)?.Name ?? "Hurt",
                    RaidsLeft = RaidsLeft(run, injury),
                    HideoutBonus = (int)Math.Round((HideoutFactor(run) - 1) * 100),
                    CanTreat = TreatRoom(run, injury) > 0,
                }
                : null,
            Last = progress.Last,
            Along = AlongView(run),
            Clothes = ClothesView(run),
        };
    }

    /// <summary>Her line when she won't go as things stand, or null when she will.</summary>
    private static string? Blocker(Run run, KitScore score) =>
        run.Progress.Injury != null ? run.Rules.Lines.Benched
        : !score.HasWeapon ? run.Rules.Lines.NoWeapon
        : !score.HasMedical ? run.Rules.Lines.NoMedical
        : null;

    // ---------- what the model is told ----------

    /// <summary>Her runs as she knows them, for the prompt. Empty when the story hasn't opened them up.</summary>
    public string Describe(CompanionStore.ProfileScope scope, string sessionId, Companion companion)
    {
        var card = characters.Get(companion.BuiltIn);
        if (!config.EnableLootRuns || card?.Runs == null || card.Id != kits.Owner?.Id)
        {
            return "";
        }

        var run = new Run(scope, sessionId, companion, card, Effective(scope, companion, card.Runs), scope.Data.Runs.GetValueOrDefault(card.Id) ?? new RunProgress());
        if (!Unlocked(run))
        {
            return "";
        }

        var sb = new StringBuilder();
        var open = Places(run.Rules).Where(p => Open(run, p)).Select(p => p.Name).ToList();
        sb.AppendLine("{{char}} goes out alone on loot runs now. She started with the blocks around the bunker and goes further as her nerve comes back; she will not go to Woods. " +
                      "She goes when {{user}} asks her to and says where and what to look for, she is out while {{user}} is on a raid, and she takes the kit {{user}} has given her. " +
                      "What she finds she hands over to {{user}}.");
        sb.AppendLine($"- So far she has come home from {run.Progress.Count} run(s), and will go as far as: {string.Join(", ", open)}.");

        var wearing = wardrobe.Worn(scope, companion, card);
        foreach (var outfit in wardrobe.Outfits(scope, companion, card).Where(o => o.About.Length > 0))
        {
            sb.AppendLine($"- {outfit.About} {(outfit.Id == wearing.Outfit?.Id ? outfit.Worn : outfit.Kept)}".TrimEnd());
        }

        var given = new[] { wearing.TopGiven ? $"a top called \"{wearing.Top!.Name}\"" : null, wearing.BottomGiven ? $"trousers called \"{wearing.Bottom!.Name}\"" : null }
            .OfType<string>().ToList();
        if (given.Count > 0)
        {
            sb.AppendLine($"- {{{{user}}}} picked something out of their own clothes for her to go out in: {string.Join(" and ", given)}. That is what she wears on raids now, until {{{{user}}}} picks something else.");
        }

        var progress = run.Progress;
        if (progress.Injury is { } injury)
        {
            var name = run.Rules.Recovery.Injuries.FirstOrDefault(k => k.Id == injury.Kind)?.Name ?? "hurt";
            sb.AppendLine($"- Right now: {name.ToLowerInvariant()} on her last run, and benched for about {RaidsLeft(run, injury)} more of {{{{user}}}}'s raids. She hates being the patient.");
        }
        else if (progress.Pending == RunKinds.Along)
        {
            sb.AppendLine("- Right now: {{user}} has asked her to come with them on their next raid from home, in her own kit. She goes when they go.");
        }
        else if (run.Rules.Types.FirstOrDefault(t => t.Id == progress.Pending) is { } asked)
        {
            var where = Place(run.Rules, progress.PendingPlace) ?? Places(run.Rules)[0];
            sb.AppendLine($"- Right now: {{{{user}}}} has asked her to go to {where.Name} for {asked.Name.ToLowerInvariant()}. She leaves when {{{{user}}}} next goes on a raid.");
        }
        else
        {
            sb.AppendLine("- Right now: fit, and waiting to be asked.");
        }

        if (progress.Last is { Type: RunKinds.Along } along)
        {
            var how = along.Outcome switch
            {
                RunOutcomes.Withdrew => $"she went down out there, pulled out {along.Injury?.ToLowerInvariant() ?? "hurt"}, and made her own way home",
                RunOutcomes.Hurt => $"she walked out with {{{{user}}}}, but {along.Injury?.ToLowerInvariant() ?? "hurt"}",
                _ => "she walked out with {{user}} on her own feet",
            };
            sb.AppendLine($"- The last time she went out, she went with {{{{user}}}} on their raid to {RaidReportService.MapName(along.Place)}: {how}."
                          + (along.Lost.Count > 0 ? $" She lost {RunItem.Join(along.Lost)} out there." : ""));
            sb.AppendLine($"  What she said about it afterwards: \"{along.Line}\"");
        }
        else if (progress.Last is { } last)
        {
            var what = run.Rules.Types.FirstOrDefault(t => t.Id == last.Type)?.Name.ToLowerInvariant() ?? "supplies";
            var how = last.Outcome switch
            {
                RunOutcomes.Haul => $"she came back with {RunItem.Join(last.Found)}",
                RunOutcomes.Hurt => "she came back hurt, with nothing",
                _ => "she came back with nothing",
            };
            var went = Place(run.Rules, last.Place)?.Name ?? Places(run.Rules)[0].Name;
            sb.AppendLine($"- Her last run, to {went} for {what}: {how}." + (last.Lost.Count > 0 ? $" She lost {RunItem.Join(last.Lost)} out there." : ""));
            sb.AppendLine($"  What she told {{{{user}}}} about it: \"{last.Line}\"");
        }
        else
        {
            sb.AppendLine("- She has not been out on one yet.");
        }

        return sb.ToString().TrimEnd();
    }

    // ---------- when a raid ends ----------

    /// <summary>
    /// Called from the end-of-raid patch. A run she was asked for is played out, or an injury heals a
    /// little. Nothing when she came on this raid (<paramref name="cameAlong"/>): that was her outing,
    /// and an injury from it starts healing with the next raid. Never throws: a failure here must not
    /// break raid end.
    /// </summary>
    public void RaidEnded(MongoId sessionId, bool cameAlong = false)
    {
        try
        {
            if (cameAlong)
            {
                return;
            }

            var card = kits.Owner;
            if (!config.EnableLootRuns || card?.Runs == null)
            {
                return;
            }

            // Waited for on purpose: her kit is changed in the save, and that has to be finished
            // before the server goes on to work through the raid's own changes to the same save.
            store.WithProfileAsync(sessionId.ToString(), scope =>
            {
                characters.EnsureSeeded(scope);
                var companion = scope.Data.Companions.FirstOrDefault(c => c.BuiltIn == card.Id);
                if (companion == null || !scope.Data.Runs.TryGetValue(card.Id, out var progress))
                {
                    return;
                }

                var run = new Run(scope, sessionId.ToString(), companion, card, Effective(scope, companion, card.Runs), progress);

                // Out with the player but not on this raid (Woods, benched, a Scav run): she is still with them.
                // The trip ends for her when they are home (TripState.EndAtHome) or she is sent home.

                if (progress.Injury != null)
                {
                    Heal(run);
                }
                else if (progress.Pending is not null and not RunKinds.Along)
                {
                    Resolve(run);
                }
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not play out the loot run: {ex.Message}");
        }
    }

    /// <summary>
    /// A night at camp she slept through while the player kept watch: her injury heals as by one raid sat out.
    /// Inside the profile's scope. True when she had one.
    /// </summary>
    public bool RestAtCamp(CompanionStore.ProfileScope scope, string sessionId)
    {
        var card = kits.Owner;
        var companion = card == null ? null : scope.Data.Companions.FirstOrDefault(c => c.BuiltIn == card.Id);
        if (card?.Runs == null || companion == null || !scope.Data.Runs.TryGetValue(card.Id, out var progress) || progress.Injury == null)
        {
            return false;
        }

        Heal(new Run(scope, sessionId, companion, card, Effective(scope, companion, card.Runs), progress));
        return true;
    }

    private void Heal(Run run)
    {
        run.Progress.Injury!.Healed += run.Rules.Recovery.PerRaid * HideoutFactor(run);
        run.Scope.MarkDataDirty();
        if (Recovered(run))
        {
            Send(run, run.Rules.Lines.Healed, []);
        }
    }

    /// <summary>Clears an injury that has healed and says so in her chat. True when it did.</summary>
    private bool Recovered(Run run)
    {
        if (run.Progress.Injury is not { } injury || injury.Healed < injury.Points)
        {
            return false;
        }

        run.Progress.Injury = null;
        run.Scope.MarkDataDirty();
        Note(run, $"{FirstName(run)} has recovered and is fit to go out again.");
        return true;
    }

    private void Resolve(Run run)
    {
        var rules = run.Rules;
        var progress = run.Progress;
        var type = rules.Types.FirstOrDefault(t => t.Id == progress.Pending);
        var place = Place(rules, progress.PendingPlace) ?? Places(rules)[0];
        var kit = kits.Open(run.SessionId, run.Card);
        SetPending(run, null, null);
        if (type == null || kit == null)
        {
            return;
        }

        // The kit as she walked out with it decides the run; what the run did to it comes after
        var score = kits.Score(kit, rules);
        if (Blocker(run, score) is { } stayed)
        {
            Note(run, $"Loot run ({place.Name}, {type.Name.ToLowerInvariant()}): {FirstName(run)} did not go. Her kit was not fit for it.");
            Send(run, stayed, []);
            return;
        }

        var rng = Random.Shared;
        var loyalty = Loyalty(run);
        var keys = RunKitService.Usable(kits.Keys(kit, rules), place.Id);
        var (hurt, empty) = Chances(run, place, type, score.Total / 100, loyalty, keys.Count > 0);
        var outcome = config.DebugRunOutcome is RunOutcomes.Haul or RunOutcomes.Empty or RunOutcomes.Hurt ? config.DebugRunOutcome
            : rng.NextDouble() < hurt ? RunOutcomes.Hurt
            : rng.NextDouble() < empty ? RunOutcomes.Empty
            : RunOutcomes.Haul;

        var report = new RunReport { Type = type.Id, Place = place.Id, At = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
        var haul = new List<List<Item>>();
        if (outcome == RunOutcomes.Haul)
        {
            var odds = rules.Odds;
            var budget = type.Budget * place.Value * place.Focus.GetValueOrDefault(type.Id, 1)
                         * (odds.HaulBare + (odds.HaulFull - odds.HaulBare) * score.Total / 100)
                         * (1 + odds.HaulPerLoyalty * (loyalty - 1))
                         * (1 + odds.HaulSpread * (rng.NextDouble() * 2 - 1));
            var room = score.FreeCells;

            // What she was asked to look out for comes first, and out of the same bag and the same luck
            foreach (var item in progress.Wanted.Select(wishable.Find).Where(i => i != null).Select(i => i!))
            {
                // A haul forced for testing is a lucky one all round
                var lucky = config.DebugRunOutcome == RunOutcomes.Haul || rng.NextDouble() < WishChance(run, place, item, score.Total / 100, loyalty);
                if (!lucky || Build(place, item.Tpl) is not { } made || made.Cells > room)
                {
                    continue;
                }

                haul.Add(made.Items);
                room -= made.Cells;
                budget = Math.Max(0, budget - item.Price);
                report.Value += (long)Math.Round(item.Price);
                report.Found.Add(kits.Entry(made.Items[0], (int)(made.Items[0].Upd?.StackObjectsCount ?? 1), "asked for"));
            }

            // Then what is behind the doors she has keys for; a door she brings nothing out of costs the key nothing
            foreach (var key in keys)
            {
                var behind = BehindDoor(rules, place, key.Key, ref room, rng, report);
                if (behind.Count > 0)
                {
                    haul.AddRange(behind);
                    kits.UseKey(kit, key.Item, report.Used);
                }
            }

            haul.AddRange(Haul(place, type, budget, TopPrice(run, score.Total / 100, loyalty), room, rng, report));
            if (haul.Count == 0)
            {
                outcome = RunOutcomes.Empty;
            }
        }

        report.Outcome = outcome;
        if (outcome == RunOutcomes.Hurt)
        {
            var kind = Weighted(rules.Recovery.Injuries, rng);
            report.Injury = kind?.Name;
            progress.Injury = new RunInjury { Kind = kind?.Id ?? "", Points = kind?.Points ?? 100 };
            report.Line = Pick(rules.Lines.Hurt.GetValueOrDefault(kind?.Id ?? "") ?? [], rng);
        }
        else
        {
            report.Line = Pick(outcome == RunOutcomes.Haul ? rules.Lines.Haul : rules.Lines.Empty, rng);
        }

        kits.Wear(kit, rules, place.Id, outcome, rng, report);
        progress.Last = report;
        progress.Unseen = true;
        progress.Count++;

        Send(run, report.Line, haul.SelectMany(i => i).ToList());
        Note(run, Headline(run, place, type, report));
        logger.Info($"[Companions] {Headline(run, place, type, report)}");
    }

    /// <summary>What the run did, as one note for her chat (and for the model to read).</summary>
    private string Headline(Run run, RunPlace place, RunType type, RunReport report)
    {
        var name = FirstName(run);
        var text = report.Outcome switch
        {
            RunOutcomes.Haul => $"{name} is back with a haul: {RunItem.Join(report.Found)} (about {report.Value:N0} roubles). It is in your messages.",
            RunOutcomes.Hurt => $"{name} came back hurt ({report.Injury?.ToLowerInvariant()}) and with nothing. She is benched for about {RaidsLeft(run, run.Progress.Injury!)} raids.",
            _ => $"{name} came back with nothing.",
        };
        return $"Loot run ({place.Name}, {type.Name.ToLowerInvariant()}): {text}"
               + (report.Lost.Count > 0 ? $" Lost from her kit: {RunItem.Join(report.Lost)}." : "");
    }

    /// <summary>
    /// Things worth about <paramref name="budget"/> roubles, of the kind she was sent for, out of the
    /// containers of that kind on the place's own maps. Held to the budget, to the dearest single thing
    /// her kit and standing allow, and to the room she has.
    /// </summary>
    private List<List<Item>> Haul(RunPlace place, RunType type, double budget, double dearest, int room, Random rng, RunReport report)
    {
        var picked = new List<List<Item>>();
        var total = 0.0;
        foreach (var (items, cells) in Candidates(place, type, rng))
        {
            var price = items.Sum(i => handbook.GetTemplatePrice(i.Template) * (i.Upd?.StackObjectsCount ?? 1));
            if (price <= 0 || (dearest > 0 && price > dearest) || total + price > budget * 1.15 || cells > room)
            {
                continue;
            }

            picked.Add(items);
            total += price;
            room -= cells;
            report.Found.Add(kits.Entry(items[0], (int)(items[0].Upd?.StackObjectsCount ?? 1)));
            if (room <= 0 || total >= budget * 0.85)
            {
                break;
            }
        }

        report.Found = RunKitService.Counted(report.Found);
        report.Value += (long)Math.Round(total);
        return picked;
    }

    /// <summary>Things she might come across, each with the cells it takes up: more than she will bring, to choose from.</summary>
    private IEnumerable<(List<Item> Items, int Cells)> Candidates(RunPlace place, RunType type, Random rng)
    {
        var pool = _pools.GetOrAdd($"{place.Id}/{type.Id}", _ => Pool(place, type));
        if (pool.Count == 0 || BuildStaticLoot == null || Ammo(place) == null)
        {
            // No table to draw on (a place without maps, or a server that works differently): any item of the right kind
            foreach (var items in loot.CreateRandomLoot(AnyOfKind(type)).Where(c => c.Count > 0))
            {
                yield return (items, kits.Cells(items[0], items));
            }

            yield break;
        }

        var weight = pool.Sum(p => p.Weight);
        for (var i = 0; i < HaulCandidates; i++)
        {
            var roll = rng.NextDouble() * weight;
            var tpl = pool[^1].Tpl;
            foreach (var entry in pool)
            {
                roll -= entry.Weight;
                if (roll < 0)
                {
                    tpl = entry.Tpl;
                    break;
                }
            }

            if (Build(place, tpl) is { } made)
            {
                yield return made;
            }
        }
    }

    /// <summary>
    /// One thing as the game would put it in a container on that map: with its parts, its rounds, a
    /// stack of a sensible size, and the cells it takes up. Null when the game can't build it.
    /// </summary>
    private (List<Item> Items, int Cells)? Build(RunPlace place, MongoId tpl)
    {
        try
        {
            if (BuildStaticLoot?.Invoke(locationLoot, [tpl, Ammo(place), null]) is ContainerItem made && made.Items?.ToList() is { Count: > 0 } items)
            {
                return (items, Math.Max(1, (made.Width ?? 1) * (made.Height ?? 1)));
            }
        }
        catch (Exception ex)
        {
            logger.Debug($"[Companions] Could not build loot item {tpl}: {(ex.InnerException ?? ex).Message}");
        }

        return null;
    }

    /// <summary>
    /// What she brings out from behind a door: things from the key's pool worth about its budget,
    /// dearer ones rarer, as long as they fit in her bag. The first thing picked may be worth more
    /// than the whole budget, which is how a rare find happens; then that is all there was.
    /// </summary>
    private List<List<Item>> BehindDoor(RunRules rules, RunPlace place, RunKey key, ref int room, Random rng, RunReport report)
    {
        var picked = new List<List<Item>>();
        var pool = _behindDoors.GetOrAdd(key.Pool, id => KeyPool(rules, id));
        if (pool.Count == 0)
        {
            return picked;
        }

        var weight = pool.Sum(p => p.Weight);
        var total = 0.0;
        for (var tries = 0; tries < HaulCandidates && total < key.Budget * 0.85 && room > 0; tries++)
        {
            var roll = rng.NextDouble() * weight;
            var item = pool[^1].Item;
            foreach (var entry in pool)
            {
                roll -= entry.Weight;
                if (roll < 0)
                {
                    item = entry.Item;
                    break;
                }
            }

            if ((total > 0 && total + item.Price > key.Budget * 1.15) || Build(place, item.Tpl) is not { } made || made.Cells > room)
            {
                continue;
            }

            picked.Add(made.Items);
            total += item.Price;
            room -= made.Cells;
            report.Found.Add(kits.Entry(made.Items[0], (int)(made.Items[0].Upd?.StackObjectsCount ?? 1), "behind a locked door"));
        }

        report.Value += (long)Math.Round(total);
        return picked;
    }

    /// <summary>Everything that can be behind a door of this kind, each with how likely it is: dearer is rarer.</summary>
    private List<(WishItem Item, double Weight)> KeyPool(RunRules rules, string id) =>
        rules.KeyPools.GetValueOrDefault(id) is not { } pool
            ? []
            : wishable.All
                .Where(i => i.Price >= pool.MinPrice && i.Price <= pool.MaxPrice && pool.ItemTypes.Any(kind => itemHelper.IsOfBaseclass(i.Tpl, kind)))
                .Select(i => (i, Math.Pow(i.Price, -pool.Rarity)))
                .ToList();

    /// <summary>Which rounds turn up in which calibre: the place's own table, or failing that any map's.</summary>
    private Dictionary<string, IEnumerable<StaticAmmoDetails>>? Ammo(RunPlace place) =>
        place.Maps.Append("bigmap").Select(Map).FirstOrDefault(m => m?.StaticAmmo != null)?.StaticAmmo;

    /// <summary>True when the thing turns up at the place at all: in any container there, or lying about.</summary>
    private bool Occurs(RunPlace place, MongoId tpl) =>
        _found.GetOrAdd(place.Id, _ =>
        {
            var found = new HashSet<MongoId>();
            foreach (var map in place.Maps.Select(Map).Where(m => m != null))
            {
                foreach (var entry in (map!.StaticLoot?.Value ?? []).Values.SelectMany(c => c.ItemDistribution ?? []))
                {
                    found.Add(entry.Tpl);
                }

                foreach (var item in (map.LooseLoot?.Value?.Spawnpoints ?? []).SelectMany(p => p.Template?.Items ?? []))
                {
                    found.Add(item.Template);
                }
            }

            return found;
        }).Contains(tpl);

    /// <summary>
    /// What the place's maps keep in the containers this kind of run goes through, narrowed to the
    /// kind's own item categories, with how likely each thing is.
    /// </summary>
    private List<(MongoId Tpl, double Weight)> Pool(RunPlace place, RunType type)
    {
        var weights = new Dictionary<MongoId, double>();
        foreach (var table in place.Maps.Select(m => Map(m)?.StaticLoot?.Value).Where(t => t != null))
        {
            foreach (var container in type.Containers)
            {
                if (!table!.TryGetValue(container, out var contents) || contents.ItemDistribution == null)
                {
                    continue;
                }

                foreach (var entry in contents.ItemDistribution)
                {
                    weights[entry.Tpl] = weights.GetValueOrDefault(entry.Tpl) + (entry.RelativeProbability ?? 0);
                }
            }
        }

        return weights
            .Where(w => w.Value > 0
                        && (type.ItemTypes.Count == 0 || type.ItemTypes.Any(kind => itemHelper.IsOfBaseclass(w.Key, kind)))
                        && !itemFilter.IsItemBlacklisted(w.Key)
                        && !itemFilter.IsItemRewardBlacklisted(w.Key)
                        && itemHelper.GetItem(w.Key) is { Key: true, Value.Properties.QuestItem: not true })
            .Select(w => (w.Key, w.Value))
            .ToList();
    }

    private Location? Map(string name)
    {
        try
        {
            return locations.GetLocation(name);
        }
        catch
        {
            return null;
        }
    }

    private static LootRequest AnyOfKind(RunType type) => new()
    {
        ItemCount = new MinMax<int>(HaulCandidates, HaulCandidates),
        WeaponPresetCount = new MinMax<int>(0, 0),
        ArmorPresetCount = new MinMax<int>(0, 0),
        WeaponCrateCount = new MinMax<int>(0, 0),
        ItemTypeWhitelist = type.ItemTypes.Select(t => (MongoId)t).ToHashSet(),
        ItemBlacklist = [],
        ItemLimits = [],
        ItemStackLimits = [],
        ArmorLevelWhitelist = [],
        ForcedLoot = [],
        AllowBossItems = false,
        UseRewardItemBlacklist = true,
        UseForcedLoot = false,
        BlockSeasonalItemsOutOfSeason = true,
    };

    /// <summary>A message from her in the game's messenger, with whatever she brought attached.</summary>
    private void Send(Run run, string line, List<Item> items)
    {
        if (string.IsNullOrWhiteSpace(run.Card.TraderId) || string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        try
        {
            mail.SendDirectNpcMessageToPlayer(run.SessionId, run.Card.TraderId,
                items.Count > 0 ? MessageType.MessageWithItems : MessageType.NpcTraderMessage, line, items, MailKeptSeconds, null, null);
        }
        catch (Exception ex)
        {
            logger.Error($"[Companions] Could not send {run.Card.Name}'s message ({items.Count} item(s)): {ex.Message}");
        }
    }

    private static void Note(Run run, string text)
    {
        run.Scope.Chat(run.Companion.Id).Messages.Add(new ChatMessage
        {
            Id = Guid.NewGuid().ToString("N"),
            Role = ChatRoles.Event,
            Text = text,
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        });
        run.Scope.MarkChatDirty(run.Companion.Id);
    }

    // ---------- the numbers ----------

    /// <summary>The stage her own story ends on ("Rook").</summary>
    private const int StoryEnd = 4;

    /// <summary>
    /// The chance she comes back hurt, and the chance she finds nothing when she isn't.
    /// <paramref name="kit"/> is the kit's score from 0 to 1.
    /// </summary>
    private (double Hurt, double Empty) Chances(Run run, RunPlace place, RunType type, double kit, int loyalty, bool keyed)
    {
        var odds = run.Rules.Odds;
        // Counted up to the end of her story: what the two of them are to each other after it is no help out there
        var stage = Math.Min(run.Companion.StoryStage, StoryEnd);
        var experience = odds.PerLoyalty * (loyalty - 1) + odds.PerStage * Math.Max(0, stage - UnlockStage(run.Card));
        var hurt = type.Danger * place.Danger * (keyed ? run.Rules.KeyDanger : 1) * (1 - odds.KitShare * kit) * (1 - experience);
        var empty = odds.EmptyBase + (odds.EmptyBare - odds.EmptyBase) * (1 - kit);
        return (Math.Clamp(hurt, 0, 1), Math.Clamp(empty, 0, 1));
    }

    /// <summary>
    /// The chance she finds one wanted thing on a haul at a place. A haul there is worth so much to
    /// her kit and standing; a thing that costs no more than that is likely, a dearer one falls off
    /// fast, and one that never turns up there is a long shot.
    /// </summary>
    private double WishChance(Run run, RunPlace place, WishItem item, double kit, int loyalty)
    {
        var wish = run.Rules.Wish;
        var odds = run.Rules.Odds;
        var worth = wish.Budget * place.Value * (odds.HaulBare + (odds.HaulFull - odds.HaulBare) * kit) * (1 + odds.HaulPerLoyalty * (loyalty - 1));
        var chance = wish.Chance * Math.Pow(Math.Min(1, worth / Math.Max(1, item.Price)), wish.Power) * (Occurs(place, item.Tpl) ? 1 : wish.Elsewhere);
        return Math.Clamp(chance, wish.Least, wish.Chance);
    }

    /// <summary>The dearest single thing she brings back: set by her loyalty level, stretched by her kit.</summary>
    private static double TopPrice(Run run, double kit, int loyalty)
    {
        var odds = run.Rules.Odds;
        return odds.MaxItemPrice.ElementAtOrDefault(Math.Clamp(loyalty, 1, Math.Max(1, odds.MaxItemPrice.Count)) - 1)
               * (odds.PriceBare + (odds.PriceFull - odds.PriceBare) * kit);
    }

    private int RaidsLeft(Run run, RunInjury injury) =>
        Math.Max(1, (int)Math.Ceiling((injury.Points - injury.Healed) / Math.Max(1, run.Rules.Recovery.PerRaid * HideoutFactor(run))));

    /// <summary>How much faster she heals in the hideout as it is: 1 with nothing built.</summary>
    private double HideoutFactor(Run run)
    {
        var areas = hideout.Snapshot(run.SessionId);
        int Level(HideoutAreas area) => areas.FirstOrDefault(a => a.Type == area)?.Level ?? 0;
        return 1 + run.Rules.Recovery.PerMedstationLevel * Level(HideoutAreas.MedStation) + run.Rules.Recovery.PerRestSpaceLevel * Level(HideoutAreas.RestSpace);
    }

    private int Loyalty(Run run)
    {
        try
        {
            var traders = profileHelper.GetPmcProfile(run.SessionId)?.TradersInfo;
            return traders != null && run.Card.TraderId != null && traders.TryGetValue(run.Card.TraderId, out var info) ? Math.Max(1, info.LoyaltyLevel ?? 1) : 1;
        }
        catch
        {
            return 1;
        }
    }

    /// <summary>Where she can be sent. Rules without places still have one: everywhere, with nothing special about it.</summary>
    private static List<RunPlace> Places(RunRules rules) => rules.Places.Count > 0 ? rules.Places : [Anywhere];

    private static readonly RunPlace Anywhere = new() { Id = "anywhere", Name = "Out" };

    /// <summary>The place with this id, or the nearest one when none is named. Null for an id that isn't a place.</summary>
    private static RunPlace? Place(RunRules rules, string? id) =>
        string.IsNullOrEmpty(id) ? Places(rules)[0] : Places(rules).FirstOrDefault(p => p.Id == id);

    /// <summary>True when she will go there now: not somewhere she refuses, and she has come home from enough runs.</summary>
    private bool Open(Run run, RunPlace place) =>
        place.Refuses.Length == 0 && InStory(run, place) && (config.DebugOpenPlaces || run.Progress.Count >= place.OpensAfter);

    /// <summary>False for a place the story is still holding back. Such a place isn't shown or gone to.</summary>
    private bool InStory(Run run, RunPlace place) =>
        place.Needs.Length == 0 || config.DebugOpenPlaces || scenes.IsUnlocked(run.Scope, run.Companion, place.Needs);

    /// <summary>A key's name as the game has it, or as the rules call it when the game's can't be had.</summary>
    private string KeyName(RunRules rules, string tpl) =>
        wishable.Find(tpl)?.Name ?? rules.Keys.FirstOrDefault(k => k.Tpl == tpl)?.Name ?? "a key";

    /// <summary>
    /// The rules as they stand in this save: the card's, with what the story has given her for her
    /// runs (perks) worked in, and the kinds of run the story is still holding back left out. A copy:
    /// the card's own stay as authored.
    /// </summary>
    private RunRules Effective(CompanionStore.ProfileScope scope, Companion companion, RunRules rules)
    {
        var perks = Perks(scope, companion, rules);
        if (perks.Count == 0 && rules.Types.All(t => t.Needs.Length == 0))
        {
            return rules;
        }

        double Times(Func<RunPerk, double> factor) => perks.Aggregate(1.0, (total, perk) => total * factor(perk));
        var danger = Times(p => p.Danger);
        var loss = Times(p => p.Loss);
        return rules with
        {
            Types = rules.Types
                .Where(type => type.Needs.Length == 0 || config.DebugOpenPlaces || scenes.IsUnlocked(scope, companion, type.Needs))
                .Select(type => type with { Danger = type.Danger * danger })
                .ToList(),
            Loss = rules.Loss.ToDictionary(outcome => outcome.Key, outcome => outcome.Value.ToDictionary(slot => slot.Key, slot => Math.Clamp(slot.Value * loss, 0, 1))),
            Recovery = rules.Recovery with { PerRaid = rules.Recovery.PerRaid * Times(p => p.Recovery) },
            Wear = rules.Wear with { Eat = rules.Wear.Eat * Times(p => p.Eat), Drink = rules.Wear.Drink * Times(p => p.Drink) },
            Wish = rules.Wish with { Max = rules.Wish.Max + perks.Sum(p => p.Wish) },
        };
    }

    /// <summary>The perks this save's story has given her, in the order the rules list them.</summary>
    private List<RunPerk> Perks(CompanionStore.ProfileScope scope, Companion companion, RunRules rules) =>
        rules.Perks.Where(perk => scenes.IsUnlocked(scope, companion, perk.Unlock)).ToList();

    private bool Unlocked(Run run) => config.DebugUnlockRuns || scenes.IsUnlocked(run.Scope, run.Companion, RunKitService.RunsUnlock);

    /// <summary>The story stage at which her runs open up: the stage set by the scene that unlocks them.</summary>
    private static int UnlockStage(CharacterCard card) =>
        card.Scenes.Values.Where(s => s.Effects.Unlocks.Contains(RunKitService.RunsUnlock)).Select(s => s.Effects.Stage ?? 0).FirstOrDefault();

    private static RunProgress Progress(CompanionStore.ProfileScope scope, CharacterCard card)
    {
        if (!scope.Data.Runs.TryGetValue(card.Id, out var progress))
        {
            scope.Data.Runs[card.Id] = progress = new RunProgress();
        }

        return progress;
    }

    private static string FirstName(Run run) => run.Companion.Name.Split(' ')[0];

    private static string Pick(List<string> lines, Random rng) => lines.Count == 0 ? "" : lines[rng.Next(lines.Count)];

    private static RunInjuryKind? Weighted(List<RunInjuryKind> kinds, Random rng)
    {
        var roll = rng.NextDouble() * kinds.Sum(k => k.Weight);
        foreach (var kind in kinds)
        {
            roll -= kind.Weight;
            if (roll < 0)
            {
                return kind;
            }
        }

        return kinds.LastOrDefault();
    }
}
