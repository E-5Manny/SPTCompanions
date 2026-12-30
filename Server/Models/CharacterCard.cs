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

    /// <summary>Her 3D look when she comes on a raid: customization ids (the game's or a mod's). Null: she can't come.</summary>
    [JsonPropertyName("appearance")] public CharacterAppearance? Appearance { get; set; }

    /// <summary>What she can wear on a raid, in the order she gets it: the first is what she has from the start.</summary>
    [JsonPropertyName("outfits")] public List<CharacterOutfit> Outfits { get; set; } = [];

    /// <summary>Their portraits in the Companions screen. The first is the usual one.</summary>
    [JsonPropertyName("portraits")] public List<CharacterPortrait> Portraits { get; set; } = [];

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

    /// <summary>Where in the hideout the character can be put to work, and how much faster crafts run there. Null when nowhere.</summary>
    [JsonPropertyName("work")] public WorkRules? Work { get; set; }

    /// <summary>
    /// The cat from Tarkin's Hideout Cat, when that mod is in the game: what the character is told
    /// about it and the lines it gets beside hers. Null when the character never mentions a cat.
    /// </summary>
    [JsonPropertyName("cat")] public CatRules? Cat { get; set; }

    /// <summary>What the character knows about the player's Scav runs, once the scene that tells her has played. Null when she is never told.</summary>
    [JsonPropertyName("scav")] public ScavRules? Scav { get; set; }

    /// <summary>The rules of the character's loot runs, from runs.json next to the card. Null when they have none.</summary>
    [JsonIgnore] public RunRules? Runs { get; set; }

    /// <summary>Where the player can be between raids and what is there, from travel.json next to the card. Null when none.</summary>
    [JsonIgnore] public TravelRules? Travel { get; set; }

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

/// <summary>
/// The character's work in the hideout. While they work at an area, its crafts take <c>reduction</c>
/// less time: the area's base, plus every boost the story has earned for it, at most <see cref="Cap"/>.
/// </summary>
public record WorkRules
{
    /// <summary>The most a craft's time can be cut, as a share (0.35 is 35% less time).</summary>
    [JsonPropertyName("cap")] public double Cap { get; set; } = 0.35;

    /// <summary>Keyed by hideout area name (HideoutAreas enum).</summary>
    [JsonPropertyName("areas")] public Dictionary<string, WorkArea> Areas { get; set; } = [];

    [JsonPropertyName("boosts")] public List<WorkBoost> Boosts { get; set; } = [];

    /// <summary>
    /// What she does when she isn't working, keyed by relationship stage: the highest key at or below
    /// her stage applies, so her days follow her story (hurt, then light work, then everything).
    /// </summary>
    [JsonPropertyName("routine")] public Dictionary<int, RoutineStage> Routine { get; set; } = [];

    /// <summary>
    /// More lines for her routine that hold only while a hideout area stands at some level: a can eaten cold
    /// until there is a kitchen, the sofa once there is one.
    /// </summary>
    [JsonPropertyName("home")] public List<HomeLines> Home { get; set; } = [];

    /// <summary>Where she can be found in the hideout: places in its areas, and one with no area for everything else.</summary>
    [JsonPropertyName("stands")] public List<HideoutStand> Stands { get; set; } = [];

    /// <summary>
    /// Her place as the hideout is built now. Asleep: where she sleeps, or null when there is no such place yet. Otherwise the first one that
    /// names her <paramref name="line"/>, then the first of the <paramref name="area"/> what she does belongs to, then the one with no area.
    /// </summary>
    public HideoutStand? StandAt(string? area, string? line, bool asleep, IReadOnlyDictionary<string, int> built)
    {
        var fits = Stands.Where(s => s.Asleep == asleep && s.Area.Length > 0 && built.GetValueOrDefault(s.Area) is var level
                                     && level >= s.Level && level <= (s.Until ?? int.MaxValue)).ToList();
        return asleep
            ? fits.FirstOrDefault()
            : fits.FirstOrDefault(s => line != null && s.Lines.Contains(line))
              ?? fits.FirstOrDefault(s => string.Equals(s.Area, area, StringComparison.OrdinalIgnoreCase))
              ?? Usual;
    }

    /// <summary>For testing: every place awake that fits this hideout, or those with one of these poses, in the order they are asked for.</summary>
    public List<HideoutStand> Tour(string poses, IReadOnlyDictionary<string, int> built)
    {
        var fits = Stands.Where(s => !s.Asleep && (s.Area.Length == 0 || (built.GetValueOrDefault(s.Area) is var level
                                     && level >= s.Level && level <= (s.Until ?? int.MaxValue)))).ToList();
        var asked = poses.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return asked.SelectMany(pose => fits.Where(s => pose.Equals("all", StringComparison.OrdinalIgnoreCase)
                                                        || pose.Equals(s.Pose, StringComparison.OrdinalIgnoreCase))).Distinct().ToList();
    }

    /// <summary>Where she is when no other place fits.</summary>
    [JsonIgnore] public HideoutStand? Usual => Stands.FirstOrDefault(s => s.Area.Length == 0);

