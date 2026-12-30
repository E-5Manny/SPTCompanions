using System.Text.Json.Serialization;
using SPTarkov.Server.Core.Models.Utils;

namespace SPTCompanions.Server.Models;

// ---------- Requests (bodies the client POSTs) ----------

public record CompanionIdRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }
}

public record PresenceStateRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }

    /// <summary>The player left the hideout for the main menu: with <c>debugHideoutPlace</c>, on to her next place.</summary>
    [JsonPropertyName("leftHideout")] public bool LeftHideout { get; set; }
}

/// <summary>The game client says whether Tarkin's Hideout Cat is loaded, and the cat's coat in its settings.</summary>
public record CatReportRequest : IRequestData
{
    [JsonPropertyName("present")] public bool Present { get; set; }
    [JsonPropertyName("coat")] public string? Coat { get; set; }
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

public record PickPortraitRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }

    /// <summary>One of the choices. Null or empty: the portrait goes with the clothes.</summary>
    [JsonPropertyName("id")] public string? Id { get; set; }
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

/// <summary>Rewrites one message of free chat. Scripted lines and notes can't be changed.</summary>
public record ChatEditRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }
    [JsonPropertyName("messageId")] public string? MessageId { get; set; }
    [JsonPropertyName("text")] public string? Text { get; set; }
}

public record ChatDeleteRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }
    [JsonPropertyName("messageId")] public string? MessageId { get; set; }
}

public record SceneChooseRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }

    /// <summary>The scene and node the buttons were shown for, so a stale click can't answer a later question.</summary>
    [JsonPropertyName("sceneId")] public string? SceneId { get; set; }
    [JsonPropertyName("nodeId")] public string? NodeId { get; set; }
    [JsonPropertyName("choiceId")] public string? ChoiceId { get; set; }
}

/// <summary>Something the player brings up with her: one of <see cref="PresenceResponse.Asks"/>.</summary>
public record SceneAskRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }
    [JsonPropertyName("sceneId")] public string? SceneId { get; set; }
}

public record RunStartRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }

    /// <summary>What she is asked to look for: a run type id.</summary>
    [JsonPropertyName("type")] public string? Type { get; set; }

    /// <summary>Where: a place id. Left out means the nearest place.</summary>
    [JsonPropertyName("place")] public string? Place { get; set; }
}

/// <summary>The game asks, as a raid starts, whether the story character comes on it, and for her bot profile when she does.</summary>
public record AlongProfileRequest : IRequestData
{
    /// <summary>The raid's location id ("bigmap").</summary>
    [JsonPropertyName("location")] public string? Location { get; set; }

    /// <summary>True for a Scav raid: she doesn't come on those.</summary>
    [JsonPropertyName("scav")] public bool Scav { get; set; }
}

/// <summary>
/// How it went for her, sent by the game as the raid ends, before the raid's own end: her bot's items
/// (the raid copy's ids, the bot's equipment item among them), her limbs, and whether she pulled out.
/// </summary>
public record AlongReportRequest : IRequestData
{
    /// <summary>The bot profile id the server gave out for this raid.</summary>
    [JsonPropertyName("botId")] public string? BotId { get; set; }

    /// <summary>"out" (on her feet at the end) or "withdrew" (went down and was taken out of the raid).</summary>
    [JsonPropertyName("outcome")] public string? Outcome { get; set; }

    [JsonPropertyName("items")] public List<SPTarkov.Server.Core.Models.Eft.Common.Tables.Item>? Items { get; set; }
    [JsonPropertyName("limbs")] public List<AlongLimb>? Limbs { get; set; }
    [JsonPropertyName("kills")] public int Kills { get; set; }
}

public record AlongLimb
{
    /// <summary>The game's body part name ("Head", "LeftLeg").</summary>
    [JsonPropertyName("part")] public string? Part { get; set; }
    [JsonPropertyName("current")] public double Current { get; set; }
    [JsonPropertyName("max")] public double Max { get; set; }
}

public record RunWishRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }

    /// <summary>The whole wish list as it should be now: item templates.</summary>
    [JsonPropertyName("items")] public List<string>? Items { get; set; }
}

/// <summary>What she should wear on raids: suites of the game, from the lists in the page's state. One left out stays as it is.</summary>
public record RunClothesRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }
    [JsonPropertyName("top")] public string? Top { get; set; }
    [JsonPropertyName("bottom")] public string? Bottom { get; set; }
}

public record SavePlayerRequest : IRequestData
{
    [JsonPropertyName("player")] public PlayerProfile? Player { get; set; }
}

public record PlayerResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("player")] public PlayerProfile Player { get; init; } = new();
    [JsonPropertyName("playerName")] public string PlayerName { get; init; } = "";
}

public record RunTreatRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }

    /// <summary>The med item the player handed her, one of those <c>/companions/runs/meds</c> listed.</summary>
    [JsonPropertyName("itemId")] public string? ItemId { get; set; }
}

public record RunItemSearchRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }
    [JsonPropertyName("query")] public string? Query { get; set; }
}

public record ChatResetRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }
    [JsonPropertyName("clearMemory")] public bool ClearMemory { get; set; }
}

public record PresenceWorkRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }

    /// <summary>A hideout area name (HideoutAreas enum), one of those the state lists.</summary>
    [JsonPropertyName("area")] public string? Area { get; set; }
}

public record OrderRequest : IRequestData
{
    /// <summary>The trader to order from (the catalogue: empty for the first one).</summary>
    [JsonPropertyName("trader")] public string? Trader { get; set; }

    /// <summary>The offer's id in the trader's assort, and how many (placing an order).</summary>
    [JsonPropertyName("offer")] public string? Offer { get; set; }
    [JsonPropertyName("count")] public int Count { get; set; } = 1;
}

public record SendHomeRequest : IRequestData
{
    /// <summary>The trader asked to send things home.</summary>
    [JsonPropertyName("trader")] public string? Trader { get; set; }

    /// <summary>The ids of the items to send (for the send itself).</summary>
    [JsonPropertyName("items")] public List<string>? Items { get; set; }
}

public record RoadSleepRequest : IRequestData
{
    /// <summary>"camp", "trader" or "post".</summary>
    [JsonPropertyName("kind")] public string? Kind { get; set; }

    /// <summary>A camp with her: who keeps watch, "her" or "you"; null alone.</summary>
    [JsonPropertyName("watch")] public string? Watch { get; set; }

    /// <summary>A camp: the id of the food eaten; null for none. (What is shared with her is shared before, from its own window.)</summary>
    [JsonPropertyName("meal")] public string? Meal { get; set; }
}

public record CampShareRequest : IRequestData
{
    /// <summary>The id of the drink or cigarettes to share with her.</summary>
    [JsonPropertyName("item")] public string? Item { get; set; }
}

public record FireTalkRequest : IRequestData
{
    /// <summary>The option picked: a written talk's id, "scene" for her fire scene, or "item:" and a scene's id.</summary>
    [JsonPropertyName("id")] public string? Id { get; set; }
}

public record RoadPictureRequest : IRequestData
{
    /// <summary>A card's picture name: an encounter id or a kind.</summary>
    [JsonPropertyName("name")] public string? Name { get; set; }
}

public record RoadSetOutRequest : IRequestData
{
    /// <summary>Where to: a place key from travel.json, or "home".</summary>
    [JsonPropertyName("to")] public string? To { get; set; }

