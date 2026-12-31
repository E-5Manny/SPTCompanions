using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using SPTCompanions.Client.Net;
using UnityEngine;
using UnityEngine.AI;

namespace SPTCompanions.Client.Raid;

/// <summary>Patching her up where she fell. As written for SPT 4.1, not in the build yet (see the project file).</summary>
internal static partial class Along
{
    /// <summary>
    /// A player object taken from the game's pool can still carry the body of whoever had it last (the game
    /// sends a body's object back to the pool with the body on it). On her, that body would answer the
    /// crosshair in her place: anything of the kind on her new object goes.
    /// </summary>
    private static void NoOldBody(BotOwner bot)
    {
        try
        {
            var player = bot.GetPlayer;
            if (player == null)
            {
                return;
            }

            var removed = 0;
            foreach (var stale in player.GetComponentsInParent<InteractableObject>(true))
            {
                UnityEngine.Object.DestroyImmediate(stale);
                removed++;
            }

            foreach (var stale in player.GetComponentsInChildren<Corpse>(true))
            {
                UnityEngine.Object.DestroyImmediate(stale);
                removed++;
            }

            if (removed > 0)
            {
                CompanionsPlugin.Log.LogInfo($"{Tag}: her new body came with an old corpse's loot on it ({removed}); removed.");
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't check her new body for an old corpse: {ex.Message}");
        }
    }

    /// <summary>The med kit the player would use on her: one with enough left for her, else the fullest one.</summary>
    internal static Item FindKit(Player main)
    {
        Item best = null;
        float bestLeft = 0f;
        foreach (var item in main?.Inventory?.Equipment?.GetAllItems() ?? Enumerable.Empty<Item>())
        {
            var kit = item.GetItemComponent<MedKitComponent>();
            if (kit == null || kit.MaxHpResource < KitAtLeast || kit.HpResource < 1f)
            {
                continue;
            }

            // Prefer the emptiest kit that still covers her, so a fresh one isn't opened for nothing
            var covers = kit.HpResource >= KitCost;
            var bestCovers = bestLeft >= KitCost;
            if (best == null || (covers && (!bestCovers || kit.HpResource < bestLeft)) || (!covers && !bestCovers && kit.HpResource > bestLeft))
            {
                best = item;
                bestLeft = kit.HpResource;
            }
        }

        return best;
    }

    /// <summary>From "Patch her up" on her body: a med kit spent, her body taken away, and she is brought back in where she lay.</summary>
    internal static async void PatchUp(Player main)
    {
        if (_reviving || _corpse == null || main == null)
        {
            return;
        }

        var kitItem = FindKit(main);
        if (kitItem == null)
        {
            EFT.Communications.NotificationManager.DisplayWarningNotification($"You need a med kit to patch {_name} up.");
            return;
        }

        var raid = _raid;
        var world = Singleton<GameWorld>.Instance;
        _reviving = true;
        try
        {
            Spend(main, kitItem);
            var corpse = _corpse;
            var equipment = corpse.ItemOwner.RootItem;
            var items = JArray.Parse(Singleton<ItemFactory>.Instance.TreeToFlatItems(equipment).ToJson());
            var json = PatchedProfile(items);
            var where = Ground(BodyPosition(corpse));
            CompanionsPlugin.Log.LogInfo($"{Tag}: you patch {_name} up; {items.Count} item(s) still on her.");
            EFT.Communications.NotificationManager.DisplayMessageNotification($"You patch {_name} up.");

            // Her body goes: she gets up from where it lay, with what was left on it
            try
            {
                corpse.Ragdoll?.ClearWeapon();
            }
            catch (Exception ex)
            {
                Trace($"couldn't clear the weapon off her body: {ex.Message}");
            }

            // The game puts a body on the dead player's own object and, once the body is taken away, sends that
            // object back to its pool with the body still on it. Her new bot is built from the pool, often on that
            // same object, and the crosshair then found "a body" on her living self (SEARCH, and no menu of hers).
            world.DestroyLoot(corpse);
            UnityEngine.Object.DestroyImmediate(corpse);
            _corpse = null;
            _down = null;
            await Bring(world, main, json, where, raid, true);
        }
        catch (Exception ex)
        {
            // With no body and no bot the raid's end reports nothing, and her kit comes home as it left
            CompanionsPlugin.Log.LogError($"{Tag}: couldn't get her back up: {ex}");
        }
        finally
        {
            _reviving = false;
        }
    }

    /// <summary>What patching her up takes out of the kit: up to <see cref="KitCost"/> points, the kit gone when it runs out.</summary>
    private static void Spend(Player main, Item item)
    {
        var kit = item.GetItemComponent<MedKitComponent>();
        var cost = Mathf.Min(kit.HpResource, KitCost);
        kit.HpResource -= cost;
        if (kit.HpResource >= 1f)
        {
            return;
        }

        var controller = main.InventoryController;
        controller.TryRunNetworkTransaction(ItemManipulator.Remove(item, controller, true));
    }

    /// <summary>Her bot's profile again, with a new id, what was left on her body, and her limbs patched to a little over a third.</summary>
    private static JObject PatchedProfile(JArray items)
    {
        var json = (JObject)_profile.DeepClone();
        json["_id"] = MongoID.Generate().ToString();

        var inventory = (JObject)json["Inventory"];
        var equipmentId = (string)inventory["equipment"];
        var old = (JArray)inventory["items"];
        var under = new HashSet<string> { equipmentId };
        bool grew;
        do
        {
            grew = false;
            foreach (var item in old)
            {
                var parent = (string)item["parentId"];
                if (parent != null && under.Contains(parent) && under.Add((string)item["_id"]))
                {
                    grew = true;
                }
            }
        }
        while (grew);

        var kept = new JArray(old.Where(item => !under.Contains((string)item["_id"])));
        foreach (var item in items)
        {
            kept.Add(item);
        }

        inventory["items"] = kept;
        inventory["fastPanel"] = new JObject();

        if (json["Health"]?["BodyParts"] is JObject parts && _down != null)
        {
            foreach (var limb in _down.Limbs)
            {
                if (parts[limb.Part]?["Health"] is JObject health)
                {
                    health["Current"] = Math.Round(Math.Max(limb.Current, limb.Max * PatchedTo));
                }
            }
        }

        return json;
    }

    private static Vector3 BodyPosition(Corpse corpse)
    {
        if (PelvisField?.GetValue(corpse) is Transform pelvis && pelvis != null)
        {
            return pelvis.position;
        }

        return corpse.transform.position;
    }

    private static Vector3 Ground(Vector3 at) => NavMesh.SamplePosition(at, out var hit, 2.5f, NavMesh.AllAreas) ? hit.position : at;
}

/// <summary>Just patched up: she lies where she fell for a few seconds before anything else (above every SAIN layer).</summary>
internal class RecoverLayer : CustomLayer
{
    public RecoverLayer(BotOwner botOwner, int priority)
        : base(botOwner, priority)
    {
    }

