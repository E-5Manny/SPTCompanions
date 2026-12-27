using System.Text.Json.Serialization;

namespace SPTCompanions.Server.Models;

// ---------- Rules (road.json "camp") ----------

/// <summary>
/// The player's camp: pitched at one place, with storage they can leave things in while they raid, and a
/// night there that can give raid-long conditions when it is comfortable (a fire, bedding) and, with her,
/// when they talked or shared something.
/// </summary>
public record CampRules
{
    /// <summary>The storage container: a copy of a game container under an id of our own, with no filters.</summary>
    [JsonPropertyName("storage")] public CampStorage Storage { get; set; } = new();

    /// <summary>What lights a fire: an igniter (used up or kept) and fuel (used up).</summary>
    [JsonPropertyName("fire")] public CampFire Fire { get; set; } = new();

    /// <summary>What makes a bed: kept, never used up.</summary>
    [JsonPropertyName("bedding")] public CampBedding Bedding { get; set; } = new();

    /// <summary>What can be shared with her by the fire: a drink, or cigarettes. Used up.</summary>
    [JsonPropertyName("share")] public List<CampShare> Share { get; set; } = [];

    /// <summary>A meal before sleeping: any food, used up; the night then costs no energy or water and gives this.</summary>
    [JsonPropertyName("meal")] public CampMeal? Meal { get; set; }

    /// <summary>Rested, Medic's Watch: buff sets added to the game's globals, applied for the whole next PMC raid.</summary>
    [JsonPropertyName("conditions")] public List<CampCondition> Conditions { get; set; } = [];

    /// <summary>A talk by the fire when no fire scene is left: lines the player and she say, one pair picked.</summary>
    [JsonPropertyName("talks")] public List<CampTalk> Talks { get; set; } = [];

    /// <summary>How many things to talk about her chat offers at once by the fire; the rest follow as these are had.</summary>
    [JsonPropertyName("offered")] public int Offered { get; set; } = 4;

    /// <summary>The page's lines, and hers.</summary>
    [JsonPropertyName("lines")] public CampLines Lines { get; set; } = new();

    /// <summary>Messages with her in person that count as a talk by the fire.</summary>
    [JsonPropertyName("talkMessages")] public int TalkMessages { get; set; } = 3;
}

public record CampStorage
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("copyOf")] public string CopyOf { get; set; } = "";
    [JsonPropertyName("cellsH")] public int CellsH { get; set; } = 10;
    [JsonPropertyName("cellsV")] public int CellsV { get; set; } = 10;
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("shortName")] public string ShortName { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
}

public record CampFire
{
    /// <summary>Lighters and the like: a fire lit with one keeps it.</summary>
    [JsonPropertyName("kept")] public List<string> Kept { get; set; } = [];

    /// <summary>Matches: one is used up a night when no lighter is there.</summary>
    [JsonPropertyName("usedUp")] public List<string> UsedUp { get; set; } = [];

    /// <summary>Fuel: one used up a night.</summary>
    [JsonPropertyName("fuel")] public List<string> Fuel { get; set; } = [];
}

public record CampBedding
{
    [JsonPropertyName("tpl")] public List<string> Tpl { get; set; } = [];
    [JsonPropertyName("count")] public int Count { get; set; } = 1;
}

public record CampShare
{
    /// <summary>"drink" or "smoke": which of her lines answers it.</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("tpl")] public List<string> Tpl { get; set; } = [];

    /// <summary>The player handing it over, in her chat, with {{item}}.</summary>
    [JsonPropertyName("give")] public string Give { get; set; } = "";

    /// <summary>What she does with it, one picked, as a line of her chat (her actions in *italics*), with {{item}}.</summary>
    [JsonPropertyName("her")] public List<string> Her { get; set; } = [];

    /// <summary>What she is told about it, with {{user}}, {{char}} and {{item}}.</summary>
    [JsonPropertyName("told")] public string Told { get; set; } = "";
}

