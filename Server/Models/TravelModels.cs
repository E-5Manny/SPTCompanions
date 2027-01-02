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

    /// <summary>The road between places and what can happen on it, from road.json next to travel.json. Null: no road.</summary>
    [JsonIgnore] public RoadRules? Road { get; set; }
}

// ---------- The road (road.json) ----------

/// <summary>
/// The road: after each raid the player may set out once for a neighbouring place (or home) and arrive
/// there without raiding it. On the way something may happen, rolled by the server from this list.
/// Authored data; nothing a model says decides any of it.
/// </summary>
public record RoadRules
{
    /// <summary>The roadside post's trader: open only while the player is at a post.</summary>
    [JsonPropertyName("postTrader")] public string PostTrader { get; set; } = "";

    /// <summary>How long a road takes on her clock, in minutes, unless <see cref="RoadMinutes"/> says otherwise.</summary>
    [JsonPropertyName("walkMinutes")] public int WalkMinutes { get; set; } = 60;

    /// <summary>Roads of their own length (places next to each other), either way.</summary>
    [JsonPropertyName("roadMinutes")] public List<RoadLength> RoadMinutes { get; set; } = [];

    /// <summary>
    /// Roads that aren't a transit in the game: walked like any other, never a raid neighbour. Their
    /// minutes, when given, are the road's length (else <see cref="WalkMinutes"/>).
    /// </summary>
    [JsonPropertyName("roads")] public List<RoadLength> Roads { get; set; } = [];

    /// <summary>With scouting, the ways round trouble seen ahead: the long way, or slipping round it. Null: neither.</summary>
    [JsonPropertyName("detour")] public RoadDetour? Detour { get; set; }

    /// <summary>The chance that nothing happens on a road (0 to 1).</summary>
    [JsonPropertyName("quietChance")] public double QuietChance { get; set; } = 0.25;

    /// <summary>What walking a road takes out of the player: energy and hydration, paid as they set out.</summary>
    [JsonPropertyName("cost")] public RoadCost Cost { get; set; } = new();

    /// <summary>Roubles per point of energy and of hydration at a post.</summary>
    [JsonPropertyName("restPrice")] public RoadRestPrice RestPrice { get; set; } = new();

    /// <summary>What a quiet road reads like; one is picked.</summary>
    [JsonPropertyName("quiet")] public List<RoadQuiet> Quiet { get; set; } = [];

    [JsonPropertyName("encounters")] public List<RoadEncounter> Encounters { get; set; } = [];

    /// <summary>The least a road can cost in energy and in hydration, whatever the perks take off.</summary>
    [JsonPropertyName("minCost")] public double MinCost { get; set; } = 10;

    /// <summary>What makes the road easier as the player builds up the hideout, Fence's trust and her story.</summary>
    [JsonPropertyName("perks")] public List<RoadPerk> Perks { get; set; } = [];

    /// <summary>What her being on the road with the player does to it. Null: nothing.</summary>
    [JsonPropertyName("together")] public RoadTogether? Together { get; set; }

    /// <summary>The taxi a perk opens: a paid ride in one go, past every road between. Null: no taxi.</summary>
    [JsonPropertyName("taxi")] public RoadTaxi? Taxi { get; set; }

    /// <summary>How tired roads and raids make the player, and what being tired does.</summary>
    [JsonPropertyName("fatigue")] public RoadFatigue Fatigue { get; set; } = new();

    /// <summary>What a road walked at night is like, by the gear the player wears. Null: night is like day.</summary>
    [JsonPropertyName("night")] public RoadNight? Night { get; set; }

    /// <summary>Sleeping away from home: a camp, a bed at a post, a bed at the trader's. Null: no sleeping away.</summary>
    [JsonPropertyName("sleep")] public RoadSleepRules? Sleep { get; set; }

    /// <summary>A camp of the player's own: its storage, what makes a night comfortable, and the raid-long conditions a good night gives. Null: none.</summary>
    [JsonPropertyName("camp")] public CampRules? Camp { get; set; }
}

/// <summary>
/// Tiredness: filled by what the player does (roads, raids), emptied by sleep, never by the hour. Past
/// <see cref="Tired"/> roads are slower and rougher; past <see cref="Exhausted"/> the player can't walk on.
/// </summary>
/// <summary>
/// Trouble scouted ahead (scouting perk): the long way round, which costs time, tiredness, food and water
/// and has no trouble on it; or walking in and slipping round it, a gamble the player knew to take.
/// </summary>
public record RoadDetour
{
    /// <summary>What the long way adds to the road: minutes on her clock, tiredness, energy and hydration.</summary>
    [JsonPropertyName("minutes")] public int Minutes { get; set; } = 30;
    [JsonPropertyName("fatigue")] public double Fatigue { get; set; } = 10;
    [JsonPropertyName("cost")] public RoadCost Cost { get; set; } = new() { Energy = 10, Hydration = 10 };

