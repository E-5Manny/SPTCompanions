using System.Text.Json;
using System.Text.Json.Serialization;

namespace SPTCompanions.Server.Models;

// ---------- Rules (runs.json next to the card) ----------

/// <summary>
/// Everything that decides how a character's loot runs go: what she can be asked for, how her kit is
/// scored, the odds, what a run costs the kit, how long an injury lasts, and her lines for all of it.
/// Authored data; the code only applies it.
/// </summary>
public record RunRules
{
    [JsonPropertyName("types")] public List<RunType> Types { get; set; } = [];

    /// <summary>Where she can be sent, nearest first.</summary>
    [JsonPropertyName("places")] public List<RunPlace> Places { get; set; } = [];
    [JsonPropertyName("kit")] public KitWeights Kit { get; set; } = new();
    [JsonPropertyName("odds")] public RunOdds Odds { get; set; } = new();
    [JsonPropertyName("wear")] public RunWear Wear { get; set; } = new();

    /// <summary>Chance of losing a piece for good, by outcome, then by equipment slot or "loose" (one item out of a container).</summary>
    [JsonPropertyName("loss")] public Dictionary<string, Dictionary<string, double>> Loss { get; set; } = [];

    [JsonPropertyName("recovery")] public RunRecovery Recovery { get; set; } = new();

    /// <summary>Keys she can use: each opens something at one place and adds what is behind it to a haul.</summary>
    [JsonPropertyName("keys")] public List<RunKey> Keys { get; set; } = [];

    /// <summary>What can be behind a door, by pool id (see <see cref="RunKey.Pool"/>).</summary>
    [JsonPropertyName("keyPools")] public Dictionary<string, RunKeyPool> KeyPools { get; set; } = [];

    /// <summary>Times the danger of a run on which she has a key to use: locked rooms are where people fight.</summary>
    [JsonPropertyName("keyDanger")] public double KeyDanger { get; set; } = 1;

    [JsonPropertyName("wish")] public RunWish Wish { get; set; } = new();
    [JsonPropertyName("lines")] public RunLines Lines { get; set; } = new();

    /// <summary>What the story has given her for her runs: each perk waits for a story unlock and changes the numbers above.</summary>
    [JsonPropertyName("perks")] public List<RunPerk> Perks { get; set; } = [];

    /// <summary>
    /// What items with no handbook price of their own (the character's own, copied from a game item)
    /// count for when her kit is scored, in roubles, by template id.
    /// </summary>
    [JsonPropertyName("worth")] public Dictionary<string, double> Worth { get; set; } = [];

    /// <summary>Taking her along on a raid of the player's instead of sending her out alone. Null: she only goes alone.</summary>
    [JsonPropertyName("along")] public RunAlong? Along { get; set; }
}

/// <summary>
/// Her coming along on the player's next raid from home, in her kit, as a friendly bot. Down means hurt,
/// not dead: she pulls out, is benched as after a hurt run and may lose kit by the "hurt" loss rules.
/// </summary>
public record RunAlong
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("blurb")] public string Blurb { get; set; } = "";

    /// <summary>Her answer when asked, one picked at random.</summary>
    [JsonPropertyName("ask")] public List<string> Ask { get; set; } = [];

    /// <summary>Her line when the player asks from away (she is at the hideout).</summary>
    [JsonPropertyName("away")] public string Away { get; set; } = "";

    /// <summary>
    /// When she first comes along: after this many runs of her own, or (<see cref="OrStage"/>) from that story
    /// stage, whichever comes first. Until then she only goes out alone. 0 for either leaves it out.
    /// </summary>
    [JsonPropertyName("opensAfter")] public int OpensAfter { get; set; }
    [JsonPropertyName("orStage")] public int OrStage { get; set; }

    /// <summary>The bot difficulty she is made with ("easy", "normal", "hard", "impossible").</summary>
    [JsonPropertyName("difficulty")] public string Difficulty { get; set; } = "normal";

    /// <summary>Her health on every limb but the head, in raid (current and maximum). 0 leaves the game's own.</summary>
    [JsonPropertyName("limbHealth")] public int LimbHealth { get; set; }

    /// <summary>Her head's health in raid (current and maximum). 0 leaves the game's own (35).</summary>
    [JsonPropertyName("headHealth")] public int HeadHealth { get; set; }

    /// <summary>Came out with less than this share of her health: hurt (the injury <see cref="HurtInjury"/>), though she walked.</summary>
    [JsonPropertyName("hurtBelow")] public double HurtBelow { get; set; } = 0.4;
    [JsonPropertyName("hurtInjury")] public string HurtInjury { get; set; } = "";

    /// <summary>What she says afterwards, by outcome: "out", "hurt", "withdrew".</summary>
    [JsonPropertyName("lines")] public Dictionary<string, List<string>> Lines { get; set; } = [];

    /// <summary>
    /// With travel on, a place her own runs refuse (Woods) she also refuses with the player until this scene has
    /// been played (the squad laid to rest); then she comes. Empty: she refuses it with the player as on her runs.
    /// </summary>
    [JsonPropertyName("refusesUntil")] public string RefusesUntil { get; set; } = "";

    /// <summary>Her line when she sits out a raid on such a place while travelling with the player: she waits for them.</summary>
    [JsonPropertyName("waits")] public string Waits { get; set; } = "";

    /// <summary>The note in her chat when the player sends her home from the road.</summary>
    [JsonPropertyName("sentHome")] public string SentHome { get; set; } = "";

    /// <summary>Her answer when sent home, one picked at random.</summary>
    [JsonPropertyName("goesHome")] public List<string> GoesHome { get; set; } = [];
}