    /// <summary>The routine for a character at <paramref name="stage"/>. Null when there is none.</summary>
    public RoutineStage? RoutineAt(int stage) =>
        Routine.Where(r => r.Key <= stage).OrderByDescending(r => r.Key).Select(r => r.Value).FirstOrDefault();
}

public record RoutineStage
{
    /// <summary>When she sleeps on her own at this stage, "22:00-08:00". Empty means the usual hours.</summary>
    [JsonPropertyName("sleep")] public string Sleep { get; set; } = "";

    /// <summary>Her lines by part of the day (DayParts names).</summary>
    [JsonPropertyName("lines")] public Dictionary<string, List<string>> Lines { get; set; } = [];
}

public record HomeLines
{
    /// <summary>Hideout area (HideoutAreas name) and the levels it has to stand at: from <see cref="Level"/> to <see cref="Until"/>.</summary>
    [JsonPropertyName("area")] public string Area { get; set; } = "";
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("until")] public int? Until { get; set; }

    /// <summary>The relationship stages the lines fit.</summary>
    [JsonPropertyName("stage")] public int Stage { get; set; }
    [JsonPropertyName("untilStage")] public int? UntilStage { get; set; }

    /// <summary>Her lines by part of the day (DayParts names).</summary>
    [JsonPropertyName("lines")] public Dictionary<string, List<string>> Lines { get; set; } = [];

    public bool Holds(IReadOnlyDictionary<string, int> built, int stage)
    {
        var level = built.GetValueOrDefault(Area);
        return level >= Level && level <= (Until ?? int.MaxValue) && stage >= Stage && stage <= (UntilStage ?? int.MaxValue);
    }
}

/// <summary>
/// A place in the hideout, which way she faces there (degrees) and the pose she is in: one of the game's mannequin poses, or one of ours
/// (HideoutPose in the client): "table", "arms", "mug", "counter", "chairback", "sit", "stool", "bench", "sofa", "desk", "radio", "read", "lie", "asleep". Standing, the place is where her feet are; sitting or lying,
/// where her hips are, on the floor under them; lying, she faces the way her feet point.
/// </summary>
public record HideoutStand
{
    /// <summary>Hideout area (HideoutAreas name) and the levels the place is right for. Empty: where she is when no other place fits.</summary>
    [JsonPropertyName("area")] public string Area { get; set; } = "";
    [JsonPropertyName("level")] public int Level { get; set; }
    [JsonPropertyName("until")] public int? Until { get; set; }

    [JsonPropertyName("x")] public float X { get; set; }
    [JsonPropertyName("y")] public float Y { get; set; }
    [JsonPropertyName("z")] public float Z { get; set; }
    [JsonPropertyName("facing")] public float Facing { get; set; }
    [JsonPropertyName("pose")] public string Pose { get; set; } = "standing";

    /// <summary>Something of the hideout's own she has in her hands: the name of the object in the game's scene. She gets a copy.</summary>
    [JsonPropertyName("holds")] public string Holds { get; set; } = "";

    /// <summary>Things lying where she sits, by their names in the game's scene: out of sight while she is there.</summary>
    [JsonPropertyName("clears")] public List<string> Clears { get; set; } = [];

    /// <summary>A chair for her where the hideout has none. Null when she needs none.</summary>
    [JsonPropertyName("chair")] public HideoutChair? Chair { get; set; }

    /// <summary>Where she is while she sleeps, and at no other time.</summary>
    [JsonPropertyName("asleep")] public bool Asleep { get; set; }

    /// <summary>Lines of hers that put her here, whatever area they are about: "checking the door, the way she does every morning".</summary>
    [JsonPropertyName("lines")] public List<string> Lines { get; set; } = [];
}

/// <summary>A copy of one of the hideout's own chairs, and where it stands.</summary>
public record HideoutChair
{
    /// <summary>The name of the chair in the game's scene.</summary>
    [JsonPropertyName("copy")] public string Copy { get; set; } = "";
    [JsonPropertyName("x")] public float X { get; set; }
    [JsonPropertyName("y")] public float Y { get; set; }
    [JsonPropertyName("z")] public float Z { get; set; }

    /// <summary>The way somebody sitting on it faces (degrees).</summary>
    [JsonPropertyName("facing")] public float Facing { get; set; }
}

public record WorkArea
{
    /// <summary>A story unlock the area waits for. Empty when it is open from the start.</summary>
    [JsonPropertyName("needs")] public string Needs { get; set; } = "";

    /// <summary>How much less time a craft takes there from the moment the area opens.</summary>
    [JsonPropertyName("base")] public double Base { get; set; }

    /// <summary>What the character is doing there, one picked at a time: "sorting the dressings by lot".</summary>
    [JsonPropertyName("lines")] public List<string> Lines { get; set; } = [];

    /// <summary>Lines for one part of the day only (DayParts names), used before <see cref="Lines"/> at that time.</summary>
    [JsonPropertyName("at")] public Dictionary<string, List<string>> At { get; set; } = [];
}

