using System.Text.Json.Serialization;

namespace SPTCompanions.Server.Models;

/// <summary>
/// A scripted exchange at a story-important moment. The character's lines and the replies the
/// player can pick are all written in advance, so the story can't be talked off course. Lives in
/// Characters/&lt;id&gt;/scenes/*.json.
/// </summary>
public record StoryScene
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("trigger")] public SceneTrigger Trigger { get; set; } = new();

    /// <summary>Id of the node the scene opens on.</summary>
    [JsonPropertyName("start")] public string Start { get; set; } = "";

    [JsonPropertyName("nodes")] public Dictionary<string, SceneNode> Nodes { get; set; } = [];

    /// <summary>
    /// The part of the day the scene is set in (one of <c>DayParts</c>), when its text names one
    /// ("tonight"). The story clock moves forward to it before the scene starts. Null: any time.
    /// </summary>
    [JsonPropertyName("at")] public string? At { get; set; }

    /// <summary>What changes once the scene has been played to its end.</summary>
    [JsonPropertyName("effects")] public SceneEffects Effects { get; set; } = new();
}

public record SceneEffects
{
    /// <summary>Relationship stage the story has reached by the end of the scene. Only ever moves it forward.</summary>
    [JsonPropertyName("stage")] public int? Stage { get; set; }

    /// <summary>
    /// Things the story opens up from here on, by name (declared under "unlocks" in card.json).
    /// The scene only records them; the feature behind a name checks for it.
    /// </summary>
    [JsonPropertyName("unlocks")] public List<string> Unlocks { get; set; } = [];
}

public static class SceneTriggers
{
    /// <summary>The first time the player talks to the character (their chat is still empty).</summary>
    public const string FirstMeeting = "firstMeeting";

    /// <summary>The player turned in the quest named by <see cref="SceneTrigger.Quest"/>.</summary>
    public const string QuestCompleted = "questCompleted";

    /// <summary>The player built or upgraded the hideout area named by <see cref="SceneTrigger.Area"/>.</summary>
    public const string HideoutArea = "hideoutArea";

    /// <summary>The hideout cat (Tarkin's Hideout Cat) is in the hideout, which the game client reports: she meets it.</summary>
    public const string Cat = "cat";

    /// <summary>The player petted the hideout cat for the first time, after she met it.</summary>
    public const string CatPetted = "catPetted";

    /// <summary>The first Scav run that comes back: one of Fence's Scavs knocks at the door with the bag.</summary>
    public const string ScavRun = "scavRun";

    /// <summary>A talk by the fire at the player's camp, with her there (road.json camp): one played per evening asked for, in the order listed, by her stage.</summary>
    public const string Fire = "fire";
}

public record SceneTrigger
{
    [JsonPropertyName("on")] public string On { get; set; } = "";
    [JsonPropertyName("quest")] public string? Quest { get; set; }

    /// <summary>For hideoutArea: the area's name in the HideoutAreas enum, e.g. "MedStation".</summary>
    [JsonPropertyName("area")] public string? Area { get; set; }

    /// <summary>For hideoutArea: the level the area has to reach. 1 (built) when left out.</summary>
    [JsonPropertyName("level")] public int? Level { get; set; }

    /// <summary>For fire: the lowest and highest relationship stage it fits.</summary>
    [JsonPropertyName("stage")] public int? Stage { get; set; }
    [JsonPropertyName("until")] public int? Until { get; set; }
}

public record SceneNode
{
    /// <summary>What the character says or does here. One chat message.</summary>
    [JsonPropertyName("text")] public string Text { get; set; } = "";

    /// <summary>Replies the player can pick. Empty means the character keeps going (see Next) or the scene ends.</summary>
    [JsonPropertyName("choices")] public List<SceneChoice> Choices { get; set; } = [];

    /// <summary>For a node without choices: the node that follows straight away. Lets branches rejoin.</summary>
    [JsonPropertyName("next")] public string? Next { get; set; }
}

public record SceneChoice
{
    /// <summary>The player's reply, shown on the button and then posted as their message.</summary>
    [JsonPropertyName("text")] public string Text { get; set; } = "";

    /// <summary>Node the character answers with. Leave out to end the scene on this reply.</summary>
    [JsonPropertyName("next")] public string? Next { get; set; }

    /// <summary>Flags to remember (see flagNotes in card.json). They colour later conversation, never the plot.</summary>
    [JsonPropertyName("flags")] public List<string> Flags { get; set; } = [];
}

/// <summary>Where one profile stands in one character's story. Stored with the companion data.</summary>
public record StoryProgress
{
    [JsonPropertyName("activeScene")] public string? ActiveScene { get; set; }
    [JsonPropertyName("activeNode")] public string? ActiveNode { get; set; }

    /// <summary>Scenes waiting for the player to open the chat, in order.</summary>
    [JsonPropertyName("queued")] public List<string> Queued { get; set; } = [];

    [JsonPropertyName("done")] public List<string> Done { get; set; } = [];
    [JsonPropertyName("flags")] public List<string> Flags { get; set; } = [];

    /// <summary>What the story has opened up so far (see SceneEffects.Unlocks).</summary>
    [JsonPropertyName("unlocks")] public List<string> Unlocks { get; set; } = [];
}