    /// <summary>By taxi rather than on foot (a road perk).</summary>
    [JsonPropertyName("taxi")] public bool Taxi { get; set; }

    /// <summary>The long way round trouble scouted ahead (the scouting perk).</summary>
    [JsonPropertyName("detour")] public bool Detour { get; set; }
}

public record RoadChooseRequest : IRequestData
{
    /// <summary>The choice's index on the node the player is at.</summary>
    [JsonPropertyName("index")] public int Index { get; set; }

    /// <summary>For a ride: where to (a place key, or "home").</summary>
    [JsonPropertyName("place")] public string? Place { get; set; }
}

public record PresenceSkipRequest : IRequestData
{
    [JsonPropertyName("companionId")] public string? CompanionId { get; set; }

    /// <summary>How much time passes, one of <see cref="Services.TimeSkips"/>.</summary>
    [JsonPropertyName("kind")] public string? Kind { get; set; }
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
    /// <summary>The name she knows the player by: the one on their profile, otherwise the PMC's nickname.</summary>
    [JsonPropertyName("playerName")] public string PlayerName { get; init; } = "";

    /// <summary>The PMC's own nickname, which an empty profile name falls back to.</summary>
    [JsonPropertyName("nickname")] public string Nickname { get; init; } = "";
    [JsonPropertyName("player")] public PlayerProfile Player { get; init; } = new();
    [JsonPropertyName("traits")] public List<TraitDefinition> Traits { get; init; } = [];
    [JsonPropertyName("companions")] public List<CompanionSummary> Companions { get; init; } = [];
    [JsonPropertyName("activeCompanionId")] public string? ActiveCompanionId { get; init; }
}

public static class AttentionKinds
{
    public const string Scene = "scene";
    public const string Run = "run";
}

/// <summary>
/// Whether a story character has something for the player: a scripted scene, or the report of a
/// loot run they haven't looked at. Asked from outside the Companions screen.
/// </summary>
public record AttentionResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;

    /// <summary>The character who is waiting. Null when nobody is.</summary>
    [JsonPropertyName("from")] public CompanionSummary? From { get; init; }

    /// <summary>What they have, one of <see cref="AttentionKinds"/>.</summary>
    [JsonPropertyName("kind")] public string? Kind { get; init; }

    /// <summary>Names this one thing, so the client can tell a new one from one it already announced.</summary>
    [JsonPropertyName("key")] public string? Key { get; init; }

    /// <summary>The scene they are waiting with, when it is a scene.</summary>
    [JsonPropertyName("sceneId")] public string? SceneId { get; init; }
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

/// <summary>A story character's portraits to pick from, with the one that goes with the clothes first (its id is empty).</summary>
public record PortraitChoicesResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("companionId")] public string CompanionId { get; init; } = "";
    [JsonPropertyName("choices")] public List<PortraitChoice> Choices { get; init; } = [];
}

public record PortraitChoice
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("picked")] public bool Picked { get; init; }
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

public record ChatMessageResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;

    /// <summary>The message as it is stored now.</summary>
    [JsonPropertyName("message")] public ChatMessage? Message { get; init; }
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

    /// <summary>
    /// One per message: the spot in the map that line waits for when the scene is played in the raid, or null
    /// when it follows where the last one was said.
    /// </summary>
    [JsonPropertyName("spots")] public List<SceneSpot?> Spots { get; init; } = [];
}

public record RaidSceneRequest : IRequestData
{
    [JsonPropertyName("sceneId")] public string? SceneId { get; set; }
}

/// <summary>The scenes she has for the raid under way, each with where it starts.</summary>
public record RaidScenesResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("companionId")] public string? CompanionId { get; init; }
    [JsonPropertyName("scenes")] public List<RaidSceneView> Scenes { get; init; } = [];
}

public record RaidSceneView
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";

    /// <summary>Where it starts, or, left half-way, where it goes on.</summary>
    [JsonPropertyName("spot")] public SceneSpot? Spot { get; init; }

    /// <summary>It was left half-way: it goes on from the reply it is waiting for.</summary>
    [JsonPropertyName("resume")] public bool Resume { get; init; }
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

    /// <summary>How many of the last messages a scene that began on this request posted: the client plays them one at a time.</summary>
    [JsonPropertyName("fresh")] public int Fresh { get; init; }

    /// <summary>Sitting by the fire with her: what can be talked about. Null when not.</summary>
    [JsonPropertyName("fire")] public FireTalkView? Fire { get; init; }
}

/// <summary>By the fire: the talks still to be had, picked like a scene's replies.</summary>
public record FireTalkView
{
    [JsonPropertyName("options")] public List<SceneChoiceView> Options { get; init; } = [];

    /// <summary>With no option left, what the screen says.</summary>
    [JsonPropertyName("line")] public string Line { get; init; } = "";
}

public record FireTalkResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;

    /// <summary>What was said, in order: the client plays it one at a time.</summary>
    [JsonPropertyName("messages")] public List<ChatMessage> Messages { get; init; } = [];

    /// <summary>A fire scene that began, waiting for a reply; null otherwise.</summary>
    [JsonPropertyName("scene")] public SceneView? Scene { get; init; }
    [JsonPropertyName("fire")] public FireTalkView? Fire { get; init; }

    /// <summary>The item a scene used up, in the game's item event format; null when nothing was.</summary>
    [JsonPropertyName("changes")] public System.Text.Json.Nodes.JsonNode? Changes { get; init; }
}

/// <summary>One part of what her kit is worth (weapon, armour, medical...), out of the points that part can give.</summary>
public record KitPartView
{
    [JsonPropertyName("label")] public string Label { get; init; } = "";
    [JsonPropertyName("points")] public double Points { get; init; }
    [JsonPropertyName("max")] public double Max { get; init; }

    /// <summary>What it found there ("class 4, 96%").</summary>
    [JsonPropertyName("note")] public string Note { get; init; } = "";
}

/// <summary>Something she can be asked to look for.</summary>
public record RunTypeView
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("blurb")] public string Blurb { get; init; } = "";
}

/// <summary>Something the story has given her for her runs, for the page.</summary>
public record RunPerkView
{
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("blurb")] public string Blurb { get; init; } = "";
}

/// <summary>Her chances for one kind of run at one place, with the kit she has now, in percent.</summary>
public record RunChanceView
{
    [JsonPropertyName("type")] public string Type { get; init; } = "";
    [JsonPropertyName("haulChance")] public int HaulChance { get; init; }
    [JsonPropertyName("hurtChance")] public int HurtChance { get; init; }
}

/// <summary>An item that is, or could be put, on her wish list.</summary>
public record RunWishView
{
    [JsonPropertyName("tpl")] public string Tpl { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";

    /// <summary>Handbook price in roubles: what makes it easy or hard to find.</summary>
    [JsonPropertyName("price")] public long Price { get; init; }
}

/// <summary>The chance of one wanted item on a haul at one place, in percent.</summary>
public record RunWishChanceView
{
    [JsonPropertyName("tpl")] public string Tpl { get; init; } = "";
    [JsonPropertyName("chance")] public int Chance { get; init; }
}

public record RunItemSearchResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("items")] public List<RunWishView> Items { get; init; } = [];
}