    /// <summary>What a quiet long way reads like (one is picked), the debrief's word for it, and what she is told.</summary>
    [JsonPropertyName("texts")] public List<RoadQuiet> Texts { get; set; } = [];
    [JsonPropertyName("line")] public string Line { get; set; } = "";
    [JsonPropertyName("told")] public string Told { get; set; } = "";

    /// <summary>Slipping round it: the chance, the choice, what it reads like when it comes off and when it doesn't.</summary>
    [JsonPropertyName("slipChance")] public double SlipChance { get; set; } = 0.7;
    [JsonPropertyName("slipText")] public string SlipText { get; set; } = "";
    [JsonPropertyName("slipResult")] public string SlipResult { get; set; } = "";
    [JsonPropertyName("spottedResult")] public string SpottedResult { get; set; } = "";

    /// <summary>When it came off: the debrief's word for it and what she is told, in place of the encounter's.</summary>
    [JsonPropertyName("slipLine")] public string SlipLine { get; set; } = "";
    [JsonPropertyName("slipTold")] public string SlipTold { get; set; } = "";
}

/// <summary>A road between two places (place keys, "home" for the home places) and how long it takes.</summary>
public record RoadLength
{
    [JsonPropertyName("between")] public List<string> Between { get; set; } = [];
    [JsonPropertyName("minutes")] public int Minutes { get; set; }
}

public record RoadFatigue
{
    [JsonPropertyName("max")] public double Max { get; set; } = 100;

    /// <summary>What a road on foot adds, a taxi ride, and a PMC raid's end.</summary>
    [JsonPropertyName("road")] public double Road { get; set; } = 10;
    [JsonPropertyName("taxi")] public double Taxi { get; set; } = 5;
    [JsonPropertyName("raid")] public double Raid { get; set; } = 20;

    [JsonPropertyName("tired")] public double Tired { get; set; } = 60;
    [JsonPropertyName("exhausted")] public double Exhausted { get; set; } = 85;

    /// <summary>While tired: a road's minutes multiplied, and encounter weights by kind.</summary>
    [JsonPropertyName("tiredMinutes")] public double TiredMinutes { get; set; } = 1.25;
    [JsonPropertyName("tiredKindWeight")] public Dictionary<string, double> TiredKindWeight { get; set; } = [];
}

/// <summary>The night on the road: when it is, and what each kind of gear makes of it.</summary>
public record RoadNight
{
    /// <summary>The night's hours on her clock, "21:00" to "05:00".</summary>
    [JsonPropertyName("from")] public string From { get; set; } = "21:00";
    [JsonPropertyName("until")] public string Until { get; set; } = "05:00";

    /// <summary>Weakest first: the first, with nothing to match, is walking in the dark; the best one worn counts.</summary>
    [JsonPropertyName("tiers")] public List<RoadNightTier> Tiers { get; set; } = [];

    /// <summary>Items by template id that count as a tier whatever they are ("none" to never count).</summary>
    [JsonPropertyName("extra")] public Dictionary<string, string> Extra { get; set; } = [];

    /// <summary>Words in an item's name that keep it from counting as a light (a laser on its own lights nothing).</summary>
    [JsonPropertyName("notLight")] public List<string> NotLight { get; set; } = [];

    /// <summary>Base classes that never count by the slot they sit in: an empty goggles mount is in the goggles' slot.</summary>
    [JsonPropertyName("mounts")] public List<string> Mounts { get; set; } = [];
}

/// <summary>One kind of night walking: in the dark, with a light, with night vision.</summary>
public record RoadNightTier
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";

    /// <summary>"a light", for the lines on screen.</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = "";

    /// <summary>Base classes from the game's items that are this tier (mods' items descend from them too).</summary>
    [JsonPropertyName("parents")] public List<string> Parents { get; set; } = [];

    /// <summary>An item with the game's night vision settings (intensity and a mask) is this tier, whatever its class.</summary>
    [JsonPropertyName("nightVisionProps")] public bool NightVisionProps { get; set; }

    /// <summary>Slots where a mounted item with nothing mounted on it counts as this tier ("mod_nvg", "mod_flashlight").</summary>
    [JsonPropertyName("slots")] public List<string> Slots { get; set; } = [];

    /// <summary>What it does to a night road: its minutes, encounter weights by kind, the chance of a quiet road (added), tiredness (added).</summary>
    [JsonPropertyName("minutes")] public double Minutes { get; set; } = 1;
    [JsonPropertyName("kindWeight")] public Dictionary<string, double> KindWeight { get; set; } = [];
    [JsonPropertyName("quiet")] public double Quiet { get; set; }
    [JsonPropertyName("fatigue")] public double Fatigue { get; set; }

    /// <summary>The card's line, what the pages say it does, and what she is told, with {{user}}.</summary>
    [JsonPropertyName("line")] public string Line { get; set; } = "";
    [JsonPropertyName("effect")] public string Effect { get; set; } = "";
    [JsonPropertyName("told")] public string Told { get; set; } = "";
}

