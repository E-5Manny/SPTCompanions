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

    /// <summary>The player as they describe themselves on the PROFILE tab. An empty name means the PMC's nickname.</summary>
    public class PlayerProfile
    {
        [JsonProperty("name")] public string Name = "";
        [JsonProperty("gender")] public string Gender = "";
        [JsonProperty("pronouns")] public string Pronouns = "";
        [JsonProperty("age")] public string Age = "";
        [JsonProperty("appearance")] public string Appearance = "";
        [JsonProperty("background")] public string Background = "";
    }

    public class PlayerResponse : ApiResult
    {
        [JsonProperty("player")] public PlayerProfile Player = new PlayerProfile();
        [JsonProperty("playerName")] public string PlayerName;
    }

    public class BootstrapResponse : ApiResult
    {
        [JsonProperty("modVersion")] public string ModVersion;
        [JsonProperty("status")] public ServiceStatus Status = new ServiceStatus();
        // The name she knows the player by (the profile's, else the PMC's), the PMC's own, and the profile
        [JsonProperty("playerName")] public string PlayerName;
        [JsonProperty("nickname")] public string Nickname;
        [JsonProperty("player")] public PlayerProfile Player = new PlayerProfile();
        [JsonProperty("traits")] public List<TraitDefinition> Traits = new List<TraitDefinition>();
        [JsonProperty("companions")] public List<CompanionSummary> Companions = new List<CompanionSummary>();
        [JsonProperty("activeCompanionId")] public string ActiveCompanionId;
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
        [JsonProperty("from")] public CompanionSummary From;
        [JsonProperty("kind")] public string Kind;

        // Names this one thing, to tell a new one from one already shown
        [JsonProperty("key")] public string Key;
        [JsonProperty("sceneId")] public string SceneId;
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

    public class PortraitChoicesResponse : ApiResult
    {
        [JsonProperty("companionId")] public string CompanionId;
        [JsonProperty("choices")] public List<PortraitChoice> Choices = new List<PortraitChoice>();
    }

    /// <summary>One of her portraits. Without an id: the one that goes with what she wears.</summary>
    public class PortraitChoice
    {
        [JsonProperty("id")] public string Id = "";
        [JsonProperty("name")] public string Name = "";
        [JsonProperty("picked")] public bool Picked;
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

        // True for a note that only marks the time ("Day 12 · 21:40")
        [JsonProperty("divider")] public bool Divider;

        // True for the player's debrief: the trip home told in one go, a heading line and then one per thing
        [JsonProperty("debrief")] public bool Debrief;

        // The story clock when it was said (minutes since Day 1, 00:00); null on messages from before the clock
        [JsonProperty("storyAt")] public long? StoryAt;

        // Said over the radio, the player away from home
        [JsonProperty("radio")] public bool Radio;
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

        // One per message: the spot in the map that line waits for in the raid, or null
        [JsonProperty("spots")] public List<SceneSpot> Spots = new List<SceneSpot>();
    }

    // A place in the map where part of a scene happens
    public class SceneSpot
    {
        [JsonProperty("label")] public string Label;
        [JsonProperty("way")] public string Way;
        [JsonProperty("x")] public float? X;
        [JsonProperty("y")] public float? Y;
        [JsonProperty("z")] public float? Z;
        [JsonProperty("radius")] public float Radius = 6f;
    }

    // The scenes she has for the raid under way, each with where it starts (or goes on)
    public class RaidScenesResponse : ApiResult
    {
        [JsonProperty("companionId")] public string CompanionId;
        [JsonProperty("scenes")] public List<RaidScene> Scenes = new List<RaidScene>();
    }

    public class RaidScene
    {
        [JsonProperty("id")] public string Id;
        [JsonProperty("spot")] public SceneSpot Spot;
        [JsonProperty("resume")] public bool Resume;
    }

    public static class JobStates
    {
        public const string Pending = "pending";
        public const string Done = "done";
        public const string Failed = "failed";
    }

    public class ChatMessageResponse : ApiResult
    {
        [JsonProperty("message")] public ChatMessage Message;
    }

    public class ChatJobResponse : ApiResult
    {
        [JsonProperty("clientMessageId")] public string ClientMessageId;
        [JsonProperty("state")] public string State;
        [JsonProperty("userMessage")] public ChatMessage UserMessage;
        [JsonProperty("reply")] public ChatMessage Reply;
    }

    /// <summary>One part of what her kit is worth, out of the points that part can give.</summary>
    public class KitPart
    {
        [JsonProperty("label")] public string Label;
        [JsonProperty("points")] public float Points;
        [JsonProperty("max")] public float Max;
        [JsonProperty("note")] public string Note;
    }

    /// <summary>Something she can be asked to look for.</summary>
    public class RunType
    {
        [JsonProperty("id")] public string Id;
        [JsonProperty("name")] public string Name;
        [JsonProperty("blurb")] public string Blurb;
    }

    /// <summary>Something the story has given her that makes every run go better.</summary>
    public class RunPerk
    {
        [JsonProperty("name")] public string Name;
        [JsonProperty("blurb")] public string Blurb;
    }

    /// <summary>Her chances for one kind of run at one place, with the kit she has now, in percent.</summary>
    public class RunChance
    {
        [JsonProperty("type")] public string Type;
        [JsonProperty("haulChance")] public int HaulChance;
        [JsonProperty("hurtChance")] public int HurtChance;
    }

    /// <summary>An item that is, or could be put, on her wish list.</summary>
    public class RunWish
    {
        [JsonProperty("tpl")] public string Tpl;
        [JsonProperty("name")] public string Name;
        [JsonProperty("price")] public long Price;
    }

    /// <summary>The chance of one wanted item on a haul at one place, in percent.</summary>
    public class RunWishChance
    {
        [JsonProperty("tpl")] public string Tpl;
        [JsonProperty("chance")] public int Chance;
    }

    public class RunItemSearchResponse : ApiResult
    {
        [JsonProperty("items")] public List<RunWish> Items = new List<RunWish>();
    }

    /// <summary>A key that opens something at a place, and whether she has it.</summary>
    public class RunKey
    {
        [JsonProperty("tpl")] public string Tpl;
        [JsonProperty("name")] public string Name;
        [JsonProperty("carried")] public bool Carried;

        // Uses left on the one she carries; -1 for a key that never wears out
        [JsonProperty("usesLeft")] public int UsesLeft;

        // Another key she must also carry for this one to be any use, while she doesn't; null otherwise
        [JsonProperty("needs")] public string Needs;
    }

    /// <summary>Somewhere she can be sent, or can't yet, or won't.</summary>
    public class RunPlace
    {
        [JsonProperty("id")] public string Id;
        [JsonProperty("name")] public string Name;
        [JsonProperty("blurb")] public string Blurb;
        [JsonProperty("open")] public bool Open;
        [JsonProperty("runsToOpen")] public int RunsToOpen;

        // Her answer when she will never go there; null for anywhere she does go
        [JsonProperty("refuses")] public string Refuses;

        // How dangerous and how rich it is next to the other places, 0 to 100
        [JsonProperty("risk")] public int Risk;
        [JsonProperty("loot")] public int Loot;
        [JsonProperty("chances")] public List<RunChance> Chances = new List<RunChance>();
        [JsonProperty("keys")] public List<RunKey> Keys = new List<RunKey>();
        [JsonProperty("wishes")] public List<RunWishChance> Wishes = new List<RunWishChance>();
    }

    public class RunInjury
    {
        [JsonProperty("name")] public string Name;
        [JsonProperty("raidsLeft")] public int RaidsLeft;
        [JsonProperty("hideoutBonus")] public int HideoutBonus;
        [JsonProperty("canTreat")] public bool CanTreat;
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
        [JsonProperty("tpl")] public string Tpl;
        [JsonProperty("name")] public string Name;
        [JsonProperty("count")] public int Count = 1;
        [JsonProperty("note")] public string Note;
    }

    /// <summary>How one run went.</summary>
    public class RunReport
    {
        [JsonProperty("type")] public string Type;
        [JsonProperty("place")] public string Place;
        [JsonProperty("outcome")] public string Outcome;
        [JsonProperty("injury")] public string Injury;
        [JsonProperty("at")] public long At;
        [JsonProperty("line")] public string Line;
        [JsonProperty("found")] public List<RunItem> Found = new List<RunItem>();
        [JsonProperty("value")] public long Value;
        [JsonProperty("used")] public List<RunItem> Used = new List<RunItem>();
        [JsonProperty("worn")] public List<RunItem> Worn = new List<RunItem>();
        [JsonProperty("lost")] public List<RunItem> Lost = new List<RunItem>();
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
        [JsonProperty("id")] public string Id;
        [JsonProperty("tpl")] public string Tpl;
        [JsonProperty("name")] public string Name;

        // What is left in it: "220 HP", "5 uses"
        [JsonProperty("note")] public string Note;
        [JsonProperty("inKit")] public bool InKit;
        [JsonProperty("count")] public int Count = 1;

        // Raids she is fit sooner with it (0: less than a raid), whether it heals her outright,
        // and whether there is more in it than meds can still do
        [JsonProperty("raids")] public int Raids;
        [JsonProperty("fit")] public bool Fit;
        [JsonProperty("over")] public bool Over;
    }

    public class RunMedsResponse : ApiResult
    {
        [JsonProperty("meds")] public List<RunMed> Meds = new List<RunMed>();
        [JsonProperty("raidsLeft")] public int RaidsLeft;
        [JsonProperty("raidsByMeds")] public int RaidsByMeds;

        // Her line when there is nothing to pick from, or nothing more meds can do
        [JsonProperty("said")] public string Said;
    }

    public class RunsStateResponse : ApiResult
    {
        // False for a character without runs: the page is hidden
        [JsonProperty("available")] public bool Available;
        [JsonProperty("unlocked")] public bool Unlocked;

        // Where her kit is in the save, as a hideout area number
        [JsonProperty("kitArea")] public int KitArea;
        [JsonProperty("kitReady")] public bool KitReady;

        // What the kit is worth, 0 to 100
        [JsonProperty("score")] public int Score;
        [JsonProperty("parts")] public List<KitPart> Parts = new List<KitPart>();

        // Room for loot in cells, and the dearest single item she would bring back, in roubles
        [JsonProperty("freeCells")] public int FreeCells;
        [JsonProperty("topPrice")] public long TopPrice;

        [JsonProperty("types")] public List<RunType> Types = new List<RunType>();
        [JsonProperty("places")] public List<RunPlace> Places = new List<RunPlace>();

        // Runs she has come home from, which is what opens places
        [JsonProperty("runsDone")] public int RunsDone;

        // Her wish list, and how many things it can hold
        [JsonProperty("wanted")] public List<RunWish> Wanted = new List<RunWish>();
        [JsonProperty("wishMax")] public int WishMax;

        // What the story has given her that makes every run go better
        [JsonProperty("perks")] public List<RunPerk> Perks = new List<RunPerk>();
        [JsonProperty("status")] public string Status;

        // The run she has been asked for and where, while Status is "asked"
        [JsonProperty("pending")] public string Pending;
        [JsonProperty("pendingPlace")] public string PendingPlace;

        // Her line when she won't go as things stand; null when she will
        [JsonProperty("blocker")] public string Blocker;

        // What the last action did, in the mod's voice, for a message on screen
        [JsonProperty("notice")] public string Notice;

        // Her portrait's version: it moves on when she is asked out and when she is back (geared, then not)
        [JsonProperty("portraitVersion")] public int PortraitVersion;

        // Her answer to what was just done on the page
        [JsonProperty("said")] public string Said;
        [JsonProperty("injury")] public RunInjury Injury;
        [JsonProperty("last")] public RunReport Last;

        // Taking her along on the next raid; null when that isn't offered at all
        [JsonProperty("along")] public RunAlongView Along;

        // What she wears on raids and what else she could; null when she has no look for a raid
        [JsonProperty("clothes")] public RunClothes Clothes;
    }

    // Her clothes for a raid. Changed with /companions/runs/clothes; it counts from the next raid.
    public class RunClothes
    {
        [JsonProperty("wearing")] public string Wearing = "";
        [JsonProperty("head")] public string Head = "";
        [JsonProperty("tops")] public List<RunGarment> Tops = new List<RunGarment>();
        [JsonProperty("bottoms")] public List<RunGarment> Bottoms = new List<RunGarment>();
    }

    // A top (body and hands) or trousers (feet) she could wear; one of hers goes by our name for it
    public class RunGarment
    {
        [JsonProperty("id")] public string Id = "";
        [JsonProperty("name")] public string Name = "";
        [JsonProperty("hers")] public bool Hers;
        [JsonProperty("worn")] public bool Worn;
        [JsonProperty("body")] public string Body;
        [JsonProperty("hands")] public string Hands;
        [JsonProperty("feet")] public string Feet;
    }

    // Taking her along, as the page shows it. Asked with /companions/runs/start and type "along".
    public class RunAlongView
    {
        [JsonProperty("name")] public string Name = "";
        [JsonProperty("blurb")] public string Blurb = "";

        // True when she can be asked now (her kit's own blocker aside); else why not
        [JsonProperty("open")] public bool Open;
        [JsonProperty("reason")] public string Reason;
    }

    // /companions/along/profile: whether she comes on the raid starting now, and her bot when she does
    public class AlongProfileRequest
    {
        [JsonProperty("location")] public string Location;
        [JsonProperty("scav")] public bool Scav;
    }

    public class AlongProfileResponse : ApiResult
    {
        [JsonProperty("along")] public bool Along;
        [JsonProperty("reason")] public string Reason;

        // Her bot as /client/game/bot/generate answers one: parse it into a ProfileDescriptor
        [JsonProperty("profile")] public Newtonsoft.Json.Linq.JObject Profile;
        [JsonProperty("botId")] public string BotId;
        [JsonProperty("nickname")] public string Nickname;
    }

    // /companions/along/report, sent as the raid ends and before the raid's own end
    public class AlongReportRequest
    {
        [JsonProperty("botId")] public string BotId;

        // "out" (on her feet at the end) or "withdrew" (went down and was taken out)
        [JsonProperty("outcome")] public string Outcome;

        // Her bot's items as the game flattens them (_id, _tpl, parentId, slotId, location, upd), her equipment among them
        [JsonProperty("items")] public Newtonsoft.Json.Linq.JArray Items;
        [JsonProperty("limbs")] public List<AlongLimb> Limbs = new List<AlongLimb>();
        [JsonProperty("kills")] public int Kills;
    }

    public class AlongLimb
    {
        [JsonProperty("part")] public string Part;
        [JsonProperty("current")] public double Current;
        [JsonProperty("max")] public double Max;
    }

    public class ChatHistoryResponse : ApiResult
    {
        [JsonProperty("companionId")] public string CompanionId;
        [JsonProperty("messages")] public List<ChatMessage> Messages = new List<ChatMessage>();
        [JsonProperty("hasMore")] public bool HasMore;
        [JsonProperty("pendingClientMessageId")] public string PendingClientMessageId;
        [JsonProperty("scene")] public SceneView Scene;

        // How many of the last messages a scene that began just now posted: played one at a time
        [JsonProperty("fresh")] public int Fresh;

        // Sitting by the fire with her: what can be talked about; null when not
        [JsonProperty("fire")] public FireTalkView Fire;
    }

    public class FireTalkView
    {
        [JsonProperty("options")] public List<SceneChoice> Options = new List<SceneChoice>();
        [JsonProperty("line")] public string Line = "";
    }

    public class FireTalkResponse : ApiResult
    {
        [JsonProperty("messages")] public List<ChatMessage> Messages = new List<ChatMessage>();
        [JsonProperty("scene")] public SceneView Scene;
        [JsonProperty("fire")] public FireTalkView Fire;

        /// <summary>The item a scene used up, in the game's item event format; null when nothing was.</summary>
        [JsonProperty("changes")] public Newtonsoft.Json.Linq.JObject Changes;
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
        [JsonProperty("available")] public bool Available;

        // The story clock: the day (shown to the player only), the time, the part of the day
        [JsonProperty("day")] public int Day;
        [JsonProperty("time")] public string Time = "";
        [JsonProperty("partOfDay")] public string PartOfDay = "";

        // When she sleeps on her own at her stage of the story ("22:00" to "08:00" while she is hurt)
        [JsonProperty("sleepFrom")] public string SleepFrom = "";
        [JsonProperty("sleepUntil")] public string SleepUntil = "";

        // What she is doing while awake and not working
        [JsonProperty("idleLine")] public string IdleLine;

        // What the hideout cat is up to, a whole sentence; null when nothing
        [JsonProperty("catLine")] public string CatLine;
        [JsonProperty("state")] public string State = PresenceStates.Awake;
        [JsonProperty("area")] public string Area;
        [JsonProperty("areaName")] public string AreaName;
        [JsonProperty("line")] public string Line;

        // Notes waiting for the next homecoming
        [JsonProperty("held")] public int Held;

        // Something to tell her and she is awake: the DEBRIEF button
        [JsonProperty("debriefable")] public bool Debriefable;

        // What the player can bring up with her right now, at home: a button each
        [JsonProperty("asks")] public List<SceneChoice> Asks = new List<SceneChoice>();
        [JsonProperty("evening")] public SceneChoice Evening;
        [JsonProperty("workEnabled")] public bool WorkEnabled;
        [JsonProperty("areas")] public List<WorkAreaView> Areas = new List<WorkAreaView>();

        // For the game's own craft timers: the area (EAreaType number) whose crafts run faster, and how much. -1 and 1 when none.
        [JsonProperty("craftArea")] public int CraftArea = -1;
        [JsonProperty("craftSpeed")] public double CraftSpeed = 1;
        [JsonProperty("notice")] public string Notice;

        // The note the action put in her chat
        [JsonProperty("message")] public ChatMessage Message;
    }

    public class WorkAreaView
    {
        [JsonProperty("area")] public string Area;
        [JsonProperty("name")] public string Name;
        [JsonProperty("percent")] public int Percent;
        [JsonProperty("open")] public bool Open;
        [JsonProperty("reason")] public string Reason;
    }

    // Where the player is between raids (travel), and what is open to them there
    public class TravelStateResponse : ApiResult
    {
        // False with travel switched off: everything open as in the base game
        [JsonProperty("enabled")] public bool Enabled;
        [JsonProperty("home")] public bool Home = true;

        // The place ("customs"), null at home, and its name
        [JsonProperty("at")] public string At;
        [JsonProperty("atName")] public string AtName = "";

        // Location ids a PMC raid may start on from here; empty with travel off
        [JsonProperty("raidMaps")] public List<string> RaidMaps = new List<string>();

        // Of the traders travel.json places: open here, and not
        [JsonProperty("traders")] public List<string> Traders = new List<string>();
        [JsonProperty("closedTraders")] public List<string> ClosedTraders = new List<string>();

        // What only home has
        [JsonProperty("stash")] public bool Stash = true;
        [JsonProperty("flea")] public bool Flea = true;
        [JsonProperty("hideout")] public bool Hideout = true;
        [JsonProperty("scav")] public bool Scav = true;

        // Raids played since leaving home
        [JsonProperty("legs")] public int Legs;

        // Away, with a radio at her end (the intelligence center, or "On the Net"): her chat opens as the radio
        [JsonProperty("radio")] public bool Radio;

        // The road: on at all, a road can be set out on now, one is under way
        [JsonProperty("road")] public bool Road;
        [JsonProperty("canSetOut")] public bool CanSetOut;
        [JsonProperty("onRoad")] public bool OnRoad;

        // The roadside post's trader, hidden from the trader list unless the player is at a post
        [JsonProperty("postTrader")] public string PostTrader;

        // The traders here who send things home (the map's own trader, away from home)
        [JsonProperty("sendHome")] public List<string> SendHome = new List<string>();

        // Orders from traders away can be placed now (the perk, at home, off the road)
        [JsonProperty("orders")] public bool Orders;

        // Traders away open at home for their tasks only (the "tasks" road perk); they are in Traders too
        [JsonProperty("tasksOnly")] public List<string> TasksOnly = new List<string>();

        // The story clock, for the taskbar; null with travel off
        [JsonProperty("clock")] public StoryClockView Clock;

        // Rhea is out with the player on this trip (away or on a road): her chat opens in person, and she can be sent home
        [JsonProperty("together")] public bool Together;
        [JsonProperty("togetherName")] public string TogetherName;

        // At the player's camp: the character screen shows its storage where the stash would be
        [JsonProperty("campHere")] public bool CampHere;

        // Where the camp is pitched (its name and the game's location ids), for the map select; null and empty when none
        [JsonProperty("campAt")] public string CampAt;
        [JsonProperty("campMaps")] public List<string> CampMaps = new List<string>();

        // What the last camp night earned for the next PMC raid, put on the player at its start
        [JsonProperty("conditions")] public List<CampCondition> Conditions = new List<CampCondition>();
    }

    // The story clock as the player sees it: "Day 3 · 22:10", and whether it is night on the road
    public class StoryClockView
    {
        [JsonProperty("minutes")] public long Minutes;
        [JsonProperty("day")] public int Day;
        [JsonProperty("time")] public string Time = "";
        [JsonProperty("part")] public string Part = "";
        [JsonProperty("night")] public bool Night;
    }

    // A way to sleep from here: "camp", "trader" or "post"
    public class RoadSleep
    {
        [JsonProperty("kind")] public string Kind = "";
        [JsonProperty("label")] public string Label = "";
        [JsonProperty("price")] public int Price;
        [JsonProperty("hours")] public double Hours;

        // Tiredness left after it
        [JsonProperty("fatigue")] public double Fatigue;
        [JsonProperty("open")] public bool Open;
        [JsonProperty("reason")] public string Reason;
    }

    // What the player wears for the night: "none", "light" or "nvg", and what it does
    public class RoadNightGear
    {
        [JsonProperty("tier")] public string Tier = "";
        [JsonProperty("name")] public string Name = "";
        [JsonProperty("effect")] public string Effect = "";
    }

    public class SendableResponse : ApiResult
    {
        [JsonProperty("sends")] public bool Sends;
        [JsonProperty("reason")] public string Reason;
        [JsonProperty("minimum")] public int Minimum;
        [JsonProperty("money")] public long Money;
        [JsonProperty("items")] public List<SendableItem> Items = new List<SendableItem>();
    }

    public class SendableItem
    {
        [JsonProperty("id")] public string Id = "";
        [JsonProperty("tpl")] public string Tpl = "";
        [JsonProperty("name")] public string Name = "";
        [JsonProperty("count")] public int Count = 1;
        [JsonProperty("cells")] public int Cells;
        [JsonProperty("price")] public int Price;
    }

    public class SendHomeResponse : ApiResult
    {
        [JsonProperty("paid")] public int Paid;
        [JsonProperty("money")] public long Money;
        [JsonProperty("notice")] public string Notice;

        // What left the bags and the money paid, in the game's own format
        [JsonProperty("changes")] public Newtonsoft.Json.Linq.JObject Changes;
    }

    public class RoadStateResponse : ApiResult
    {
        [JsonProperty("enabled")] public bool Enabled;
        [JsonProperty("canSetOut")] public bool CanSetOut;

        // Why not, when it can't and no road is under way
        [JsonProperty("reason")] public string Reason;

        [JsonProperty("at")] public string At;
        [JsonProperty("atName")] public string AtName = "";

        // Where the player is, with its maps (the map select draws the roads from there)
        [JsonProperty("here")] public RoadPlace Here = new RoadPlace();

        // She has a scene about the place they are at: her name, for the button; null when not
        [JsonProperty("herScene")] public string HerScene;
        [JsonProperty("destinations")] public List<RoadPlace> Destinations = new List<RoadPlace>();

        // The road under way; null when on none
        [JsonProperty("road")] public RoadCard Road;

        // Roubles the player carries
        [JsonProperty("money")] public long Money;

        // After a road ends: where the player is now
        [JsonProperty("arrived")] public RoadPlace Arrived;

        // What the action changed in the profile, in the game's own format ("items", "traderRelations")
        [JsonProperty("changes")] public Newtonsoft.Json.Linq.JObject Changes;

        // Energy and hydration as they now stand, and what a road takes
        [JsonProperty("energy")] public double Energy;
        [JsonProperty("energyMax")] public double EnergyMax;
        [JsonProperty("hydration")] public double Hydration;
        [JsonProperty("hydrationMax")] public double HydrationMax;
        [JsonProperty("cost")] public RoadCost Cost = new RoadCost();

        // This action changed energy and hydration (setting out, a rest): the game's bars are set to the numbers above
        [JsonProperty("health")] public bool Health;

        // With health: every body part as the server now has it (after a wound or a patch-up)
        [JsonProperty("limbs")] public List<RoadLimb> Limbs;

        [JsonProperty("notice")] public string Notice;

        // What helps on the road: the perks earned, and the ones still to earn
        [JsonProperty("perks")] public List<RoadPerk> Perks = new List<RoadPerk>();

        // Where a taxi goes from here and for how much; empty without the perk, or on a road
        [JsonProperty("taxis")] public List<RoadTaxi> Taxis = new List<RoadTaxi>();
        [JsonProperty("taxiCost")] public RoadCost TaxiCost = new RoadCost();

        // Why no taxi can be taken now; null when one can
        [JsonProperty("taxiReason")] public string TaxiReason;

        // Roubles a taxi can be paid with: at home the stash's too, away only what is carried
        [JsonProperty("taxiMoney")] public long TaxiMoney;

        // The story clock now
        [JsonProperty("clock")] public StoryClockView Clock = new StoryClockView();

        // How tired the player is, the most, and where tired and exhausted start
        [JsonProperty("fatigue")] public double Fatigue;
        [JsonProperty("fatigueMax")] public double FatigueMax = 100;
        [JsonProperty("tired")] public double Tired;
        [JsonProperty("exhausted")] public double Exhausted;

        // A road walked now: its minutes on foot, and the night gear worn
        [JsonProperty("walkMinutes")] public int WalkMinutes;
        [JsonProperty("nightGear")] public RoadNightGear NightGear;

        // Ways to sleep from here (away: a camp and the trader's bed; at a post: its bed)
        [JsonProperty("sleeps")] public List<RoadSleep> Sleeps = new List<RoadSleep>();

        // After a road, a camp or a bed: the clock when it began and now, and the minutes of it slept
        [JsonProperty("departedAt")] public long? DepartedAt;
        [JsonProperty("arrivedAt")] public long? ArrivedAt;
        [JsonProperty("slept")] public int Slept;

        // The road walked was a night road: its line
        [JsonProperty("nightLine")] public string NightLine;

        // The camp page; null at home, on a road, or with no camp rules
        [JsonProperty("camp")] public CampView Camp;
    }

    public class CampView
    {
        // Where the camp is pitched (its name), and whether the player is at it
        [JsonProperty("pitched")] public string Pitched;
        [JsonProperty("here")] public bool Here;
        [JsonProperty("canPitch")] public bool CanPitch;
        [JsonProperty("pitchReason")] public string PitchReason;
        [JsonProperty("canStrike")] public bool CanStrike;
        [JsonProperty("strikeReason")] public string StrikeReason;
        [JsonProperty("stored")] public int Stored;
        [JsonProperty("storageLine")] public string StorageLine = "";

        [JsonProperty("fire")] public CampNeed Fire = new CampNeed();
        [JsonProperty("bedding")] public CampNeed Bedding = new CampNeed();

        [JsonProperty("together")] public bool Together;
        [JsonProperty("herName")] public string HerName;
        [JsonProperty("herLine")] public string HerLine;

        [JsonProperty("shares")] public List<CampItem> Shares = new List<CampItem>();
        [JsonProperty("meals")] public List<CampItem> Meals = new List<CampItem>();
        [JsonProperty("talked")] public bool Talked;

        // What was shared with her this evening, its template, and what she said to it; null when nothing
        [JsonProperty("shared")] public string Shared;
        [JsonProperty("sharedTpl")] public string SharedTpl;
        [JsonProperty("sharedLine")] public string SharedLine;

        [JsonProperty("conditions")] public List<CampCondition> Conditions = new List<CampCondition>();
        [JsonProperty("earned")] public List<CampCondition> Earned = new List<CampCondition>();
    }

    public class CampNeed
    {
        [JsonProperty("ok")] public bool Ok;
        [JsonProperty("line")] public string Line = "";
    }

    public class CampItem
    {
        [JsonProperty("id")] public string Id = "";
        [JsonProperty("tpl")] public string Tpl = "";
        [JsonProperty("name")] public string Name = "";

        // "drink", "smoke" or "food"; "carried" or "camp"
        [JsonProperty("kind")] public string Kind = "";
        [JsonProperty("where")] public string Where = "";
    }

    public class CampCondition
    {
        [JsonProperty("id")] public string Id = "";
        [JsonProperty("name")] public string Name = "";
        [JsonProperty("blurb")] public string Blurb = "";

        // The buff set's name in the game's globals
        [JsonProperty("buff")] public string Buff = "";

        // "comfort" or "her"; the night as it stands earns it, else why not
        [JsonProperty("needs")] public string Needs = "";
        [JsonProperty("ready")] public bool Ready;
        [JsonProperty("why")] public string Why;
    }

    public class RoadTaxi
    {
        [JsonProperty("place")] public RoadPlace Place = new RoadPlace();
        [JsonProperty("price")] public int Price;

        // How many roads it saves walking
        [JsonProperty("roads")] public int Roads;
        [JsonProperty("affordable")] public bool Affordable;
    }

    public class OrderCatalogueResponse : ApiResult
    {
        // Orders can be placed now; when not, Reason says why
        [JsonProperty("open")] public bool Open;
        [JsonProperty("reason")] public string Reason;

        [JsonProperty("traders")] public List<OrderTrader> Traders = new List<OrderTrader>();

        // The trader shown and their offers
        [JsonProperty("trader")] public string Trader;
        [JsonProperty("offers")] public List<OrderOffer> Offers = new List<OrderOffer>();

        // How long an order takes (real minutes) and the markup on top (percent)
        [JsonProperty("minutes")] public int Minutes;
        [JsonProperty("markup")] public int Markup;

        // What the player has of each currency ("RUB", "USD", "EUR"), stash and all
        [JsonProperty("money")] public Dictionary<string, long> Money = new Dictionary<string, long>();

        [JsonProperty("pending")] public List<OrderPending> Pending = new List<OrderPending>();
        [JsonProperty("notice")] public string Notice;

        // What the order took out of the stash, in the game's own format ("items")
        [JsonProperty("changes")] public Newtonsoft.Json.Linq.JObject Changes;
    }

    public class OrderTrader
    {
        [JsonProperty("id")] public string Id = "";
        [JsonProperty("name")] public string Name = "";
        [JsonProperty("place")] public string Place = "";
    }

    public class OrderOffer
    {
        [JsonProperty("offer")] public string Offer = "";
        [JsonProperty("tpl")] public string Tpl = "";
        [JsonProperty("name")] public string Name = "";

        // The price of one with the markup, and its currency
        [JsonProperty("price")] public long Price;
        [JsonProperty("currency")] public string Currency = "RUB";

        // How many can be ordered now; null when there's no limit
        [JsonProperty("left")] public int? Left;

        // The handbook's top category, for the window's filters: "Weapons", "Ammo", "Medication"...
        [JsonProperty("category")] public string Category = "";
    }

    public class OrderPending
    {
        [JsonProperty("name")] public string Name = "";
        [JsonProperty("trader")] public string Trader = "";
        [JsonProperty("minutesLeft")] public int MinutesLeft;
    }

    public class RoadPerk
    {
        [JsonProperty("id")] public string Id = "";
        [JsonProperty("name")] public string Name = "";
        [JsonProperty("blurb")] public string Blurb = "";
        [JsonProperty("earned")] public bool Earned;

        // What it needs, in words: "Intelligence center level 2"
        [JsonProperty("needs")] public string Needs = "";
    }

    public class RoadCost
    {
        [JsonProperty("energy")] public double Energy;
        [JsonProperty("hydration")] public double Hydration;
    }

    public class RoadPlace
    {
        [JsonProperty("key")] public string Key = "";
        [JsonProperty("name")] public string Name = "";
        [JsonProperty("home")] public bool Home;

        // The game's location ids that are this place (every home map for "home")
        [JsonProperty("maps")] public List<string> Maps = new List<string>();

        // With scouting, what is on the road there: "quiet" or an encounter's kind ("post", "trouble", ...); null without
        [JsonProperty("scouted")] public string Scouted;

        // A destination: how long the walk takes from now (minutes), when it arrives ("00:40"), and whether it is a night road
        [JsonProperty("walkMinutes")] public int WalkMinutes;
        [JsonProperty("arrive")] public string Arrive;
        [JsonProperty("night")] public bool Night;

        // With scouting, when trouble is ahead: the long way round; null otherwise
        [JsonProperty("detour")] public RoadDetour Detour;

        // What she says about the road there, when it was she who saw the trouble on it; null otherwise
        [JsonProperty("her")] public string Her;
    }

    // The long way round scouted trouble: what is on it, how long, when it arrives, and what it costs on top
    public class RoadDetour
    {
        // Null without scouting: she saw the trouble, not what is on the long way
        [JsonProperty("scouted")] public string Scouted;
        [JsonProperty("walkMinutes")] public int WalkMinutes;
        [JsonProperty("arrive")] public string Arrive;
        [JsonProperty("night")] public bool Night;
        [JsonProperty("extraMinutes")] public int ExtraMinutes;
        [JsonProperty("fatigue")] public double Fatigue;
        [JsonProperty("energy")] public double Energy;
        [JsonProperty("hydration")] public double Hydration;

        // Why it can't be walked now (too hungry for the extra); null when it can
        [JsonProperty("reason")] public string Reason;
    }

    public class RoadPictureResponse : ApiResult
    {
        [JsonProperty("name")] public string Name = "";

        // Null when there is no such picture
        [JsonProperty("dataBase64")] public string DataBase64;
    }

    public class RoadCard
    {
        [JsonProperty("from")] public RoadPlace From = new RoadPlace();
        [JsonProperty("to")] public RoadPlace To = new RoadPlace();

        // post, btr, pmc, trouble, find, trader, local, friend, radio, taxi or quiet
        [JsonProperty("kind")] public string Kind = "";

        // The picture shipped for this card (its encounter id or its kind); null when there is none
        [JsonProperty("picture")] public string Picture;
        [JsonProperty("title")] public string Title = "";
        [JsonProperty("text")] public string Text = "";

        // What she says or does here, when she is with the player; null otherwise
        [JsonProperty("her")] public string Her;

        // What the last choice did, a line each, losses marked
        [JsonProperty("results")] public List<RoadResult> Results = new List<RoadResult>();

        // The trader the encounter is about, for the portrait; null when none
        [JsonProperty("trader")] public string Trader;

        [JsonProperty("choices")] public List<RoadChoice> Choices = new List<RoadChoice>();

        // The encounter is over: the player goes on (or back)
        [JsonProperty("over")] public bool Over;
        [JsonProperty("turnedBack")] public bool TurnedBack;

        // At a post: rest and trade
        [JsonProperty("post")] public RoadPost Post;

        // "Set out 22:10", and the night's line on a night road
        [JsonProperty("setOut")] public string SetOut;
        [JsonProperty("night")] public string Night;

        // A night in a rough camp rather than a road
        [JsonProperty("camp")] public bool Camp;
    }

    public class RoadChoice
    {
        [JsonProperty("index")] public int Index;
        [JsonProperty("text")] public string Text = "";
        [JsonProperty("pay")] public int Pay;
        [JsonProperty("affordable")] public bool Affordable = true;

        // What it asks the player to hand over ("a bandage"); null when nothing
        [JsonProperty("wants")] public string Wants;

        // A ride: where it can go
        [JsonProperty("ride")] public List<RoadPlace> Ride;
    }

    public class RoadResult
    {
        [JsonProperty("text")] public string Text = "";
        [JsonProperty("bad")] public bool Bad;
    }

    public class RoadLimb
    {
        // The game's body part name (EBodyPart): Head, Chest, Stomach, LeftArm, RightArm, LeftLeg, RightLeg
        [JsonProperty("part")] public string Part = "";
        [JsonProperty("current")] public double Current;
        [JsonProperty("max")] public double Max;
        [JsonProperty("fracture")] public bool Fracture;
    }

    public class RoadPost
    {
        [JsonProperty("trader")] public string Trader = "";
        [JsonProperty("energy")] public double Energy;
        [JsonProperty("energyMax")] public double EnergyMax;
        [JsonProperty("hydration")] public double Hydration;
        [JsonProperty("hydrationMax")] public double HydrationMax;
        [JsonProperty("restPrice")] public int RestPrice;
    }

    public class RadioCheckInResponse : ApiResult
    {
        // The player's call, then her answer (or a note that nobody answered)
        [JsonProperty("messages")] public List<ChatMessage> Messages = new List<ChatMessage>();
    }
}