/// <summary>A key that opens something at a place, and whether she has it.</summary>
public record RunKeyView
{
    [JsonPropertyName("tpl")] public string Tpl { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";

    /// <summary>True when it is in her kit.</summary>
    [JsonPropertyName("carried")] public bool Carried { get; init; }

    /// <summary>Uses left on the one she carries. -1 for a key that never wears out.</summary>
    [JsonPropertyName("usesLeft")] public int UsesLeft { get; init; }

    /// <summary>The name of another key she must also carry for this one to be any use, while she doesn't. Null otherwise.</summary>
    [JsonPropertyName("needs")] public string? Needs { get; init; }
}

/// <summary>Somewhere she can be sent, or can't yet, or won't.</summary>
public record RunPlaceView
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("blurb")] public string Blurb { get; init; } = "";

    /// <summary>True when she will go there now.</summary>
    [JsonPropertyName("open")] public bool Open { get; init; }

    /// <summary>Runs she still has to come home from before it opens. 0 when open, or when she never will.</summary>
    [JsonPropertyName("runsToOpen")] public int RunsToOpen { get; init; }

    /// <summary>Her answer when she will never go there. Null for anywhere she does go.</summary>
    [JsonPropertyName("refuses")] public string? Refuses { get; init; }

    /// <summary>How dangerous and how rich the place is next to the others, 0 to 100, for a bar each.</summary>
    [JsonPropertyName("risk")] public int Risk { get; init; }
    [JsonPropertyName("loot")] public int Loot { get; init; }

    [JsonPropertyName("chances")] public List<RunChanceView> Chances { get; init; } = [];

    /// <summary>The keys that open something here, the ones she carries first.</summary>
    [JsonPropertyName("keys")] public List<RunKeyView> Keys { get; init; } = [];

    /// <summary>For each item on her wish list, the chance she finds it on a haul here.</summary>
    [JsonPropertyName("wishes")] public List<RunWishChanceView> Wishes { get; init; } = [];
}

public record RunInjuryView
{
    [JsonPropertyName("name")] public string Name { get; init; } = "";

    /// <summary>About how many of the player's raids until she is fit.</summary>
    [JsonPropertyName("raidsLeft")] public int RaidsLeft { get; init; }

    /// <summary>How much faster she heals thanks to the hideout, in percent.</summary>
    [JsonPropertyName("hideoutBonus")] public int HideoutBonus { get; init; }

    /// <summary>False once meds have done all they can for this injury.</summary>
    [JsonPropertyName("canTreat")] public bool CanTreat { get; init; }
}

public static class RunStatuses
{
    public const string Ready = "ready";

    /// <summary>She has been asked and leaves with the player's next raid.</summary>
    public const string Asked = "asked";
    public const string Benched = "benched";
}

public record RunsStateResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;

    /// <summary>False for a character without runs, or when loot runs are switched off. The page is hidden then.</summary>
    [JsonPropertyName("available")] public bool Available { get; init; }

    /// <summary>True once her story has reached the point where she goes out.</summary>
    [JsonPropertyName("unlocked")] public bool Unlocked { get; init; }

    /// <summary>Where her kit is in the save: the key under hideoutAreaStashes, which the client reads as an area number.</summary>
    [JsonPropertyName("kitArea")] public int KitArea { get; init; }

    /// <summary>False until the save has her kit container (it is added at game start).</summary>
    [JsonPropertyName("kitReady")] public bool KitReady { get; init; }

    /// <summary>What the kit is worth, 0 to 100, and part by part.</summary>
    [JsonPropertyName("score")] public int Score { get; init; }
    [JsonPropertyName("parts")] public List<KitPartView> Parts { get; init; } = [];

    /// <summary>Room for loot: free cells in her backpack and pockets.</summary>
    [JsonPropertyName("freeCells")] public int FreeCells { get; init; }

    /// <summary>The dearest single item she would bring back as things stand, in roubles.</summary>
    [JsonPropertyName("topPrice")] public long TopPrice { get; init; }

    [JsonPropertyName("types")] public List<RunTypeView> Types { get; init; } = [];
    [JsonPropertyName("places")] public List<RunPlaceView> Places { get; init; } = [];

    /// <summary>Runs she has come home from, which is what opens places.</summary>
    [JsonPropertyName("runsDone")] public int RunsDone { get; init; }

    /// <summary>Her wish list, and how many things it can hold.</summary>
    [JsonPropertyName("wanted")] public List<RunWishView> Wanted { get; init; } = [];
    [JsonPropertyName("wishMax")] public int WishMax { get; init; }

    /// <summary>What the story has given her that makes every run go better.</summary>
    [JsonPropertyName("perks")] public List<RunPerkView> Perks { get; init; } = [];
    [JsonPropertyName("status")] public string Status { get; init; } = RunStatuses.Ready;

    /// <summary>The run type she has been asked for and where, while Status is "asked".</summary>
    [JsonPropertyName("pending")] public string? Pending { get; init; }
    [JsonPropertyName("pendingPlace")] public string? PendingPlace { get; init; }

    /// <summary>Her line when she won't go as things stand (no weapon, nothing medical, hurt). Null when she will.</summary>
    [JsonPropertyName("blocker")] public string? Blocker { get; init; }

    /// <summary>Her answer to what the player just did on the page.</summary>
    [JsonPropertyName("said")] public string? Said { get; init; }

    /// <summary>What the player's last action did, in the mod's voice, for a message on screen.</summary>
    [JsonPropertyName("notice")] public string? Notice { get; init; }

    /// <summary>Her portrait's version: it moves on when she is asked to go out and when she is back (geared, then not).</summary>
    [JsonPropertyName("portraitVersion")] public int PortraitVersion { get; init; }

    [JsonPropertyName("injury")] public RunInjuryView? Injury { get; init; }
    [JsonPropertyName("last")] public RunReport? Last { get; init; }

    /// <summary>Taking her along on the player's next raid. Null when that isn't offered at all (switched off, or no rules for it).</summary>
    [JsonPropertyName("along")] public RunAlongView? Along { get; init; }

    /// <summary>What she wears on raids and what else she could. Null when she has no look for a raid.</summary>
    [JsonPropertyName("clothes")] public RunClothesView? Clothes { get; init; }
}

/// <summary>Her clothes for a raid. Changed with /companions/runs/clothes; it counts from the next raid.</summary>
public record RunClothesView
{
    /// <summary>What she has on, in words.</summary>
    [JsonPropertyName("wearing")] public string Wearing { get; init; } = "";

    /// <summary>Her head, for showing her on screen.</summary>
    [JsonPropertyName("head")] public string Head { get; init; } = "";
    [JsonPropertyName("tops")] public List<RunGarmentView> Tops { get; init; } = [];
    [JsonPropertyName("bottoms")] public List<RunGarmentView> Bottoms { get; init; } = [];
}

/// <summary>A top (body and hands) or trousers (feet) she could wear.</summary>
public record RunGarmentView
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";

    /// <summary>One of her own, under our name for it; the rest go by the game's.</summary>
    [JsonPropertyName("hers")] public bool Hers { get; init; }
    [JsonPropertyName("worn")] public bool Worn { get; init; }
    [JsonPropertyName("body")] public string? Body { get; init; }
    [JsonPropertyName("hands")] public string? Hands { get; init; }
    [JsonPropertyName("feet")] public string? Feet { get; init; }
}