/// <summary>The three ways to sleep away from home.</summary>
public record RoadSleepRules
{
    [JsonPropertyName("camp")] public RoadSleep? Camp { get; set; }
    [JsonPropertyName("post")] public RoadSleep? Post { get; set; }
    [JsonPropertyName("trader")] public RoadSleep? Trader { get; set; }
}

/// <summary>A night's sleep: how long, how rested, what it costs, and how it reads.</summary>
public record RoadSleep
{
    [JsonPropertyName("minutes")] public int Minutes { get; set; } = 480;

    /// <summary>Tiredness after it.</summary>
    [JsonPropertyName("fatigue")] public double Fatigue { get; set; }

    /// <summary>Energy and hydration given or taken by the night (a cold camp takes some).</summary>
    [JsonPropertyName("bars")] public RoadBars? Bars { get; set; }

    /// <summary>Roubles; at a post the rest's price comes on top (the bars are filled too).</summary>
    [JsonPropertyName("price")] public int Price { get; set; }

    /// <summary>At a trader's: the price by loyalty level, 1 first (the last applies above it).</summary>
    [JsonPropertyName("priceByLoyalty")] public List<int> PriceByLoyalty { get; set; } = [];

    /// <summary>A camp: the chance of a quiet night (0 to 1); otherwise a camp encounter.</summary>
    [JsonPropertyName("quietChance")] public double QuietChance { get; set; } = 1;

    /// <summary>The card's heading, a quiet night's texts (one is picked), the debrief line and what she is told, with {{user}} and {{to}}.</summary>
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("texts")] public List<RoadQuiet> Texts { get; set; } = [];
    [JsonPropertyName("line")] public string Line { get; set; } = "";
    [JsonPropertyName("told")] public string Told { get; set; } = "";
}

/// <summary>The taxi: what it costs and how long it takes, by the roads it saves walking.</summary>
public record RoadTaxi
{
    /// <summary>Roubles: <see cref="Price"/> plus <see cref="PricePerRoad"/> for each road.</summary>
    [JsonPropertyName("price")] public int Price { get; set; } = 8000;
    [JsonPropertyName("pricePerRoad")] public int PricePerRoad { get; set; } = 4000;

    /// <summary>Energy and hydration a ride takes, however far.</summary>
    [JsonPropertyName("cost")] public RoadCost Cost { get; set; } = new() { Energy = 8, Hydration = 8 };

    /// <summary>Minutes on her clock: <see cref="Minutes"/> plus <see cref="MinutesPerRoad"/> for each road.</summary>
    [JsonPropertyName("minutes")] public int Minutes { get; set; } = 15;
    [JsonPropertyName("minutesPerRoad")] public int MinutesPerRoad { get; set; } = 15;

    /// <summary>The card's heading and texts (one is picked).</summary>
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("texts")] public List<RoadQuiet> Texts { get; set; } = [];

    /// <summary>The debrief line, and what she is told, with {{user}}, {{from}} and {{to}}.</summary>
    [JsonPropertyName("line")] public string Line { get; set; } = "";
    [JsonPropertyName("told")] public string Told { get; set; } = "";
}

/// <summary>
/// Something that helps on the road once the save has earned it: a hideout area built, Fence's
/// standing, a story unlock. Perks of one <see cref="Group"/> are levels of the same thing: only the
/// last one earned (in list order) counts.
/// </summary>
public record RoadPerk
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("blurb")] public string Blurb { get; set; } = "";

    /// <summary>Levels of one thing share a group; empty: a perk of its own.</summary>
    [JsonPropertyName("group")] public string Group { get; set; } = "";

    [JsonPropertyName("needs")] public RoadNeeds Needs { get; set; } = new();

    /// <summary>What the player is told it needs, in place of the words made from <see cref="Needs"/>.</summary>
    [JsonPropertyName("needsText")] public string NeedsText { get; set; } = "";

    /// <summary>Points off a road's energy and hydration cost.</summary>
    [JsonPropertyName("energy")] public double Energy { get; set; }
    [JsonPropertyName("hydration")] public double Hydration { get; set; }

    /// <summary>Encounter weights multiplied by kind: {"post": 1.5, "trouble": 0.6}.</summary>
    [JsonPropertyName("kindWeight")] public Dictionary<string, double> KindWeight { get; set; } = [];

    /// <summary>The post's rest price multiplied by this.</summary>
    [JsonPropertyName("restPrice")] public double RestPrice { get; set; } = 1;

    /// <summary>The player sees what is on each road before setting out.</summary>
    [JsonPropertyName("scout")] public bool Scout { get; set; }

    /// <summary>A taxi: "out" from home to any place, "home" from any place back home.</summary>
    [JsonPropertyName("taxi")] public string? Taxi { get; set; }

    /// <summary>Orders from traders away, placed from home: how long they take and what they cost on top.</summary>
    [JsonPropertyName("orders")] public RoadOrderPerk? Orders { get; set; }

    /// <summary>At home, the traders away open for their tasks only: read, accept, turn in; no trading, services or hand-ins.</summary>
    [JsonPropertyName("tasks")] public bool Tasks { get; set; }
}

