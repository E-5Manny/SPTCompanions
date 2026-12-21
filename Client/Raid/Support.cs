using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using UnityEngine;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// What she does for the player besides fighting: patching them up with her own kit's meds (by herself when it is
/// quiet, or when asked), opening her bag to them (the game's own loot screen on her gear: take and give), and
/// searching a body or a container they point her at, keeping what is worth carrying in her bag (it comes home in her
/// kit). Orders by key (rebindable in F12) or from the interaction menu, looking at her or at the body or container.
/// The walking and standing is <see cref="TaskLayer"/>, above her following and SAIN's fighting; this holds the order.
/// </summary>
internal static class Support
{
    private const string Tag = "Rhea in raid";

    internal enum Kind
    {
        Heal,
        Bag,
        Search,
    }

    /// <summary>An order she is carrying out, or null.</summary>
    internal sealed class Order
    {
        internal Kind Kind;
        internal bool Asked;
        internal float Since;
        internal LootableContainer Container;
        internal Corpse Body;
        internal string What;

        internal Vector3 Where => Container != null ? Container.transform.position : Body != null ? BodyPosition(Body) : default;
    }

    internal static Order Current { get; private set; }

    // Healing: a step is one med on one limb, as the game's own med effect, on the player, with her item
    private static IHealthEffect _effect;
    private static float _effectFrom;
    private const float StepAtMost = 20f;
    private const int StepsAtMost = 10;
    private static string _lastStep;
    private static readonly List<string> Used = new List<string>();

    // Quiet enough to patch the player up unasked: they haven't been hurt for a while and have stopped moving
    private const float QuietFor = 12f;
    private const float StillFor = 2f;
    private const float StillWithin = 1.5f;
    private const float AutoAgain = 25f;
    private static float _playerHurtAt = -100f;
    private static float _lastHealth = -1f;
    private static Vector3 _stillFrom;
    private static float _stillSince;
    private static float _nextAuto;
    private static float _nextSample;
    private static bool _menuLogged;

    internal static bool Busy => Current != null;

    internal static void Reset()
    {
        Current = null;
        _effect = null;
        Used.Clear();
        _playerHurtAt = -100f;
        _lastHealth = -1f;
        _nextAuto = 0f;
        _menuLogged = false;
    }

    private static void Say(string text) => EFT.Communications.NotificationManager.DisplayMessageNotification($"{Along.Name}: {text}");

    private static void Voice(EPhraseTrigger phrase)
    {
        try
        {
            Along.Bot?.BotTalk?.Say(phrase, true);
        }
        catch
        {
            // A voice line is never worth an error
        }
    }

    private static bool Ready(out BotOwner her, out Player main)
    {
        her = Along.Bot;
        main = Along.Main;
        return Along.Active && her != null && main != null && !Along.IsDown && !Along.Reviving
               && her.GetPlayer != null && her.GetPlayer.HealthController.IsAlive && main.HealthController.IsAlive;
    }

    internal static void Done(string why)
    {
        if (Current != null)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: order done ({Current.Kind}): {why}.");
        }

