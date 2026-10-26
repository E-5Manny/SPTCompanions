using System.Collections.Concurrent;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// The cat from Tarkin's Hideout Cat, another mod that only runs in the game client. The client says
/// whether that mod is loaded each time the menus come up; the server keeps that in memory, never in
/// the save, so with the mod taken out the cat is simply never mentioned again. The cat is "there"
/// when the mod is loaded and the Nutrition unit is built (the mod's own rule for spawning it), and
/// she knows it once she has met it in its scene.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class CatService(
    ISptLogger<CatService> logger,
    CompanionStore store,
    CharacterCatalog characters,
    SceneService scenes,
    ProfileHelper profileHelper)
{
    // profile id -> the coat the cat mod has set, for profiles whose game has the mod loaded
    private readonly ConcurrentDictionary<string, string> _seen = new();

    private static readonly Dictionary<string, string> Coats = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Grey"] = "a grey cat",
        ["Black"] = "a black cat",
        ["Orange"] = "a ginger cat",
        ["White"] = "a white cat",
        ["Brown"] = "a brown cat",
        ["Bicolor"] = "a black-and-white cat",
    };

    /// <summary>The route the client calls: whether the mod is loaded, and its coat.</summary>
    public async Task<OkResponse> ReportAsync(string sessionId, CatReportRequest report)
    {
        var id = CompanionStore.SafeId(sessionId);
        if (!report.Present)
        {
            _seen.TryRemove(id, out _);
            return new OkResponse();
        }

        if (_seen.TryAdd(id, report.Coat ?? ""))
        {
            logger.Info("[Companions] The hideout cat mod is loaded: she can meet the cat.");
        }

        _seen[id] = report.Coat ?? "";
        await store.WithProfileAsync(sessionId, scope =>
        {
            characters.EnsureSeeded(scope);
            Check(scope);
        });
        return new OkResponse();
    }

    /// <summary>The route the client calls when the player pets the cat in the hideout.</summary>
    public async Task<OkResponse> PettedAsync(string sessionId)
    {
        await store.WithProfileAsync(sessionId, scope =>
        {
            if (Story(scope) is not { } story)
            {
                return;
            }

            Of(scope, story.Card).CatPets++;
            scope.MarkDataDirty();
            Check(scope);
        });
        return new OkResponse();
    }

    /// <summary>
    /// Lines up her scene about the cat once it is there, and the one about the player petting it once
    /// they have. Only after her first meeting with the player, and not while the Nutrition unit is
    /// still news she hasn't been told. Call before looking for a due scene.
    /// </summary>
    public void Check(CompanionStore.ProfileScope scope)
    {
        if (Story(scope) is not { } story || !Here(scope))
        {
            return;
        }

        var presence = Of(scope, story.Card);
        if (!scenes.Reached(scope, story.Card, SceneTriggers.FirstMeeting)
            || presence.HeldHideout.Any(h => string.Equals(h.Area, nameof(HideoutAreas.Kitchen), StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        scenes.QueueFor(scope, story.Card, SceneTriggers.Cat);
        if (presence.CatPets > 0 && scenes.Reached(scope, story.Card, SceneTriggers.Cat, finished: false))
        {
            scenes.QueueFor(scope, story.Card, SceneTriggers.CatPetted);
        }
    }

    /// <summary>True when the cat is in the hideout and she has met it: only then is it mentioned.</summary>
    public bool Around(CompanionStore.ProfileScope scope, Companion companion) =>
        characters.Get(companion.BuiltIn) is { Cat: not null } card
        && Here(scope)
        && scenes.Reached(scope, card, SceneTriggers.Cat);

    /// <summary>What the model is told about the cat, with what it is up to right now. Empty when it isn't around.</summary>
    public string Describe(CompanionStore.ProfileScope scope, Companion companion)
    {
        if (!Around(scope, companion) || characters.Get(companion.BuiltIn) is not { Cat: { } rules } card)
        {
            return "";
        }

        var coat = Coats.GetValueOrDefault(_seen.GetValueOrDefault(scope.ProfileId, ""), "a cat");
        var text = rules.About.Replace("{{coat}}", coat);
        if (scenes.Reached(scope, card, SceneTriggers.CatPetted) && rules.Petted.Length > 0)
        {
            text += " " + rules.Petted;
        }

        var line = Line(scope, companion, Of(scope, card));
        return line == null ? text : $"{text} Right now: {line}";
    }

    /// <summary>
    /// What the cat is up to beside her own line: picked again whenever her line is (a new part of the
    /// day or a new stage) or she falls asleep or wakes, and sometimes nothing. Null when there's nothing to say.
    /// </summary>
    public string? Line(CompanionStore.ProfileScope scope, Companion companion, Presence presence)
    {
        if (!Around(scope, companion) || characters.Get(companion.BuiltIn)?.Cat is not { } rules)
        {
            return null;
        }

        var asleep = presence.State == PresenceStates.Resting;
        var key = $"{presence.LinePart}/{(asleep ? "asleep" : "awake")}";
        if (presence.CatLinePart != key)
        {
            var lines = (asleep ? rules.Asleep : rules.Lines).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            var fresh = lines.Where(l => l != presence.CatLine).ToList();
            presence.CatLine = lines.Count == 0 || Random.Shared.NextDouble() >= rules.Chance ? ""
                : (fresh.Count > 0 ? fresh : lines)[Random.Shared.Next(fresh.Count > 0 ? fresh.Count : lines.Count)].Trim();
            presence.CatLinePart = key;
            scope.MarkDataDirty();
        }

        return presence.CatLine.Length > 0 ? presence.CatLine : null;
    }

    /// <summary>The cat mod is loaded in this profile's game and the Nutrition unit is built.</summary>
    private bool Here(CompanionStore.ProfileScope scope)
    {
        if (!_seen.ContainsKey(scope.ProfileId))
        {
            return false;
        }

        try
        {
            return (profileHelper.GetPmcProfile(scope.ProfileId)?.Hideout?.Areas ?? [])
                .Any(a => a.Type == HideoutAreas.Kitchen && (a.Level ?? 0) > 0);
        }
        catch
        {
            return false;
        }
    }

    private (Companion Companion, CharacterCard Card)? Story(CompanionStore.ProfileScope scope) =>
        scope.Data.Companions.FirstOrDefault(c => c.BuiltIn != null) is { } story && characters.Get(story.BuiltIn) is { Cat: not null } card
            ? (story, card)
            : null;

    private static Presence Of(CompanionStore.ProfileScope scope, CharacterCard card)
    {
        if (!scope.Data.Presence.TryGetValue(card.Id, out var presence))
        {
            scope.Data.Presence[card.Id] = presence = new Presence();
        }

        return presence;
    }
}
