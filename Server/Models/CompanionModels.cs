using System.Text.Json.Serialization;

namespace SPTCompanions.Server.Models;

/// <summary>
/// A companion's identity and character card. The personality text is the heart of it: like a
/// SillyTavern / JanitorAI card, it is handed to the model as the character's definition.
/// {{char}} and {{user}} placeholders are supported in every text field.
/// </summary>
public record Companion
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("callsign")] public string Callsign { get; set; } = "";

    /// <summary>Short line shown under the portrait, e.g. "Ex-USEC medic".</summary>
    [JsonPropertyName("tagline")] public string Tagline { get; set; } = "";

    /// <summary>Main character definition (description + personality), free-form.</summary>
    [JsonPropertyName("personality")] public string Personality { get; set; } = "";

    /// <summary>Trait ids from traits.json.</summary>
    [JsonPropertyName("traits")] public List<string> Traits { get; set; } = [];

    /// <summary>Where/how the two of them are, framing for the conversation.</summary>
    [JsonPropertyName("scenario")] public string Scenario { get; set; } = "";

    /// <summary>How they talk: accent, slang, verbosity.</summary>
    [JsonPropertyName("speechStyle")] public string SpeechStyle { get; set; } = "";

    /// <summary>Sample exchanges used as style reference (not shown in chat).</summary>
    [JsonPropertyName("exampleDialogue")] public string ExampleDialogue { get; set; } = "";

    /// <summary>First message, posted when a conversation starts empty.</summary>
    [JsonPropertyName("greeting")] public string Greeting { get; set; } = "";

    /// <summary>Long-term memory. Written by the summarizer and editable by the player.</summary>
    [JsonPropertyName("memory")] public string Memory { get; set; } = "";

    /// <summary>How many chat messages (from the start of the log) are already folded into Memory.</summary>
    [JsonPropertyName("memorizedMessageCount")] public int MemorizedMessageCount { get; set; }

    [JsonPropertyName("portraitVersion")] public int PortraitVersion { get; set; }
    [JsonPropertyName("portraitFile")] public string? PortraitFile { get; set; }

    [JsonPropertyName("createdAt")] public long CreatedAt { get; set; }
    [JsonPropertyName("updatedAt")] public long UpdatedAt { get; set; }

    /// <summary>Id of the shipped character card this companion comes from. Null for player-made ones.</summary>
    [JsonPropertyName("builtIn")] public string? BuiltIn { get; set; }

    /// <summary>Version of the shipped card last applied, so card updates reach existing saves.</summary>
    [JsonPropertyName("cardVersion")] public int CardVersion { get; set; }

    /// <summary>How far this character's story has come. Picks the relationship stage from the card.</summary>
    [JsonPropertyName("storyStage")] public int StoryStage { get; set; }
}

public static class ChatRoles
{
    public const string User = "user";
    public const string Companion = "companion";

    /// <summary>Notes about things that happened (a raid, hideout work). Shown centered in the UI.</summary>
    public const string Event = "event";
}

public record ChatMessage
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("role")] public string Role { get; set; } = ChatRoles.User;
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("createdAt")] public long CreatedAt { get; set; }

    /// <summary>Idempotency key from the client, so retried requests never double-post.</summary>
    [JsonPropertyName("clientMessageId")] public string? ClientMessageId { get; set; }

    /// <summary>True for lines from a scripted scene (the character's and the player's picked replies).</summary>
    [JsonPropertyName("scripted")] public bool Scripted { get; set; }

    /// <summary>
    /// For a note: what the model is told in its place, with {{char}} and {{user}}. The note itself is
    /// written for the player. Empty for notes the model reads as they are.
    /// </summary>
    [JsonPropertyName("about")] public string? About { get; set; }

    /// <summary>For a note: true when the character doesn't bring it up unasked (it only says what was just done).</summary>
    [JsonPropertyName("quiet")] public bool? Quiet { get; set; }

    /// <summary>For a note: true when it only marks the time ("Day 12 · 21:40"), drawn as a rule across the chat.</summary>
    [JsonPropertyName("divider")] public bool? Divider { get; set; }

    /// <summary>For a note: true when it is the player's debrief, the trip home told in one go (several lines).</summary>
    [JsonPropertyName("debrief")] public bool? Debrief { get; set; }

    /// <summary>True when it was said over the radio, the player away from home.</summary>
    [JsonPropertyName("radio")] public bool? Radio { get; set; }

    /// <summary>The story clock when the message was written. Null on messages from before the clock.</summary>
    [JsonPropertyName("storyAt")] public long? StoryAt { get; set; }
}

