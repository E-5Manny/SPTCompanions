using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SPTCompanions.Client.Net
{
    // Mirrors SPTCompanions.Server.Models. Field names are the JSON contract.

    public class ApiResult
    {
        [JsonPropertyName("ok")] public bool Ok;
        [JsonPropertyName("error")] public string Error;
        [JsonPropertyName("code")] public string Code;
    }

    public class Companion
    {
        [JsonPropertyName("id")] public string Id = "";
        [JsonPropertyName("name")] public string Name = "";
        [JsonPropertyName("callsign")] public string Callsign = "";
        [JsonPropertyName("tagline")] public string Tagline = "";
        [JsonPropertyName("personality")] public string Personality = "";
        [JsonPropertyName("traits")] public List<string> Traits = new List<string>();
        [JsonPropertyName("scenario")] public string Scenario = "";
        [JsonPropertyName("speechStyle")] public string SpeechStyle = "";
        [JsonPropertyName("exampleDialogue")] public string ExampleDialogue = "";
        [JsonPropertyName("greeting")] public string Greeting = "";
        [JsonPropertyName("memory")] public string Memory = "";
        [JsonPropertyName("portraitVersion")] public int PortraitVersion;
        [JsonPropertyName("portraitFile")] public string PortraitFile;

        // Server-owned: set for characters that ship with the mod
        [JsonPropertyName("builtIn")] public string BuiltIn;
        [JsonPropertyName("cardVersion")] public int CardVersion;
        [JsonPropertyName("storyStage")] public int StoryStage;
    }

    public class CompanionSummary
    {
        [JsonPropertyName("id")] public string Id;
        [JsonPropertyName("name")] public string Name;
        [JsonPropertyName("callsign")] public string Callsign;
        [JsonPropertyName("tagline")] public string Tagline;
        [JsonPropertyName("portraitVersion")] public int PortraitVersion;
    }

    public class TraitDefinition
    {
        [JsonPropertyName("id")] public string Id;
        [JsonPropertyName("label")] public string Label;
        [JsonPropertyName("description")] public string Description;
    }

    public class ServiceStatus
    {
        [JsonPropertyName("aiConfigured")] public bool AiConfigured;
        [JsonPropertyName("model")] public string Model;
        [JsonPropertyName("provider")] public string Provider;
        [JsonPropertyName("problem")] public string Problem;
    }

    /// <summary>The player as they describe themselves on the PROFILE tab. An empty name means the PMC's nickname.</summary>
    public class PlayerProfile
    {
        [JsonPropertyName("name")] public string Name = "";
        [JsonPropertyName("gender")] public string Gender = "";
        [JsonPropertyName("pronouns")] public string Pronouns = "";
        [JsonPropertyName("age")] public string Age = "";
        [JsonPropertyName("appearance")] public string Appearance = "";
        [JsonPropertyName("background")] public string Background = "";
    }

    public class PlayerResponse : ApiResult
    {
        [JsonPropertyName("player")] public PlayerProfile Player = new PlayerProfile();
        [JsonPropertyName("playerName")] public string PlayerName;
    }

    public class BootstrapResponse : ApiResult
    {
        [JsonPropertyName("modVersion")] public string ModVersion;
        [JsonPropertyName("status")] public ServiceStatus Status = new ServiceStatus();
        // The name she knows the player by (the profile's, else the PMC's), the PMC's own, and the profile
        [JsonPropertyName("playerName")] public string PlayerName;
        [JsonPropertyName("nickname")] public string Nickname;
        [JsonPropertyName("player")] public PlayerProfile Player = new PlayerProfile();
        [JsonPropertyName("traits")] public List<TraitDefinition> Traits = new List<TraitDefinition>();
        [JsonPropertyName("companions")] public List<CompanionSummary> Companions = new List<CompanionSummary>();
        [JsonPropertyName("activeCompanionId")] public string ActiveCompanionId;
    }

    public static class AttentionKinds
    {
        public const string Scene = "scene";
        public const string Run = "run";
    }

    /// <summary>Whether a story character has something for the player: a scripted scene, or a loot run report.</summary>
    public class AttentionResponse : ApiResult
    {
        // Null when nobody is waiting
        [JsonPropertyName("from")] public CompanionSummary From;
        [JsonPropertyName("kind")] public string Kind;

        // Names this one thing, to tell a new one from one already shown
        [JsonPropertyName("key")] public string Key;
        [JsonPropertyName("sceneId")] public string SceneId;
    }

    public class CompanionResponse : ApiResult
    {
        [JsonPropertyName("companion")] public Companion Companion;
    }

    public class PortraitResponse : ApiResult
    {
        [JsonPropertyName("companionId")] public string CompanionId;
        [JsonPropertyName("version")] public int Version;
        [JsonPropertyName("dataBase64")] public string DataBase64;
    }

    public class PortraitChoicesResponse : ApiResult
    {
        [JsonPropertyName("companionId")] public string CompanionId;
        [JsonPropertyName("choices")] public List<PortraitChoice> Choices = new List<PortraitChoice>();
    }

    /// <summary>One of her portraits. Without an id: the one that goes with what she wears.</summary>
    public class PortraitChoice
    {
        [JsonPropertyName("id")] public string Id = "";
        [JsonPropertyName("name")] public string Name = "";
        [JsonPropertyName("picked")] public bool Picked;
        [JsonPropertyName("dataBase64")] public string DataBase64;
    }

    public static class Roles
    {
        public const string User = "user";
        public const string Companion = "companion";
        public const string Event = "event";
    }

    public class ChatMessage
    {
        [JsonPropertyName("id")] public string Id;
        [JsonPropertyName("role")] public string Role;
        [JsonPropertyName("text")] public string Text;
        [JsonPropertyName("createdAt")] public long CreatedAt;
        [JsonPropertyName("clientMessageId")] public string ClientMessageId;

        // True for lines from a scripted scene
        [JsonPropertyName("scripted")] public bool Scripted;

        // True for a note that only marks the time ("Day 12 · 21:40")
        [JsonPropertyName("divider")] public bool Divider;

        // True for the player's debrief: the trip home told in one go, a heading line and then one per thing
        [JsonPropertyName("debrief")] public bool Debrief;

        // The story clock when it was said (minutes since Day 1, 00:00); null on messages from before the clock
        [JsonPropertyName("storyAt")] public long? StoryAt;

        // Said over the radio, the player away from home
        [JsonPropertyName("radio")] public bool Radio;
    }

    public class SceneChoice
    {
        [JsonPropertyName("id")] public string Id;
        [JsonPropertyName("text")] public string Text;
    }

    /// <summary>A scripted moment waiting for the player: the replies they can pick from.</summary>
    public class SceneView
    {
        [JsonPropertyName("sceneId")] public string SceneId;
        [JsonPropertyName("nodeId")] public string NodeId;
        [JsonPropertyName("choices")] public List<SceneChoice> Choices = new List<SceneChoice>();
    }

    public class SceneChooseResponse : ApiResult
    {
        [JsonPropertyName("messages")] public List<ChatMessage> Messages = new List<ChatMessage>();
        [JsonPropertyName("scene")] public SceneView Scene;

        // One per message: the spot in the map that line waits for in the raid, or null
        [JsonPropertyName("spots")] public List<SceneSpot> Spots = new List<SceneSpot>();
    }

    // A place in the map where part of a scene happens
    public class SceneSpot
    {
        [JsonPropertyName("label")] public string Label;
        [JsonPropertyName("way")] public string Way;
        [JsonPropertyName("x")] public float? X;
        [JsonPropertyName("y")] public float? Y;
        [JsonPropertyName("z")] public float? Z;
        [JsonPropertyName("radius")] public float Radius = 6f;
    }

    // The scenes she has for the raid under way, each with where it starts (or goes on)
    public class RaidScenesResponse : ApiResult
    {
        [JsonPropertyName("companionId")] public string CompanionId;
        [JsonPropertyName("scenes")] public List<RaidScene> Scenes = new List<RaidScene>();
    }

    public class RaidScene
    {
        [JsonPropertyName("id")] public string Id;
        [JsonPropertyName("spot")] public SceneSpot Spot;
        [JsonPropertyName("resume")] public bool Resume;
    }

    public static class JobStates
    {
        public const string Pending = "pending";
        public const string Done = "done";
        public const string Failed = "failed";
    }

    public class ChatMessageResponse : ApiResult
    {
        [JsonPropertyName("message")] public ChatMessage Message;
    }

    public class ChatJobResponse : ApiResult
    {
        [JsonPropertyName("clientMessageId")] public string ClientMessageId;
        [JsonPropertyName("state")] public string State;
        [JsonPropertyName("userMessage")] public ChatMessage UserMessage;
        [JsonPropertyName("reply")] public ChatMessage Reply;
    }

    /// <summary>One part of what her kit is worth, out of the points that part can give.</summary>
    public class KitPart
    {
        [JsonPropertyName("label")] public string Label;
        [JsonPropertyName("points")] public float Points;
        [JsonPropertyName("max")] public float Max;
        [JsonPropertyName("note")] public string Note;
    }

    /// <summary>Something she can be asked to look for.</summary>
    public class RunType
    {
        [JsonPropertyName("id")] public string Id;
        [JsonPropertyName("name")] public string Name;
        [JsonPropertyName("blurb")] public string Blurb;
    }

    /// <summary>Something the story has given her that makes every run go better.</summary>
    public class RunPerk
    {
        [JsonPropertyName("name")] public string Name;
        [JsonPropertyName("blurb")] public string Blurb;
    }

    /// <summary>Her chances for one kind of run at one place, with the kit she has now, in percent.</summary>
    public class RunChance
    {
        [JsonPropertyName("type")] public string Type;
        [JsonPropertyName("haulChance")] public int HaulChance;
        [JsonPropertyName("hurtChance")] public int HurtChance;
    }

    /// <summary>An item that is, or could be put, on her wish list.</summary>
    public class RunWish
    {
        [JsonPropertyName("tpl")] public string Tpl;
        [JsonPropertyName("name")] public string Name;
        [JsonPropertyName("price")] public long Price;
    }

    /// <summary>The chance of one wanted item on a haul at one place, in percent.</summary>
    public class RunWishChance
    {
        [JsonPropertyName("tpl")] public string Tpl;
        [JsonPropertyName("chance")] public int Chance;
    }

    public class RunItemSearchResponse : ApiResult
    {
        [JsonPropertyName("items")] public List<RunWish> Items = new List<RunWish>();
    }

    /// <summary>A key that opens something at a place, and whether she has it.</summary>
    public class RunKey
    {
        [JsonPropertyName("tpl")] public string Tpl;
        [JsonPropertyName("name")] public string Name;
        [JsonPropertyName("carried")] public bool Carried;

        // Uses left on the one she carries; -1 for a key that never wears out
        [JsonPropertyName("usesLeft")] public int UsesLeft;

        // Another key she must also carry for this one to be any use, while she doesn't; null otherwise
        [JsonPropertyName("needs")] public string Needs;
    }

    /// <summary>Somewhere she can be sent, or can't yet, or won't.</summary>
    public class RunPlace
    {
        [JsonPropertyName("id")] public string Id;
        [JsonPropertyName("name")] public string Name;
        [JsonPropertyName("blurb")] public string Blurb;
        [JsonPropertyName("open")] public bool Open;
        [JsonPropertyName("runsToOpen")] public int RunsToOpen;

        // Her answer when she will never go there; null for anywhere she does go
        [JsonPropertyName("refuses")] public string Refuses;

        // How dangerous and how rich it is next to the other places, 0 to 100
        [JsonPropertyName("risk")] public int Risk;
        [JsonPropertyName("loot")] public int Loot;
        [JsonPropertyName("chances")] public List<RunChance> Chances = new List<RunChance>();
        [JsonPropertyName("keys")] public List<RunKey> Keys = new List<RunKey>();
        [JsonPropertyName("wishes")] public List<RunWishChance> Wishes = new List<RunWishChance>();
    }

    public class RunInjury
    {
        [JsonPropertyName("name")] public string Name;
        [JsonPropertyName("raidsLeft")] public int RaidsLeft;
        [JsonPropertyName("hideoutBonus")] public int HideoutBonus;
        [JsonPropertyName("canTreat")] public bool CanTreat;
    }

    public static class RunOutcomes
    {
        public const string Haul = "haul";
        public const string Empty = "empty";
        public const string Hurt = "hurt";
    }

    /// <summary>One line of a run report: an item, how many, and a word on what happened to it.</summary>
    public class RunItem
    {
        [JsonPropertyName("tpl")] public string Tpl;
        [JsonPropertyName("name")] public string Name;
        [JsonPropertyName("count")] public int Count = 1;
        [JsonPropertyName("note")] public string Note;
    }

    /// <summary>How one run went.</summary>
    public class RunReport
    {
        [JsonPropertyName("type")] public string Type;
        [JsonPropertyName("place")] public string Place;
        [JsonPropertyName("outcome")] public string Outcome;
        [JsonPropertyName("injury")] public string Injury;
        [JsonPropertyName("at")] public long At;
        [JsonPropertyName("line")] public string Line;
        [JsonPropertyName("found")] public List<RunItem> Found = new List<RunItem>();
        [JsonPropertyName("value")] public long Value;
        [JsonPropertyName("used")] public List<RunItem> Used = new List<RunItem>();
        [JsonPropertyName("worn")] public List<RunItem> Worn = new List<RunItem>();
        [JsonPropertyName("lost")] public List<RunItem> Lost = new List<RunItem>();
    }

    public static class RunStatuses
    {
        public const string Ready = "ready";
        public const string Asked = "asked";
        public const string Benched = "benched";
    }

    /// <summary>Something medical the player could hand her for her injury.</summary>
    public class RunMed
    {
        // The item in the save; with several alike, one of them
        [JsonPropertyName("id")] public string Id;
        [JsonPropertyName("tpl")] public string Tpl;
        [JsonPropertyName("name")] public string Name;

        // What is left in it: "220 HP", "5 uses"
        [JsonPropertyName("note")] public string Note;
        [JsonPropertyName("inKit")] public bool InKit;
        [JsonPropertyName("count")] public int Count = 1;

        // Raids she is fit sooner with it (0: less than a raid), whether it heals her outright,
        // and whether there is more in it than meds can still do
        [JsonPropertyName("raids")] public int Raids;
        [JsonPropertyName("fit")] public bool Fit;
        [JsonPropertyName("over")] public bool Over;
    }

    public class RunMedsResponse : ApiResult
    {
        [JsonPropertyName("meds")] public List<RunMed> Meds = new List<RunMed>();
        [JsonPropertyName("raidsLeft")] public int RaidsLeft;
        [JsonPropertyName("raidsByMeds")] public int RaidsByMeds;

        // Her line when there is nothing to pick from, or nothing more meds can do
        [JsonPropertyName("said")] public string Said;
    }

    public class RunsStateResponse : ApiResult
    {
        // False for a character without runs: the page is hidden
        [JsonPropertyName("available")] public bool Available;
        [JsonPropertyName("unlocked")] public bool Unlocked;

        // Where her kit is in the save, as a hideout area number
        [JsonPropertyName("kitArea")] public int KitArea;
        [JsonPropertyName("kitReady")] public bool KitReady;

        // What the kit is worth, 0 to 100
        [JsonPropertyName("score")] public int Score;
        [JsonPropertyName("parts")] public List<KitPart> Parts = new List<KitPart>();

        // Room for loot in cells, and the dearest single item she would bring back, in roubles
        [JsonPropertyName("freeCells")] public int FreeCells;
        [JsonPropertyName("topPrice")] public long TopPrice;

        [JsonPropertyName("types")] public List<RunType> Types = new List<RunType>();
        [JsonPropertyName("places")] public List<RunPlace> Places = new List<RunPlace>();

        // Runs she has come home from, which is what opens places
        [JsonPropertyName("runsDone")] public int RunsDone;

        // Her wish list, and how many things it can hold
        [JsonPropertyName("wanted")] public List<RunWish> Wanted = new List<RunWish>();
        [JsonPropertyName("wishMax")] public int WishMax;

        // What the story has given her that makes every run go better
        [JsonPropertyName("perks")] public List<RunPerk> Perks = new List<RunPerk>();
        [JsonPropertyName("status")] public string Status;

        // The run she has been asked for and where, while Status is "asked"
        [JsonPropertyName("pending")] public string Pending;
        [JsonPropertyName("pendingPlace")] public string PendingPlace;

        // Her line when she won't go as things stand; null when she will
        [JsonPropertyName("blocker")] public string Blocker;

        // What the last action did, in the mod's voice, for a message on screen
        [JsonPropertyName("notice")] public string Notice;

        // Her portrait's version: it moves on when she is asked out and when she is back (geared, then not)
        [JsonPropertyName("portraitVersion")] public int PortraitVersion;

        // Her answer to what was just done on the page
        [JsonPropertyName("said")] public string Said;
        [JsonPropertyName("injury")] public RunInjury Injury;
        [JsonPropertyName("last")] public RunReport Last;

        // Taking her along on the next raid; null when that isn't offered at all
        [JsonPropertyName("along")] public RunAlongView Along;

        // What she wears on raids and what else she could; null when she has no look for a raid
        [JsonPropertyName("clothes")] public RunClothes Clothes;
    }

    // Her clothes for a raid. Changed with /companions/runs/clothes; it counts from the next raid.
    public class RunClothes
    {
        [JsonPropertyName("wearing")] public string Wearing = "";
        [JsonPropertyName("head")] public string Head = "";
        [JsonPropertyName("tops")] public List<RunGarment> Tops = new List<RunGarment>();
        [JsonPropertyName("bottoms")] public List<RunGarment> Bottoms = new List<RunGarment>();
    }

    // A top (body and hands) or trousers (feet) she could wear; one of hers goes by our name for it
    public class RunGarment
    {
        [JsonPropertyName("id")] public string Id = "";
        [JsonPropertyName("name")] public string Name = "";
        [JsonPropertyName("hers")] public bool Hers;
        [JsonPropertyName("worn")] public bool Worn;
        [JsonPropertyName("body")] public string Body;
        [JsonPropertyName("hands")] public string Hands;
        [JsonPropertyName("feet")] public string Feet;
    }

    // Taking her along, as the page shows it. Asked with /companions/runs/start and type "along".
    public class RunAlongView
    {
        [JsonPropertyName("name")] public string Name = "";
        [JsonPropertyName("blurb")] public string Blurb = "";

        // True when she can be asked now (her kit's own blocker aside); else why not
        [JsonPropertyName("open")] public bool Open;
        [JsonPropertyName("reason")] public string Reason;
    }

    // /companions/along/profile: whether she comes on the raid starting now, and her bot when she does
    public class AlongProfileRequest
    {
        [JsonPropertyName("location")] public string Location;
        [JsonPropertyName("scav")] public bool Scav;
    }

    public class AlongProfileResponse : ApiResult
    {
        [JsonPropertyName("along")] public bool Along;
        [JsonPropertyName("reason")] public string Reason;

        // Her bot as /client/game/bot/generate answers one: parse it into a ProfileDescriptor
        [JsonPropertyName("profile")] public JsonObject Profile;
        [JsonPropertyName("botId")] public string BotId;
        [JsonPropertyName("nickname")] public string Nickname;
    }

    // /companions/along/report, sent as the raid ends and before the raid's own end
    public class AlongReportRequest
    {
        [JsonPropertyName("botId")] public string BotId;

        // "out" (on her feet at the end) or "withdrew" (went down and was taken out)
        [JsonPropertyName("outcome")] public string Outcome;

        // Her bot's items as the game flattens them (_id, _tpl, parentId, slotId, location, upd), her equipment among them
        [JsonPropertyName("items")] public JsonArray Items;
        [JsonPropertyName("limbs")] public List<AlongLimb> Limbs = new List<AlongLimb>();
        [JsonPropertyName("kills")] public int Kills;
    }

    public class AlongLimb
    {
        [JsonPropertyName("part")] public string Part;
        [JsonPropertyName("current")] public double Current;
        [JsonPropertyName("max")] public double Max;
    }

    public class ChatHistoryResponse : ApiResult
    {
        [JsonPropertyName("companionId")] public string CompanionId;
        [JsonPropertyName("messages")] public List<ChatMessage> Messages = new List<ChatMessage>();
        [JsonPropertyName("hasMore")] public bool HasMore;
        [JsonPropertyName("pendingClientMessageId")] public string PendingClientMessageId;
        [JsonPropertyName("scene")] public SceneView Scene;

        // How many of the last messages a scene that began just now posted: played one at a time
        [JsonPropertyName("fresh")] public int Fresh;

        // Sitting by the fire with her: what can be talked about; null when not
        [JsonPropertyName("fire")] public FireTalkView Fire;
    }

    public class FireTalkView
    {
        [JsonPropertyName("options")] public List<SceneChoice> Options = new List<SceneChoice>();
        [JsonPropertyName("line")] public string Line = "";
    }

    public class FireTalkResponse : ApiResult
    {
        [JsonPropertyName("messages")] public List<ChatMessage> Messages = new List<ChatMessage>();
        [JsonPropertyName("scene")] public SceneView Scene;
        [JsonPropertyName("fire")] public FireTalkView Fire;

        /// <summary>The item a scene used up, in the game's item event format; null when nothing was.</summary>
        [JsonPropertyName("changes")] public JsonObject Changes;
    }

    public static class PresenceStates
    {
        public const string Awake = "awake";
        public const string Resting = "resting";
        public const string Working = "working";
    }

    public static class TimeSkips
    {
        public const string Later = "later";
        public const string Evening = "evening";
        public const string Morning = "morning";
    }

    // What a story character is doing at the hideout, and where she can be put to work
    public class PresenceResponse : ApiResult
    {
        // False for a character with no presence of their own: no controls
        [JsonPropertyName("available")] public bool Available;

        // The story clock: the day (shown to the player only), the time, the part of the day
        [JsonPropertyName("day")] public int Day;
        [JsonPropertyName("time")] public string Time = "";
        [JsonPropertyName("partOfDay")] public string PartOfDay = "";

        // When she sleeps on her own at her stage of the story ("22:00" to "08:00" while she is hurt)
        [JsonPropertyName("sleepFrom")] public string SleepFrom = "";
        [JsonPropertyName("sleepUntil")] public string SleepUntil = "";

        // What she is doing while awake and not working
        [JsonPropertyName("idleLine")] public string IdleLine;

        // What the hideout cat is up to, a whole sentence; null when nothing
        [JsonPropertyName("catLine")] public string CatLine;
        [JsonPropertyName("state")] public string State = PresenceStates.Awake;
        [JsonPropertyName("area")] public string Area;
        [JsonPropertyName("areaName")] public string AreaName;
        [JsonPropertyName("line")] public string Line;

        // Notes waiting for the next homecoming
        [JsonPropertyName("held")] public int Held;

        // Something to tell her and she is awake: the DEBRIEF button
        [JsonPropertyName("debriefable")] public bool Debriefable;

        // What the player can bring up with her right now, at home: a button each
        [JsonPropertyName("asks")] public List<SceneChoice> Asks = new List<SceneChoice>();
        [JsonPropertyName("evening")] public SceneChoice Evening;
        [JsonPropertyName("workEnabled")] public bool WorkEnabled;
        [JsonPropertyName("areas")] public List<WorkAreaView> Areas = new List<WorkAreaView>();

        // For the game's own craft timers: the area (EAreaType number) whose crafts run faster, and how much. -1 and 1 when none.
        [JsonPropertyName("craftArea")] public int CraftArea = -1;
        [JsonPropertyName("craftSpeed")] public double CraftSpeed = 1;

        // How she looks standing in the hideout; null while she isn't to be seen there
        [JsonPropertyName("body")] public HideoutBody Body;
        [JsonPropertyName("notice")] public string Notice;

        // The note the action put in her chat
        [JsonPropertyName("message")] public ChatMessage Message;
    }

    // Her body in the hideout: customization ids for the parts, item ids (or null) for what she has on her head
    public class HideoutBody
    {
        [JsonPropertyName("companionId")] public string CompanionId = "";
        [JsonPropertyName("name")] public string Name = "";
        [JsonPropertyName("trader")] public string Trader = "";
        [JsonPropertyName("head")] public string Head = "";
        [JsonPropertyName("body")] public string Body = "";
        [JsonPropertyName("hands")] public string Hands = "";
        [JsonPropertyName("feet")] public string Feet = "";
        [JsonPropertyName("faceCover")] public string FaceCover;
        [JsonPropertyName("headwear")] public string Headwear;

        // Where she is, by what she is doing; null when there is no place for it
        [JsonPropertyName("stand")] public HideoutStand Stand;
    }

    public class HideoutStand
    {
        [JsonPropertyName("area")] public string Area = "";
        [JsonPropertyName("x")] public float X;
        [JsonPropertyName("y")] public float Y;
        [JsonPropertyName("z")] public float Z;
        [JsonPropertyName("facing")] public float Facing;
        [JsonPropertyName("pose")] public string Pose = "standing";

        // By their names in the hideout's scene: what she has in her hands (a copy), and what is out of sight while she sits there
        [JsonPropertyName("holds")] public string Holds = "";
        [JsonPropertyName("clears")] public List<string> Clears = new();
        [JsonPropertyName("asleep")] public bool Asleep;

        // A chair for her where there is none; null for none
        [JsonPropertyName("chair")] public HideoutChair Chair;
    }

    public class HideoutChair
    {
        [JsonPropertyName("copy")] public string Copy = "";
        [JsonPropertyName("x")] public float X;
        [JsonPropertyName("y")] public float Y;
        [JsonPropertyName("z")] public float Z;
        [JsonPropertyName("facing")] public float Facing;
    }

    public class WorkAreaView
    {
        [JsonPropertyName("area")] public string Area;
        [JsonPropertyName("name")] public string Name;
        [JsonPropertyName("percent")] public int Percent;
        [JsonPropertyName("open")] public bool Open;
        [JsonPropertyName("reason")] public string Reason;
    }

    // Where the player is between raids (travel), and what is open to them there
    public class TravelStateResponse : ApiResult
    {
        // False with travel switched off: everything open as in the base game
        [JsonPropertyName("enabled")] public bool Enabled;
        [JsonPropertyName("home")] public bool Home = true;

        // The place ("customs"), null at home, and its name
        [JsonPropertyName("at")] public string At;
        [JsonPropertyName("atName")] public string AtName = "";

        // Location ids a PMC raid may start on from here; empty with travel off
        [JsonPropertyName("raidMaps")] public List<string> RaidMaps = new List<string>();

        // Of the traders travel.json places: open here, and not
        [JsonPropertyName("traders")] public List<string> Traders = new List<string>();
        [JsonPropertyName("closedTraders")] public List<string> ClosedTraders = new List<string>();

        // What only home has
        [JsonPropertyName("stash")] public bool Stash = true;
        [JsonPropertyName("flea")] public bool Flea = true;
        [JsonPropertyName("hideout")] public bool Hideout = true;
        [JsonPropertyName("scav")] public bool Scav = true;

        // Raids played since leaving home
        [JsonPropertyName("legs")] public int Legs;

        // Away, with a radio at her end (the intelligence center, or "On the Net"): her chat opens as the radio
        [JsonPropertyName("radio")] public bool Radio;

        // The road: on at all, a road can be set out on now, one is under way
        [JsonPropertyName("road")] public bool Road;
        [JsonPropertyName("canSetOut")] public bool CanSetOut;
        [JsonPropertyName("onRoad")] public bool OnRoad;

        // The roadside post's trader, hidden from the trader list unless the player is at a post
        [JsonPropertyName("postTrader")] public string PostTrader;

        // The traders here who send things home (the map's own trader, away from home)
        [JsonPropertyName("sendHome")] public List<string> SendHome = new List<string>();

        // Orders from traders away can be placed now (the perk, at home, off the road)
        [JsonPropertyName("orders")] public bool Orders;

        // Traders away open at home for their tasks only (the "tasks" road perk); they are in Traders too
        [JsonPropertyName("tasksOnly")] public List<string> TasksOnly = new List<string>();

        // The story clock, for the taskbar; null with travel off
        [JsonPropertyName("clock")] public StoryClockView Clock;

        // Rhea is out with the player on this trip (away or on a road): her chat opens in person, and she can be sent home
        [JsonPropertyName("together")] public bool Together;
        [JsonPropertyName("togetherName")] public string TogetherName;

        // At the player's camp: the character screen shows its storage where the stash would be
        [JsonPropertyName("campHere")] public bool CampHere;

        // Where the camp is pitched (its name and the game's location ids), for the map select; null and empty when none
        [JsonPropertyName("campAt")] public string CampAt;
        [JsonPropertyName("campMaps")] public List<string> CampMaps = new List<string>();

        // What the last camp night earned for the next PMC raid, put on the player at its start
        [JsonPropertyName("conditions")] public List<CampCondition> Conditions = new List<CampCondition>();
    }

    // The story clock as the player sees it: "Day 3 · 22:10", and whether it is night on the road
    public class StoryClockView
    {
        [JsonPropertyName("minutes")] public long Minutes;
        [JsonPropertyName("day")] public int Day;
        [JsonPropertyName("time")] public string Time = "";
        [JsonPropertyName("part")] public string Part = "";
        [JsonPropertyName("night")] public bool Night;
    }

    // A way to sleep from here: "camp", "trader" or "post"
    public class RoadSleep
    {
        [JsonPropertyName("kind")] public string Kind = "";
        [JsonPropertyName("label")] public string Label = "";
        [JsonPropertyName("price")] public int Price;
        [JsonPropertyName("hours")] public double Hours;

        // Tiredness left after it
        [JsonPropertyName("fatigue")] public double Fatigue;
        [JsonPropertyName("open")] public bool Open;
        [JsonPropertyName("reason")] public string Reason;
    }

    // What the player wears for the night: "none", "light" or "nvg", and what it does
    public class RoadNightGear
    {
        [JsonPropertyName("tier")] public string Tier = "";
        [JsonPropertyName("name")] public string Name = "";
        [JsonPropertyName("effect")] public string Effect = "";
    }

    public class SendableResponse : ApiResult
    {
        [JsonPropertyName("sends")] public bool Sends;
        [JsonPropertyName("reason")] public string Reason;
        [JsonPropertyName("minimum")] public int Minimum;
        [JsonPropertyName("money")] public long Money;
        [JsonPropertyName("items")] public List<SendableItem> Items = new List<SendableItem>();
    }

    public class SendableItem
    {
        [JsonPropertyName("id")] public string Id = "";
        [JsonPropertyName("tpl")] public string Tpl = "";
        [JsonPropertyName("name")] public string Name = "";
        [JsonPropertyName("count")] public int Count = 1;
        [JsonPropertyName("cells")] public int Cells;
        [JsonPropertyName("price")] public int Price;
    }

    public class SendHomeResponse : ApiResult
    {
        [JsonPropertyName("paid")] public int Paid;
        [JsonPropertyName("money")] public long Money;
        [JsonPropertyName("notice")] public string Notice;

        // What left the bags and the money paid, in the game's own format
        [JsonPropertyName("changes")] public JsonObject Changes;
    }

    public class RoadStateResponse : ApiResult
    {
        [JsonPropertyName("enabled")] public bool Enabled;
        [JsonPropertyName("canSetOut")] public bool CanSetOut;

        // Why not, when it can't and no road is under way
        [JsonPropertyName("reason")] public string Reason;

        [JsonPropertyName("at")] public string At;
        [JsonPropertyName("atName")] public string AtName = "";

        // Where the player is, with its maps (the map select draws the roads from there)
        [JsonPropertyName("here")] public RoadPlace Here = new RoadPlace();

        // She has a scene about the place they are at: her name, for the button; null when not
        [JsonPropertyName("herScene")] public string HerScene;
        [JsonPropertyName("destinations")] public List<RoadPlace> Destinations = new List<RoadPlace>();

        // The road under way; null when on none
        [JsonPropertyName("road")] public RoadCard Road;

        // Roubles the player carries
        [JsonPropertyName("money")] public long Money;

        // After a road ends: where the player is now
        [JsonPropertyName("arrived")] public RoadPlace Arrived;

        // What the action changed in the profile, in the game's own format ("items", "traderRelations")
        [JsonPropertyName("changes")] public JsonObject Changes;

        // Energy and hydration as they now stand, and what a road takes
        [JsonPropertyName("energy")] public double Energy;
        [JsonPropertyName("energyMax")] public double EnergyMax;
        [JsonPropertyName("hydration")] public double Hydration;
        [JsonPropertyName("hydrationMax")] public double HydrationMax;
        [JsonPropertyName("cost")] public RoadCost Cost = new RoadCost();

        // This action changed energy and hydration (setting out, a rest): the game's bars are set to the numbers above
        [JsonPropertyName("health")] public bool Health;

        // With health: every body part as the server now has it (after a wound or a patch-up)
        [JsonPropertyName("limbs")] public List<RoadLimb> Limbs;

        [JsonPropertyName("notice")] public string Notice;

        // What helps on the road: the perks earned, and the ones still to earn
        [JsonPropertyName("perks")] public List<RoadPerk> Perks = new List<RoadPerk>();

        // Where a taxi goes from here and for how much; empty without the perk, or on a road
        [JsonPropertyName("taxis")] public List<RoadTaxi> Taxis = new List<RoadTaxi>();
        [JsonPropertyName("taxiCost")] public RoadCost TaxiCost = new RoadCost();

        // Why no taxi can be taken now; null when one can
        [JsonPropertyName("taxiReason")] public string TaxiReason;

        // Roubles a taxi can be paid with: at home the stash's too, away only what is carried
        [JsonPropertyName("taxiMoney")] public long TaxiMoney;

        // The story clock now
        [JsonPropertyName("clock")] public StoryClockView Clock = new StoryClockView();

        // How tired the player is, the most, and where tired and exhausted start
        [JsonPropertyName("fatigue")] public double Fatigue;
        [JsonPropertyName("fatigueMax")] public double FatigueMax = 100;
        [JsonPropertyName("tired")] public double Tired;
        [JsonPropertyName("exhausted")] public double Exhausted;

        // A road walked now: its minutes on foot, and the night gear worn
        [JsonPropertyName("walkMinutes")] public int WalkMinutes;
        [JsonPropertyName("nightGear")] public RoadNightGear NightGear;

        // Ways to sleep from here (away: a camp and the trader's bed; at a post: its bed)
        [JsonPropertyName("sleeps")] public List<RoadSleep> Sleeps = new List<RoadSleep>();

        // After a road, a camp or a bed: the clock when it began and now, and the minutes of it slept
        [JsonPropertyName("departedAt")] public long? DepartedAt;
        [JsonPropertyName("arrivedAt")] public long? ArrivedAt;
        [JsonPropertyName("slept")] public int Slept;

        // The road walked was a night road: its line
        [JsonPropertyName("nightLine")] public string NightLine;

        // The camp page; null at home, on a road, or with no camp rules
        [JsonPropertyName("camp")] public CampView Camp;
    }

    public class CampView
    {
        // Where the camp is pitched (its name), and whether the player is at it
        [JsonPropertyName("pitched")] public string Pitched;
        [JsonPropertyName("here")] public bool Here;
        [JsonPropertyName("canPitch")] public bool CanPitch;
        [JsonPropertyName("pitchReason")] public string PitchReason;
        [JsonPropertyName("canStrike")] public bool CanStrike;
        [JsonPropertyName("strikeReason")] public string StrikeReason;
        [JsonPropertyName("stored")] public int Stored;
        [JsonPropertyName("storageLine")] public string StorageLine = "";

        [JsonPropertyName("fire")] public CampNeed Fire = new CampNeed();
        [JsonPropertyName("bedding")] public CampNeed Bedding = new CampNeed();

        [JsonPropertyName("together")] public bool Together;
        [JsonPropertyName("herName")] public string HerName;
        [JsonPropertyName("herLine")] public string HerLine;

        [JsonPropertyName("shares")] public List<CampItem> Shares = new List<CampItem>();
        [JsonPropertyName("meals")] public List<CampItem> Meals = new List<CampItem>();
        [JsonPropertyName("talked")] public bool Talked;

        // What was shared with her this evening, its template, and what she said to it; null when nothing
        [JsonPropertyName("shared")] public string Shared;
        [JsonPropertyName("sharedTpl")] public string SharedTpl;
        [JsonPropertyName("sharedLine")] public string SharedLine;

        [JsonPropertyName("conditions")] public List<CampCondition> Conditions = new List<CampCondition>();
        [JsonPropertyName("earned")] public List<CampCondition> Earned = new List<CampCondition>();
    }

    public class CampNeed
    {
        [JsonPropertyName("ok")] public bool Ok;
        [JsonPropertyName("line")] public string Line = "";
    }

    public class CampItem
    {
        [JsonPropertyName("id")] public string Id = "";
        [JsonPropertyName("tpl")] public string Tpl = "";
        [JsonPropertyName("name")] public string Name = "";

        // "drink", "smoke" or "food"; "carried" or "camp"
        [JsonPropertyName("kind")] public string Kind = "";
        [JsonPropertyName("where")] public string Where = "";
    }

    public class CampCondition
    {
        [JsonPropertyName("id")] public string Id = "";
        [JsonPropertyName("name")] public string Name = "";
        [JsonPropertyName("blurb")] public string Blurb = "";

        // The buff set's name in the game's globals
        [JsonPropertyName("buff")] public string Buff = "";

        // "comfort" or "her"; the night as it stands earns it, else why not
        [JsonPropertyName("needs")] public string Needs = "";
        [JsonPropertyName("ready")] public bool Ready;
        [JsonPropertyName("why")] public string Why;
    }

    public class RoadTaxi
    {
        [JsonPropertyName("place")] public RoadPlace Place = new RoadPlace();
        [JsonPropertyName("price")] public int Price;

        // How many roads it saves walking
        [JsonPropertyName("roads")] public int Roads;
        [JsonPropertyName("affordable")] public bool Affordable;
    }

    public class OrderCatalogueResponse : ApiResult
    {
        // Orders can be placed now; when not, Reason says why
        [JsonPropertyName("open")] public bool Open;
        [JsonPropertyName("reason")] public string Reason;

        [JsonPropertyName("traders")] public List<OrderTrader> Traders = new List<OrderTrader>();

        // The trader shown and their offers
        [JsonPropertyName("trader")] public string Trader;
        [JsonPropertyName("offers")] public List<OrderOffer> Offers = new List<OrderOffer>();

        // How long an order takes (real minutes) and the markup on top (percent)
        [JsonPropertyName("minutes")] public int Minutes;
        [JsonPropertyName("markup")] public int Markup;

        // What the player has of each currency ("RUB", "USD", "EUR"), stash and all
        [JsonPropertyName("money")] public Dictionary<string, long> Money = new Dictionary<string, long>();

        [JsonPropertyName("pending")] public List<OrderPending> Pending = new List<OrderPending>();
        [JsonPropertyName("notice")] public string Notice;

        // What the order took out of the stash, in the game's own format ("items")
        [JsonPropertyName("changes")] public JsonObject Changes;
    }

    public class OrderTrader
    {
        [JsonPropertyName("id")] public string Id = "";
        [JsonPropertyName("name")] public string Name = "";
        [JsonPropertyName("place")] public string Place = "";
    }

    public class OrderOffer
    {
        [JsonPropertyName("offer")] public string Offer = "";
        [JsonPropertyName("tpl")] public string Tpl = "";
        [JsonPropertyName("name")] public string Name = "";

        // The price of one with the markup, and its currency
        [JsonPropertyName("price")] public long Price;
        [JsonPropertyName("currency")] public string Currency = "RUB";

        // How many can be ordered now; null when there's no limit
        [JsonPropertyName("left")] public int? Left;

        // The handbook's top category, for the window's filters: "Weapons", "Ammo", "Medication"...
        [JsonPropertyName("category")] public string Category = "";
    }

    public class OrderPending
    {
        [JsonPropertyName("name")] public string Name = "";
        [JsonPropertyName("trader")] public string Trader = "";
        [JsonPropertyName("minutesLeft")] public int MinutesLeft;
    }

    public class RoadPerk
    {
        [JsonPropertyName("id")] public string Id = "";
        [JsonPropertyName("name")] public string Name = "";
        [JsonPropertyName("blurb")] public string Blurb = "";
        [JsonPropertyName("earned")] public bool Earned;

        // What it needs, in words: "Intelligence center level 2"
        [JsonPropertyName("needs")] public string Needs = "";
    }

    public class RoadCost
    {
        [JsonPropertyName("energy")] public double Energy;
        [JsonPropertyName("hydration")] public double Hydration;
    }

    public class RoadPlace
    {
        [JsonPropertyName("key")] public string Key = "";
        [JsonPropertyName("name")] public string Name = "";
        [JsonPropertyName("home")] public bool Home;

        // The game's location ids that are this place (every home map for "home")
        [JsonPropertyName("maps")] public List<string> Maps = new List<string>();

        // With scouting, what is on the road there: "quiet" or an encounter's kind ("post", "trouble", ...); null without
        [JsonPropertyName("scouted")] public string Scouted;

        // A destination: how long the walk takes from now (minutes), when it arrives ("00:40"), and whether it is a night road
        [JsonPropertyName("walkMinutes")] public int WalkMinutes;
        [JsonPropertyName("arrive")] public string Arrive;
        [JsonPropertyName("night")] public bool Night;

        // With scouting, when trouble is ahead: the long way round; null otherwise
        [JsonPropertyName("detour")] public RoadDetour Detour;

        // What she says about the road there, when it was she who saw the trouble on it; null otherwise
        [JsonPropertyName("her")] public string Her;
    }

    // The long way round scouted trouble: what is on it, how long, when it arrives, and what it costs on top
    public class RoadDetour
    {
        // Null without scouting: she saw the trouble, not what is on the long way
        [JsonPropertyName("scouted")] public string Scouted;
        [JsonPropertyName("walkMinutes")] public int WalkMinutes;
        [JsonPropertyName("arrive")] public string Arrive;
        [JsonPropertyName("night")] public bool Night;
        [JsonPropertyName("extraMinutes")] public int ExtraMinutes;
        [JsonPropertyName("fatigue")] public double Fatigue;
        [JsonPropertyName("energy")] public double Energy;
        [JsonPropertyName("hydration")] public double Hydration;

        // Why it can't be walked now (too hungry for the extra); null when it can
        [JsonPropertyName("reason")] public string Reason;
    }

    public class RoadPictureResponse : ApiResult
    {
        [JsonPropertyName("name")] public string Name = "";

        // Null when there is no such picture
        [JsonPropertyName("dataBase64")] public string DataBase64;
    }

    public class RoadCard
    {
        [JsonPropertyName("from")] public RoadPlace From = new RoadPlace();
        [JsonPropertyName("to")] public RoadPlace To = new RoadPlace();

        // post, btr, pmc, trouble, find, trader, local, friend, radio, taxi or quiet
        [JsonPropertyName("kind")] public string Kind = "";

        // The picture shipped for this card (its encounter id or its kind); null when there is none
        [JsonPropertyName("picture")] public string Picture;
        [JsonPropertyName("title")] public string Title = "";
        [JsonPropertyName("text")] public string Text = "";

        // What she says or does here, when she is with the player; null otherwise
        [JsonPropertyName("her")] public string Her;

        // What the last choice did, a line each, losses marked
        [JsonPropertyName("results")] public List<RoadResult> Results = new List<RoadResult>();

        // The trader the encounter is about, for the portrait; null when none
        [JsonPropertyName("trader")] public string Trader;

        [JsonPropertyName("choices")] public List<RoadChoice> Choices = new List<RoadChoice>();

        // The encounter is over: the player goes on (or back)
        [JsonPropertyName("over")] public bool Over;
        [JsonPropertyName("turnedBack")] public bool TurnedBack;

        // At a post: rest and trade
        [JsonPropertyName("post")] public RoadPost Post;

        // "Set out 22:10", and the night's line on a night road
        [JsonPropertyName("setOut")] public string SetOut;
        [JsonPropertyName("night")] public string Night;

        // A night in a rough camp rather than a road
        [JsonPropertyName("camp")] public bool Camp;
    }

    public class RoadChoice
    {
        [JsonPropertyName("index")] public int Index;
        [JsonPropertyName("text")] public string Text = "";
        [JsonPropertyName("pay")] public int Pay;
        [JsonPropertyName("affordable")] public bool Affordable = true;

        // What it asks the player to hand over ("a bandage"); null when nothing
        [JsonPropertyName("wants")] public string Wants;

        // A ride: where it can go
        [JsonPropertyName("ride")] public List<RoadPlace> Ride;
    }

    public class RoadResult
    {
        [JsonPropertyName("text")] public string Text = "";
        [JsonPropertyName("bad")] public bool Bad;
    }

    public class RoadLimb
    {
        // The game's body part name (EBodyPart): Head, Chest, Stomach, LeftArm, RightArm, LeftLeg, RightLeg
        [JsonPropertyName("part")] public string Part = "";
        [JsonPropertyName("current")] public double Current;
        [JsonPropertyName("max")] public double Max;
        [JsonPropertyName("fracture")] public bool Fracture;
    }

    public class RoadPost
    {
        [JsonPropertyName("trader")] public string Trader = "";
        [JsonPropertyName("energy")] public double Energy;
        [JsonPropertyName("energyMax")] public double EnergyMax;
        [JsonPropertyName("hydration")] public double Hydration;
        [JsonPropertyName("hydrationMax")] public double HydrationMax;
        [JsonPropertyName("restPrice")] public int RestPrice;
    }

    public class RadioCheckInResponse : ApiResult
    {
        // The player's call, then her answer (or a note that nobody answered)
        [JsonPropertyName("messages")] public List<ChatMessage> Messages = new List<ChatMessage>();
    }
}