/// <summary>
/// The hideout cat (another mod's). It is only ever mentioned while the game says that mod is loaded
/// and the cat is in the hideout, and only after the scene in which she meets it.
/// </summary>
public record CatRules
{
    /// <summary>What the model is told about the cat, with {{coat}} for its coat ("a grey cat").</summary>
    [JsonPropertyName("about")] public string About { get; set; } = "";

    /// <summary>Added to <see cref="About"/> once the scene about the player petting it has played.</summary>
    [JsonPropertyName("petted")] public string Petted { get; set; } = "";

    /// <summary>What the cat is up to while she is awake: whole sentences, shown beside her own line.</summary>
    [JsonPropertyName("lines")] public List<string> Lines { get; set; } = [];

    /// <summary>The same while she is asleep.</summary>
    [JsonPropertyName("asleep")] public List<string> Asleep { get; set; } = [];

    /// <summary>How often a new part of the day has a line about the cat at all (0 to 1).</summary>
    [JsonPropertyName("chance")] public double Chance { get; set; } = 0.6;
}

/// <summary>
/// The player's Scav runs, as the story has them: one of Fence's Scavs goes out on the player's word
/// and brings the bag to the door. Told to the model once the scene in which she meets the first one has played.
/// </summary>
public record ScavRules
{
    /// <summary>What the model is told about the arrangement.</summary>
    [JsonPropertyName("about")] public string About { get; set; } = "";

    /// <summary>Added to <see cref="About"/> once the Scav case is built: how the men leave the bag since.</summary>
    [JsonPropertyName("case")] public string Case { get; set; } = "";
}

public record WorkBoost
{
    /// <summary>The story unlock that earns it.</summary>
    [JsonPropertyName("needs")] public string Needs { get; set; } = "";
    [JsonPropertyName("area")] public string Area { get; set; } = "";

    /// <summary>Added to the area's reduction.</summary>
    [JsonPropertyName("add")] public double Add { get; set; }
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

    /// <summary>The relationship stage the quest waits for, on top of the game's own conditions. Null: none.</summary>
    [JsonPropertyName("stage")] public int? Stage { get; set; }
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

/// <summary>Something her story gives her to wear on raids. The first is what she has from the start, trousers included.</summary>
public record CharacterOutfit
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";

    /// <summary>The story unlock it waits for. Empty when she has it from the start.</summary>
    [JsonPropertyName("needs")] public string Needs { get; set; } = "";

    /// <summary>The top, one of the game's suites (body and hands), and on the first outfit her own trousers with their name.</summary>
    [JsonPropertyName("suite")] public string Suite { get; set; } = "";
    [JsonPropertyName("bottom")] public string Bottom { get; set; } = "";
    [JsonPropertyName("bottomName")] public string BottomName { get; set; } = "";

    /// <summary>What the model is told once she has it, and then whether she goes out in it or not.</summary>
    [JsonPropertyName("about")] public string About { get; set; } = "";
    [JsonPropertyName("worn")] public string Worn { get; set; } = "";
    [JsonPropertyName("kept")] public string Kept { get; set; } = "";

    /// <summary>More of what she can be doing at home once she has it, by part of the day (as the routine's lines).</summary>
    [JsonPropertyName("lines")] public Dictionary<string, List<string>> Lines { get; set; } = [];

    public bool Has(ICollection<string> unlocks) => Needs.Length == 0 || unlocks.Contains(Needs);
}

/// <summary>A portrait of theirs, in one of the tops they can wear. The first is the usual one, shown in anything without a portrait of its own.</summary>
public record CharacterPortrait
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";

    /// <summary>The top they wear in it, one of the game's suites: it is theirs to pick once they can wear that.</summary>
    [JsonPropertyName("suite")] public string Suite { get; set; } = "";

    /// <summary>The picture, next to the card, and the one for while they are asked out, in their gear. No second one: the usual one's.</summary>
    [JsonPropertyName("picture")] public string Picture { get; set; } = "";
    [JsonPropertyName("geared")] public string Geared { get; set; } = "";
}

/// <summary>Customization ids for a character's body in raid, as card.json "appearance" has them.</summary>
public record CharacterAppearance
{
    [JsonPropertyName("head")] public string Head { get; set; } = "";
    [JsonPropertyName("body")] public string Body { get; set; } = "";
    [JsonPropertyName("hands")] public string Hands { get; set; } = "";
    [JsonPropertyName("feet")] public string Feet { get; set; } = "";
    [JsonPropertyName("voice")] public string Voice { get; set; } = "";

    /// <summary>In the hideout, while her own head isn't installed: one of the game's, under a mask.</summary>
    [JsonPropertyName("standIn")] public CharacterStandIn? StandIn { get; set; }
}

/// <summary>A head every install has, and what covers it: a customization id and two item ids.</summary>
public record CharacterStandIn
{
    [JsonPropertyName("head")] public string Head { get; set; } = "";
    [JsonPropertyName("faceCover")] public string FaceCover { get; set; } = "";
    [JsonPropertyName("headwear")] public string Headwear { get; set; } = "";
}