        Current = null;
        _effect = null;
    }

    // ---------- every frame ----------

    internal static void Tick()
    {
        if (!Ready(out var her, out var main))
        {
            if (Current != null)
            {
                Done("she or you can't go on");
            }

            return;
        }

        Keys(main);
        Watch(main);
        if (Current == null && CompanionsPlugin.RaidAutoHeal.Value && Time.time >= _nextAuto && Quiet(her, main) && WorthHealing(main))
        {
            _nextAuto = Time.time + AutoAgain;
            Heal(asked: false);
        }
    }

    private static void Keys(Player main)
    {
        // Not while a screen (her bag, the player's inventory) or the chat takes the keyboard
        if (BagOpen())
        {
            return;
        }

        if (CompanionsPlugin.RaidHealKey.Value.IsDown())
        {
            Heal(asked: true);
        }
        else if (CompanionsPlugin.RaidBagKey.Value.IsDown())
        {
            OpenBag();
        }
        else if (CompanionsPlugin.RaidSearchKey.Value.IsDown())
        {
            SearchWhatYouLookAt(main);
        }
    }

    /// <summary>Whether the player has been hurt lately and whether they have stopped moving.</summary>
    private static void Watch(Player main)
    {
        var now = Time.time;
        if (now < _nextSample)
        {
            return;
        }

        _nextSample = now + 0.25f;
        var health = 0f;
        foreach (EBodyPart part in Limbs)
        {
            health += main.HealthController.GetBodyPartHealth(part).Current;
        }

        if (_lastHealth >= 0f && health < _lastHealth - 0.5f)
        {
            _playerHurtAt = now;
        }

        _lastHealth = health;
        if ((main.Position - _stillFrom).sqrMagnitude > StillWithin * StillWithin)
        {
            _stillFrom = main.Position;
            _stillSince = now;
        }
    }

    /// <summary>Unasked, she comes over for a bleed, a break, a blacked-out limb, or a limb under 70%: not for every scratch.</summary>
    private static bool WorthHealing(Player main)
    {
        var health = main.ActiveHealthController;
        return Hurts(main).Any(h => h.Effect != null
                                    || health.GetBodyPartHealth(h.Part).Current < 0.7f * health.GetBodyPartHealth(h.Part).Maximum);
    }

    private static bool Quiet(BotOwner her, Player main) =>
        Time.time - _playerHurtAt > QuietFor
        && Time.time - _stillSince > StillFor
        && !Follow.SeesEnemy(her)
        && !Follow.KnowsEnemy(her, QuietFor, out _, out _)
        && !Along.HitRecently(her, QuietFor)
        && !main.IsSprintEnabled
        && Vector3.Distance(her.Position, main.Position) < 25f;

    // ---------- healing ----------

    private static readonly EBodyPart[] Limbs =
    {
        EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach, EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg,
    };

    /// <summary>One thing wrong with the player: what it is, on which limb, and what cures it.</summary>
    internal struct Hurt
    {
        internal EBodyPart Part;
        internal EDamageEffectType? Effect;
        internal string What;
    }

    /// <summary>What is wrong with the player, the worst first: heavy bleeds, light bleeds, breaks, blacked-out limbs, then lost health.</summary>
    internal static IEnumerable<Hurt> Hurts(Player main)
    {
        var health = main.ActiveHealthController;
        if (health == null)
        {
            yield break;
        }

        foreach (var part in Limbs)
        {
            if (health.FindActiveEffect<IHeavyBleeding>(part) != null)
            {
                yield return new Hurt { Part = part, Effect = EDamageEffectType.HeavyBleeding, What = $"heavy bleeding ({Name(part)})" };
            }
        }

        foreach (var part in Limbs)
        {
            if (health.FindActiveEffect<ILightBleeding>(part) != null)
            {
                yield return new Hurt { Part = part, Effect = EDamageEffectType.LightBleeding, What = $"bleeding ({Name(part)})" };
            }
        }

        foreach (var part in Limbs)
        {
            if (health.FindActiveEffect<IFracture>(part) != null)
            {
                yield return new Hurt { Part = part, Effect = EDamageEffectType.Fracture, What = $"a broken {Name(part)}" };
            }
        }

        foreach (var part in Limbs)
        {
            if (health.IsBodyPartDestroyed(part))
            {
                yield return new Hurt { Part = part, Effect = EDamageEffectType.DestroyedPart, What = $"a blacked-out {Name(part)}" };
            }
        }

        foreach (var part in Limbs.OrderBy(p => health.GetBodyPartHealth(p).Current - health.GetBodyPartHealth(p).Maximum))
        {
            var value = health.GetBodyPartHealth(part);
            if (!health.IsBodyPartDestroyed(part) && value.Maximum - value.Current >= 10f)
            {
                yield return new Hurt { Part = part, Effect = null, What = $"wounds ({Name(part)})" };
            }
        }
    }

    private static string Name(EBodyPart part) => part switch
    {
        EBodyPart.LeftArm => "left arm",
        EBodyPart.RightArm => "right arm",
        EBodyPart.LeftLeg => "left leg",
        EBodyPart.RightLeg => "right leg",
        _ => part.ToString().ToLowerInvariant(),
    };

    /// <summary>Her meds: everything she carries that the game treats with (no stimulators, no painkillers).</summary>
    private static IEnumerable<Item> Meds(BotOwner her) =>
        her.GetPlayer.Inventory.Equipment.GetAllItems().Where(i => (i is MedKit || i is Medical) && i.GetItemComponent<HealthEffectsComponent>() != null);

    /// <summary>What she would use on this: a dedicated item before a med kit, the least used up first.</summary>
    private static Item Pick(BotOwner her, Player main, Hurt hurt)
    {
        var health = main.ActiveHealthController;
        Item best = null;
        var bestScore = float.MaxValue;
        foreach (var item in Meds(her))
        {
            var effects = item.GetItemComponent<HealthEffectsComponent>();
            var kit = item.GetItemComponent<MedKitComponent>();
            if (kit != null && kit.HpResource < 1f)
            {
                continue;
            }

            float score;
            if (hurt.Effect is { } effect)
            {
                if (!effects.DamageEffects.TryGetValue(effect, out var cure) || (kit != null && kit.HpResource < cure.Cost))
                {
                    continue;
                }

                // A bandage for a bleed, a splint for a break; a med kit only when there is nothing else
                score = (kit != null && kit.HpResourceRate > 0f ? 1000f : 0f) + (kit?.HpResource ?? 1f);
            }
            else
            {
                if (kit == null || kit.HpResourceRate <= 0f)
                {
                    continue;
                }

                // The emptiest kit that still has something in it, so a fresh one isn't opened for a scratch
                score = kit.HpResource;
            }

            try
            {
                if (!health.TryGetBodyPartToApply(item, hurt.Part, out var part) || part != hurt.Part)
                {
                    continue;
                }
            }
            catch
            {
                continue;
            }

            if (score < bestScore)
            {
                best = item;
                bestScore = score;
            }
        }

        return best;
    }

    /// <summary>The next thing she can treat, with what, or nothing. <paramref name="lacking"/>: what she has nothing for.</summary>
    internal static bool NextStep(BotOwner her, Player main, out Hurt hurt, out Item item, out List<string> lacking)
    {
        lacking = new List<string>();
        foreach (var h in Hurts(main))
        {
            var with = Pick(her, main, h);
            if (with != null)
            {
                hurt = h;
                item = with;
                return true;
            }

            if (!lacking.Contains(h.What))
            {
                lacking.Add(h.What);
            }
        }

        hurt = default;
        item = null;
        return false;
    }

    /// <summary>For the menu: whether asking her to heal makes sense, and why not.</summary>
    internal static string HealRefusal()
    {
        if (!Ready(out var her, out var main))
        {
            return "she can't";
        }

        if (!Hurts(main).Any())
        {
            return "you're fine";
        }

        return NextStep(her, main, out _, out _, out _) ? null : "she has nothing for it";
    }

    /// <summary>Asked (key or menu) or by herself: she comes over and treats the player with her own meds.</summary>
    internal static void Heal(bool asked)
    {
        if (!Ready(out var her, out var main))
        {
            return;
        }

        if (Current != null)
        {
            if (Current.Kind == Kind.Heal)
            {
                return;
            }

            if (!asked)
            {
                return;
            }
        }

        var hurts = Hurts(main).ToList();
        if (hurts.Count == 0)
        {
            if (asked)
            {
                Say("You're fine. Nothing to patch.");
            }

            return;
        }

        if (!NextStep(her, main, out _, out _, out var lacking))
        {
            if (asked)
            {
                Say($"I've got nothing for {string.Join(", ", lacking)}.");
            }

            CompanionsPlugin.Log.LogInfo($"{Tag}: she can't treat you ({string.Join(", ", lacking)}): nothing in her kit for it.");
            return;
        }

        Current = new Order { Kind = Kind.Heal, Asked = asked, Since = Time.time, What = string.Join(", ", hurts.Select(h => h.What)) };
        Used.Clear();
        _effect = null;
        _lastStep = null;
        Voice(asked ? EPhraseTrigger.Roger : EPhraseTrigger.Cooperation);
        Say(asked ? "Coming. Hold still." : "Hold still, let me look at that.");
        CompanionsPlugin.Log.LogInfo($"{Tag}: she comes to patch you up ({(asked ? "asked" : "by herself")}): {Current.What}.");
    }

    /// <summary>
    /// Beside the player: one med at a time, as the game's own med effect on the player's limb, with her item (its
    /// charges come out of her kit, and a used-up item leaves it). True when she is done.
    /// </summary>
    internal static bool TreatStep(BotOwner her, Player main)
    {
        if (_effect != null)
        {
            if ((_effect.State == EEffectState.Added || _effect.State == EEffectState.Started) && Time.time - _effectFrom < StepAtMost)
            {
                return false;
            }

            _effect = null;
            _effectFrom = Time.time;
        }

        // Not over the player's own med (they are treating themselves), nor over the tail of hers
        if (main.ActiveHealthController.GetAllActiveEffects().Any(e => e is IMedEffect) && Time.time - _effectFrom < StepAtMost)
        {
            return false;
        }

        if (Used.Count >= StepsAtMost)
        {
            Say($"That's enough for now. Used {Join(Used)}.");
            CompanionsPlugin.Log.LogInfo($"{Tag}: she stops after {Used.Count} meds on you: {Join(Used)}.");
            return true;
        }

        if (!NextStep(her, main, out var hurt, out var item, out var lacking))
        {
            var left = Hurts(main).Any();
            Say(Used.Count == 0 ? (left ? $"I've got nothing for {string.Join(", ", lacking)}." : "You're fine.")
                : left ? $"That's what I can do. Used {Join(Used)}. Still {string.Join(", ", lacking)}."
                : $"Done. Used {Join(Used)}.");
            CompanionsPlugin.Log.LogInfo($"{Tag}: she has patched you up; used {Join(Used)}" + (left ? $"; nothing for {string.Join(", ", lacking)}" : "") + ".");
            return true;
        }

        // The same med on the same thing twice running: it didn't take (the game refused it quietly); don't loop on it
        var step = $"{item.Id}@{hurt.What}";
        if (step == _lastStep && !(item.GetItemComponent<MedKitComponent>() is { HpResourceRate: > 0f }) )
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: her {item.ShortName.Localized()} didn't take on {hurt.What}; she stops.");
            Say(Used.Count > 0 ? $"That's what I can do. Used {Join(Used)}." : "Can't do it here.");
            return true;
        }

        _lastStep = step;
        try
        {
            var name = item.ShortName.Localized();
            _effectFrom = Time.time;
            _effect = main.ActiveHealthController.DoMedEffect(item, hurt.Part);
            if (_effect == null)
            {
                CompanionsPlugin.Log.LogWarning($"{Tag}: the game wouldn't take her {name} for {hurt.What}.");
                Say("Can't do it here.");
                return true;
            }

            Used.Add(name);
            if (Used.Count == 1)
            {
                Voice(EPhraseTrigger.StartHeal);
            }

            CompanionsPlugin.Log.LogInfo($"{Tag}: she treats {hurt.What} with her {name}.");
            return false;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: treating you threw: {ex}");
            Say("Can't do it here.");
            return true;
        }
    }

    /// <summary>The player walked off or the fight came back: the med under way stops, as when you move your own.</summary>
    internal static void Interrupt(string why)
    {
        try
        {
            if (_effect is ActiveHealthController.Effect effect && (effect.State == EEffectState.Added || effect.State == EEffectState.Started))
            {
                effect.ForceResidue();
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't stop the med under way: {ex.Message}");
        }

        if (Current != null && Current.Kind == Kind.Heal)
        {
            Say(Used.Count > 0 ? $"Stopped. Used {Join(Used)}." : why);
        }

        Done(why);
    }

    private static string Join(IEnumerable<string> names) =>
        string.Join(", ", names.GroupBy(n => n).Select(g => g.Count() > 1 ? $"{g.Count()}× {g.Key}" : g.Key));

    // ---------- her bag ----------

    internal static string BagRefusal(float distance)
    {
        if (!Ready(out _, out _))
        {
            return "she can't";
        }

        return distance > BagReach ? "get closer" : null;
    }

    internal const float BagReach = 3f;

    /// <summary>Her gear as the game's loot screen, as a body's would be: take from it and give to it. She stands still meanwhile.</summary>
    internal static void OpenBag()
    {
        if (!Ready(out var her, out var main))
        {
            return;
        }

        var distance = Vector3.Distance(her.Position, main.Position);
        if (distance > BagReach)
        {
            Say("Come here first.");
            return;
        }

        try
        {
            var owner = main.GetComponent<GamePlayerOwner>();
            if (owner == null)
            {
                CompanionsPlugin.Log.LogWarning($"{Tag}: no player owner to open her bag with.");
                return;
            }

            Current = new Order { Kind = Kind.Bag, Asked = true, Since = Time.time };
            Voice(EPhraseTrigger.Roger);
            owner.ShowInventoryScreenLoot(her.GetPlayer.Inventory.Equipment, () => { });
            CompanionsPlugin.Log.LogInfo($"{Tag}: her bag is open to you.");
        }
        catch (Exception ex)
        {
            Current = null;
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't open her bag: {ex}");
        }
    }

    /// <summary>The loot screen is still up.</summary>
    internal static bool BagOpen()
    {
        if (!Singleton<CommonUI>.Instantiated)
        {
            return false;
        }

        var screen = Singleton<CommonUI>.Instance.InventoryScreen;
        return screen != null && screen.isActiveAndEnabled;
    }

    /// <summary>
    /// The gun in her hands (and what is on it) stays hers while her bag is open: taking it out from under her would
    /// leave her bot holding nothing it knows of.
    /// </summary>
    internal static bool InHerHands(ItemController controller, Item item)
    {
        if (Current?.Kind != Kind.Bag)
        {
            // Her own reloading and weapon swaps go through the same check: only while her bag is open to the player
            return false;
        }

        var her = Along.Bot?.GetPlayer;
        if (her == null || item == null || controller != her.InventoryController)
        {
            return false;
        }

        var hands = her.HandsController?.Item;
        if (hands == null)
        {
            return false;
        }

        for (var at = item; at != null; at = at.Parent?.Container?.ParentItem)
        {
            if (at == hands)
            {
                return true;
            }
        }

        return item is CompoundItem compound && compound.GetAllItems().Contains(hands);
    }

    // ---------- searching ----------

    internal const float SearchFrom = 35f;

    /// <summary>The key: the body or container the player is looking at (out to <see cref="SearchFrom"/> m).</summary>
    private static void SearchWhatYouLookAt(Player main)
    {
        LootableContainer container = main.InteractableObject as LootableContainer;
        Corpse body = main.InteractableObject as Corpse;
        if (container == null && body == null)
        {
            try
            {
                var ray = main.InteractionRay;
                foreach (var hit in Physics.RaycastAll(ray, SearchFrom, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
                {
                    if (hit.collider.GetComponentInParent<Player>() is { } someone && (someone == main || Along.IsHer(someone)))
                    {
                        continue;
                    }

                    container = hit.collider.GetComponentInParent<LootableContainer>();
                    body = hit.collider.GetComponentInParent<Corpse>();
                    break;
                }
            }
            catch (Exception ex)
            {
                CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't see what you point at: {ex.Message}");
            }
        }

        if (container != null)
        {
            Search(container, null);
        }
        else if (body != null)
        {
            Search(null, body);
        }
        else
        {
            Say("Search what? Look at a body or a container.");
        }
    }

    internal static string SearchRefusal(LootableContainer container, Corpse body)
    {
        if (!Ready(out _, out _))
        {
            return "she can't";
        }

        if (body != null && (Along.IsHerBody(body) || body.IsZombieCorpse))
        {
            return "no";
        }

        return container != null && container.DoorState == EDoorState.Locked ? "it's locked" : null;
    }

    /// <summary>A body or a container, from the menu or the key: she goes over, searches it, and keeps what is worth carrying.</summary>
    internal static void Search(LootableContainer container, Corpse body)
    {
        if (!Ready(out var her, out var main))
        {
            return;
        }

        var refusal = SearchRefusal(container, body);
        if (refusal == "it's locked")
        {
            Say("It's locked.");
            return;
        }

        if (refusal != null)
        {
            return;
        }

        var order = new Order { Kind = Kind.Search, Asked = true, Since = Time.time, Container = container, Body = body };
        order.What = container != null ? Localized(container.ItemOwner?.RootItem) ?? "the container" : "the body";
        if (Vector3.Distance(order.Where, main.Position) > SearchFrom)
        {
            Say("Too far. Get me closer.");
            return;
        }

        if (Current?.Kind == Kind.Heal)
        {
            Interrupt("search order");
        }

        Current = order;
        Voice(body != null ? EPhraseTrigger.LootBody : EPhraseTrigger.LootContainer);
        Say($"On it. Checking {order.What}.");
        CompanionsPlugin.Log.LogInfo($"{Tag}: she goes to search {order.What}, {Vector3.Distance(her.Position, order.Where):0.0} m from her.");
    }

    private static string Localized(Item item)
    {
        try
        {
            return item?.ShortName.Localized();
        }
        catch
        {
            return null;
        }
    }

    internal static Vector3 BodyPosition(Corpse body)
    {
        try
        {
            return body.TrackableTransform != null ? body.TrackableTransform.position : body.transform.position;
        }
        catch
        {
            return body.transform.position;
        }
    }

    /// <summary>Open a shut container the way a player does (the game's own interaction, played by her).</summary>
    internal static void OpenContainer(BotOwner her, LootableContainer container)
    {
        if (container == null || container.DoorState != EDoorState.Shut)
        {
            return;
        }

        try
        {
            her.GetPlayer.ExecuteInteraction(container, new InteractionResult(EInteractionType.Open));
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: she couldn't open {Current?.What} the usual way ({ex.Message}); she searches it shut.");
        }
    }

    /// <summary>What the search would turn up: loose things in the container's or the body's bags, by worth per cell.</summary>
    internal static List<Item> Candidates(Order order)
    {
        var found = new List<Item>();
        var root = order.Container != null ? order.Container.ItemOwner?.RootItem : order.Body?.ItemOwner?.RootItem;
        if (!(root is CompoundItem compound))
        {
            return found;
        }

        IEnumerable<CompoundItem> containers;
        if (root is InventoryEquipment equipment)
        {
            // A body: what is in its bags, not what it wears or holds
            containers = new[] { EquipmentSlot.Backpack, EquipmentSlot.TacticalVest, EquipmentSlot.Pockets }
                .Select(slot => equipment.GetSlot(slot).ContainedItem as CompoundItem).Where(c => c != null);
        }
        else
        {
            containers = new[] { compound };
        }

        foreach (var container in containers)
        {
            foreach (var grid in container.Grids)
            {
                foreach (var item in grid.Items)
                {
                    if (item.QuestItem || item.Template.QuestItem || item.GetItemComponent<DogtagComponent>() != null)
                    {
                        continue;
                    }

                    if (Worth(item) >= CompanionsPlugin.RaidLootWorth.Value)
                    {
                        found.Add(item);
                    }
                }
            }
        }

        return found.OrderByDescending(Worth).ToList();
    }

    /// <summary>Roughly what an item is worth per cell it takes up, from the game's own base price.</summary>
    internal static float Worth(Item item)
    {
        var size = item.CalculateCellSize();
        var cells = Mathf.Max(1, size.X * size.Y);
        return (float)item.Template.CreditsPrice * Mathf.Max(1, item.StackObjectsCount) / cells;
    }

    /// <summary>Everything worth carrying that fits goes into her bag (backpack, then rig, then pockets), the best first.</summary>
    internal static void Take(BotOwner her, Order order)
    {
        var candidates = Candidates(order);
        var controller = her.GetPlayer.InventoryController;
        var equipment = her.GetPlayer.Inventory.Equipment;
        var bags = new[] { EquipmentSlot.Backpack, EquipmentSlot.TacticalVest, EquipmentSlot.Pockets }
            .Select(slot => equipment.GetSlot(slot).ContainedItem as CompoundItem).Where(c => c != null).ToList();
        var taken = new List<string>();
        var full = false;
        foreach (var item in candidates.Take(12))
        {
            var placed = false;
            foreach (var bag in bags)
            {
                foreach (var grid in bag.Grids)
                {
                    var address = grid.FindLocationForItem(item);
                    if (address == null)
                    {
                        continue;
                    }

                    var move = ItemManipulator.Move(item, address, controller, false);
                    if (move.Failed)
                    {
                        continue;
                    }

                    controller.TryRunNetworkTransaction(move);
                    placed = true;
                    break;
                }

                if (placed)
                {
                    break;
                }
            }

            if (placed)
            {
                taken.Add(item.StackObjectsCount > 1 ? $"{item.ShortName.Localized()} ({item.StackObjectsCount})" : item.ShortName.Localized());
            }
            else
            {
                full = true;
            }
        }

        if (taken.Count == 0)
        {
            Voice(EPhraseTrigger.LootNothing);
            Say(full ? "No room in my bag." : "Nothing worth carrying.");
        }
        else
        {
            Voice(EPhraseTrigger.LootGeneric);
            Say($"Took {string.Join(", ", taken)}." + (full ? " My bag's full." : ""));
        }

        CompanionsPlugin.Log.LogInfo($"{Tag}: she searched {order.What}: {candidates.Count} thing(s) worth it, took {taken.Count}" + (taken.Count > 0 ? $" ({string.Join(", ", taken)})" : "") + (full ? ", bag full" : "") + ".");
    }

    // ---------- the menu on her ----------

    /// <summary>The interaction menu when the player looks at her up close: heal me, open your bag.</summary>
    internal static AvailableInteractionState MenuOnHer(Player main)
    {
        if (!Ready(out var her, out _))
        {
            return null;
        }

        var distance = Vector3.Distance(her.Position, main.Position);
        if (distance > BagReach)
        {
            return null;
        }

        if (!_menuLogged)
        {
            _menuLogged = true;
            CompanionsPlugin.Log.LogInfo($"{Tag}: you looked at her: her menu is shown.");
        }

        var heal = HealRefusal();
        var bag = BagRefusal(distance);
        var state = new AvailableInteractionState();
        state.Actions.Add(new InteractionAction
        {
            Name = heal == null ? "Heal me" : $"Heal me ({heal})",
            Disabled = heal != null || Current?.Kind == Kind.Heal,
            Action = () => Heal(asked: true),
        });
        state.Actions.Add(new InteractionAction
        {
            Name = bag == null ? $"Open {Along.Name}'s bag" : $"Open {Along.Name}'s bag ({bag})",
            Disabled = bag != null,
            Action = OpenBag,
        });
        return state;
    }
}
