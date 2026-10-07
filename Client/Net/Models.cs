using System.Collections.Generic;
using Newtonsoft.Json;

namespace SPTCompanions.Client.Net
{
    // Mirrors SPTCompanions.Server.Models. Field names are the JSON contract.

    public class ApiResult
    {
        [JsonProperty("ok")] public bool Ok;
        [JsonProperty("error")] public string Error;
        [JsonProperty("code")] public string Code;
    }

    public class Companion
    {
        [JsonProperty("id")] public string Id = "";
        [JsonProperty("name")] public string Name = "";
        [JsonProperty("callsign")] public string Callsign = "";
        [JsonProperty("tagline")] public string Tagline = "";
        [JsonProperty("personality")] public string Personality = "";
        [JsonProperty("traits")] public List<string> Traits = new List<string>();
        [JsonProperty("scenario")] public string Scenario = "";
        [JsonProperty("speechStyle")] public string SpeechStyle = "";
        [JsonProperty("exampleDialogue")] public string ExampleDialogue = "";
        [JsonProperty("greeting")] public string Greeting = "";
        [JsonProperty("memory")] public string Memory = "";
        [JsonProperty("portraitVersion")] public int PortraitVersion;
        [JsonProperty("portraitFile")] public string PortraitFile;

        // Server-owned: set for characters that ship with the mod
        [JsonProperty("builtIn")] public string BuiltIn;
        [JsonProperty("cardVersion")] public int CardVersion;
        [JsonProperty("storyStage")] public int StoryStage;

        public Companion Clone()
        {
            var copy = (Companion)MemberwiseClone();
            copy.Traits = new List<string>(Traits ?? new List<string>());
            return copy;
        }
    }

    public class CompanionSummary
    {
        [JsonProperty("id")] public string Id;
        [JsonProperty("name")] public string Name;
        [JsonProperty("callsign")] public string Callsign;
        [JsonProperty("tagline")] public string Tagline;
        [JsonProperty("portraitVersion")] public int PortraitVersion;
    }

    public class TraitDefinition
    {
        [JsonProperty("id")] public string Id;
        [JsonProperty("label")] public string Label;
        [JsonProperty("description")] public string Description;
    }

    public class ServiceStatus
    {
        [JsonProperty("aiConfigured")] public bool AiConfigured;
        [JsonProperty("model")] public string Model;
        [JsonProperty("provider")] public string Provider;
        [JsonProperty("problem")] public string Problem;
    }

    public class BootstrapResponse : ApiResult
    {
        [JsonProperty("modVersion")] public string ModVersion;
        [JsonProperty("status")] public ServiceStatus Status = new ServiceStatus();
        [JsonProperty("playerName")] public string PlayerName;
        [JsonProperty("traits")] public List<TraitDefinition> Traits = new List<TraitDefinition>();
        [JsonProperty("companions")] public List<CompanionSummary> Companions = new List<CompanionSummary>();
        [JsonProperty("activeCompanionId")] public string ActiveCompanionId;
    }

    public class CompanionResponse : ApiResult
    {
        [JsonProperty("companion")] public Companion Companion;
    }

    public class PortraitResponse : ApiResult
    {
        [JsonProperty("companionId")] public string CompanionId;
        [JsonProperty("version")] public int Version;
        [JsonProperty("dataBase64")] public string DataBase64;
    }

    public static class Roles
    {
        public const string User = "user";
        public const string Companion = "companion";
        public const string Event = "event";
    }

    public class ChatMessage
    {
        [JsonProperty("id")] public string Id;
        [JsonProperty("role")] public string Role;
        [JsonProperty("text")] public string Text;
        [JsonProperty("createdAt")] public long CreatedAt;
        [JsonProperty("clientMessageId")] public string ClientMessageId;

        // True for lines from a scripted scene
        [JsonProperty("scripted")] public bool Scripted;
    }

    public class SceneChoice
    {
        [JsonProperty("id")] public string Id;
        [JsonProperty("text")] public string Text;
    }

    /// <summary>A scripted moment waiting for the player: the replies they can pick from.</summary>
    public class SceneView
    {
        [JsonProperty("sceneId")] public string SceneId;
        [JsonProperty("nodeId")] public string NodeId;
        [JsonProperty("choices")] public List<SceneChoice> Choices = new List<SceneChoice>();
    }

    public class SceneChooseResponse : ApiResult
    {
        [JsonProperty("messages")] public List<ChatMessage> Messages = new List<ChatMessage>();
        [JsonProperty("scene")] public SceneView Scene;
    }

    public static class JobStates
    {
        public const string Pending = "pending";
        public const string Done = "done";
        public const string Failed = "failed";
    }

    public class ChatJobResponse : ApiResult
    {
        [JsonProperty("clientMessageId")] public string ClientMessageId;
        [JsonProperty("state")] public string State;
        [JsonProperty("userMessage")] public ChatMessage UserMessage;
        [JsonProperty("reply")] public ChatMessage Reply;
    }

    public class ChatHistoryResponse : ApiResult
    {
        [JsonProperty("companionId")] public string CompanionId;
        [JsonProperty("messages")] public List<ChatMessage> Messages = new List<ChatMessage>();
        [JsonProperty("hasMore")] public bool HasMore;
        [JsonProperty("pendingClientMessageId")] public string PendingClientMessageId;
        [JsonProperty("scene")] public SceneView Scene;
    }
}
