using System.Text.Json.Serialization;
using SPTarkov.Server.Core.Models.Utils;

namespace SPTCompanions.Server.Models;

// ---------- Requests (bodies the client POSTs) ----------

public record CompanionIdRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }
}

public record SaveCompanionRequest : IRequestData
{
    [JsonPropertyName("companion")] public Companion? Companion { get; set; }
}

public record SetPortraitRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }
    [JsonPropertyName("fileName")] public string? FileName { get; set; }
    [JsonPropertyName("dataBase64")] public string? DataBase64 { get; set; }
}

public record ChatHistoryRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }
    [JsonPropertyName("limit")] public int Limit { get; set; } = 80;
}

public record ChatSendRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }
    [JsonPropertyName("clientMessageId")] public string? ClientMessageId { get; set; }
    [JsonPropertyName("text")] public string? Text { get; set; }
}

public record ChatPollRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }
    [JsonPropertyName("clientMessageId")] public string? ClientMessageId { get; set; }
}

public record SceneChooseRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }

    /// <summary>The scene and node the buttons were shown for, so a stale click can't answer a later question.</summary>
    [JsonPropertyName("sceneId")] public string? SceneId { get; set; }
    [JsonPropertyName("nodeId")] public string? NodeId { get; set; }
    [JsonPropertyName("choiceId")] public string? ChoiceId { get; set; }
}

public record ChatResetRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }
    [JsonPropertyName("clearMemory")] public bool ClearMemory { get; set; }
}

// ---------- Responses ----------

public record ApiError
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = false;
    [JsonPropertyName("error")] public string Error { get; init; } = "";
    [JsonPropertyName("code")] public string Code { get; init; } = "error";
}

public record ServiceStatus
{
    [JsonPropertyName("aiConfigured")] public bool AiConfigured { get; init; }
    [JsonPropertyName("model")] public string Model { get; init; } = "";
    [JsonPropertyName("provider")] public string Provider { get; init; } = "";
    [JsonPropertyName("problem")] public string? Problem { get; init; }
}

public record CompanionSummary
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("callsign")] public string Callsign { get; init; } = "";
    [JsonPropertyName("tagline")] public string Tagline { get; init; } = "";
    [JsonPropertyName("portraitVersion")] public int PortraitVersion { get; init; }
}

public record BootstrapResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("modVersion")] public string ModVersion { get; init; } = "";
    [JsonPropertyName("status")] public ServiceStatus Status { get; init; } = new();
    [JsonPropertyName("playerName")] public string PlayerName { get; init; } = "";
    [JsonPropertyName("traits")] public List<TraitDefinition> Traits { get; init; } = [];
    [JsonPropertyName("companions")] public List<CompanionSummary> Companions { get; init; } = [];
    [JsonPropertyName("activeCompanionId")] public string? ActiveCompanionId { get; init; }
}

public record CompanionResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("companion")] public Companion? Companion { get; init; }
}

public record PortraitResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("companionId")] public string CompanionId { get; init; } = "";
    [JsonPropertyName("version")] public int Version { get; init; }

    /// <summary>Null when the companion has no portrait.</summary>
    [JsonPropertyName("dataBase64")] public string? DataBase64 { get; init; }
}

public static class JobStates
{
    public const string Pending = "pending";
    public const string Done = "done";
    public const string Failed = "failed";
}

public record ChatJobResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("clientMessageId")] public string ClientMessageId { get; init; } = "";
    [JsonPropertyName("state")] public string State { get; init; } = JobStates.Pending;

    /// <summary>The player's message as stored (present once accepted).</summary>
    [JsonPropertyName("userMessage")] public ChatMessage? UserMessage { get; init; }

    /// <summary>The companion's reply, when State is done.</summary>
    [JsonPropertyName("reply")] public ChatMessage? Reply { get; init; }

    [JsonPropertyName("error")] public string? Error { get; init; }
}

public record SceneChoiceView
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("text")] public string Text { get; init; } = "";
}

/// <summary>A scripted moment waiting for the player: the replies they can pick from.</summary>
public record SceneView
{
    [JsonPropertyName("sceneId")] public string SceneId { get; init; } = "";
    [JsonPropertyName("nodeId")] public string NodeId { get; init; } = "";
    [JsonPropertyName("choices")] public List<SceneChoiceView> Choices { get; init; } = [];
}

public record SceneChooseResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;

    /// <summary>The player's reply as posted, then what the character said next.</summary>
    [JsonPropertyName("messages")] public List<ChatMessage> Messages { get; init; } = [];

    /// <summary>The next replies to pick from. Null when the scene is over and free chat is open again.</summary>
    [JsonPropertyName("scene")] public SceneView? Scene { get; init; }
}

public record ChatHistoryResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("companionId")] public string CompanionId { get; init; } = "";
    [JsonPropertyName("messages")] public List<ChatMessage> Messages { get; init; } = [];
    [JsonPropertyName("hasMore")] public bool HasMore { get; init; }

    /// <summary>A reply still being generated (e.g. the screen was closed mid-reply).</summary>
    [JsonPropertyName("pendingClientMessageId")] public string? PendingClientMessageId { get; init; }

    /// <summary>Set while a scripted scene is waiting for the player to pick a reply. Free chat is closed until then.</summary>
    [JsonPropertyName("scene")] public SceneView? Scene { get; init; }
}

public record OkResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
}