public static class PresenceStates
{
    public const string Awake = "awake";
    public const string Resting = "resting";
    public const string Working = "working";
}

/// <summary>
/// What a story character is doing at the hideout right now, set by the player's buttons, and the
/// news that is waiting for the next homecoming. Missing means awake with nothing held.
/// </summary>
public record Presence
{
    /// <summary>What her story has opened up, put here when her presence is read: some of her lines wait for it.</summary>
    [JsonIgnore] public ICollection<string> Unlocks { get; set; } = [];

    /// <summary>The hideout as it stands (area name -> level), put here the same way: her lines and evenings fit what is built.</summary>
    [JsonIgnore] public IReadOnlyDictionary<string, int> Built { get; set; } = new Dictionary<string, int>();

    /// <summary>The story day the player last spent an evening with her: there is one an evening.</summary>
    [JsonPropertyName("eveningDay")] public int? EveningDay { get; set; }

    /// <summary>The scene of the bad day she is having (until the player goes to her, or the day ends), the story day it began, and the last day it was asked whether she has one.</summary>
    [JsonPropertyName("low")] public string? Low { get; set; }
    [JsonPropertyName("lowDay")] public int? LowDay { get; set; }
    [JsonPropertyName("lowAsked")] public int? LowAsked { get; set; }

    [JsonPropertyName("state")] public string State { get; set; } = PresenceStates.Awake;

    /// <summary>The hideout area she works at (HideoutAreas name) while working.</summary>
    [JsonPropertyName("area")] public string? Area { get; set; }

    /// <summary>What she is doing there, one of the area's lines.</summary>
    [JsonPropertyName("line")] public string Line { get; set; } = "";

    [JsonPropertyName("since")] public long Since { get; set; }

    /// <summary>Notes about things that happened while the player was out (other traders' tasks, hideout work), not posted yet.</summary>
    [JsonPropertyName("held")] public List<ChatMessage> Held { get; set; } = [];

    /// <summary>Hideout levels reached meanwhile, whose scenes are lined up when the news is.</summary>
    [JsonPropertyName("heldHideout")] public List<HeldUpgrade> HeldHideout { get; set; } = [];

    /// <summary>The story clock: minutes since Day 1, 00:00. Null until the save first has one.</summary>
    [JsonPropertyName("clock")] public long? Clock { get; set; }

    /// <summary>The game's time of day (minutes after midnight) in the raid the player is in, null when none.</summary>
    [JsonPropertyName("raidAt")] public int? RaidAt { get; set; }

    /// <summary>True when that raid started away from home (travel): it starts when the player is ready, not at its time of day.</summary>
    [JsonPropertyName("raidAway")] public bool RaidAway { get; set; }

    /// <summary>Where she was working before she went to sleep on her own; she goes back to it when she wakes.</summary>
    [JsonPropertyName("resumeArea")] public string? ResumeArea { get; set; }

    /// <summary>True when she went to sleep on her own (her hours), not because the player asked.</summary>
    [JsonPropertyName("ownHours")] public bool OwnHours { get; set; }

    /// <summary>The part of the day her current line was picked for, so a new one is picked when it changes.</summary>
    [JsonPropertyName("linePart")] public string? LinePart { get; set; }

    /// <summary>Real time (unix seconds) from which messages are dated on the story clock; older ones aren't.</summary>
    [JsonPropertyName("clockFrom")] public long? ClockFrom { get; set; }

    /// <summary>Real time (unix seconds) the player's current or last raid started: news from before it is the previous trip's.</summary>
    [JsonPropertyName("raidStartedAt")] public long? RaidStartedAt { get; set; }