    public override string GetName() => "RheaGettingUp";

    public override bool IsActive() => Along.IsHer(BotOwner) && Time.time < Along.RecoverUntil;

    public override Action GetNextAction() => new Action(typeof(RecoverLogic), "getting up");

    public override bool IsCurrentActionEnding() => false;
}

/// <summary>Prone, still, looking at the player; up again when it ends.</summary>
internal class RecoverLogic : CustomLogic
{
    public RecoverLogic(BotOwner botOwner)
        : base(botOwner)
    {
    }

    public override void Start()
    {
        Along.Trace("she lies there a moment");
        try
        {
            BotOwner.BotLay.IsLay = true;
        }
        catch (Exception ex)
        {
            Along.Trace($"couldn't lay her down: {ex.Message}");
        }
    }

    public override void Stop()
    {
        Along.Trace("she gets up");
        try
        {
            BotOwner.BotLay.IsLay = false;
        }
        catch (Exception ex)
        {
            Along.Trace($"couldn't get her up: {ex.Message}");
        }
    }

    public override void Update(CustomLayer.ActionData data)
    {
        SoftHooks.ReleaseSain(BotOwner);
        if (BotOwner.Mover.HasPathAndNoComplete)
        {
            BotOwner.Mover.Stop();
        }

        BotOwner.Sprint(false);
        var main = Along.Main;
        if (main != null)
        {
            BotOwner.Steering.LookToPoint(main.Position + Vector3.up * 1.4f);
        }
    }
}