/// <summary>What a run is, besides the run types of runs.json.</summary>
public static class RunKinds
{
    /// <summary>Pending, and a report's type: she comes on the player's raid.</summary>
    public const string Along = "along";
}

/// <summary>
/// Something a quest gave her that makes every run go better from then on. It waits for a story
/// unlock (see "unlocks" in card.json), recorded by the scene of the quest that earns it. The
/// factors multiply: 0.9 is a tenth less.
/// </summary>
public record RunPerk
{
    [JsonPropertyName("unlock")] public string Unlock { get; set; } = "";

    /// <summary>For the page: a short name and one line on what it does.</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("blurb")] public string Blurb { get; set; } = "";

    /// <summary>Times the chance of coming back hurt, on every kind of run.</summary>
    [JsonPropertyName("danger")] public double Danger { get; set; } = 1;

    /// <summary>Times every chance of losing a piece of her kit for good.</summary>
    [JsonPropertyName("loss")] public double Loss { get; set; } = 1;

    /// <summary>Times how fast an injury heals.</summary>
    [JsonPropertyName("recovery")] public double Recovery { get; set; } = 1;

    /// <summary>Times the food and water a run uses.</summary>
    [JsonPropertyName("eat")] public double Eat { get; set; } = 1;
    [JsonPropertyName("drink")] public double Drink { get; set; } = 1;

    /// <summary>More things on her wish list.</summary>
    [JsonPropertyName("wish")] public int Wish { get; set; }
}

public record RunType
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";

    /// <summary>One line for the page, in the mod's voice.</summary>
    [JsonPropertyName("blurb")] public string Blurb { get; set; } = "";

    /// <summary>Chance of coming back hurt with no kit at all, before loyalty and story.</summary>
    [JsonPropertyName("danger")] public double Danger { get; set; }

    /// <summary>What a haul is worth in roubles (handbook prices) with an average kit.</summary>
    [JsonPropertyName("budget")] public double Budget { get; set; }

    /// <summary>The item categories she brings back, as the game's item parents (or their ancestors).</summary>
    [JsonPropertyName("itemTypes")] public List<string> ItemTypes { get; set; } = [];

    /// <summary>The containers she goes through for it, as the keys of a map's static loot table (toolbox, medcase...).</summary>
    [JsonPropertyName("containers")] public List<string> Containers { get; set; } = [];

    /// <summary>What she says when asked to go.</summary>
    [JsonPropertyName("ask")] public string Ask { get; set; } = "";

    /// <summary>A story unlock this kind of run waits for, the same as a place's. Until then it isn't offered.</summary>
    [JsonPropertyName("needs")] public string Needs { get; set; } = "";
}

