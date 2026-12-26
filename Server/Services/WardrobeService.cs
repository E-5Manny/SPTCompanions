using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Locales;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// What a story character wears on raids: a top and trousers, each one of the game's own suites. She can be given
/// anything the player has unlocked themselves (either side's), besides her own clothes and what her story gives her.
/// Something her story still has to give her is left out even when the player owns it.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class WardrobeService(TemplateTable templates, ProfileHelper profiles, SceneService scenes, LocaleService locales)
{
    // The two kinds of suite in the game's customization table
    private const string Tops = "5cd944ca1388ce03a44dc2a4";
    private const string Bottoms = "5cd944d01388ce000a659df9";

    /// <summary>A top or trousers: the suite, what it is called, whether it is one of hers, and the parts of the body it is.</summary>
    public record Garment(string Id, string Name, bool Hers, string? Body, string? Hands, string? Feet);

    /// <summary>What she has on. Outfit is the card's entry for the top, null for one of the player's. A garment is null when the game has none for it.</summary>
    public record Clothes(CharacterOutfit? Outfit, Garment? Top, Garment? Bottom)
    {
        /// <summary>The top or the trousers are ones the player gave her.</summary>
        public bool TopGiven => Top is { Hers: false };
        public bool BottomGiven => Bottom is { Hers: false };
    }

    /// <summary>What her story has given her to wear so far, in the order she gets it.</summary>
    public List<CharacterOutfit> Outfits(CompanionStore.ProfileScope scope, Companion companion, CharacterCard card) =>
        card.Outfits.Where(o => o.Needs.Length == 0 || scenes.IsUnlocked(scope, companion, o.Needs)).ToList();

    /// <summary>What she wears: what the player picked, otherwise the last thing her story gave her, with her own trousers.</summary>
    public Clothes Worn(CompanionStore.ProfileScope scope, Companion companion, CharacterCard card)
    {
        var progress = scope.Data.Runs.GetValueOrDefault(card.Id);
        var outfits = Outfits(scope, companion, card);
        var usual = outfits.FirstOrDefault(o => o.Id == progress?.Outfit) ?? outfits.LastOrDefault();

        // A pick can go: clothes of a mod that was taken out, or her story hasn't given her this one after all
        var top = Suite(card, progress?.Top, Tops) is { } picked && !Locked(card, outfits).Contains(picked.Id)
            ? picked
            : Suite(card, usual?.Suite, Tops);
        var bottom = Suite(card, progress?.Bottom, Bottoms) ?? Suite(card, OwnBottom(card), Bottoms);
        return new Clothes(top == null ? usual : outfits.FirstOrDefault(o => o.Suite == top.Id), top, bottom);
    }

    /// <summary>The portraits the player can pick: the usual one, and those in a top she can wear by now.</summary>
    public List<CharacterPortrait> Portraits(CompanionStore.ProfileScope scope, string sessionId, Companion companion, CharacterCard card)
    {
        var tops = TopsFor(scope, sessionId, companion, card).Select(g => g.Id).Append(Worn(scope, companion, card).Top?.Id).ToHashSet();
        return card.Portraits.Where((portrait, i) => i == 0 || tops.Contains(portrait.Suite)).ToList();
    }

    /// <summary>The portrait that goes with what she wears: the one in that top, otherwise the usual one.</summary>
    public CharacterPortrait? Matching(CompanionStore.ProfileScope scope, Companion companion, CharacterCard card) =>
        Worn(scope, companion, card).Top is { } top && card.Portraits.FirstOrDefault(p => p.Suite == top.Id) is { } portrait
            ? portrait
            : card.Portraits.FirstOrDefault();

    /// <summary>The portrait she has: the one the player picked, otherwise the one that goes with what she wears.</summary>
    public CharacterPortrait? Portrait(CompanionStore.ProfileScope scope, string sessionId, Companion companion, CharacterCard card) =>
        scope.Data.Runs.GetValueOrDefault(card.Id)?.Portrait is { } picked
        && Portraits(scope, sessionId, companion, card).FirstOrDefault(p => p.Id == picked) is { } portrait
            ? portrait
            : Matching(scope, companion, card);

    /// <summary>The tops she can be given: hers first, then what the player has unlocked, by name.</summary>
    public List<Garment> TopsFor(CompanionStore.ProfileScope scope, string sessionId, Companion companion, CharacterCard card)
    {
        var outfits = Outfits(scope, companion, card);
        return Choices(card, Tops, outfits.Select(o => o.Suite), Unlocked(sessionId).Except(Locked(card, outfits)));
    }

    /// <summary>The same for trousers.</summary>
    public List<Garment> BottomsFor(string sessionId, CharacterCard card) =>
        Choices(card, Bottoms, [OwnBottom(card)], Unlocked(sessionId));

    private List<Garment> Choices(CharacterCard card, string kind, IEnumerable<string> hers, IEnumerable<string> unlocked)
    {
        var own = hers.Select(id => Suite(card, id, kind)).OfType<Garment>().ToList();
        return
        [
            .. own,
            .. unlocked.Distinct().Where(id => own.All(o => o.Id != id)).Select(id => Suite(card, id, kind)).OfType<Garment>()
                .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>Every suite the player can wear on the character screen, for both sides: what everybody has and what this save has unlocked.</summary>
    private IEnumerable<string> Unlocked(string sessionId) =>
        (templates.CustomisationStorage ?? []).Concat(profiles.GetFullProfile(sessionId)?.CustomisationUnlocks ?? []).Select(entry => entry.Id.ToString());

    /// <summary>The tops her story hasn't given her yet.</summary>
    private static HashSet<string> Locked(CharacterCard card, List<CharacterOutfit> outfits) =>
        card.Outfits.Except(outfits).Select(o => o.Suite).Where(id => id.Length > 0).ToHashSet();

    private static string OwnBottom(CharacterCard card) => card.Outfits.FirstOrDefault()?.Bottom ?? "";

    /// <summary>A suite as the game has it. Null when it doesn't, or it is of the other kind.</summary>
    private Garment? Suite(CharacterCard card, string? id, string kind)
    {
        if (string.IsNullOrEmpty(id) || !MongoId.IsValidMongoId(id) || !templates.Customization.TryGetValue(id, out CustomizationItem? suite)
            || suite?.Properties is not { } parts || suite.Parent != kind)
        {
            return null;
        }

        var (body, hands, feet) = (Part(parts.Body), Part(parts.Hands), Part(parts.Feet));
        if (kind == Tops ? body == null || hands == null : feet == null)
        {
            return null;
        }

        var name = kind == Tops ? card.Outfits.FirstOrDefault(o => o.Suite == id)?.Name : id == OwnBottom(card) ? card.Outfits[0].BottomName : null;
        return new Garment(id, string.IsNullOrEmpty(name) ? GameName(id, suite) : name, !string.IsNullOrEmpty(name), body, hands, feet);
    }

    private string? Part(MongoId? id) => id is { } part && templates.Customization.ContainsKey(part) ? part.ToString() : null;

    private string GameName(string id, CustomizationItem suite) =>
        locales.GetLocaleDb("en").TryGetValue($"{id} Name", out var name) && !string.IsNullOrWhiteSpace(name) ? name.Trim()
        : !string.IsNullOrWhiteSpace(suite.Properties?.Name) ? suite.Properties.Name.Trim()
        : suite.Name ?? id;
}
