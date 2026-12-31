using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Utils.Cloners;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>A key in her kit that she can use: the item, what the rules say it opens, and the uses it has left (-1: it never wears out).</summary>
public record CarriedKey(Item Item, RunKey Key, int UsesLeft);

/// <summary>What a kit is worth for a run: 0 to 100, part by part, whether it meets her minimum, and the room it leaves for loot.</summary>
public record KitScore(double Total, List<KitPartView> Parts, bool HasWeapon, bool HasMedical, int FreeCells);

/// <summary>
/// The kit a story character takes on her runs: real items, kept in the player's save in a container
/// of her own. It is built exactly like one mannequin of the hideout's Gear rack (a stand holding an
/// equipment item with every slot), so the game's own screens can show it and items move in and out
/// of it with ordinary inventory moves. It is registered beside the hideout's own stashes under an
/// area number no real area has. This class also reads what the kit is worth and wears it down.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class RunKitService(
    ISptLogger<RunKitService> logger,
    CompanionConfig config,
    CharacterCatalog characters,
    ProfileHelper profileHelper,
    InventoryHelper inventoryHelper,
    HandbookHelper handbook,
    ItemHelper itemHelper,
    ICloner cloner)
{
    /// <summary>The unlock in card.json that says a character goes on runs.</summary>
    public const string RunsUnlock = "runs";

    /// <summary>Her key under hideoutAreaStashes. The game's areas are numbered 0 to 27.</summary>
    public const int KitArea = 9401;

    // EquipmentPresetStand_Stash_1 (one slot, Stand1) and the equipment item that goes in it
    private static readonly MongoId StandTemplate = "65e5957613227bb7690ce9f6";
    private static readonly MongoId EquipmentTemplate = "55d7217a4bdc2d86028b456d";
    private const string StandSlot = "Stand1";
    private const string PocketsSlot = "Pockets";
    private const string SecureSlot = "SecuredContainer";
    private const int TopArmorClass = 6;

    // Item categories, as the game's item parents
    private static readonly MongoId Weapon = "5422acb9af1c889c16000029";
    private static readonly MongoId Ammo = "5485a8684bdc2da71d8b4567";
    private static readonly MongoId MedKit = "5448f39d4bdc2d0a728b4568";
    private static readonly MongoId Medical = "5448f3ac4bdc2dce718b4569";
    private static readonly MongoId Drugs = "5448f3a14bdc2d27728b4569";
    private static readonly MongoId Stimulator = "5448f3a64bdc2d60728b456a";
    private static readonly MongoId Food = "5448e8d04bdc2ddf718b4569";
    private static readonly MongoId Drink = "5448e8d64bdc2dce718b4568";
    private static readonly MongoId Grenade = "543be6564bdc2df4348b4568";
    private static readonly MongoId Headphones = "5645bcb74bdc2ded0b8b4578";

    private static readonly string[] WeaponSlots = ["FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster"];
    private static readonly string[] BodyArmorSlots = ["ArmorVest", "TacticalVest"];
    private static readonly string[] HeadArmorSlots = ["Headwear"];

    /// <summary>A character's kit as it is in the save right now. Changes go straight into the save.</summary>
    public sealed class Kit(List<Item> inventory, Item equipment)
    {
        /// <summary>Everything she has, at any depth.</summary>
        public List<Item> All => Under(inventory, equipment.Id);

        /// <summary>What sits in an equipment slot ("Backpack"), or null.</summary>
        public Item? In(string slot) => inventory.FirstOrDefault(i => i.ParentId == equipment.Id.ToString() && i.SlotId == slot);

        /// <summary>An item with everything in and on it.</summary>
        public List<Item> Tree(Item? root) => root == null ? [] : [root, .. Under(inventory, root.Id)];

        /// <summary>What lies directly in a container (not what is inside those things in turn).</summary>
        public IEnumerable<Item> Inside(Item container) => inventory.Where(i => i.ParentId == container.Id.ToString());

        /// <summary>The whole inventory she is part of, for the game's own size calculation.</summary>
        public List<Item> Inventory => inventory;

        /// <summary>Her equipment item: what everything she wears hangs under.</summary>
        public Item Equipment => equipment;

        public void Remove(Item item)
        {
            var gone = Tree(item);
            inventory.RemoveAll(gone.Contains);

            if (item.SlotId == "cartridges" && item.ParentId != null)
            {
                Renumber(item.ParentId);
            }
        }

        /// <summary>
        /// Numbers the rounds in each of her magazines 0, 1, 2... again where rounds were used up from
        /// the middle. A gap makes the game refuse to load the whole profile. How many were mended.
        /// </summary>
        public int MendMagazines() =>
            All.Where(i => i.SlotId == "cartridges" && i.ParentId != null && Position(i.Location?.Value) != null)
               .Select(i => i.ParentId!).Distinct().ToList().Count(Renumber);

        private bool Renumber(string magazine)
        {
            var rounds = inventory.Where(i => i.ParentId == magazine && i.SlotId == "cartridges").ToList();
            if (rounds.Any(i => Position(i.Location?.Value) == null))
            {
                return false; // an ammo box: its rounds have no places
            }

            var mended = false;
            var n = 0;
            foreach (var stack in rounds.OrderBy(i => Position(i.Location?.Value)))
            {
                if (Position(stack.Location?.Value) != n)
                {
                    stack.Location = new ItemLocationOrIndex(n);
                    mended = true;
                }

                n++;
            }

            return mended;
        }

        /// <summary>A round stack's place in its magazine, or null for anything else.</summary>
        private static int? Position(object? location) => location switch
        {
            int n => n,
            long n => (int)n,
            double n => (int)n,
            JsonElement { ValueKind: JsonValueKind.Number } n => n.GetInt32(),
            _ => null
        };
    }

    /// <summary>The character whose kit this is, or null when no shipped character goes on runs.</summary>
    public CharacterCard? Owner => characters.All.FirstOrDefault(c => c.Unlocks.ContainsKey(RunsUnlock));

    /// <summary>
    /// Called when the game starts a session: makes sure the save has her kit container, or takes an
    /// empty one out again when loot runs are switched off. Never throws.
    /// </summary>
    public void Ensure(MongoId sessionId)
    {
        try
        {
            var card = Owner;
            var inventory = profileHelper.GetPmcProfile(sessionId)?.Inventory;
            if (card == null || inventory?.Items is not { } items || inventory.Equipment == null)
            {
                return; // no character in this save yet
            }

            if (config.EnableLootRuns)
            {
                Add(inventory, items, card);
                if (Equipment(items, card) is { } equipment && new Kit(items, equipment).MendMagazines() is > 0 and var mended)
                {
                    logger.Info($"[Companions] Mended {mended} magazine(s) in {card.Name}'s kit.");
                }
            }
            else
            {
                Remove(inventory, items, card);
            }
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not set up the loot run kit: {ex.Message}");
        }
    }

    /// <summary>Her kit in this save, or null when the save has no kit container.</summary>
    public Kit? Open(string sessionId, CharacterCard card)
    {
        var items = profileHelper.GetPmcProfile(sessionId)?.Inventory?.Items;
        return items != null && Equipment(items, card) is { } equipment ? new Kit(items, equipment) : null;
    }

    // ---------- what the kit is worth ----------

    public KitScore Score(Kit kit, RunRules rules)
    {
        var w = rules.Kit;
        var all = kit.All;
        var parts = new List<KitPartView>();

        // Guns: the best long gun by what the whole build is worth, and a sidearm on top of it
        var guns = WeaponSlots.Select(kit.In).Where(i => i != null && Is(i, Weapon)).Select(i => i!).ToList();
        var gun = guns.Where(g => g.SlotId != "Holster").OrderByDescending(g => Worth(kit, g, rules)).FirstOrDefault();
        var sidearm = guns.FirstOrDefault(g => g.SlotId == "Holster");

        // Only rounds she can fire count, and what they do to armour counts as much as how many
        var calibres = guns.Select(g => Props(g)?.AmmoCaliber).Where(c => !string.IsNullOrEmpty(c)).ToHashSet();
        var rounds = all.Where(i => Is(i, Ammo) && calibres.Contains(Props(i)?.Caliber)).ToList();
        var count = rounds.Sum(Stack);
        var penetration = count == 0 ? 0 : rounds.Sum(r => Stack(r) * (double)(Props(r)?.PenetrationPower ?? 0)) / count;
        var weapon = (gun == null ? 0 : w.GunValue * Quality(kit, gun, w.GunValueFull, rules))
                     + (guns.Count == 0 ? 0 : w.Rounds * Math.Min(1, count / Math.Max(1, w.RoundsFull))
                                              + w.Penetration * Math.Min(1, penetration / Math.Max(1, w.PenetrationFull)));
        parts.Add(Part("Weapon", weapon, w.GunValue + w.Rounds + w.Penetration,
            guns.Count == 0 ? "none"
            : (gun == null ? "no long gun" : $"{Name(gun)}, a build worth about {Worth(kit, gun, rules):N0} roubles") + $", {count} rounds, penetration {penetration:0}"));
        parts.Add(Part("Sidearm", sidearm == null ? 0 : w.Sidearm * Quality(kit, sidearm, w.SidearmValueFull, rules), w.Sidearm,
            sidearm == null ? "none" : $"{Name(sidearm)}, worth about {Worth(kit, sidearm, rules):N0} roubles"));

        // Armour: the best class on her, weighed by the state it is in
        var (bodyClass, bodyState) = Armor(kit, BodyArmorSlots);
        parts.Add(Part("Body armor", w.BodyArmor * bodyClass / TopArmorClass * bodyState, w.BodyArmor, bodyClass == 0 ? "none" : $"class {bodyClass}, {bodyState:P0}"));
        var (headClass, headState) = Armor(kit, HeadArmorSlots);
        parts.Add(Part("Helmet", w.Helmet * headClass / TopArmorClass * headState, w.Helmet, headClass == 0 ? "none" : $"class {headClass}, {headState:P0}"));
        var headset = kit.In("Earpiece") ?? kit.Tree(kit.In("Headwear")).FirstOrDefault(i => Is(i, Headphones));
        parts.Add(Part("Headset", headset == null ? 0 : w.Headset, w.Headset, headset == null ? "none" : Name(headset)));

        // Medical
        var healing = all.Where(i => Is(i, MedKit)).Sum(Resource);
        var treatments = all.Count(i => Is(i, Medical));
        var painkillers = all.Count(i => Is(i, Drugs));
        var stims = all.Count(i => Is(i, Stimulator));
        var medical = w.Healing * Math.Min(1, healing / Math.Max(1, w.HealingHp))
                      + w.Treatment * Math.Min(treatments, w.TreatmentMax)
                      + (painkillers > 0 ? w.Painkiller : 0)
                      + w.Stim * Math.Min(stims, w.StimMax);
        var hasMedical = healing > 0 || treatments > 0;
        parts.Add(Part("Medical", medical, w.Healing + w.Treatment * w.TreatmentMax + w.Painkiller + w.Stim * w.StimMax,
            hasMedical || painkillers + stims > 0 ? $"{healing:0} HP of med kits, {treatments + painkillers + stims} other" : "none"));

        // Provisions and grenades
        var food = all.Any(i => Is(i, Food));
        var drink = all.Any(i => Is(i, Drink));
        parts.Add(Part("Food and water", (food ? w.Food : 0) + (drink ? w.Drink : 0), w.Food + w.Drink,
            food && drink ? "both" : food ? "no water" : drink ? "no food" : "none"));

        var grenades = all.Count(i => Is(i, Grenade));
        parts.Add(Part("Grenades", w.Grenade * Math.Min(grenades, w.GrenadeMax), w.Grenade * w.GrenadeMax, grenades == 0 ? "none" : grenades.ToString()));

        // Room to carry things home
        var free = FreeCells(kit);
        parts.Add(Part("Carrying", w.Carry * Math.Min(1, free / Math.Max(1, w.CarryFull)), w.Carry,
            kit.In("Backpack") == null ? $"no backpack, {free} free cells in her pockets" : $"{free} free cells"));

        return new KitScore(Math.Clamp(parts.Sum(p => p.Points), 0, 100), parts, guns.Count > 0, hasMedical, free);
    }

    private static KitPartView Part(string label, double points, double max, string note) =>
        new() { Label = label, Points = Math.Round(points, 1), Max = Math.Round(max, 1), Note = note };

    /// <summary>
    /// What a gun is worth with everything on it, in handbook roubles. The rounds in it are not part
    /// of the gun. The character's own items have no handbook price; the rules say what they count for.
    /// </summary>
    private double Worth(Kit kit, Item gun, RunRules rules) => kit.Tree(gun).Where(i => !Is(i, Ammo))
        .Sum(i => rules.Worth.TryGetValue(i.Template.ToString(), out var worth) ? worth : handbook.GetTemplatePrice(i.Template));

    /// <summary>
    /// A gun from 0 to 1: what it is worth against <paramref name="full"/>, by the state it is in.
    /// The square root keeps a plain rifle worth something next to an expensive build.
    /// </summary>
    private double Quality(Kit kit, Item gun, double full, RunRules rules) => Math.Sqrt(Math.Min(1, Worth(kit, gun, rules) / Math.Max(1, full))) * Condition(gun);

    /// <summary>The best armour class worn in these slots, and how whole that armour is (0 to 1).</summary>
    private (int Class, double State) Armor(Kit kit, string[] slots)
    {
        var pieces = ArmorPieces(kit, slots);
        if (pieces.Count == 0)
        {
            return (0, 0);
        }

        var full = pieces.Sum(MaxDurability);
        return (Math.Min(TopArmorClass, pieces.Max(p => Props(p)?.ArmorClass ?? 0)), full <= 0 ? 1 : pieces.Sum(Durability) / full);
    }

    /// <summary>Plates, inserts and helmets she is wearing in these slots (not spares carried in a pocket).</summary>
    private List<Item> ArmorPieces(Kit kit, string[] slots) =>
        slots.SelectMany(s => kit.Tree(kit.In(s))).Where(i => i.Location == null && (Props(i)?.ArmorClass ?? 0) > 0).ToList();

    /// <summary>Room for what she finds: the empty cells of her backpack and her pockets.</summary>
    public int FreeCells(Kit kit) => Free(kit, kit.In("Backpack")) + Free(kit, kit.In(PocketsSlot));

    private int Free(Kit kit, Item? container)
    {
        if (container == null)
        {
            return 0;
        }

        var cells = (Props(container)?.Grids ?? []).Sum(g => (g.Properties?.CellsH ?? 0) * (g.Properties?.CellsV ?? 0));
        return Math.Max(0, cells - kit.Inside(container).Where(i => i.Location != null).Sum(i => Cells(i, kit.Inventory)));
    }

    /// <summary>The cells an item takes up, with what is attached to it, as the game counts them.</summary>
    public int Cells(Item item, IEnumerable<Item> among)
    {
        var (width, height) = inventoryHelper.GetItemSize(item.Template, item.Id, among);
        return Math.Max(1, width * height);
    }

    // ---------- keys ----------

    /// <summary>
    /// The keys in her kit that are in the rules, each once (the one with the fewest uses left, so a
    /// spare stays whole). One that needs another key she doesn't carry is still listed; see <see cref="Usable"/>.
    /// </summary>
    public List<CarriedKey> Keys(Kit kit, RunRules rules) =>
        kit.All
            .Select(item => (Item: item, Key: rules.Keys.FirstOrDefault(k => k.Tpl == item.Template.ToString())))
            .Where(k => k.Key != null)
            .Select(k => new CarriedKey(k.Item, k.Key!, UsesLeft(k.Item)))
            .GroupBy(k => k.Key.Tpl)
            .Select(g => g.OrderBy(k => k.UsesLeft).First())
            .ToList();

    /// <summary>The keys she can use at a place: hers, for that place, with whatever other key each one needs.</summary>
    public static List<CarriedKey> Usable(List<CarriedKey> carried, string placeId) =>
        carried.Where(k => k.Key.Place == placeId && (string.IsNullOrEmpty(k.Key.Needs) || carried.Any(o => o.Key.Tpl == k.Key.Needs))).ToList();

    private int UsesLeft(Item key)
    {
        var most = Props(key)?.MaximumNumberOfUsage ?? 0;
        return most <= 0 ? -1 : Math.Max(0, most - (key.Upd?.Key?.NumberOfUsages ?? 0));
    }

    /// <summary>Takes one use off a key; a key on its last use is gone. Says so in <paramref name="used"/>.</summary>
    public void UseKey(Kit kit, Item key, List<RunItem> used)
    {
        var left = UsesLeft(key);
        if (left < 0)
        {
            used.Add(Entry(key, 1, "opened a door"));
        }
        else if (left <= 1)
        {
            used.Add(Entry(key, 1, "last use"));
            kit.Remove(key);
        }
        else
        {
            var upd = key.Upd ??= new Upd();
            upd.Key = new UpdKey { NumberOfUsages = (upd.Key?.NumberOfUsages ?? 0) + 1 };
            used.Add(Entry(key, 1, "1 use"));
        }
    }

    // ---------- what a run costs it ----------

    /// <summary>Wears the kit down for one run and writes what happened to it into <paramref name="report"/>.</summary>
    public void Wear(Kit kit, RunRules rules, string placeId, string outcome, Random rng, RunReport report)
    {
        var wear = rules.Wear;
        var hurt = outcome == RunOutcomes.Hurt;
        var intensity = wear.Intensity.GetValueOrDefault(outcome, 1);

        // What the run itself already used (a key's use) stays on the list
        var used = report.Used.ToList();

        // Armour and guns
        foreach (var slot in BodyArmorSlots.Concat(HeadArmorSlots))
        {
            var pieces = ArmorPieces(kit, [slot]);
            if (pieces.Count == 0)
            {
                continue;
            }

            var before = pieces.Sum(Durability);
            foreach (var piece in pieces)
            {
                var share = Between(rng, wear.Armor) * intensity + (hurt ? Between(rng, wear.ArmorHurt) : 0);
                SetDurability(piece, Durability(piece) - MaxDurability(piece) * share);
            }

            Worn(report, kit.In(slot)!, before, pieces.Sum(Durability));
        }

        var guns = WeaponSlots.Select(kit.In).Where(i => i != null && Is(i, Weapon)).Select(i => i!).ToList();
        foreach (var gun in guns)
        {
            var before = Durability(gun);
            SetDurability(gun, before - Between(rng, wear.Weapon) * intensity);
            Worn(report, gun, before, Durability(gun));
        }

        // Ammunition: spare magazines and loose rounds first, what is in the guns last
        if (guns.Count > 0)
        {
            var loaded = guns.SelectMany(kit.Tree).ToHashSet();
            var wanted = (int)Math.Round(Between(rng, wear.Rounds) * intensity);
            var fired = 0;
            foreach (var stack in kit.All.Where(i => Is(i, Ammo)).OrderBy(loaded.Contains).ToList())
            {
                var take = Math.Min(wanted - fired, Stack(stack));
                if (take <= 0)
                {
                    break;
                }

                fired += take;
                used.Add(Entry(stack, take));
                if (take >= Stack(stack))
                {
                    kit.Remove(stack);
                }
                else
                {
                    (stack.Upd ??= new Upd()).StackObjectsCount = Stack(stack) - take;
                }
            }
        }

        // Medical
        SpendHealing(kit, hurt ? Between(rng, wear.HealingHurt) : Between(rng, wear.Healing) * intensity, used);
        if (hurt)
        {
            var treatments = (int)Math.Round(Between(rng, wear.TreatmentHurt));
            foreach (var item in Shuffled(kit.All.Where(i => Is(i, Medical)), rng).Take(treatments))
            {
                UseOnce(kit, item, used);
            }

            if (Shuffled(kit.All.Where(i => Is(i, Drugs)), rng).FirstOrDefault() is { } painkiller)
            {
                UseOnce(kit, painkiller, used);
            }
        }

        // Food, water, grenades
        foreach (var (kind, chance) in new[] { (Food, wear.Eat), (Drink, wear.Drink) })
        {
            if (rng.NextDouble() < chance && Shuffled(kit.All.Where(i => Is(i, kind)), rng).FirstOrDefault() is { } meal)
            {
                used.Add(Entry(meal));
                kit.Remove(meal);
            }
        }

        foreach (var grenade in kit.All.Where(i => Is(i, Grenade)).ToList())
        {
            if (rng.NextDouble() < wear.Grenade.GetValueOrDefault(outcome))
            {
                used.Add(Entry(grenade));
                kit.Remove(grenade);
            }
        }

        report.Used = Counted(used);
        Lose(kit, rules, outcome, placeId, rng, report);
    }

    /// <summary>
    /// What a run of this outcome loses for good, by the loss rules: never the gun on her sling, her armour,
    /// her rig or what is in a secure container. Adds to <paramref name="report"/>'s lost list.
    /// </summary>
    public void Lose(Kit kit, RunRules rules, string outcome, string placeId, Random rng, RunReport report)
    {
        var lost = report.Lost.ToList();
        foreach (var (what, chance) in rules.Loss.GetValueOrDefault(outcome) ?? [])
        {
            if (rng.NextDouble() >= chance)
            {
                continue;
            }

            // "key": one of the keys she took for this place, unless it was kept in a secure container
            var item = what == "loose" ? Shuffled(Loose(kit), rng).FirstOrDefault()
                : what == "key" ? Shuffled(Usable(Keys(kit, rules), placeId).Select(k => k.Item).Where(Loose(kit).Contains), rng).FirstOrDefault()
                : kit.In(what);
            if (item != null && kit.All.Contains(item))
            {
                var inside = kit.Tree(item).Count(i => i.Location != null && i.SlotId != "cartridges" && i != item);
                lost.Add(Entry(item, 1, inside > 0 ? $"and the {inside} thing(s) in it" : ""));
                kit.Remove(item);
            }
        }

        report.Lost = Counted(lost);
    }

    /// <summary>
    /// Takes up to <paramref name="hp"/> hit points out of her med kits, emptiest first so a fresh one
    /// stays fresh. Returns what was taken.
    /// </summary>
    public double SpendHealing(Kit kit, double hp, List<RunItem> used)
    {
        var spent = 0.0;
        foreach (var medkit in kit.All.Where(i => Is(i, MedKit)).OrderBy(Resource).ToList())
        {
            var take = Math.Min(Math.Round(hp - spent), Resource(medkit));
            if (take <= 0)
            {
                break;
            }

            spent += take;
            if (take >= Resource(medkit))
            {
                used.Add(Entry(medkit));
                kit.Remove(medkit);
            }
            else
            {
                (medkit.Upd ??= new Upd()).MedKit = new UpdMedKit { HpResource = Resource(medkit) - take };
                used.Add(Entry(medkit, 1, $"{take:0} HP"));
            }
        }

        return spent;
    }

    /// <summary>Something medical that can be handed to her for an injury: where it is and what it would do.</summary>
    public sealed record Med(Item Item, bool InKit, double Left, double Points);

    /// <summary>
    /// Everything in the player's stash and in her own kit that the rules say treats an injury, with
    /// the healing each would give. What the player is wearing is left alone.
    /// </summary>
    public List<Med> Meds(string sessionId, Kit kit, RunRules rules)
    {
        var inventory = profileHelper.GetPmcProfile(sessionId)?.Inventory;
        if (inventory?.Items is not { } items)
        {
            return [];
        }

        var hers = kit.All;
        var stashed = inventory.Stash is { } stash ? Under(items, stash) : [];
        return hers.Select(i => (Item: i, InKit: true)).Concat(stashed.Select(i => (Item: i, InKit: false)))
            .Select(m => new Med(m.Item, m.InKit, Resource(m.Item), Resource(m.Item) * TreatRate(m.Item, rules)))
            .Where(m => m.Points > 0)
            .ToList();
    }

    /// <summary>True while the save still has this item anywhere.</summary>
    public bool Has(string sessionId, string itemId) =>
        profileHelper.GetPmcProfile(sessionId)?.Inventory?.Items?.Any(i => i.Id.ToString() == itemId) == true;

    /// <summary>"220 HP" for a med kit, "5 uses" for anything counted in uses.</summary>
    public string Left(Med med) => Is(med.Item, MedKit) ? $"{med.Left:0} HP" : med.Left == 1 ? "1 use" : $"{med.Left:0} uses";

    private double TreatRate(Item item, RunRules rules)
    {
        var rates = rules.Recovery.Treat;
        var rate = rates.FirstOrDefault(r => r.Item == item.Template.ToString())
                   ?? rates.FirstOrDefault(r => MongoId.IsValidMongoId(r.Item) && Is(item, r.Item));
        return rate?.Per ?? 0;
    }

    /// <summary>One use of a dressing, a splint or a pack of pills: a use off its counter, or the item itself.</summary>
    private void UseOnce(Kit kit, Item item, List<RunItem> used)
    {
        var left = Resource(item) - 1;
        if ((Props(item)?.MaxHpResource ?? 0) > 0 && left > 0)
        {
            (item.Upd ??= new Upd()).MedKit = new UpdMedKit { HpResource = left };
            used.Add(Entry(item, 1, "1 use"));
        }
        else
        {
            used.Add(Entry(item));
            kit.Remove(item);
        }
    }

    /// <summary>Things lying in her rig, pockets and backpack. What is in a secure container is never lost.</summary>
    private static List<Item> Loose(Kit kit)
    {
        var secure = kit.Tree(kit.In(SecureSlot)).ToHashSet();
        return kit.All.Where(i => i.Location != null && i.SlotId != "cartridges" && !secure.Contains(i)).ToList();
    }

    private void Worn(RunReport report, Item item, double before, double after)
    {
        if (before - after >= 0.05)
        {
            report.Worn.Add(Entry(item, 1, $"{before:0.#} to {after:0.#}"));
        }
    }

    public RunItem Entry(Item item, int count = 1, string note = "") =>
        new() { Tpl = item.Template.ToString(), Name = Name(item), Count = count, Note = note };

    /// <summary>The same thing listed several times becomes one line with a count.</summary>
    public static List<RunItem> Counted(IEnumerable<RunItem> entries) =>
        entries.GroupBy(e => (e.Tpl, e.Note)).Select(g => g.First() with { Count = g.Sum(e => e.Count) }).ToList();

    private static double Between(Random rng, double[] range) =>
        range.Length < 2 ? 0 : range[0] + rng.NextDouble() * (range[1] - range[0]);

    private static List<Item> Shuffled(IEnumerable<Item> items, Random rng) => items.OrderBy(_ => rng.Next()).ToList();

    // ---------- her copy in a raid ----------

    /// <summary>
    /// Her kit as a raid copy: every item under a fresh id (the kit's own ids are in the player's profile
    /// too, and the same id twice in one raid is asking for trouble), what she wears hung under
    /// <paramref name="equipmentId"/>. <paramref name="ids"/> gets each new id with the kit item it came from.
    /// </summary>
    public List<Item> CopyForRaid(Kit kit, string equipmentId, Dictionary<string, string> ids)
    {
        var all = kit.All;
        var fresh = all.ToDictionary(i => i.Id.ToString(), _ => new MongoId().ToString());
        var copy = new List<Item>();
        foreach (var item in all)
        {
            var made = cloner.Clone(item)!;
            made.Id = fresh[item.Id.ToString()];
            made.ParentId = item.ParentId == kit.Equipment.Id.ToString() ? equipmentId : (fresh.TryGetValue(item.ParentId ?? "", out var parent) ? parent : item.ParentId);
            ids[made.Id.ToString()] = item.Id.ToString();
            copy.Add(made);
        }

        return copy;
    }

    /// <summary>
    /// Puts her kit back as the raid left it: what the game reported under the raid's equipment item,
    /// each item under its kit id again where it had one, anything new (a split stack of rounds) under
    /// its own id. Nothing found in raid comes of it: an item keeps the found-in-raid mark its kit item
    /// had. False, with the kit untouched, when the report doesn't hold her equipment.
    /// </summary>
    public bool ReplaceFromRaid(Kit kit, List<Item> reported, string raidEquipment, Dictionary<string, string> ids, List<string>? mask = null)
    {
        var byParent = reported.Where(i => i.ParentId != null).ToLookup(i => i.ParentId!);
        if (reported.All(i => i.Id.ToString() != raidEquipment) && !byParent.Contains(raidEquipment))
        {
            return false;
        }

        var before = kit.All.ToDictionary(i => i.Id.ToString());
        var taken = kit.Inventory.Select(i => i.Id.ToString()).Except(before.Keys).ToHashSet();
        var back = new List<Item>();
        var open = new Queue<(string Raid, string Kit)>([(raidEquipment, kit.Equipment.Id.ToString())]);
        while (open.Count > 0)
        {
            var (raidParent, kitParent) = open.Dequeue();
            foreach (var item in byParent[raidParent])
            {
                if (item.SlotId == "Dogtag" || mask?.Contains(item.Id.ToString()) == true || !itemHelper.GetItem(item.Template).Key)
                {
                    continue; // never hers, or nothing this server knows: dropped with what is in it
                }

                var raidId = item.Id.ToString();
                var id = ids.GetValueOrDefault(raidId) is { } known && !taken.Contains(known) ? known
                    : taken.Contains(raidId) || before.ContainsKey(raidId) ? new MongoId().ToString()
                    : raidId;
                var made = cloner.Clone(item)!;
                made.Id = id;
                made.ParentId = kitParent;
                if (made.Upd != null)
                {
                    made.Upd.SpawnedInSession = before.TryGetValue(id, out var was) ? was.Upd?.SpawnedInSession : null;
                }

                taken.Add(id);
                back.Add(made);
                open.Enqueue((raidId, id));
            }
        }

        kit.Inventory.RemoveAll(i => before.ContainsKey(i.Id.ToString()));
        kit.Inventory.AddRange(back);
        kit.MendMagazines();
        return true;
    }

    /// <summary>
    /// What a raid did to her kit, as a report reads it: what was used up (rounds, med kit HP, meds,
    /// grenades) from <paramref name="before"/> to the kit as it is now, and what wore down.
    /// </summary>
    public void Compare(List<Item> before, Kit kit, RunReport report)
    {
        var after = kit.All;
        double Amount(Item i) => Is(i, MedKit) ? Resource(i) : Stack(i);
        var had = before.GroupBy(i => i.Template).ToDictionary(g => g.Key, g => (Sum: g.Sum(Amount), First: g.First()));
        var has = after.GroupBy(i => i.Template).ToDictionary(g => g.Key, g => g.Sum(Amount));
        var used = new List<RunItem>();
        foreach (var (tpl, (sum, first)) in had)
        {
            var gone = sum - has.GetValueOrDefault(tpl);
            if (gone < 0.5 || first.SlotId == "Pockets")
            {
                continue;
            }

            used.Add(Is(first, MedKit) ? Entry(first, 1, $"{gone:0} HP") : Entry(first, (int)Math.Round(gone)));
        }

        var now = after.ToDictionary(i => i.Id.ToString());
        foreach (var item in before.Where(i => MaxDurability(i) > 0 && (Is(i, Weapon) || (Props(i)?.ArmorClass ?? 0) > 0)))
        {
            if (now.TryGetValue(item.Id.ToString(), out var still))
            {
                Worn(report, item, Durability(item), Durability(still));
            }
        }

        report.Used = Counted(report.Used.Concat(used));
    }

    /// <summary>
    /// What is in her kit now that she didn't go out with, by template and count (a stack of rounds she picked up adds
    /// its count): what she searched out in raid and what the player handed her.
    /// </summary>
    public void Gained(List<Item> before, Kit kit, RunReport report)
    {
        var had = before.GroupBy(i => i.Template).ToDictionary(g => g.Key, g => g.Sum(Stack));
        var oldIds = before.Select(i => i.Id.ToString()).ToHashSet();
        var found = new List<RunItem>();
        foreach (var group in kit.All.Where(i => !oldIds.Contains(i.Id.ToString())).GroupBy(i => i.Template))
        {
            // Parts on a new gun or rounds in a new magazine come with it: only what lies loose counts
            var loose = group.Where(i => i.SlotId != "cartridges" && !(i.SlotId?.StartsWith("mod_") ?? false) && i.SlotId != "patron_in_weapon").ToList();
            if (loose.Count == 0)
            {
                continue;
            }

            var gain = kit.All.Where(i => i.Template == group.Key).Sum(Stack) - had.GetValueOrDefault(group.Key);
            if (gain > 0)
            {
                found.Add(Entry(loose[0], Math.Min(gain, loose.Sum(Stack))));
            }
        }

        report.Found = Counted(report.Found.Concat(found));
    }

    // ---------- items ----------

    public string Name(Item item) => itemHelper.GetItemName(item.Template);

    private bool Is(Item? item, MongoId category) => item != null && itemHelper.IsOfBaseclass(item.Template, category);

    private TemplateItemProperties? Props(Item item)
    {
        var found = itemHelper.GetItem(item.Template);
        return found.Key ? found.Value?.Properties : null;
    }

    private static int Stack(Item item) => (int)(item.Upd?.StackObjectsCount ?? 1);

    /// <summary>What is left in a med kit, or the uses left in a dressing or a pack of pills.</summary>
    private double Resource(Item item) => item.Upd?.MedKit?.HpResource ?? Props(item)?.MaxHpResource ?? 0;

    private double MaxDurability(Item item) => Props(item)?.MaxDurability ?? item.Upd?.Repairable?.MaxDurability ?? 0;

    private double Durability(Item item) => item.Upd?.Repairable?.Durability ?? MaxDurability(item);

    /// <summary>How whole something is, 0 to 1.</summary>
    private double Condition(Item item) => MaxDurability(item) <= 0 ? 1 : Math.Clamp(Durability(item) / MaxDurability(item), 0, 1);

    private void SetDurability(Item item, double value)
    {
        var upd = item.Upd ??= new Upd();
        upd.Repairable ??= new UpdRepairable { MaxDurability = MaxDurability(item) };
        upd.Repairable.Durability = Math.Round(Math.Max(0, value), 1);
    }

    // ---------- the container ----------

    private void Add(BotBaseInventory inventory, List<Item> items, CharacterCard card)
    {
        inventory.HideoutAreaStashes ??= [];
        var stand = Id(card, "stand");
        if (!inventory.HideoutAreaStashes.TryGetValue(KitArea.ToString(), out var registered) || registered != stand)
        {
            inventory.HideoutAreaStashes[KitArea.ToString()] = stand;
        }

        if (items.All(i => i.Id != stand))
        {
            items.Add(new Item { Id = stand, Template = StandTemplate });
            logger.Info($"[Companions] Added {card.Name}'s kit to the save.");
        }

        if (Equipment(items, card) != null)
        {
            return;
        }

        var equipment = Id(card, "equipment");
        items.Add(new Item { Id = equipment, Template = EquipmentTemplate, ParentId = stand, SlotId = StandSlot });

        // An equipment item always has pockets; she gets the same kind the player has
        var pockets = items.FirstOrDefault(i => i.SlotId == PocketsSlot && i.ParentId == inventory.Equipment.ToString());
        if (pockets != null)
        {
            items.Add(new Item { Id = Id(card, "pockets"), Template = pockets.Template, ParentId = equipment, SlotId = PocketsSlot });
        }
    }

    private void Remove(BotBaseInventory inventory, List<Item> items, CharacterCard card)
    {
        var stand = Id(card, "stand");
        var contents = Under(items, stand);
        if (contents.Count == 0 && items.All(i => i.Id != stand))
        {
            return;
        }

        var equipment = Id(card, "equipment");
        if (contents.Any(i => i.Id != equipment && !(i.SlotId == PocketsSlot && i.ParentId == equipment.ToString())))
        {
            logger.Warning($"[Companions] Loot runs are off, but {card.Name}'s kit still holds gear. Turn them on and take it back first.");
            return;
        }

        items.RemoveAll(i => i.Id == stand || contents.Contains(i));
        inventory.HideoutAreaStashes?.Remove(KitArea.ToString());
        logger.Info($"[Companions] Removed {card.Name}'s empty kit from the save.");
    }

    private static Item? Equipment(List<Item> items, CharacterCard card)
    {
        var stand = Id(card, "stand").ToString();
        return items.FirstOrDefault(i => i.ParentId == stand && i.SlotId == StandSlot);
    }

    /// <summary>Everything inside <paramref name="root"/>, at any depth.</summary>
    private static List<Item> Under(List<Item> items, MongoId root)
    {
        var byParent = items.Where(i => i.ParentId != null).ToLookup(i => i.ParentId!);
        var found = new List<Item>();
        var open = new Queue<string>([root.ToString()]);
        while (open.Count > 0)
        {
            foreach (var child in byParent[open.Dequeue()])
            {
                found.Add(child);
                open.Enqueue(child.Id.ToString());
            }
        }

        return found;
    }

    /// <summary>The same id every time for the same character and label, as tools/story.py makes them.</summary>
    private static MongoId Id(CharacterCard card, string label) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes($"spt-companions/{card.Id}/kit/{label}")))[..24].ToLowerInvariant();
}
