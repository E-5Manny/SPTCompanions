using System.Text.Json.Serialization;

namespace SPTCompanions.Server.Models;

/// <summary>
/// A character that ships with the mod: who they are, how they open, and how their relationship
/// with the player changes as the story moves on. Lives in Characters/&lt;id&gt;/ (card.json plus
/// personality.md, greeting.md and examples.md for the long texts) and is embedded in the DLL.
/// </summary>
public record CharacterCard
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";

    /// <summary>Raise this when the card's text changes, so existing saves pick up the new text.</summary>
    [JsonPropertyName("version")] public int Version { get; set; } = 1;

    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("callsign")] public string Callsign { get; set; } = "";
    [JsonPropertyName("tagline")] public string Tagline { get; set; } = "";
    [JsonPropertyName("traits")] public List<string> Traits { get; set; } = [];
    [JsonPropertyName("speechStyle")] public string SpeechStyle { get; set; } = "";

    /// <summary>Filled from personality.md, greeting.md and examples.md when left out of card.json.</summary>
    [JsonPropertyName("personality")] public string Personality { get; set; } = "";
    [JsonPropertyName("greeting")] public string Greeting { get; set; } = "";
    [JsonPropertyName("exampleDialogue")] public string ExampleDialogue { get; set; } = "";

    /// <summary>Relationship stages in story order. A companion's StoryStage is an index into this.</summary>
    [JsonPropertyName("stages")] public List<StoryStage> Stages { get; set; } = [];

    [JsonPropertyName("hideout")] public HideoutScene? Hideout { get; set; }

    /// <summary>
    /// Set when the character is also a trader. The trader itself (trader/base.json, assort.json,
    /// quests.json, locale.json, avatar.png next to the card) is in the game's own data formats.
    /// </summary>
    [JsonPropertyName("traderId")] public string? TraderId { get; set; }

    /// <summary>What the character knows about the quests they give, so chat stays consistent with them.</summary>
    [JsonPropertyName("jobs")] public List<StoryJob> Jobs { get; set; } = [];

    /// <summary>
    /// What each story flag means, told to the model once the player has earned it. Flags are set by
    /// the replies the player picks in scenes.
    /// </summary>
    [JsonPropertyName("flagNotes")] public Dictionary<string, string> FlagNotes { get; set; } = [];

    /// <summary>
    /// The things a scene can open up (see SceneEffects.Unlocks), each with a line saying what it is.
    /// A register for whoever writes the story; the features themselves live in code.
    /// </summary>
    [JsonPropertyName("unlocks")] public Dictionary<string, string> Unlocks { get; set; } = [];

    /// <summary>
    /// Things a quest can't be finished without, which the character therefore makes sure the player
    /// has while that quest is running: sent again by messenger when they are gone.
    /// </summary>
    [JsonPropertyName("lent")] public List<LentItem> Lent { get; set; } = [];

    /// <summary>The rules of the character's loot runs, from runs.json next to the card. Null when they have none.</summary>
    [JsonIgnore] public RunRules? Runs { get; set; }

    /// <summary>Scripted scenes from the scenes/ folder next to the card, keyed by scene id.</summary>
    [JsonIgnore] public Dictionary<string, StoryScene> Scenes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Extra card text from &lt;mod folder&gt;/characters/&lt;id&gt;.local.md. Never shipped: it is
    /// the player's own addition and stays on their machine.
    /// </summary>
    [JsonIgnore] public string LocalNotes { get; set; } = "";
}

public record LentItem
{
    [JsonPropertyName("quest")] public string Quest { get; set; } = "";

    /// <summary>Item id: one of the character's own items or any game item, such as a key.</summary>
    [JsonPropertyName("item")] public string Item { get; set; } = "";

    /// <summary>The quest objective the item is for. Once that is met the item is no longer replaced.</summary>
    [JsonPropertyName("until")] public string Until { get; set; } = "";

    /// <summary>What the character says in the messenger when she sends it. Plain speech.</summary>
    [JsonPropertyName("line")] public string Line { get; set; } = "";
}

public record StoryStage
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";

    /// <summary>Where the two of them stand at this point, including what the character keeps to themselves.</summary>
    [JsonPropertyName("relationship")] public string Relationship { get; set; } = "";
}

public record StoryJob
{
    [JsonPropertyName("questId")] public string QuestId { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";

    /// <summary>What was asked and why, from the character's side.</summary>
    [JsonPropertyName("brief")] public string Brief { get; set; } = "";

    /// <summary>How it went and what it meant to them, once the quest is completed.</summary>
    [JsonPropertyName("done")] public string Done { get; set; } = "";
}

/// <summary>How the character experiences the hideout, so the scene follows what the player has built.</summary>
public record HideoutScene
{
    [JsonPropertyName("intro")] public string Intro { get; set; } = "";

    /// <summary>Keyed by hideout area name (HideoutAreas enum), in the order they should be described.</summary>
    [JsonPropertyName("areas")] public Dictionary<string, AreaScene> Areas { get; set; } = [];
}

public record AreaScene
{
    /// <summary>What it is like without this area. Leave empty to say nothing.</summary>
    [JsonPropertyName("missing")] public string Missing { get; set; } = "";

    /// <summary>What it is like once the area exists, when <see cref="Levels"/> has nothing for its level.</summary>
    [JsonPropertyName("built")] public string Built { get; set; } = "";

    /// <summary>
    /// What it is like at each level, keyed by level. An area between two entries uses the lower one,
    /// so a level that looks the same as the one before needs no text of its own.
    /// </summary>
    [JsonPropertyName("levels")] public Dictionary<int, string> Levels { get; set; } = [];

    /// <summary>The text for an area that stands at <paramref name="level"/>. Empty when there is none.</summary>
    public string At(int level)
    {
        var text = Levels.Where(l => l.Key <= level && !string.IsNullOrWhiteSpace(l.Value))
            .OrderByDescending(l => l.Key)
            .Select(l => l.Value)
            .FirstOrDefault();
        return (text ?? Built).Trim();
    }
}