/// <summary>Taking her along, as the page shows it. Asked with /companions/runs/start and type "along".</summary>
public record RunAlongView
{
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("blurb")] public string Blurb { get; init; } = "";

    /// <summary>True when she can be asked now (the kit's own blocker aside, which the page already shows).</summary>
    [JsonPropertyName("open")] public bool Open { get; init; }

    /// <summary>Why not, when not open: a mod missing, or the player away from home.</summary>
    [JsonPropertyName("reason")] public string? Reason { get; init; }
}

/// <summary>Whether she comes on the raid starting now, and her bot profile when she does.</summary>
public record AlongProfileResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("along")] public bool Along { get; init; }

    /// <summary>Why she doesn't come, when she was asked to; null when she wasn't asked at all.</summary>
    [JsonPropertyName("reason")] public string? Reason { get; init; }

    /// <summary>Her bot as the game's /client/game/bot/generate answers one (a ProfileDescriptor's JSON).</summary>
    [JsonPropertyName("profile")] public System.Text.Json.Nodes.JsonNode? Profile { get; init; }
    [JsonPropertyName("botId")] public string? BotId { get; init; }
    [JsonPropertyName("nickname")] public string? Nickname { get; init; }
}

/// <summary>Something medical the player could hand her for her injury.</summary>
public record RunMedView
{
    /// <summary>The item in the save. With several alike, one of them.</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("tpl")] public string Tpl { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";

    /// <summary>What is left in it: "220 HP", "5 uses".</summary>
    [JsonPropertyName("note")] public string Note { get; init; } = "";

    /// <summary>True when it is in her own kit, false when it is in the player's stash.</summary>
    [JsonPropertyName("inKit")] public bool InKit { get; init; }

    /// <summary>How many there are like it in that place.</summary>
    [JsonPropertyName("count")] public int Count { get; init; } = 1;

    /// <summary>Raids of the player's she is fit sooner with it. 0 when it helps by less than a raid.</summary>
    [JsonPropertyName("raids")] public int Raids { get; init; }

    /// <summary>True when it puts her back on her feet at once.</summary>
    [JsonPropertyName("fit")] public bool Fit { get; init; }

    /// <summary>True when there is more in it than meds can still do for this injury; the rest is wasted.</summary>
    [JsonPropertyName("over")] public bool Over { get; init; }
}

public record RunMedsResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("meds")] public List<RunMedView> Meds { get; init; } = [];

    /// <summary>Raids until she is fit as things stand, and how many of those meds could still take off.</summary>
    [JsonPropertyName("raidsLeft")] public int RaidsLeft { get; init; }
    [JsonPropertyName("raidsByMeds")] public int RaidsByMeds { get; init; }

    /// <summary>Her line when there is nothing to pick from, or nothing more meds can do.</summary>
    [JsonPropertyName("said")] public string? Said { get; init; }
}

public record OkResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
}

/// <summary>What a story character is doing at the hideout, and where they could be put to work.</summary>
public record PresenceResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;

    /// <summary>False for a character with no presence of their own: the controls are hidden.</summary>
    [JsonPropertyName("available")] public bool Available { get; init; }

    /// <summary>The story clock, for the player: the day (never told to her), the time and the part of the day.</summary>
    [JsonPropertyName("day")] public int Day { get; init; }
    [JsonPropertyName("time")] public string Time { get; init; } = "";
    [JsonPropertyName("partOfDay")] public string PartOfDay { get; init; } = "";

    /// <summary>When she sleeps on her own at her stage of the story ("22:00" to "08:00" while she is hurt).</summary>
    [JsonPropertyName("sleepFrom")] public string SleepFrom { get; init; } = "";
    [JsonPropertyName("sleepUntil")] public string SleepUntil { get; init; } = "";

    /// <summary>What she is doing while she isn't working and isn't asleep: "making coffee she'll let go cold".</summary>
    [JsonPropertyName("idleLine")] public string? IdleLine { get; init; }

    /// <summary>What the hideout cat is up to, a whole sentence ("Herring is asleep on the kitchen table."). Null when nothing.</summary>
    [JsonPropertyName("catLine")] public string? CatLine { get; init; }

    /// <summary>One of <see cref="PresenceStates"/>.</summary>
    [JsonPropertyName("state")] public string State { get; init; } = PresenceStates.Awake;

    /// <summary>Where she works (HideoutAreas name) and the area's name as the game shows it, while working.</summary>
    [JsonPropertyName("area")] public string? Area { get; init; }
    [JsonPropertyName("areaName")] public string? AreaName { get; init; }

    /// <summary>What she is doing there.</summary>
    [JsonPropertyName("line")] public string? Line { get; init; }

    /// <summary>How many notes are waiting for the next homecoming.</summary>
    [JsonPropertyName("held")] public int Held { get; init; }

    /// <summary>True when there is something to tell her and she is awake to hear it: the DEBRIEF button.</summary>
    [JsonPropertyName("debriefable")] public bool Debriefable { get; init; }

    /// <summary>What the player can bring up with her right now, at home and with her awake: a button each.</summary>
    [JsonPropertyName("asks")] public List<SceneChoiceView> Asks { get; init; } = [];

    /// <summary>The evening the player can spend with her now (a scene for /companions/scene/ask), null when there is none.</summary>
    [JsonPropertyName("evening")] public SceneChoiceView? Evening { get; init; }

    /// <summary>False when her work is switched off in the config: no work button.</summary>
    [JsonPropertyName("workEnabled")] public bool WorkEnabled { get; init; }

    /// <summary>Every area she knows, open or not, in the card's order.</summary>
    [JsonPropertyName("areas")] public List<WorkAreaView> Areas { get; init; } = [];

    /// <summary>
    /// For the game client's own craft timers: the area whose crafts run faster (its number in the
    /// game's area list) and by how much (1.25 is a quarter faster). 1 and -1 when nowhere.
    /// </summary>
    [JsonPropertyName("craftArea")] public int CraftArea { get; init; } = -1;
    [JsonPropertyName("craftSpeed")] public double CraftSpeed { get; init; } = 1;

    /// <summary>How she looks standing in the hideout. Null while she isn't to be seen there: asleep, out, still laid up.</summary>
    [JsonPropertyName("body")] public HideoutBodyView? Body { get; init; }

    /// <summary>What the player's last action did, for a message on screen.</summary>
    [JsonPropertyName("notice")] public string? Notice { get; init; }

    /// <summary>The note the action put in her chat, to show without reloading it. Null when none.</summary>
    [JsonPropertyName("message")] public ChatMessage? Message { get; init; }
}

/// <summary>Her body in the hideout: the four parts of it (customization ids) and what she has on her head (item ids, null for nothing).</summary>
public record HideoutBodyView
{
    /// <summary>Whose chat F opens.</summary>
    [JsonPropertyName("companionId")] public string CompanionId { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("trader")] public string Trader { get; init; } = "";
    [JsonPropertyName("head")] public string Head { get; init; } = "";
    [JsonPropertyName("body")] public string Body { get; init; } = "";
    [JsonPropertyName("hands")] public string Hands { get; init; } = "";
    [JsonPropertyName("feet")] public string Feet { get; init; } = "";
    [JsonPropertyName("faceCover")] public string? FaceCover { get; init; }
    [JsonPropertyName("headwear")] public string? Headwear { get; init; }

