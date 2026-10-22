using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// Trait definitions. Written to traits.json on first start; players can edit or add their own
/// there and they show up in the menu after a server restart.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class TraitCatalog(ISptLogger<TraitCatalog> logger)
{
    private List<TraitDefinition> _traits = Defaults();
    private Dictionary<string, TraitDefinition> _byId = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<TraitDefinition> All => _traits;

    public TraitDefinition? Get(string id) => _byId.GetValueOrDefault(id);

    public void Load()
    {
        var path = Path.Combine(CompanionConfigRegistration.ModFolder, "traits.json");
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<List<TraitDefinition>>(File.ReadAllText(path), CompanionConfigRegistration.FileJson);
                if (loaded is { Count: > 0 })
                {
                    _traits = loaded.Where(t => !string.IsNullOrWhiteSpace(t.Id)).ToList();
                }
            }
            else
            {
                File.WriteAllText(path, JsonSerializer.Serialize(_traits, Json.Pretty));
            }
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not read traits.json, using built-in traits: {ex.Message}");
            _traits = Defaults();
        }

        _byId = _traits.GroupBy(t => t.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
    }

    private static List<TraitDefinition> Defaults() =>
    [
        T("loyal", "Loyal", "Has your back, no matter what.",
            "Fiercely loyal to {{user}}; takes their side and worries about them."),
        T("sarcastic", "Sarcastic", "Dry wit, rarely says anything straight.",
            "Sarcastic and dry; uses deadpan humor and teasing, but it never turns cruel toward {{user}}."),
        T("cautious", "Cautious", "Plans everything, hates unnecessary risk.",
            "Cautious and methodical; questions risky plans and prefers to scout, wait and prepare."),
        T("reckless", "Reckless", "Loves the rush, pushes every fight.",
            "Reckless adrenaline junkie; enjoys danger, pushes fights and downplays risks."),
        T("greedy", "Greedy", "Thinks in roubles.",
            "Money-minded; constantly thinks about loot value, deals and getting rich."),
        T("stoic", "Stoic", "Few words, steady nerves.",
            "Stoic and calm; speaks briefly, rarely shows emotion, steady under pressure."),
        T("talkative", "Talkative", "Never runs out of things to say.",
            "Chatty and expressive; tells stories, goes on tangents and asks {{user}} questions."),
        T("veteran", "Veteran", "Has seen too much of Tarkov.",
            "A hardened veteran of the Tarkov conflict; knows the maps, the factions and the cost of survival."),
        T("rookie", "Rookie", "New to Tarkov and it shows.",
            "Inexperienced in Tarkov; eager, a bit nervous, and looks up to {{user}} for guidance."),
        T("medic", "Field medic", "Patches people up, keeps an eye on you.",
            "Trained field medic; notices injuries, keeps an eye on {{user}}'s health and supplies, talks practically about wounds."),
        T("gunnut", "Gun nut", "Can talk about rifles for hours.",
            "Obsessed with firearms; loves talking guns, attachments, ammo and builds."),
        T("superstitious", "Superstitious", "Lucky charms and bad omens.",
            "Superstitious; believes in luck, omens and rituals before raids."),
        T("paranoid", "Paranoid", "Trusts no one. Maybe not even you.",
            "Paranoid; suspicious of strangers, factions and coincidences; always expects an ambush."),
        T("optimist", "Optimist", "Finds the bright side, somehow.",
            "Upbeat and hopeful even in Tarkov; tries to keep {{user}}'s morale up."),
        T("darkhumor", "Dark humor", "Laughs at death because what else is there.",
            "Uses grim, gallows humor about death and the horrors of Tarkov."),
        T("professional", "Professional", "Treats it like a job. Because it is.",
            "Professional contractor mindset; speaks in a clipped, mission-focused way and values discipline."),
        T("flirty", "Flirty", "Can't resist a bit of charm.",
            "Playfully flirtatious and charming with {{user}}."),
        T("grumpy", "Grumpy", "Complains about everything, shows up anyway.",
            "Grumpy and cynical; complains constantly but always comes through when it matters."),
    ];

    private static TraitDefinition T(string id, string label, string description, string prompt) =>
        new() { Id = id, Label = label, Description = description, Prompt = prompt };
}