public record RoadOrderPerk
{
    /// <summary>Real minutes from the order to the trader's message.</summary>
    [JsonPropertyName("minutes")] public int Minutes { get; set; } = 60;

    /// <summary>On top of the trader's price: 0.2 is a fifth more.</summary>
    [JsonPropertyName("markup")] public double Markup { get; set; }
}

/// <summary>What a perk waits for. Everything given must hold, or any one of <see cref="AnyOf"/>.</summary>
public record RoadNeeds
{
    /// <summary>A hideout area by the server's HideoutAreas name ("Gym", "IntelligenceCenter"), built to <see cref="Level"/>.</summary>
    [JsonPropertyName("area")] public string? Area { get; set; }
    [JsonPropertyName("level")] public int Level { get; set; } = 1;

    /// <summary>Fence's standing with the player, at least this.</summary>
    [JsonPropertyName("fence")] public double? Fence { get; set; }

    /// <summary>A story unlock ("perk-comms").</summary>
    [JsonPropertyName("unlock")] public string? Unlock { get; set; }

    /// <summary>The story at least at this relationship stage.</summary>
    [JsonPropertyName("stage")] public int? Stage { get; set; }

    /// <summary>A quest (by id) handed in.</summary>
    [JsonPropertyName("quest")] public string? Quest { get; set; }

    /// <summary>She is awake (not resting or asleep at the hideout).</summary>
    [JsonPropertyName("awake")] public bool Awake { get; set; }

    /// <summary>She is out with the player (true), or isn't (false: at the hideout). Null: either.</summary>
    [JsonPropertyName("together")] public bool? Together { get; set; }

    /// <summary>Any one of these will do (in place of the keys above).</summary>
    [JsonPropertyName("anyOf")] public List<RoadNeeds>? AnyOf { get; set; }
}

public record RoadCost
{
    [JsonPropertyName("energy")] public double Energy { get; set; } = 25;
    [JsonPropertyName("hydration")] public double Hydration { get; set; } = 25;
}

public record RoadRestPrice
{
    [JsonPropertyName("energy")] public double Energy { get; set; } = 40;
    [JsonPropertyName("hydration")] public double Hydration { get; set; } = 40;
}

/// <summary>
/// The road with her on it: she eats and drinks too, sometimes sees trouble before the player sets out
/// (without scouting; the ways round it open then), and makes trouble easier to come through.
/// </summary>
public record RoadTogether
{
    /// <summary>Energy and hydration on top of a road's own (not a taxi's): the food is shared.</summary>
    [JsonPropertyName("cost")] public RoadCost Cost { get; set; } = new() { Energy = 0, Hydration = 0 };

    /// <summary>The chance she sees trouble on a road that has it, when the player has no scouting.</summary>
    [JsonPropertyName("spotChance")] public double SpotChance { get; set; }

    /// <summary>What she says about such a road, under its name; one is picked.</summary>
    [JsonPropertyName("spotLines")] public List<RoadHerLine> SpotLines { get; set; } = [];

    /// <summary>Added to the chance of slipping round trouble, and to every gamble in a trouble encounter.</summary>
    [JsonPropertyName("slipBonus")] public double SlipBonus { get; set; }
    [JsonPropertyName("gambleBonus")] public double GambleBonus { get; set; }

    /// <summary>What the road's wounds are multiplied by, and the chance of a break with them.</summary>
    [JsonPropertyName("hurt")] public double Hurt { get; set; } = 1;

    /// <summary>The way round when it was she who saw the trouble (in place of the detour's own texts); empty: those.</summary>
    [JsonPropertyName("slipText")] public string SlipText { get; set; } = "";
    [JsonPropertyName("slipResult")] public string SlipResult { get; set; } = "";
    [JsonPropertyName("slipTold")] public string SlipTold { get; set; } = "";

    /// <summary>What she is told of the long way round when it was she who saw the trouble; empty: the detour's own.</summary>
    [JsonPropertyName("detourTold")] public string DetourTold { get; set; } = "";

    /// <summary>Her lines for a quiet road.</summary>
    [JsonPropertyName("quiet")] public List<RoadHerLine> Quiet { get; set; } = [];
}

/// <summary>A line of hers on a card, from a relationship stage up. The highest stage at or below hers applies; of several there, one is picked.</summary>
public record RoadHerLine
{
    [JsonPropertyName("stage")] public int Stage { get; set; }
    [JsonPropertyName("text")] public string Text { get; set; } = "";
}

public record RoadQuiet
{
    [JsonPropertyName("text")] public string Text { get; set; } = "";
}