    /// <summary>Where she stands, by what she is doing. Null when the card has no place for it.</summary>
    [JsonPropertyName("stand")] public HideoutStand? Stand { get; init; }
}

/// <summary>Where the player is between raids (travel), and what is open to them there.</summary>
public record TravelStateResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;

    /// <summary>False when travel is switched off: everything is open as in the base game.</summary>
    [JsonPropertyName("enabled")] public bool Enabled { get; init; }

    /// <summary>True at home (always, with travel off).</summary>
    [JsonPropertyName("home")] public bool Home { get; init; } = true;

    /// <summary>The place the player is at, a key of travel.json's places ("customs"); null at home.</summary>
    [JsonPropertyName("at")] public string? At { get; init; }
    [JsonPropertyName("atName")] public string AtName { get; init; } = "";

    /// <summary>The game location ids a PMC raid may start on from here. Empty with travel off (all of them).</summary>
    [JsonPropertyName("raidMaps")] public List<string> RaidMaps { get; init; } = [];

    /// <summary>Of the traders travel.json places, the ids open here and the ids that aren't. Unlisted traders are open everywhere.</summary>
    [JsonPropertyName("traders")] public List<string> Traders { get; init; } = [];
    [JsonPropertyName("closedTraders")] public List<string> ClosedTraders { get; init; } = [];

    /// <summary>What only home has: the stash, the flea market, the hideout (and her screen), a Scav run.</summary>
    [JsonPropertyName("stash")] public bool Stash { get; init; } = true;
    [JsonPropertyName("flea")] public bool Flea { get; init; } = true;
    [JsonPropertyName("hideout")] public bool Hideout { get; init; } = true;
    [JsonPropertyName("scav")] public bool Scav { get; init; } = true;

    /// <summary>Raids played since leaving home.</summary>
    [JsonPropertyName("legs")] public int Legs { get; init; }

    /// <summary>Away, with the headsets from her story: her chat opens as the radio.</summary>
    [JsonPropertyName("radio")] public bool Radio { get; init; }

    /// <summary>The road is on (travel on, enableRoad on).</summary>
    [JsonPropertyName("road")] public bool Road { get; init; }

    /// <summary>A road can be set out on now (none under way; whether they have the food for it the road screen says).</summary>
    [JsonPropertyName("canSetOut")] public bool CanSetOut { get; init; }

    /// <summary>A road is under way: its card is waiting.</summary>
    [JsonPropertyName("onRoad")] public bool OnRoad { get; init; }

    /// <summary>The roadside post's trader id, which the trader list hides unless the player is at a post.</summary>
    [JsonPropertyName("postTrader")] public string? PostTrader { get; init; }

    /// <summary>The traders here who can send things home (the map's own trader, away from home).</summary>
    [JsonPropertyName("sendHome")] public List<string> SendHome { get; init; } = [];

    /// <summary>Orders from traders away can be placed now (the perk is earned and the player is home, off the road).</summary>
    [JsonPropertyName("orders")] public bool Orders { get; init; }

    /// <summary>The story clock, for the taskbar; null with travel off.</summary>
    [JsonPropertyName("clock")] public ClockView? Clock { get; init; }

    /// <summary>
    /// Traders away who are open at home for their tasks only (the "tasks" road perk): read, accept and
    /// turn in; no buying, selling, services or hand-ins. They are in <see cref="Traders"/> too.
    /// </summary>
    [JsonPropertyName("tasksOnly")] public List<string> TasksOnly { get; init; } = [];

    /// <summary>
    /// Rhea is out with the player on this trip, away from home or on a road: her chat opens in person,
    /// not as the radio, and she can be sent home. Her name in <see cref="TogetherName"/>.
    /// </summary>
    [JsonPropertyName("together")] public bool Together { get; init; }
    [JsonPropertyName("togetherName")] public string? TogetherName { get; init; }

    /// <summary>The player is at their camp: the character screen shows its storage where the stash would be.</summary>
    [JsonPropertyName("campHere")] public bool CampHere { get; init; }

    /// <summary>Where the player's camp is pitched (its name and the game's location ids), for the map select; null and empty when none.</summary>
    [JsonPropertyName("campAt")] public string? CampAt { get; init; }
    [JsonPropertyName("campMaps")] public List<string> CampMaps { get; init; } = [];

    /// <summary>What the last camp night earned for the next PMC raid: applied at its start (the buff set by name).</summary>
    [JsonPropertyName("conditions")] public List<CampConditionView> Conditions { get; init; } = [];
}

/// <summary>What can be sent home with a trader, and what it costs.</summary>
public record SendableResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("sends")] public bool Sends { get; init; }
    [JsonPropertyName("reason")] public string? Reason { get; init; }

    /// <summary>The least a delivery costs, in roubles.</summary>
    [JsonPropertyName("minimum")] public int Minimum { get; init; }

    /// <summary>The roubles the player carries.</summary>
    [JsonPropertyName("money")] public long Money { get; init; }

    [JsonPropertyName("items")] public List<SendableItemView> Items { get; init; } = [];
}

public record SendableItemView
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("tpl")] public string Tpl { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("count")] public int Count { get; init; } = 1;
    [JsonPropertyName("cells")] public int Cells { get; init; }

    /// <summary>Its share of the price (cells times the price of a cell); a delivery costs at least the minimum.</summary>
    [JsonPropertyName("price")] public int Price { get; init; }
}

public record SendHomeResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("paid")] public int Paid { get; init; }
    [JsonPropertyName("money")] public long Money { get; init; }
    [JsonPropertyName("notice")] public string? Notice { get; init; }

    /// <summary>What left the player's bags (and the money paid), in the game's item event format, for the client to apply.</summary>
    [JsonPropertyName("changes")] public System.Text.Json.Nodes.JsonNode? Changes { get; init; }
}

public record RadioCheckInResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;

    /// <summary>The player's call, then her answer (or a note that nobody answered).</summary>
    [JsonPropertyName("messages")] public List<ChatMessage> Messages { get; init; } = [];
}

public record WorkAreaView
{
    [JsonPropertyName("area")] public string Area { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";

    /// <summary>How much less time a craft takes while she works there, in percent.</summary>
    [JsonPropertyName("percent")] public int Percent { get; init; }

    /// <summary>True when she can be put to work there now.</summary>
    [JsonPropertyName("open")] public bool Open { get; init; }

    /// <summary>Why not, when it isn't open: "Not built yet".</summary>
    [JsonPropertyName("reason")] public string? Reason { get; init; }
}

/// <summary>The story clock as the player sees it: "Day 3 · 22:10", and whether it is night on the road.</summary>
public record ClockView
{
    /// <summary>Minutes since Day 1, 00:00.</summary>
    [JsonPropertyName("minutes")] public long Minutes { get; init; }
    [JsonPropertyName("day")] public int Day { get; init; }

    /// <summary>"22:10".</summary>
    [JsonPropertyName("time")] public string Time { get; init; } = "";

    /// <summary>The part of the day: "late-evening".</summary>
    [JsonPropertyName("part")] public string Part { get; init; } = "";

    /// <summary>Inside road.json's night hours.</summary>
    [JsonPropertyName("night")] public bool Night { get; init; }
}

/// <summary>A way to sleep from here: a camp, a bed at the trader's, a bed at the post.</summary>
public record RoadSleepView
{
    /// <summary>"camp", "trader" or "post".</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = "";