/// <summary>
/// Somewhere she can be sent. Her range grows: a place opens once she has come home from enough
/// runs. A place with <see cref="Refuses"/> is one she will not go to at all.
/// </summary>
public record RunPlace
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("blurb")] public string Blurb { get; set; } = "";

    /// <summary>The maps whose loot tables it draws on, as the server names them ("sandbox", "bigmap").</summary>
    [JsonPropertyName("maps")] public List<string> Maps { get; set; } = [];

    /// <summary>Runs she must have come home from before she will go this far.</summary>
    [JsonPropertyName("opensAfter")] public int OpensAfter { get; set; }

    /// <summary>
    /// A story unlock (see "unlocks" in card.json) this place waits for. Until a scene grants it the
    /// place isn't offered at all, as if it didn't exist. Empty for a place the story doesn't hold back.
    /// </summary>
    [JsonPropertyName("needs")] public string Needs { get; set; } = "";

    /// <summary>Times the danger of whatever she is sent for, and times the value of what she finds.</summary>
    [JsonPropertyName("danger")] public double Danger { get; set; } = 1;
    [JsonPropertyName("value")] public double Value { get; set; } = 1;

    /// <summary>How well each kind of run pays here, by run type id, where it isn't 1 (few guns near home).</summary>
    [JsonPropertyName("focus")] public Dictionary<string, double> Focus { get; set; } = [];

    /// <summary>What she says when asked to go there. Empty: the run type's own line.</summary>
    [JsonPropertyName("go")] public string Go { get; set; } = "";

    /// <summary>Her answer when she will never go there. Empty for anywhere she does go.</summary>
    [JsonPropertyName("refuses")] public string Refuses { get; set; } = "";
}

/// <summary>
/// Points each part of the kit is worth. They add up to 100 for a full kit. A "Full" value is the
/// amount at which that part gives all its points.
/// </summary>
public record KitWeights
{
    /// <summary>The long gun, by what the whole build is worth in roubles and the state it is in.</summary>
    [JsonPropertyName("gunValue")] public double GunValue { get; set; }
    [JsonPropertyName("gunValueFull")] public double GunValueFull { get; set; } = 1;

    /// <summary>Rounds that fit her guns: how many, and how well they go through armour on average.</summary>
    [JsonPropertyName("rounds")] public double Rounds { get; set; }
    [JsonPropertyName("roundsFull")] public double RoundsFull { get; set; } = 1;
    [JsonPropertyName("penetration")] public double Penetration { get; set; }
    [JsonPropertyName("penetrationFull")] public double PenetrationFull { get; set; } = 1;

    [JsonPropertyName("sidearm")] public double Sidearm { get; set; }
    [JsonPropertyName("sidearmValueFull")] public double SidearmValueFull { get; set; } = 1;

    /// <summary>Armour by its class (6 is full) and the state it is in.</summary>
    [JsonPropertyName("bodyArmor")] public double BodyArmor { get; set; }
    [JsonPropertyName("helmet")] public double Helmet { get; set; }
    [JsonPropertyName("headset")] public double Headset { get; set; }

    [JsonPropertyName("healing")] public double Healing { get; set; }
    [JsonPropertyName("healingHp")] public double HealingHp { get; set; } = 1;
    [JsonPropertyName("treatment")] public double Treatment { get; set; }
    [JsonPropertyName("treatmentMax")] public int TreatmentMax { get; set; }
    [JsonPropertyName("painkiller")] public double Painkiller { get; set; }
    [JsonPropertyName("stim")] public double Stim { get; set; }
    [JsonPropertyName("stimMax")] public int StimMax { get; set; }
    [JsonPropertyName("food")] public double Food { get; set; }
    [JsonPropertyName("drink")] public double Drink { get; set; }
    [JsonPropertyName("grenade")] public double Grenade { get; set; }
    [JsonPropertyName("grenadeMax")] public int GrenadeMax { get; set; }

    /// <summary>Room for loot: free cells in her backpack and pockets.</summary>
    [JsonPropertyName("carry")] public double Carry { get; set; }
    [JsonPropertyName("carryFull")] public double CarryFull { get; set; } = 1;
}

public record RunOdds
{
    /// <summary>How much of a run's danger a full kit takes away (0.8 leaves a fifth).</summary>
    [JsonPropertyName("kitShare")] public double KitShare { get; set; }

    /// <summary>Danger taken off per loyalty level above 1, and per story stage after the unlock.</summary>
    [JsonPropertyName("perLoyalty")] public double PerLoyalty { get; set; }
    [JsonPropertyName("perStage")] public double PerStage { get; set; }

    /// <summary>Chance of finding nothing with a full kit, and with none.</summary>
    [JsonPropertyName("emptyBase")] public double EmptyBase { get; set; }
    [JsonPropertyName("emptyBare")] public double EmptyBare { get; set; }

    /// <summary>What the kit does to the size of a haul: times the budget with no kit, and with a full one.</summary>
    [JsonPropertyName("haulBare")] public double HaulBare { get; set; } = 1;
    [JsonPropertyName("haulFull")] public double HaulFull { get; set; } = 1;
    [JsonPropertyName("haulPerLoyalty")] public double HaulPerLoyalty { get; set; }