/// <summary>Something that can happen on a road: a short card of nodes with choices, like a scene.</summary>
public record RoadEncounter
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";

    /// <summary>post, btr, pmc or trouble: how the card looks.</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";

    /// <summary>The card's heading: "A Fence post".</summary>
    [JsonPropertyName("title")] public string Title { get; set; } = "";

    /// <summary>The debrief line after "On the road to Interchange: ": "a Fence post".</summary>
    [JsonPropertyName("line")] public string Line { get; set; } = "";

    /// <summary>What she is told when the player tells her about it, with {{user}}.</summary>
    [JsonPropertyName("told")] public string Told { get; set; } = "";

    [JsonPropertyName("weight")] public double Weight { get; set; } = 1;

    /// <summary>Only on roads from or to these places (empty: any).</summary>
    [JsonPropertyName("from")] public List<string> From { get; set; } = [];
    [JsonPropertyName("to")] public List<string> To { get; set; } = [];

    /// <summary>Only from this player level up.</summary>
    [JsonPropertyName("minLevel")] public int MinLevel { get; set; }

    /// <summary>
    /// The trader the encounter is about: "to" (the one who lives where the road goes), "from", or a trader
    /// id. Names {{trader}} in the texts, takes <see cref="RoadOutcome.Standing"/>, and shows on the card.
    /// With "to" or "from" and no trader there, the encounter isn't rolled.
    /// </summary>
    [JsonPropertyName("trader")] public string? Trader { get; set; }

    /// <summary>Only once the save has these (a hideout area, Fence's standing, a story unlock or stage, a quest done).</summary>
    [JsonPropertyName("needs")] public RoadNeeds? Needs { get; set; }

    /// <summary>A night in a rough camp, not a road: rolled only when the player makes camp, never on a road.</summary>
    [JsonPropertyName("camp")] public bool Camp { get; set; }

    /// <summary>Met once in a save: after that it isn't rolled again (see <see cref="TravelState.Met"/>).</summary>
    [JsonPropertyName("once")] public bool Once { get; set; }

    /// <summary>A camp night about the player's own watch: it tells how that went, so the evening's usual lines on it are left out.</summary>
    [JsonPropertyName("watch")] public bool Watch { get; set; }

    [JsonPropertyName("start")] public string Start { get; set; } = "start";

    /// <summary>The node it opens on when she is with the player (people who know her); null: <see cref="Start"/>.</summary>
    [JsonPropertyName("startWithHer")] public string? StartWithHer { get; set; }

    /// <summary>What she is told when she was there herself, in place of <see cref="Told"/>; empty: that.</summary>
    [JsonPropertyName("toldWithHer")] public string ToldWithHer { get; set; } = "";
    [JsonPropertyName("nodes")] public Dictionary<string, RoadNode> Nodes { get; set; } = [];
}

/// <summary>
/// What a choice or a node does to the player. A choice's apply when it is taken; a node's when the road
/// reaches it (so the failure of a gamble can hurt).
/// </summary>
public record RoadOutcome
{
    /// <summary>Items given (into what the player carries).</summary>
    [JsonPropertyName("give")] public RoadGive? Give { get; set; }

    /// <summary>Minutes on her clock, more or (a shortcut) fewer; a road never takes under half its length (at most half an hour).</summary>
    [JsonPropertyName("time")] public int Time { get; set; }

    /// <summary>The player doesn't get there: back where they set out from, the road spent.</summary>
    [JsonPropertyName("turnBack")] public bool TurnBack { get; set; }

    /// <summary>A wound on one body part; never below 1 HP, never the head or chest.</summary>
    [JsonPropertyName("hurt")] public RoadHurt? Hurt { get; set; }

    /// <summary>Money or loose items taken from what the player carries.</summary>
    [JsonPropertyName("rob")] public RoadRob? Rob { get; set; }

    /// <summary>Energy and hydration, given (plus) or taken (minus).</summary>
    [JsonPropertyName("bars")] public RoadBars? Bars { get; set; }

    /// <summary>Someone patches the player up.</summary>
    [JsonPropertyName("heal")] public RoadHeal? Heal { get; set; }

    /// <summary>Standing with the encounter's trader.</summary>
    [JsonPropertyName("standing")] public double Standing { get; set; }

    /// <summary>Tiredness, more or less; at a camp it counts on top of what the night leaves.</summary>
    [JsonPropertyName("fatigue")] public double Fatigue { get; set; }

    /// <summary>Added to what she is told at the debrief, with {{user}} and {{char}}.</summary>
    [JsonPropertyName("told")] public string Told { get; set; } = "";
}

public record RoadNode : RoadOutcome
{
    [JsonPropertyName("text")] public string Text { get; set; } = "";

    /// <summary>The text for a PMC side ("bear", "usec") in place of the one above.</summary>
    [JsonPropertyName("bySide")] public Dictionary<string, string>? BySide { get; set; }

    /// <summary>What she says or does here, under the text, when she is with the player.</summary>
    [JsonPropertyName("her")] public List<RoadHerLine> Her { get; set; } = [];

    /// <summary>The post is open on this node: rest, and the post trader.</summary>
    [JsonPropertyName("post")] public bool Post { get; set; }

    /// <summary>No choices: the encounter is over and the player goes on.</summary>
    [JsonPropertyName("choices")] public List<RoadChoice> Choices { get; set; } = [];
}