    /// <summary>"Make camp", "A bed at Skier's".</summary>
    [JsonPropertyName("label")] public string Label { get; init; } = "";
    [JsonPropertyName("price")] public int Price { get; init; }

    /// <summary>How long and how rested: hours, and the tiredness left after.</summary>
    [JsonPropertyName("hours")] public double Hours { get; init; }
    [JsonPropertyName("fatigue")] public double Fatigue { get; init; }

    /// <summary>It can be taken now; when not, why.</summary>
    [JsonPropertyName("open")] public bool Open { get; init; }
    [JsonPropertyName("reason")] public string? Reason { get; init; }
}

/// <summary>What the player wears for the night: the tier and its line, for the pages.</summary>
public record RoadNightGearView
{
    /// <summary>"none", "light" or "nvg".</summary>
    [JsonPropertyName("tier")] public string Tier { get; init; } = "";

    /// <summary>"a flashlight", "night vision"; empty for none.</summary>
    [JsonPropertyName("name")] public string Name { get; init; } = "";

    /// <summary>What it does: "Night roads: slower, and more trouble finds you."</summary>
    [JsonPropertyName("effect")] public string Effect { get; init; } = "";
}

/// <summary>Every item that counts for the night, for the tools: what the night rules make of the game's items and the mods'.</summary>
public record NightGearListResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("items")] public List<NightGearItemView> Items { get; init; } = [];
}

public record NightGearItemView
{
    [JsonPropertyName("tpl")] public string Tpl { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("tier")] public string Tier { get; init; } = "";

    /// <summary>Why: "parent", "props", "extra".</summary>
    [JsonPropertyName("by")] public string By { get; init; } = "";

    /// <summary>Its base class's name in the game's items: "TacticalCombo".</summary>
    [JsonPropertyName("parent")] public string Parent { get; init; } = "";
}

/// <summary>The road: where the player can set out for, or the card of the road they are on.</summary>
public record RoadStateResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;

    /// <summary>Travel and the road are on.</summary>
    [JsonPropertyName("enabled")] public bool Enabled { get; init; }

    /// <summary>A road can be set out on now.</summary>
    [JsonPropertyName("canSetOut")] public bool CanSetOut { get; init; }

    /// <summary>Why not, when it can't (and no road is under way).</summary>
    [JsonPropertyName("reason")] public string? Reason { get; init; }

    [JsonPropertyName("at")] public string? At { get; init; }
    [JsonPropertyName("atName")] public string AtName { get; init; } = "";

    /// <summary>Where the player is, with its maps (the map select draws the roads from there).</summary>
    [JsonPropertyName("here")] public RoadPlaceView Here { get; init; } = new();

    /// <summary>Where the player can set out for from here.</summary>
    [JsonPropertyName("destinations")] public List<RoadPlaceView> Destinations { get; init; } = [];

    /// <summary>The road under way; null when on none.</summary>
    [JsonPropertyName("road")] public RoadCardView? Road { get; init; }

    /// <summary>The roubles the player carries.</summary>
    [JsonPropertyName("money")] public long Money { get; init; }

    /// <summary>She has something to say here (a scene about the place), with the player off the road: the name for the button; null when not.</summary>
    [JsonPropertyName("herScene")] public string? HerScene { get; init; }

    /// <summary>After a road ends: where the player is now.</summary>
    [JsonPropertyName("arrived")] public RoadPlaceView? Arrived { get; init; }

    /// <summary>
    /// What the action changed in the player's profile, in the game's own format (the "items" and
    /// "traderRelations" of an item event's profile changes), for the client to apply. Null when nothing.
    /// </summary>
    [JsonPropertyName("changes")] public System.Text.Json.Nodes.JsonNode? Changes { get; init; }

    /// <summary>The player's energy and hydration as they now stand, and what a road takes.</summary>
    [JsonPropertyName("energy")] public double Energy { get; init; }
    [JsonPropertyName("energyMax")] public double EnergyMax { get; init; }
    [JsonPropertyName("hydration")] public double Hydration { get; init; }
    [JsonPropertyName("hydrationMax")] public double HydrationMax { get; init; }
    [JsonPropertyName("cost")] public RoadCostView Cost { get; init; } = new();

    /// <summary>This action changed energy and hydration (setting out, a rest): the client sets its own bars to the numbers above.</summary>
    [JsonPropertyName("health")] public bool Health { get; init; }

    /// <summary>With <see cref="Health"/>: every body part as it now stands (after a wound or a patch-up).</summary>
    [JsonPropertyName("limbs")] public List<RoadLimbView>? Limbs { get; init; }

    /// <summary>What the action did, for a message on screen.</summary>
    [JsonPropertyName("notice")] public string? Notice { get; init; }

    /// <summary>What helps on the road: the perks the save has earned, and the ones still to earn.</summary>
    [JsonPropertyName("perks")] public List<RoadPerkView> Perks { get; init; } = [];

    /// <summary>Where a taxi goes from here and for how much; empty without the perk, or on a road.</summary>
    [JsonPropertyName("taxis")] public List<RoadTaxiView> Taxis { get; init; } = [];

    /// <summary>What a taxi ride takes in energy and hydration.</summary>
    [JsonPropertyName("taxiCost")] public RoadCostView TaxiCost { get; init; } = new();

    /// <summary>Why no taxi can be taken now (too hungry for even a ride); null when one can.</summary>
    [JsonPropertyName("taxiReason")] public string? TaxiReason { get; init; }

    /// <summary>The roubles a taxi can be paid with: at home the stash's too, away only what is carried.</summary>
    [JsonPropertyName("taxiMoney")] public long TaxiMoney { get; init; }

    /// <summary>The story clock now.</summary>
    [JsonPropertyName("clock")] public ClockView Clock { get; init; } = new();

    /// <summary>How tired the player is, the most, and where tired and exhausted start.</summary>
    [JsonPropertyName("fatigue")] public double Fatigue { get; init; }
    [JsonPropertyName("fatigueMax")] public double FatigueMax { get; init; }
    [JsonPropertyName("tired")] public double Tired { get; init; }
    [JsonPropertyName("exhausted")] public double Exhausted { get; init; }

    /// <summary>A road walked now: how long the first destination's takes on foot (minutes; each place has its own), and the night gear worn.</summary>
    [JsonPropertyName("walkMinutes")] public int WalkMinutes { get; init; }
    [JsonPropertyName("nightGear")] public RoadNightGearView? NightGear { get; init; }

    /// <summary>Ways to sleep from here (away: a camp and the trader's bed; at a post: its bed). Empty at home.</summary>
    [JsonPropertyName("sleeps")] public List<RoadSleepView> Sleeps { get; init; } = [];

    /// <summary>After a road, a camp or a bed: her clock when it began and now, and the minutes of it slept, for the clock on the page.</summary>
    [JsonPropertyName("departedAt")] public long? DepartedAt { get; init; }
    [JsonPropertyName("arrivedAt")] public long? ArrivedAt { get; init; }
    [JsonPropertyName("slept")] public int Slept { get; init; }

    /// <summary>The road walked was a night road ("Night fell on the way"), its gear's line.</summary>
    [JsonPropertyName("nightLine")] public string? NightLine { get; init; }

    /// <summary>The camp page: null at home, on a road, or with no camp rules.</summary>
    [JsonPropertyName("camp")] public CampView? Camp { get; init; }
}