    /// <summary>Luck: a haul is this much bigger or smaller either way.</summary>
    [JsonPropertyName("haulSpread")] public double HaulSpread { get; set; }

    /// <summary>
    /// The dearest single item she brings back, by her loyalty level, times what her kit allows:
    /// from priceBare with no kit to priceFull with a full one.
    /// </summary>
    [JsonPropertyName("maxItemPrice")] public List<double> MaxItemPrice { get; set; } = [];
    [JsonPropertyName("priceBare")] public double PriceBare { get; set; } = 1;
    [JsonPropertyName("priceFull")] public double PriceFull { get; set; } = 1;
}

/// <summary>What a run costs the kit. Ranges are [least, most] and are multiplied by the outcome's intensity.</summary>
public record RunWear
{
    [JsonPropertyName("intensity")] public Dictionary<string, double> Intensity { get; set; } = [];

    /// <summary>Share of each armour piece's full durability lost on a run, and extra when she is hurt.</summary>
    [JsonPropertyName("armor")] public double[] Armor { get; set; } = [0, 0];
    [JsonPropertyName("armorHurt")] public double[] ArmorHurt { get; set; } = [0, 0];

    /// <summary>Durability points off each gun.</summary>
    [JsonPropertyName("weapon")] public double[] Weapon { get; set; } = [0, 0];
    [JsonPropertyName("rounds")] public double[] Rounds { get; set; } = [0, 0];

    /// <summary>Hit points used out of her med kits, and when she is hurt.</summary>
    [JsonPropertyName("healing")] public double[] Healing { get; set; } = [0, 0];
    [JsonPropertyName("healingHurt")] public double[] HealingHurt { get; set; } = [0, 0];

    /// <summary>Uses of dressings, splints and surgery kits when she is hurt.</summary>
    [JsonPropertyName("treatmentHurt")] public double[] TreatmentHurt { get; set; } = [0, 0];
    [JsonPropertyName("eat")] public double Eat { get; set; }
    [JsonPropertyName("drink")] public double Drink { get; set; }

    /// <summary>Chance each grenade is thrown, by outcome.</summary>
    [JsonPropertyName("grenade")] public Dictionary<string, double> Grenade { get; set; } = [];
}

/// <summary>
/// A key she can use. Carried in her kit and sent to its place, it adds a roll from its pool to a
/// haul and loses one use; with no uses left it is gone.
/// </summary>
public record RunKey
{
    [JsonPropertyName("tpl")] public string Tpl { get; set; } = "";

    /// <summary>For whoever edits the file; the page shows the game's own name.</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("place")] public string Place { get; set; } = "";
    [JsonPropertyName("pool")] public string Pool { get; set; } = "";

    /// <summary>What is behind the door is worth about this much, in roubles.</summary>
    [JsonPropertyName("budget")] public double Budget { get; set; }

    /// <summary>Another key she must carry for this one to be any use (an inner door behind an outer one).</summary>
    [JsonPropertyName("needs")] public string? Needs { get; set; }
}

/// <summary>
/// What can be behind a door: any item of these categories within the price range. Dearer things
/// are rarer: an item's weight is its price to the power of minus <see cref="Rarity"/>.
/// </summary>
public record RunKeyPool
{
    [JsonPropertyName("itemTypes")] public List<string> ItemTypes { get; set; } = [];
    [JsonPropertyName("minPrice")] public double MinPrice { get; set; }
    [JsonPropertyName("maxPrice")] public double MaxPrice { get; set; }
    [JsonPropertyName("rarity")] public double Rarity { get; set; } = 0.6;
}

/// <summary>
/// The wish list: named items she keeps an eye out for. On a haul each has a chance, which is
/// <see cref="Chance"/> while the item costs no more than a haul is worth there and falls off fast
/// above that, so a rare thing stays rare however often it is asked for.
/// </summary>
public record RunWish
{
    [JsonPropertyName("max")] public int Max { get; set; } = 3;

    /// <summary>What a haul is taken to be worth for this, before the place, her kit and her loyalty.</summary>
    [JsonPropertyName("budget")] public double Budget { get; set; } = 60000;
    [JsonPropertyName("chance")] public double Chance { get; set; } = 0.5;

    /// <summary>How fast the chance falls for dearer things: (worth / price) to this power.</summary>
    [JsonPropertyName("power")] public double Power { get; set; } = 2;
    [JsonPropertyName("least")] public double Least { get; set; } = 0.01;