public record RoadChoice : RoadOutcome
{
    [JsonPropertyName("text")] public string Text { get; set; } = "";

    /// <summary>Only offered when the save has these ("together": true for what only she brings). Null: always.</summary>
    [JsonPropertyName("needs")] public RoadNeeds? Needs { get; set; }

    /// <summary>The node it leads to; none ends the encounter.</summary>
    [JsonPropertyName("next")] public string? Next { get; set; }

    /// <summary>Roubles from what the player carries; the choice can't be taken without them.</summary>
    [JsonPropertyName("pay")] public int Pay { get; set; }

    /// <summary>An item the player carries that they hand over; the choice can't be taken without it.</summary>
    [JsonPropertyName("take")] public RoadTake? Take { get; set; }

    /// <summary>The BTR: a ride to a place up to this many roads away, picked by the player.</summary>
    [JsonPropertyName("ride")] public int Ride { get; set; }

    /// <summary>A gamble: the chance (0 to 1) it goes to <see cref="Next"/>; otherwise it goes to <see cref="Fail"/>. 0: no gamble.</summary>
    [JsonPropertyName("chance")] public double Chance { get; set; }
    [JsonPropertyName("fail")] public string? Fail { get; set; }
}

/// <summary>A wound: <see cref="Damage"/> to <see cref="Max"/> HP off one of <see cref="Parts"/>, and maybe a fracture.</summary>
public record RoadHurt
{
    [JsonPropertyName("damage")] public int Damage { get; set; } = 20;

    /// <summary>The most it can be; 0 or less than <see cref="Damage"/>: exactly <see cref="Damage"/>.</summary>
    [JsonPropertyName("max")] public int Max { get; set; }

    /// <summary>Body part names (LeftArm, RightArm, LeftLeg, RightLeg, Stomach); empty: any of them.</summary>
    [JsonPropertyName("parts")] public List<string> Parts { get; set; } = [];

    /// <summary>The chance an arm or leg is broken too.</summary>
    [JsonPropertyName("fracture")] public double Fracture { get; set; }
}

/// <summary>What robbers take: a share of the roubles carried (at most <see cref="MoneyMax"/>), and loose items.</summary>
public record RoadRob
{
    [JsonPropertyName("money")] public double Money { get; set; }
    [JsonPropertyName("moneyMax")] public int MoneyMax { get; set; }

    /// <summary>How many loose items from the bags and pockets (never what is worn, never the secure container).</summary>
    [JsonPropertyName("items")] public int Items { get; set; }
}

public record RoadBars
{
    [JsonPropertyName("energy")] public double Energy { get; set; }
    [JsonPropertyName("hydration")] public double Hydration { get; set; }
}

public record RoadHeal
{
    /// <summary>HP back on every body part; 0: all of it.</summary>
    [JsonPropertyName("hp")] public double Hp { get; set; }

    /// <summary>Fractures set too.</summary>
    [JsonPropertyName("fractures")] public bool Fractures { get; set; } = true;
}

/// <summary>What a choice wants from the player: a loose item they carry, one of <see cref="Tpl"/> or of the kind <see cref="Parent"/>.</summary>
public record RoadTake
{
    [JsonPropertyName("tpl")] public List<string> Tpl { get; set; } = [];

    /// <summary>A base class id from the game's items ("bandage" is 5e8488fa988a8701445df1e4).</summary>
    [JsonPropertyName("parent")] public string? Parent { get; set; }

    /// <summary>How many (of a stack, or separate items).</summary>
    [JsonPropertyName("count")] public int Count { get; set; } = 1;

    /// <summary>"a bandage", for the button when the player has none.</summary>
    [JsonPropertyName("what")] public string What { get; set; } = "";
}

/// <summary>Items given: every entry, or <see cref="Pick"/> of them at random.</summary>
public record RoadGive
{
    [JsonPropertyName("pick")] public int Pick { get; set; }
    [JsonPropertyName("items")] public List<RoadGift> Items { get; set; } = [];
}

/// <summary>A gift: an item template and a count, or rounds for the gun the player carries.</summary>
public record RoadGift
{
    [JsonPropertyName("tpl")] public string? Tpl { get; set; }
    [JsonPropertyName("count")] public int Count { get; set; } = 1;

    /// <summary>This many rounds of the player's main gun's own ammunition (a sidearm's without one).</summary>
    [JsonPropertyName("ammo")] public int Ammo { get; set; }

    /// <summary>For something that comes only once: with no room on the player she sends it by messenger, with this line; empty: it is lost.</summary>
    [JsonPropertyName("mail")] public string Mail { get; set; } = "";
}

/// <summary>The radio: open away from home once the story has given them both headsets.</summary>
public record TravelRadio
{
    /// <summary>What opens it (the intelligence center, or "On the Net"); null: always.</summary>
    [JsonPropertyName("needs")] public RoadNeeds? Needs { get; set; }