/// <summary>The camp page: the player's camp, what the night needs and what it will give.</summary>
public record CampView
{
    /// <summary>The place the camp is pitched at, its name; null when none.</summary>
    [JsonPropertyName("pitched")] public string? Pitched { get; init; }

    /// <summary>The player is at it: its storage is on the character screen.</summary>
    [JsonPropertyName("here")] public bool Here { get; init; }

    [JsonPropertyName("canPitch")] public bool CanPitch { get; init; }
    [JsonPropertyName("pitchReason")] public string? PitchReason { get; init; }
    [JsonPropertyName("canStrike")] public bool CanStrike { get; init; }
    [JsonPropertyName("strikeReason")] public string? StrikeReason { get; init; }

    /// <summary>Things left in its storage.</summary>
    [JsonPropertyName("stored")] public int Stored { get; init; }
    [JsonPropertyName("storageLine")] public string StorageLine { get; init; } = "";

    /// <summary>A fire and a bed: found or not, and with what and where.</summary>
    [JsonPropertyName("fire")] public CampNeedView Fire { get; init; } = new();
    [JsonPropertyName("bedding")] public CampNeedView Bedding { get; init; } = new();

    /// <summary>She is here with the player, her name, her line.</summary>
    [JsonPropertyName("together")] public bool Together { get; init; }
    [JsonPropertyName("herName")] public string? HerName { get; init; }
    [JsonPropertyName("herLine")] public string? HerLine { get; init; }

    /// <summary>What can be shared with her (drinks, cigarettes) and eaten, carried or in the camp.</summary>
    [JsonPropertyName("shares")] public List<CampItemView> Shares { get; init; } = [];
    [JsonPropertyName("meals")] public List<CampItemView> Meals { get; init; } = [];

    /// <summary>They have talked by the fire this evening.</summary>
    [JsonPropertyName("talked")] public bool Talked { get; init; }

    /// <summary>What was shared with her this evening, its template, and what she said to it; null when nothing.</summary>
    [JsonPropertyName("shared")] public string? Shared { get; init; }
    [JsonPropertyName("sharedTpl")] public string? SharedTpl { get; init; }
    [JsonPropertyName("sharedLine")] public string? SharedLine { get; init; }

    /// <summary>The conditions, with whether the night as it stands earns them (Medic's Watch also with a share picked).</summary>
    [JsonPropertyName("conditions")] public List<CampConditionView> Conditions { get; init; } = [];

    /// <summary>What the last night earned, for the next raid.</summary>
    [JsonPropertyName("earned")] public List<CampConditionView> Earned { get; init; } = [];
}

public record CampNeedView
{
    [JsonPropertyName("ok")] public bool Ok { get; init; }
    [JsonPropertyName("line")] public string Line { get; init; } = "";
}

public record CampItemView
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("tpl")] public string Tpl { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";

    /// <summary>"drink", "smoke" or "food".</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = "";

    /// <summary>"carried" or "camp".</summary>
    [JsonPropertyName("where")] public string Where { get; init; } = "";
}

public record CampConditionView
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("blurb")] public string Blurb { get; init; } = "";

    /// <summary>The buff set's name in the game's globals.</summary>
    [JsonPropertyName("buff")] public string Buff { get; init; } = "";

    /// <summary>"comfort" or "her".</summary>
    [JsonPropertyName("needs")] public string Needs { get; init; } = "";

    /// <summary>The night as it stands earns it; else why not.</summary>
    [JsonPropertyName("ready")] public bool Ready { get; init; }
    [JsonPropertyName("why")] public string? Why { get; init; }
}

/// <summary>A place a taxi goes to from here.</summary>
public record RoadTaxiView
{
    [JsonPropertyName("place")] public RoadPlaceView Place { get; init; } = new();
    [JsonPropertyName("price")] public int Price { get; init; }

    /// <summary>How many roads it saves walking.</summary>
    [JsonPropertyName("roads")] public int Roads { get; init; }
    [JsonPropertyName("affordable")] public bool Affordable { get; init; }
}

/// <summary>Ordering from a trader away, from home: who can be ordered from, one trader's offers, what is on its way.</summary>
public record OrderCatalogueResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;

    /// <summary>Orders can be placed now; when not, <see cref="Reason"/> says why.</summary>
    [JsonPropertyName("open")] public bool Open { get; init; }
    [JsonPropertyName("reason")] public string? Reason { get; init; }

    [JsonPropertyName("traders")] public List<OrderTraderView> Traders { get; init; } = [];

    /// <summary>The trader shown, and their offers (money only, as the player could buy them in person).</summary>
    [JsonPropertyName("trader")] public string? Trader { get; init; }
    [JsonPropertyName("offers")] public List<OrderOfferView> Offers { get; init; } = [];

    /// <summary>How long an order takes, in real minutes, and the markup on top of the price, in percent.</summary>
    [JsonPropertyName("minutes")] public int Minutes { get; init; }
    [JsonPropertyName("markup")] public int Markup { get; init; }

    /// <summary>What the player has of each currency ("RUB", "USD", "EUR"), stash and all.</summary>
    [JsonPropertyName("money")] public Dictionary<string, long> Money { get; init; } = [];

    /// <summary>Orders on their way, soonest first.</summary>
    [JsonPropertyName("pending")] public List<OrderPendingView> Pending { get; init; } = [];

    /// <summary>What the last action did, for a message on screen.</summary>
    [JsonPropertyName("notice")] public string? Notice { get; init; }

    /// <summary>What the last order took out of the stash, in the game's own format ("items").</summary>
    [JsonPropertyName("changes")] public System.Text.Json.Nodes.JsonNode? Changes { get; init; }
}

public record OrderTraderView
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";

    /// <summary>Where they trade from: "Customs".</summary>
    [JsonPropertyName("place")] public string Place { get; init; } = "";
}

public record OrderOfferView
{
    [JsonPropertyName("offer")] public string Offer { get; init; } = "";
    [JsonPropertyName("tpl")] public string Tpl { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";

    /// <summary>The price of one, with the markup, and its currency ("RUB", "USD", "EUR").</summary>
    [JsonPropertyName("price")] public long Price { get; init; }
    [JsonPropertyName("currency")] public string Currency { get; init; } = "RUB";

    /// <summary>How many can be ordered now (stock and the trader's limit); null when there's no limit.</summary>
    [JsonPropertyName("left")] public int? Left { get; init; }

    /// <summary>The handbook's top category, for the window's filters: "Weapons", "Ammo", "Medication"...</summary>
    [JsonPropertyName("category")] public string Category { get; init; } = "";
}

public record OrderPendingView
{
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("trader")] public string Trader { get; init; } = "";

    /// <summary>Real minutes until it comes in (0: any moment).</summary>
    [JsonPropertyName("minutesLeft")] public int MinutesLeft { get; init; }
}

/// <summary>A road perk on the page: earned, or what it still needs.</summary>
public record RoadPerkView
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("blurb")] public string Blurb { get; init; } = "";
    [JsonPropertyName("earned")] public bool Earned { get; init; }

    /// <summary>What it needs, in words: "Intelligence center level 2".</summary>
    [JsonPropertyName("needs")] public string Needs { get; init; } = "";
}

