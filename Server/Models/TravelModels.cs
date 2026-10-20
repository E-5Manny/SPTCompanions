using System.Text.Json.Serialization;

namespace SPTCompanions.Server.Models;

// ---------- Rules (travel.json next to the story character's card) ----------

/// <summary>
/// Where the player can be between raids and what is there: the home places, every map grouped into
/// places, where each trader lives, and where a death wakes them up. Authored data; the code only
/// applies it. A map that no place lists is a place of its own; a trader no entry names is everywhere.
/// </summary>
public record TravelRules
{
    /// <summary>The places that are home: from any of them every home map (and their neighbours) can be picked, and the hideout is there.</summary>
    [JsonPropertyName("home")] public List<string> Home { get; set; } = [];

    /// <summary>Places by key: their name and the game's location ids that are that place (Factory by day and by night).</summary>
    [JsonPropertyName("places")] public Dictionary<string, TravelPlace> Places { get; set; } = [];

    /// <summary>
    /// Which places border which (the game has a transit both ways between them; Labs also borders
    /// Ground Zero). A PMC raid can start where the player is or on a neighbouring place; anything
    /// further is reached through transits and extracts. Listed both ways.
    /// </summary>
    [JsonPropertyName("neighbours")] public Dictionary<string, List<string>> Neighbours { get; set; } = [];

    /// <summary>An ordinary extract from these places leaves the player somewhere else (out of the Lab is out in the city).</summary>
    [JsonPropertyName("extractTo")] public Dictionary<string, string> ExtractTo { get; set; } = [];

    /// <summary>Trader id to the place they trade from; "home" for the hideout.</summary>
    [JsonPropertyName("traders")] public Dictionary<string, string> Traders { get; set; } = [];

    /// <summary>Where the player comes to after a death, by story stage (the highest stage at or below hers applies).</summary>
    [JsonPropertyName("wake")] public List<TravelWake> Wake { get; set; } = [];

    /// <summary>Talking to her over the radio while away from home. Null: no radio.</summary>
    [JsonPropertyName("radio")] public TravelRadio? Radio { get; set; }
}

/// <summary>The radio: open away from home once the story has given them both headsets.</summary>
public record TravelRadio
{
    /// <summary>The story unlock it waits for ("perk-comms", from "On the Net"); empty: always.</summary>
    [JsonPropertyName("needs")] public string Needs { get; set; } = "";

    /// <summary>What the player is told when she doesn't answer (asleep).</summary>
    [JsonPropertyName("asleep")] public string Asleep { get; set; } = "";

    /// <summary>What the model is told while they talk on the radio, with {{user}}, {{char}} and {{legs}} ("2 raids").</summary>
    [JsonPropertyName("prompt")] public string Prompt { get; set; } = "";

    /// <summary>Written check-ins: works with no AI key.</summary>
    [JsonPropertyName("checkins")] public List<TravelCheckin> Checkins { get; set; } = [];
}

/// <summary>One check-in: the player's call and her answer.</summary>
public record TravelCheckin
{
    [JsonPropertyName("player")] public string Player { get; set; } = "";
    [JsonPropertyName("reply")] public string Reply { get; set; } = "";

    /// <summary>Only at these parts of the day (DayParts names); empty: any time.</summary>
    [JsonPropertyName("parts")] public List<string> Parts { get; set; } = [];

    /// <summary>Only once the trip is at least this many raids long.</summary>
    [JsonPropertyName("minLegs")] public int MinLegs { get; set; }
}

public record TravelPlace
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("maps")] public List<string> Maps { get; set; } = [];
}

public record TravelWake
{
    [JsonPropertyName("stage")] public int Stage { get; set; }
    [JsonPropertyName("place")] public string Place { get; set; } = "";

    /// <summary>Where exactly, in words: "Therapist's clinic".</summary>
    [JsonPropertyName("where")] public string Where { get; set; } = "";

    /// <summary>Added to the raid's note in her chat, for the player: "You came to in Therapist's clinic on the Streets."</summary>
    [JsonPropertyName("note")] public string Note { get; set; } = "";

    /// <summary>How the raid ended, as she is told it (in place of the plain "it went badly"), with {{user}}.</summary>
    [JsonPropertyName("told")] public string Told { get; set; } = "";

    /// <summary>Optional: <see cref="Note"/> and <see cref="Told"/> for a PMC side ("bear", "usec"), used in place of the ones above.</summary>
    [JsonPropertyName("bySide")] public Dictionary<string, TravelWakeText>? BySide { get; set; }
}

/// <summary>A wake-up's texts for one PMC side.</summary>
public record TravelWakeText
{
    [JsonPropertyName("note")] public string Note { get; set; } = "";
    [JsonPropertyName("told")] public string Told { get; set; } = "";
}

/// <summary>A trader's place in <see cref="TravelRules.Traders"/> meaning the hideout.</summary>
public static class TravelPlaces
{
    public const string Home = "home";
}

// ---------- Per save ----------

/// <summary>Where the player is between raids, and the trip they are on. Missing means home.</summary>
public record TravelState
{
    /// <summary>The place the player is at, a key of <see cref="TravelRules.Places"/>. Null when home.</summary>
    [JsonPropertyName("at")] public string? At { get; set; }

    /// <summary>The raids of the trip so far (report ids, oldest first). Empty while the player is home.</summary>
    [JsonPropertyName("legs")] public List<string> Legs { get; set; } = [];

    /// <summary>Real time (unix seconds) the trip's first raid started: news from before it is the last trip's.</summary>
    [JsonPropertyName("tripStartedAt")] public long? TripStartedAt { get; set; }

    /// <summary>Traders this mod switched off in the save because they aren't where the player is, to switch back on.</summary>
    [JsonPropertyName("disabled")] public List<string> Disabled { get; set; } = [];
}

/// <summary>What a raid's end did to the player's whereabouts.</summary>
public record TravelStep(bool Enabled, bool Home, List<string> Legs, long? TripStartedAt);
