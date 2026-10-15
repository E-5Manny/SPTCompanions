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

    /// <summary>One-line summary used for chat notes.</summary>
    [JsonPropertyName("headline")] public string Headline { get; set; } = "";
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