/// <summary>A picture for the road's cards, shipped under road/images/.</summary>
public record RoadPictureResponse
{
    [JsonPropertyName("ok")] public bool Ok { get; init; } = true;
    [JsonPropertyName("name")] public string Name { get; init; } = "";

    /// <summary>Null when there is no such picture.</summary>
    [JsonPropertyName("dataBase64")] public string? DataBase64 { get; init; }
}

public record RoadCostView
{
    [JsonPropertyName("energy")] public double Energy { get; init; }
    [JsonPropertyName("hydration")] public double Hydration { get; init; }
}

public record RoadPlaceView
{
    /// <summary>A place key, or "home".</summary>
    [JsonPropertyName("key")] public string Key { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("home")] public bool Home { get; init; }

    /// <summary>The game's location ids that are this place (every home map for "home"), for the map select.</summary>
    [JsonPropertyName("maps")] public List<string> Maps { get; init; } = [];

    /// <summary>
    /// With scouting, what is on the road there: "quiet", or an encounter's kind ("post", "btr", "pmc",
    /// "trouble"). Null without scouting, and on places that aren't a destination.
    /// </summary>
    [JsonPropertyName("scouted")] public string? Scouted { get; init; }

    /// <summary>A destination: how long the walk there takes from now (minutes), when it arrives ("00:40"), and whether it is a night road.</summary>
    [JsonPropertyName("walkMinutes")] public int WalkMinutes { get; init; }
    [JsonPropertyName("arrive")] public string? Arrive { get; init; }
    [JsonPropertyName("night")] public bool Night { get; init; }

    /// <summary>With scouting, when trouble is ahead: the long way round. Null otherwise.</summary>
    [JsonPropertyName("detour")] public RoadDetourView? Detour { get; init; }

    /// <summary>What she says about the road there, when it was she who saw the trouble on it; null otherwise.</summary>
    [JsonPropertyName("her")] public string? Her { get; init; }
}

/// <summary>The long way round scouted trouble: what is on it, how long, when it arrives, and what it costs on top.</summary>
public record RoadDetourView
{
    /// <summary>What is on it; null without scouting (she saw the trouble, not what is on the long way).</summary>
    [JsonPropertyName("scouted")] public string? Scouted { get; init; }
    [JsonPropertyName("walkMinutes")] public int WalkMinutes { get; init; }
    [JsonPropertyName("arrive")] public string? Arrive { get; init; }
    [JsonPropertyName("night")] public bool Night { get; init; }

    /// <summary>On top of the road's own: minutes, tiredness, energy and hydration.</summary>
    [JsonPropertyName("extraMinutes")] public int ExtraMinutes { get; init; }
    [JsonPropertyName("fatigue")] public double Fatigue { get; init; }
    [JsonPropertyName("energy")] public double Energy { get; init; }
    [JsonPropertyName("hydration")] public double Hydration { get; init; }

    /// <summary>Why it can't be walked now (too hungry for the extra); null when it can.</summary>
    [JsonPropertyName("reason")] public string? Reason { get; init; }
}

/// <summary>The card of the road under way.</summary>
public record RoadCardView
{
    [JsonPropertyName("from")] public RoadPlaceView From { get; init; } = new();
    [JsonPropertyName("to")] public RoadPlaceView To { get; init; } = new();

    /// <summary>post, btr, pmc, trouble, find, trader, local, friend, radio, taxi or quiet.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = "";

    /// <summary>The picture shipped for this card (its encounter id or its kind), for /companions/road/picture; null when there is none.</summary>
    [JsonPropertyName("picture")] public string? Picture { get; init; }
    [JsonPropertyName("title")] public string Title { get; init; } = "";
    [JsonPropertyName("text")] public string Text { get; init; } = "";

    /// <summary>What she says or does here, when she is with the player; null otherwise.</summary>
    [JsonPropertyName("her")] public string? Her { get; init; }

    /// <summary>What the last choice did, a line each ("Paid 5,000 roubles.", "Hurt: left leg, 25 HP."), losses marked.</summary>
    [JsonPropertyName("results")] public List<RoadResultView> Results { get; init; } = [];

    /// <summary>The trader the encounter is about, for the portrait on the card; null when none.</summary>
    [JsonPropertyName("trader")] public string? Trader { get; init; }

    [JsonPropertyName("choices")] public List<RoadChoiceView> Choices { get; init; } = [];

    /// <summary>The encounter is over: the player can go on (or back, when they turned back).</summary>
    [JsonPropertyName("over")] public bool Over { get; init; }
    [JsonPropertyName("turnedBack")] public bool TurnedBack { get; init; }

    /// <summary>At a post: rest and trade are open.</summary>
    [JsonPropertyName("post")] public RoadPostView? Post { get; init; }

    /// <summary>"Set out 22:10", and the night's line when it is a night road.</summary>
    [JsonPropertyName("setOut")] public string? SetOut { get; init; }
    [JsonPropertyName("night")] public string? Night { get; init; }

    /// <summary>A night in a rough camp rather than a road.</summary>
    [JsonPropertyName("camp")] public bool Camp { get; init; }
}

public record RoadChoiceView
{
    [JsonPropertyName("index")] public int Index { get; init; }
    [JsonPropertyName("text")] public string Text { get; init; } = "";

    /// <summary>Roubles it costs; 0 when free.</summary>
    [JsonPropertyName("pay")] public int Pay { get; init; }

    /// <summary>False when the player doesn't carry enough money for it, or what it asks for.</summary>
    [JsonPropertyName("affordable")] public bool Affordable { get; init; } = true;

    /// <summary>What it asks the player to hand over ("a bandage"); null when nothing.</summary>
    [JsonPropertyName("wants")] public string? Wants { get; init; }

    /// <summary>A ride: the places it can go to, one of which the player picks.</summary>
    [JsonPropertyName("ride")] public List<RoadPlaceView>? Ride { get; init; }
}

public record RoadResultView
{
    [JsonPropertyName("text")] public string Text { get; init; } = "";
    [JsonPropertyName("bad")] public bool Bad { get; init; }
}

/// <summary>A body part's health as the server now has it, for the client to set its own to.</summary>
public record RoadLimbView
{
    /// <summary>The game's body part name: Head, Chest, Stomach, LeftArm, RightArm, LeftLeg, RightLeg.</summary>
    [JsonPropertyName("part")] public string Part { get; init; } = "";
    [JsonPropertyName("current")] public double Current { get; init; }
    [JsonPropertyName("max")] public double Max { get; init; }
    [JsonPropertyName("fracture")] public bool Fracture { get; init; }
}

public record RoadPostView
{
    /// <summary>The post's trader, to open the trade screen on.</summary>
    [JsonPropertyName("trader")] public string Trader { get; init; } = "";

    [JsonPropertyName("energy")] public double Energy { get; init; }
    [JsonPropertyName("energyMax")] public double EnergyMax { get; init; }
    [JsonPropertyName("hydration")] public double Hydration { get; init; }
    [JsonPropertyName("hydrationMax")] public double HydrationMax { get; init; }

    /// <summary>What filling both up costs, in roubles; 0 when there is nothing to fill.</summary>
    [JsonPropertyName("restPrice")] public int RestPrice { get; init; }
}
