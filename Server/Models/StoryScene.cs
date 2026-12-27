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

    /// <summary>
    /// For arrive: where in the map the scene's parts happen, by name. A node that names one
    /// (<see cref="SceneNode.Spot"/>) is played there, in the raid, with her standing beside the player. A
    /// scene whose every spot has been marked waits for the raid; one with none, or one still unmarked,
    /// plays in the menus.
    /// </summary>
    [JsonPropertyName("spots")] public Dictionary<string, SceneSpot> Spots { get; set; } = [];

    /// <summary>True when the scene can be played in the raid: it opens at a spot, and all its spots are marked.</summary>
    [JsonIgnore]
    public bool InRaid => Spots.Count > 0 && Spots.Values.All(s => s.Marked)
                          && Nodes.TryGetValue(Start, out var first) && first.Spot != null && Spots.ContainsKey(first.Spot);

    /// <summary>What changes once the scene has been played to its end.</summary>
    [JsonPropertyName("effects")] public SceneEffects Effects { get; set; } = new();
}

/// <summary>A place in a map where part of a scene happens. x, y and z are null until the spot has been marked in game.</summary>
public record SceneSpot
{
    /// <summary>What the player is told it is: "the front doors".</summary>
    [JsonPropertyName("label")] public string Label { get; set; } = "";

    /// <summary>How she tells the player the way when asked: only what she has seen, or that they have been there.</summary>
    [JsonPropertyName("way")] public string Way { get; set; } = "";
    [JsonPropertyName("x")] public double? X { get; set; }
    [JsonPropertyName("y")] public double? Y { get; set; }
    [JsonPropertyName("z")] public double? Z { get; set; }

    /// <summary>How near the player has to be, in metres.</summary>
    [JsonPropertyName("radius")] public double Radius { get; set; } = 6;

    [JsonIgnore] public bool Marked => X != null && Y != null && Z != null;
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

    /// <summary>Flags an earlier reply set that no longer hold ("not like that", once the player has said otherwise).</summary>
    [JsonPropertyName("forgets")] public List<string> Forgets { get; set; } = [];

    /// <summary>How long it took, in minutes on her clock, on top of the talking.</summary>
    [JsonPropertyName("minutes")] public int Minutes { get; set; }

    /// <summary>True when she is asleep at the end of it.</summary>
    [JsonPropertyName("rests")] public bool Rests { get; set; }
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

    /// <summary>
    /// Out with the player, she is at the place named by <see cref="SceneTrigger.Place"/> (by road or by
    /// raid): plays in person there, one a visit, by her stage and once <see cref="SceneTrigger.After"/> is done.
    /// </summary>
    public const string Arrive = "arrive";

    /// <summary>
    /// By the fire, about a thing the player has with them (<see cref="SceneTrigger.Items"/>): offered as
    /// <see cref="SceneTrigger.Text"/> while one is carried or lies in the camp, played once.
    /// </summary>
    public const string Item = "item";

    /// <summary>
    /// Something the player can bring up again at home, while they hold the flag named by <see cref="SceneTrigger.Flag"/>:
    /// a button in her chat (<see cref="SceneTrigger.Label"/>). Never counted as played, so it can be had again until an
    /// ending of it takes the flag away.
    /// </summary>
    public const string Ask = "ask";

    /// <summary>
    /// The player spends the evening with her at home (a button in her chat): from <c>stage</c> to <c>until</c>, and
    /// with <c>area</c> and <c>level</c> only once that room is built. Once per save, one an evening.
    /// </summary>
    public const string Evening = "evening";

    /// <summary>
    /// She is having a bad day at home. She doesn't call: her chat bar says what she looks like (<see cref="SceneTrigger.Line"/>)
    /// and offers a button (<see cref="SceneTrigger.Label"/>), and if nobody comes the day passes and it is offered another
    /// time. By her stage, once <see cref="SceneTrigger.After"/> is done, on one weekday only when it names one; played once.
    /// </summary>
    public const string Low = "low";

    /// <summary>The scenes the player starts by the fire: they are lined up when picked.</summary>
    public static bool ByFire(string trigger) => trigger is Fire or Item;

    /// <summary>The scenes that only play away, with her there: never at the hideout.</summary>
    public static bool OnTrip(string trigger) => trigger is Fire or Arrive or Item;
}

public record SceneTrigger
{
    [JsonPropertyName("on")] public string On { get; set; } = "";

    /// <summary>For questCompleted: the quest. For arrive (optional): only while that quest is running.</summary>
    [JsonPropertyName("quest")] public string? Quest { get; set; }

    /// <summary>For hideoutArea: the area's name in the HideoutAreas enum, e.g. "MedStation".</summary>
    [JsonPropertyName("area")] public string? Area { get; set; }

    /// <summary>For hideoutArea: the level the area has to reach. 1 (built) when left out.</summary>
    [JsonPropertyName("level")] public int? Level { get; set; }

    /// <summary>For arrive: the place's key in travel.json, and a scene that has to have been played first (optional).</summary>
    [JsonPropertyName("place")] public string? Place { get; set; }
    [JsonPropertyName("after")] public string? After { get; set; }

    /// <summary>For item: the things it is about (any one of them), and whether playing it uses one up.</summary>
    [JsonPropertyName("items")] public List<string> Items { get; set; } = [];
    [JsonPropertyName("usedUp")] public bool UsedUp { get; set; }

    /// <summary>For item: what the player picks by the fire to start it. For ask: what the player says to start it.</summary>
    [JsonPropertyName("text")] public string Text { get; set; } = "";

    /// <summary>For low: what she is doing, as her chat bar puts it ("sitting at the table..."), and the only day of the week it happens on ("thursday").</summary>
    [JsonPropertyName("line")] public string Line { get; set; } = "";
    [JsonPropertyName("weekday")] public string? Weekday { get; set; }

    /// <summary>For ask: the flag that has to be held, and what the button says (low: the button too).</summary>
    [JsonPropertyName("flag")] public string? Flag { get; set; }
    [JsonPropertyName("label")] public string Label { get; set; } = "";

    /// <summary>For fire, item and arrive: the lowest and highest relationship stage it fits.</summary>
    [JsonPropertyName("stage")] public int? Stage { get; set; }
    [JsonPropertyName("until")] public int? Until { get; set; }
}

public record SceneNode
{
    /// <summary>What the character says or does here. One chat message.</summary>
    [JsonPropertyName("text")] public string Text { get; set; } = "";

    /// <summary>The same moment worded for the player's side ("bear", "usec"), where it matters to her. A side not listed gets <see cref="Text"/>.</summary>
    [JsonPropertyName("bySide")] public Dictionary<string, string>? BySide { get; set; }

    public string TextFor(string side) =>
        BySide?.GetValueOrDefault(side.ToLowerInvariant()) is { Length: > 0 } text ? text : Text;

    /// <summary>Replies the player can pick. Empty means the character keeps going (see Next) or the scene ends.</summary>
    [JsonPropertyName("choices")] public List<SceneChoice> Choices { get; set; } = [];

    /// <summary>For a node without choices: the node that follows straight away. Lets branches rejoin.</summary>
    [JsonPropertyName("next")] public string? Next { get; set; }

    /// <summary>For an arrive scene played in the raid: the spot (a name in the scene's spots) this node waits for. Null: where the last one was.</summary>
    [JsonPropertyName("spot")] public string? Spot { get; set; }

    /// <summary>For a node the scene ends on: what changes when it ends here, on top of the scene's own effects.</summary>
    [JsonPropertyName("effects")] public SceneEffects? Effects { get; set; }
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