public record CampMeal
{
    /// <summary>Item base classes that count as a meal.</summary>
    [JsonPropertyName("parents")] public List<string> Parents { get; set; } = [];
    [JsonPropertyName("bars")] public RoadBars Bars { get; set; } = new();
}

public record CampCondition
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("blurb")] public string Blurb { get; set; } = "";

    /// <summary>The buff set's name in the game's globals (Health.Effects.Stimulator.Buffs).</summary>
    [JsonPropertyName("buff")] public string Buff { get; set; } = "";
    [JsonPropertyName("buffs")] public List<CampBuff> Buffs { get; set; } = [];

    /// <summary>What earns it: "comfort" (a fire and bedding), "her" (with her, and a talk or something shared).</summary>
    [JsonPropertyName("needs")] public string Needs { get; set; } = "";

    /// <summary>What the morning card says when it is earned.</summary>
    [JsonPropertyName("morning")] public string Morning { get; set; } = "";

    /// <summary>What she is told about it, with {{user}} and {{char}}.</summary>
    [JsonPropertyName("told")] public string Told { get; set; } = "";
}

public record CampBuff
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("value")] public double Value { get; set; }
}

public record CampTalk
{
    /// <summary>Its id, so each is had once on a save.</summary>
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("you")] public string You { get; set; } = "";
    [JsonPropertyName("her")] public string Her { get; set; } = "";

    /// <summary>Lowest and highest relationship stage it fits.</summary>
    [JsonPropertyName("stage")] public int Stage { get; set; }
    [JsonPropertyName("until")] public int Until { get; set; } = 99;
}

public record CampLines
{
    [JsonPropertyName("pitched")] public string Pitched { get; set; } = "";
    [JsonPropertyName("struck")] public string Struck { get; set; } = "";
    [JsonPropertyName("storage")] public string Storage { get; set; } = "";

    /// <summary>By the fire: the option that starts her fire scene, and what shows with nothing left to talk about.</summary>
    [JsonPropertyName("fireScene")] public string FireScene { get; set; } = "";
    [JsonPropertyName("fireDone")] public string FireDone { get; set; } = "";

    /// <summary>Her line on the camp page, one picked by the day: plain speech.</summary>
    [JsonPropertyName("her")] public List<string> Her { get; set; } = [];

    /// <summary>When she takes the watch, and when the player does.</summary>
    [JsonPropertyName("herWatch")] public List<string> HerWatch { get; set; } = [];
    [JsonPropertyName("yourWatch")] public List<string> YourWatch { get; set; } = [];

    /// <summary>The morning card, with her and alone.</summary>
    [JsonPropertyName("morningWithHer")] public List<string> MorningWithHer { get; set; } = [];

    /// <summary>What she is told about her watch, with {{user}} and {{char}}.</summary>
    [JsonPropertyName("herWatchTold")] public string HerWatchTold { get; set; } = "";
    [JsonPropertyName("yourWatchTold")] public string YourWatchTold { get; set; } = "";

    /// <summary>
    /// What the model is told while she is out with {{user}}: <c>awayTold</c> always (nothing of the bunker
    /// is around them), <c>campTold</c> at their camp ({{place}}), <c>fireTold</c> once they have sat down by
    /// the fire that evening.
    /// </summary>
    [JsonPropertyName("awayTold")] public string AwayTold { get; set; } = "";
    [JsonPropertyName("campTold")] public string CampTold { get; set; } = "";
    [JsonPropertyName("fireTold")] public string FireTold { get; set; } = "";
}

// ---------- Per save ----------

public record CampState
{
    /// <summary>The place key it is pitched at.</summary>
    [JsonPropertyName("place")] public string Place { get; set; } = "";

    /// <summary>Real time (unix seconds) it was pitched.</summary>
    [JsonPropertyName("pitchedAt")] public long PitchedAt { get; set; }
}