    /// <summary>The raid that last came home and hasn't been told about in a debrief.</summary>
    [JsonPropertyName("lastRaid")] public string? LastRaid { get; set; }

    /// <summary>
    /// Every raid of the trip that last came home (report ids, oldest first), not told about in a
    /// debrief yet. With travel off it is the one raid; empty on saves from before it was kept.
    /// </summary>
    [JsonPropertyName("trip")] public List<string> Trip { get; set; } = [];

    /// <summary>What happened on the roads of that trip, oldest first, not told about in a debrief yet.</summary>
    [JsonPropertyName("roads")] public List<RoadEvent> Roads { get; set; } = [];

    /// <summary>What the hideout cat is up to beside her line ("" for nothing), and the part of the day and state it was picked for.</summary>
    [JsonPropertyName("catLine")] public string CatLine { get; set; } = "";
    [JsonPropertyName("catLinePart")] public string? CatLinePart { get; set; }

    /// <summary>How many times the player has petted the hideout cat.</summary>
    [JsonPropertyName("catPets")] public int CatPets { get; set; }

    /// <summary>
    /// Where she is while out with the player on a trip ("at Customs", "on the road to Interchange"); null
    /// at the hideout. Her own hours and her work wait meanwhile (her work in <see cref="ResumeArea"/>).
    /// </summary>
    [JsonPropertyName("with")] public string? With { get; set; }

    /// <summary>
    /// Just home with the player from this place, the two of them through the door together, until the part
    /// of the day changes or a button is pressed. Null otherwise.
    /// </summary>
    [JsonPropertyName("cameHome")] public string? CameHome { get; set; }
}

public record HeldUpgrade
{
    [JsonPropertyName("area")] public string Area { get; set; } = "";
    [JsonPropertyName("level")] public int Level { get; set; }

    /// <summary>Real time (unix seconds) the level was reached.</summary>
    [JsonPropertyName("at")] public long At { get; set; }
}

public record ChatLog
{
    [JsonPropertyName("companionId")] public string CompanionId { get; set; } = "";
    [JsonPropertyName("messages")] public List<ChatMessage> Messages { get; set; } = [];
}

public static class RaidEndings
{
    public const string Survived = "survived";
    public const string RunThrough = "runthrough";
    public const string Transit = "transit";
    public const string Killed = "killed";
    public const string Missing = "missing";
    public const string Left = "left";
}

/// <summary>
/// One raid of the player's, built when the raid ends. All of it is for the player (the note in the
/// chat, the page); a companion is only told the part they could have seen from the hideout, see
/// <c>PromptBuilder.Seen</c>.
/// </summary>
public record RaidReport
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("endedAt")] public long EndedAt { get; set; }
    [JsonPropertyName("map")] public string Map { get; set; } = "";
    [JsonPropertyName("asScav")] public bool AsScav { get; set; }

    /// <summary>A Scav run from before the character knew about them (the scene that tells her hadn't played): she isn't told what it was. Null otherwise.</summary>
    [JsonPropertyName("hidden")] public bool? Hidden { get; set; }

    /// <summary>A Scav run from after the Scav case was built: the man left the bag in it and went, unseen. Null otherwise.</summary>
    [JsonPropertyName("viaCase")] public bool? ViaCase { get; set; }

    /// <summary>How it ended, one of <see cref="RaidEndings"/>. Empty on reports saved before this was kept.</summary>
    [JsonPropertyName("ending")] public string Ending { get; set; } = "";
    [JsonPropertyName("outcome")] public string Outcome { get; set; } = "";
    [JsonPropertyName("exitName")] public string? ExitName { get; set; }
    [JsonPropertyName("minutes")] public int Minutes { get; set; }
    [JsonPropertyName("kills")] public List<string> Kills { get; set; } = [];
    [JsonPropertyName("killedBy")] public string? KilledBy { get; set; }
    [JsonPropertyName("loot")] public List<string> Loot { get; set; } = [];
    [JsonPropertyName("lootValue")] public long LootValue { get; set; }
    [JsonPropertyName("experience")] public int Experience { get; set; }

    /// <summary>The story clock when the player was home again. Null on reports from before the clock.</summary>
    [JsonPropertyName("storyAt")] public long? StoryAt { get; set; }

    /// <summary>With travel on: the raid ended away from home (the player went on from there). Null otherwise.</summary>
    [JsonPropertyName("away")] public bool? Away { get; set; }

    /// <summary>With travel on, a death away from home: where the player came to, as she is told it (from travel.json's wake). Null otherwise.</summary>
    [JsonPropertyName("woke")] public string? Woke { get; set; }

    /// <summary>On the raid that ended a trip of several: the maps of the earlier raids, in order. Null otherwise.</summary>
    [JsonPropertyName("tripMaps")] public List<string>? TripMaps { get; set; }

    /// <summary>One-line summary used for chat notes.</summary>
    [JsonPropertyName("headline")] public string Headline { get; set; } = "";

    /// <summary>The story character came on this raid with the player. Null otherwise.</summary>
    [JsonPropertyName("along")] public RaidAlong? Along { get; set; }
}