    /// <summary>Times the chance for a thing that isn't found at that place at all.</summary>
    [JsonPropertyName("elsewhere")] public double Elsewhere { get; set; } = 0.25;
}

public record RunRecovery
{
    [JsonPropertyName("injuries")] public List<RunInjuryKind> Injuries { get; set; } = [];

    /// <summary>Healing per raid of the player's, before the hideout's bonus.</summary>
    [JsonPropertyName("perRaid")] public double PerRaid { get; set; } = 50;
    [JsonPropertyName("perMedstationLevel")] public double PerMedstationLevel { get; set; }
    [JsonPropertyName("perRestSpaceLevel")] public double PerRestSpaceLevel { get; set; }

    /// <summary>What the player can hand her for an injury, and the share of an injury meds can cover at most.</summary>
    [JsonPropertyName("treat")] public List<RunTreatRate> Treat { get; set; } = [];
    [JsonPropertyName("treatShare")] public double TreatShare { get; set; }
}

/// <summary>
/// What one kind of med does for an injury: healing per unit of what is left in it (hit points in a
/// med kit, uses in a surgical kit). An item is matched by its own template first, then by a parent.
/// </summary>
public record RunTreatRate
{
    [JsonPropertyName("item")] public string Item { get; set; } = "";
    [JsonPropertyName("per")] public double Per { get; set; }
}

public record RunInjuryKind
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("weight")] public double Weight { get; set; } = 1;
    [JsonPropertyName("points")] public double Points { get; set; } = 100;
}

/// <summary>Her words. Plain speech, as in quest text: they are shown on the page and sent to the messenger.</summary>
public record RunLines
{
    [JsonPropertyName("haul")] public List<string> Haul { get; set; } = [];
    [JsonPropertyName("empty")] public List<string> Empty { get; set; } = [];

    /// <summary>Keyed by injury id.</summary>
    [JsonPropertyName("hurt")] public Dictionary<string, List<string>> Hurt { get; set; } = [];
    [JsonPropertyName("noWeapon")] public string NoWeapon { get; set; } = "";
    [JsonPropertyName("noMedical")] public string NoMedical { get; set; } = "";
    [JsonPropertyName("benched")] public string Benched { get; set; } = "";

    /// <summary>Asked to go somewhere she isn't ready for yet.</summary>
    [JsonPropertyName("notYet")] public string NotYet { get; set; } = "";
    [JsonPropertyName("treated")] public string Treated { get; set; } = "";
    [JsonPropertyName("nothingToTreat")] public string NothingToTreat { get; set; } = "";
    [JsonPropertyName("treatedEnough")] public string TreatedEnough { get; set; } = "";
    [JsonPropertyName("healed")] public string Healed { get; set; } = "";
}

public static class RunOutcomes
{
    public const string Haul = "haul";
    public const string Empty = "empty";
    public const string Hurt = "hurt";

    /// <summary>Along: she came out of the raid on her feet and fit.</summary>
    public const string Out = "out";

    /// <summary>Along: she went down and pulled out, hurt.</summary>
    public const string Withdrew = "withdrew";
}

// ---------- Per save ----------

/// <summary>Where one profile stands with one character's runs. Stored with the companion data.</summary>
public record RunProgress
{
    /// <summary>The run she has been asked for (a run type id). She leaves with the player's next raid.</summary>
    [JsonPropertyName("pending")] public string? Pending { get; set; }

    /// <summary>Where she has been asked to go (a place id). Null means the nearest place.</summary>
    [JsonPropertyName("pendingPlace")] public string? PendingPlace { get; set; }

    /// <summary>The wish list: item templates she keeps an eye out for, until the player changes it.</summary>
    [JsonPropertyName("wanted")] public List<string> Wanted { get; set; } = [];

    [JsonPropertyName("injury")] public RunInjury? Injury { get; set; }
    [JsonPropertyName("last")] public RunReport? Last { get; set; }

    /// <summary>The last report has come in and the player hasn't opened her page since: what the chat bubble announces.</summary>
    [JsonPropertyName("unseen")] public bool Unseen { get; set; }
    [JsonPropertyName("count")] public int Count { get; set; }

    /// <summary>She is in the player's raid right now: set when the game asks for her bot profile, cleared at raid end.</summary>
    [JsonPropertyName("along")] public AlongRaid? Along { get; set; }

    /// <summary>
    /// She is out with the player on this trip, away from home: set when she sets out on a road with them
    /// or comes out of a raid with them that ended away. She comes on every PMC raid of the trip, and the
    /// chat is in person. Cleared when the player is home (a raid or a road), when she is sent home, when
    /// she goes down, and when the asking ends.
    /// </summary>
    [JsonPropertyName("alongOut")] public bool AlongOut { get; set; }