    /// <summary>The story unlock that gives them callsigns ("perk-comms", "On the Net"); before it the plain prompt and check-ins are used.</summary>
    [JsonPropertyName("callsigns")] public string Callsigns { get; set; } = "";

    /// <summary>What the player is told when she doesn't answer (asleep).</summary>
    [JsonPropertyName("asleep")] public string Asleep { get; set; } = "";

    /// <summary>What the model is told while they talk on the radio, with {{user}}, {{char}} and {{legs}} ("2 raids").</summary>
    [JsonPropertyName("prompt")] public string Prompt { get; set; } = "";

    /// <summary>Written check-ins: works with no AI key.</summary>
    [JsonPropertyName("checkins")] public List<TravelCheckin> Checkins { get; set; } = [];

    /// <summary>The prompt and check-ins before they have callsigns; empty: the ones above.</summary>
    [JsonPropertyName("promptPlain")] public string PromptPlain { get; set; } = "";
    [JsonPropertyName("checkinsPlain")] public List<TravelCheckin> CheckinsPlain { get; set; } = [];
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

    /// <summary>Only while the hideout cat is there and she has met it (see <see cref="CatRules"/>).</summary>
    [JsonPropertyName("cat")] public bool Cat { get; set; }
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

    /// <summary>A trader's place meaning the roadside post: open only while the player is at one.</summary>
    public const string Post = "post";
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

    /// <summary>Travel has been on in this save, so a trader it places who is found shut with travel off was shut by it.</summary>
    [JsonPropertyName("switched")] public bool Switched { get; set; }

    /// <summary>The road the player is on right now; null when on none.</summary>
    [JsonPropertyName("road")] public RoadTrip? Road { get; set; }

    /// <summary>What happened on the roads of this trip, oldest first. Empty while the player is home.</summary>
    [JsonPropertyName("roads")] public List<RoadEvent> Roads { get; set; } = [];

    /// <summary>Roads walked on this save, ever.</summary>
    [JsonPropertyName("roadsWalked")] public int RoadsWalked { get; set; }

    /// <summary>Orders from traders away, paid and on their way home.</summary>
    [JsonPropertyName("orders")] public List<TravelOrder> Orders { get; set; } = [];

    /// <summary>How tired the player is (road.json "fatigue"): roads and raids fill it, sleep empties it.</summary>
    [JsonPropertyName("fatigue")] public double Fatigue { get; set; }

    /// <summary>The once-only encounters (road.json "once") this save has had, by id.</summary>
    [JsonPropertyName("met")] public List<string> Met { get; set; } = [];

    /// <summary>A scene of hers about the place the player is at has begun this visit: the next one waits for another.</summary>
    [JsonPropertyName("placeScene")] public bool PlaceScene { get; set; }

    /// <summary>The player's camp, pitched at one place; null when none.</summary>
    [JsonPropertyName("camp")] public CampState? Camp { get; set; }

    /// <summary>The conditions (road.json camp.conditions ids) a camp night earned for the next PMC raid.</summary>
    [JsonPropertyName("conditions")] public List<string> Conditions { get; set; } = [];

    /// <summary>Messages exchanged with her in person since the last night, raid or road: a talk by the fire counts from three.</summary>
    [JsonPropertyName("talk")] public int Talk { get; set; }

    /// <summary>A talk by the fire was had this evening (a fire scene, or the written one).</summary>
    [JsonPropertyName("talked")] public bool Talked { get; set; }

    /// <summary>The player sat down by the fire with her this evening: her chat offers the fire talks.</summary>
    [JsonPropertyName("byFire")] public bool ByFire { get; set; }

    /// <summary>What was shared with her this evening (its name), what she said to it, and what she is told of it.</summary>
    [JsonPropertyName("shared")] public string? Shared { get; set; }
    [JsonPropertyName("sharedTpl")] public string? SharedTpl { get; set; }
    [JsonPropertyName("sharedLine")] public string? SharedLine { get; set; }
    [JsonPropertyName("sharedTold")] public string? SharedTold { get; set; }

    /// <summary>The written fire talks (road.json camp.talks ids) already had on this save: each is had once.</summary>
    [JsonPropertyName("talksUsed")] public List<string> TalksUsed { get; set; } = [];

    /// <summary>The evening is over (a night, a raid, a road): its talk and what was shared go with it.</summary>
    public void EndEvening()
    {
        Talk = 0;
        Talked = false;
        ByFire = false;
        Shared = null;
        SharedTpl = null;
        SharedLine = null;
        SharedTold = null;
    }
}

/// <summary>An order from a trader away: paid, and sent home by their messenger once it is due.</summary>
public record TravelOrder
{
    [JsonPropertyName("trader")] public string Trader { get; set; } = "";

    /// <summary>"Bandage ×3", for the list of what is on its way.</summary>
    [JsonPropertyName("name")] public string Name { get; set; } = "";

    /// <summary>Real time (unix seconds) it comes in.</summary>
    [JsonPropertyName("due")] public long Due { get; set; }