/// <summary>Her part in a raid she came on: what she was there to see and do herself.</summary>
public record RaidAlong
{
    /// <summary>She went down and pulled out partway through.</summary>
    [JsonPropertyName("withdrew")] public bool Withdrew { get; set; }

    /// <summary>She came out on her feet, but hurt.</summary>
    [JsonPropertyName("hurt")] public bool Hurt { get; set; }

    /// <summary>How many she put down herself.</summary>
    [JsonPropertyName("kills")] public int Kills { get; set; }

    /// <summary>Her part as the player reads it, added to the raid's note.</summary>
    [JsonPropertyName("headline")] public string Headline { get; set; } = "";

    /// <summary>
    /// With travel on: she stays with the player wherever the raid leaves them (travelling together), and
    /// comes home only with them. Null on raids from before she did.
    /// </summary>
    [JsonPropertyName("stays")] public bool? Stays { get; set; }
}

/// <summary>
/// The player as they describe themselves on the PROFILE tab, given to the AI so the character knows
/// who they are talking to. Every field may be empty; an empty name means the PMC's nickname.
/// </summary>
public record PlayerProfile
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("gender")] public string Gender { get; set; } = "";
    [JsonPropertyName("pronouns")] public string Pronouns { get; set; } = "";
    [JsonPropertyName("age")] public string Age { get; set; } = "";
    [JsonPropertyName("appearance")] public string Appearance { get; set; } = "";
    [JsonPropertyName("background")] public string Background { get; set; } = "";
}

/// <summary>Everything Companions stores for one SPT profile (except chat logs and portraits).</summary>
public record CompanionProfileData
{
    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; set; } = 1;
    [JsonPropertyName("activeCompanionId")] public string? ActiveCompanionId { get; set; }
    [JsonPropertyName("companions")] public List<Companion> Companions { get; set; } = [];
    [JsonPropertyName("raids")] public List<RaidReport> Raids { get; set; } = [];

    /// <summary>The player as they describe themselves.</summary>
    [JsonPropertyName("player")] public PlayerProfile Player { get; set; } = new();

    /// <summary>Story progress per shipped character, keyed by card id.</summary>
    [JsonPropertyName("story")] public Dictionary<string, StoryProgress> Story { get; set; } = [];

    /// <summary>Loot runs per shipped character, keyed by card id.</summary>
    [JsonPropertyName("runs")] public Dictionary<string, RunProgress> Runs { get; set; } = [];

    /// <summary>What each shipped character is doing at the hideout, keyed by card id.</summary>
    [JsonPropertyName("presence")] public Dictionary<string, Presence> Presence { get; set; } = [];

    /// <summary>Where the player is between raids (travel). Null means home.</summary>
    [JsonPropertyName("travel")] public TravelState? Travel { get; set; }
}

public record TraitDefinition
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";

    /// <summary>Shown as a tooltip in the UI.</summary>
    [JsonPropertyName("description")] public string Description { get; set; } = "";

    /// <summary>What the model is told about this trait.</summary>
    [JsonPropertyName("prompt")] public string Prompt { get; set; } = "";
}