    /// <summary>What the player has her wear on raids: suites of the game. Null: the last top her story gave her, her own trousers.</summary>
    [JsonPropertyName("top")] public string? Top { get; set; }
    [JsonPropertyName("bottom")] public string? Bottom { get; set; }

    /// <summary>The portrait the player picked for her, by its id on the card. Null: it goes with her clothes.</summary>
    [JsonPropertyName("portrait")] public string? Portrait { get; set; }

    /// <summary>Her clothes as saves had them before there were suites to pick: an outfit's id. Read when there is no Top, and never set any more.</summary>
    [JsonPropertyName("outfit")] public string? Outfit { get; set; }
}

/// <summary>Her copy in a raid: which bot she is, and which item in it is which item of her kit.</summary>
public record AlongRaid
{
    [JsonPropertyName("botId")] public string BotId { get; set; } = "";

    /// <summary>The bot's equipment item: her kit's things hang under it in the raid.</summary>
    [JsonPropertyName("equipment")] public string Equipment { get; set; } = "";

    /// <summary>The raid copy's item ids, each to the kit item it was made from.</summary>
    [JsonPropertyName("ids")] public Dictionary<string, string> Ids { get; set; } = [];

    /// <summary>What covers her stand-in head in the raid (item ids): for her looks only, never part of her kit.</summary>
    [JsonPropertyName("mask"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? Mask { get; set; }

    /// <summary>The location id of the raid.</summary>
    [JsonPropertyName("map")] public string Map { get; set; } = "";
    [JsonPropertyName("at")] public long At { get; set; }
}

public record RunInjury
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";

    /// <summary>Healing needed in all, healed so far, and how much of that came from meds.</summary>
    [JsonPropertyName("points")] public double Points { get; set; }
    [JsonPropertyName("healed")] public double Healed { get; set; }
    [JsonPropertyName("treated")] public double Treated { get; set; }
}

/// <summary>
/// One line of a run report: an item, how many, and a word on what happened to it ("23 HP",
/// "202 to 191.5"). Reports saved before items carried their template were plain names; those
/// still load.
/// </summary>
[JsonConverter(typeof(RunItemConverter))]
public record RunItem
{
    public string Tpl { get; set; } = "";
    public string Name { get; set; } = "";
    public int Count { get; set; } = 1;
    public string Note { get; set; } = "";

    /// <summary>"Salewa first aid kit x2 (23 HP)".</summary>
    public override string ToString() => Name + (Count > 1 ? $" x{Count}" : "") + (Note.Length > 0 ? $" ({Note})" : "");

    public static string Join(IEnumerable<RunItem> items) => string.Join(", ", items.Select(i => i.ToString()));
}

public class RunItemConverter : JsonConverter<RunItem>
{
    public override RunItem Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new RunItem { Name = reader.GetString() ?? "" };
        }

        using var document = JsonDocument.ParseValue(ref reader);
        var json = document.RootElement;
        string Text(string key) => json.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
        return new RunItem
        {
            Tpl = Text("tpl"),
            Name = Text("name"),
            Count = json.TryGetProperty("count", out var count) && count.TryGetInt32(out var n) ? n : 1,
            Note = Text("note"),
        };
    }

    public override void Write(Utf8JsonWriter writer, RunItem value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("tpl", value.Tpl);
        writer.WriteString("name", value.Name);
        writer.WriteNumber("count", value.Count);
        writer.WriteString("note", value.Note);
        writer.WriteEndObject();
    }
}

/// <summary>How one run went.</summary>
public record RunReport
{
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("place")] public string Place { get; set; } = "";
    [JsonPropertyName("outcome")] public string Outcome { get; set; } = "";
    [JsonPropertyName("injury")] public string? Injury { get; set; }
    [JsonPropertyName("at")] public long At { get; set; }

    /// <summary>What she said about it.</summary>
    [JsonPropertyName("line")] public string Line { get; set; } = "";
    [JsonPropertyName("found")] public List<RunItem> Found { get; set; } = [];
    [JsonPropertyName("value")] public long Value { get; set; }
    [JsonPropertyName("used")] public List<RunItem> Used { get; set; } = [];
    [JsonPropertyName("worn")] public List<RunItem> Worn { get; set; } = [];
    [JsonPropertyName("lost")] public List<RunItem> Lost { get; set; } = [];
}