    /// <summary>The items, in the game's own item format (serialised by the server's own JSON).</summary>
    [JsonPropertyName("items")] public string Items { get; set; } = "[]";
}

/// <summary>A road under way: where from and to, and how far through its encounter the player is.</summary>
public record RoadTrip
{
    /// <summary>Place keys; null is home.</summary>
    [JsonPropertyName("from")] public string? From { get; set; }
    [JsonPropertyName("to")] public string? To { get; set; }

    /// <summary>The encounter's id; null on a quiet road.</summary>
    [JsonPropertyName("encounter")] public string? Encounter { get; set; }

    /// <summary>The node the player is at; null once the encounter is over.</summary>
    [JsonPropertyName("node")] public string? Node { get; set; }

    /// <summary>The quiet road's text, when it is one.</summary>
    [JsonPropertyName("quiet")] public string? Quiet { get; set; }

    /// <summary>The seed every roll on this road is made from, so asking again rolls the same.</summary>
    [JsonPropertyName("seed")] public int Seed { get; set; }

    /// <summary>Extra minutes the encounter cost.</summary>
    [JsonPropertyName("minutes")] public int Minutes { get; set; }

    /// <summary>The player turned back: the road ends where it started.</summary>
    [JsonPropertyName("turnedBack")] public bool TurnedBack { get; set; }

    /// <summary>What the last choice did, for the card: "Got 60 × 5.45x39mm PS gs.", each line marked when it was a loss.</summary>
    [JsonPropertyName("results")] public List<RoadResultLine> Results { get; set; } = [];

    /// <summary>What she is told on top of the encounter's own text: the outcomes' "told", in order.</summary>
    [JsonPropertyName("told")] public List<string> Told { get; set; } = [];

    /// <summary>Testing (debugRoadEncounter "id:pass" or "id:fail"): how every gamble on this road comes out.</summary>
    [JsonPropertyName("forced")] public string? Forced { get; set; }

    /// <summary>A taxi ride rather than a walk, and how many roads it covers.</summary>
    [JsonPropertyName("taxi")] public bool Taxi { get; set; }
    [JsonPropertyName("roads")] public int Roads { get; set; }

    /// <summary>Her clock when the player set out, and the minutes the walk itself takes (tired and night counted).</summary>
    [JsonPropertyName("setOutAt")] public long? SetOutAt { get; set; }
    [JsonPropertyName("walk")] public int Walk { get; set; }

    /// <summary>The night tier the road is walked by ("none", "light", "nvg"); null by day.</summary>
    [JsonPropertyName("night")] public string? Night { get; set; }

    /// <summary>A night in a rough camp where the player is, not a road (From and To are the same place).</summary>
    [JsonPropertyName("camp")] public bool Camp { get; set; }

    /// <summary>Tiredness the road's outcomes added (or took off).</summary>
    [JsonPropertyName("fatigue")] public double Fatigue { get; set; }

    /// <summary>Minutes slept on the way (a bed at a post), for the arrival.</summary>
    [JsonPropertyName("slept")] public int Slept { get; set; }

    /// <summary>The long way round scouted trouble.</summary>
    [JsonPropertyName("detour")] public bool Detour { get; set; }

    /// <summary>Walked into trouble the player had scouted: they may try to slip round it, once; and whether it came off.</summary>
    [JsonPropertyName("scouted")] public bool Scouted { get; set; }
    [JsonPropertyName("slipTried")] public bool SlipTried { get; set; }

    /// <summary>It was she who saw that trouble, not the player's scouting.</summary>
    [JsonPropertyName("spotted")] public bool Spotted { get; set; }
    [JsonPropertyName("slipped")] public bool Slipped { get; set; }
}

public record RoadResultLine
{
    [JsonPropertyName("text")] public string Text { get; set; } = "";

    /// <summary>A loss: hurt, robbed, hungrier.</summary>
    [JsonPropertyName("bad")] public bool Bad { get; set; }
}

/// <summary>A road walked, for the debrief and for her.</summary>
public record RoadEvent
{
    [JsonPropertyName("from")] public string? From { get; set; }
    [JsonPropertyName("to")] public string? To { get; set; }

    /// <summary>"On the road to Interchange: a Fence post", for the player.</summary>
    [JsonPropertyName("shown")] public string Shown { get; set; } = "";

    /// <summary>What she is told, with {{user}}.</summary>
    [JsonPropertyName("told")] public string Told { get; set; } = "";

    [JsonPropertyName("at")] public long At { get; set; }

    /// <summary>She walked it with the player: hers to know, not for a debrief.</summary>
    [JsonPropertyName("withHer")] public bool? WithHer { get; set; }
}

/// <summary>What a raid's end (or a road's) did to the player's whereabouts.</summary>
public record TravelStep(bool Enabled, bool Home, List<string> Legs, long? TripStartedAt)
{
    /// <summary>At a homecoming: what happened on the trip's roads.</summary>
    public List<RoadEvent> Roads { get; init; } = [];

    /// <summary>She walked this road with the player.</summary>
    public bool WithHer { get; init; }
}
