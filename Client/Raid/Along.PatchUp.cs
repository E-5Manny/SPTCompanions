using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Comfort.Common;
using DrakiaXYZ.BigBrain.Brains;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using SPTCompanions.Client.Net;
using UnityEngine;
using UnityEngine.AI;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Patching her up where she fell: a med kit spent, her body taken away, and her bot made again on that spot with what
/// was left on her. Making it goes the way she came in (<see cref="Come"/>), a step a frame, nothing awaited.
/// </summary>
internal static partial class Along
{
    // A med kit this big or bigger, and what it takes out of it; what her limbs come back to, at least
    private const int KitAtLeast = 100;
    private const float KitCost = 150f;
    private const float PatchedTo = 0.35f;

    /// <summary>She lies where she fell until then.</summary>
    internal static float RecoverUntil { get; private set; }

    /// <summary>Being patched up: her body is gone and her bot isn't made yet.</summary>
    internal static bool Reviving => _reviving;

    internal static bool IsHerBody(LootItem body) => body != null && _corpse != null && body.Pointer == _corpse.Pointer;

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
        foreach (var item in Il.Under(main?.Inventory?.Equipment))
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

    /// <summary>From "Patch her up" on her body.</summary>
    internal static void PatchUp(Player main)
    {
        if (_reviving || _corpse == null || _down == null || _answer == null || main == null)
        {
            return;
        }

        var kitItem = FindKit(main);
        if (kitItem == null)
        {
            EFT.Communications.NotificationManager.DisplayWarningNotification($"You need a med kit to patch {_name} up.");
            return;
        }

        try
        {
            var corpse = _corpse;
            var items = Flat(corpse.ItemOwner.RootItem);
            // What the player took off her stays theirs: if she can't be brought back, this is what her report says
            _down.Items = items;
            var profile = PatchedProfile(items);
            var where = Ground(corpse._pelvis != null ? corpse._pelvis.position : corpse.transform.position);

            // Nothing is spent or taken away before her new self could be read
            Spend(main, kitItem);
            CompanionsPlugin.Log.LogInfo($"{Tag}: you patch {_name} up; {items.Count} item(s) still on her.");
            EFT.Communications.NotificationManager.DisplayMessageNotification($"You patch {_name} up.");
            try
            {
                corpse.Ragdoll?.ClearWeapon();
            }
            catch (Exception ex)
            {
                CompanionsPlugin.Log.LogInfo($"{Tag}: couldn't clear the weapon off her body: {ex.Message}");
            }

            // The game puts a body on the dead player's own object and, once the body is taken away, sends that
            // object back to its pool with the body still on it. Her new bot is built from the pool, often on that
            // same object, and the crosshair then found "a body" on her living self (SEARCH, and no menu of hers).
            _corpse = null;
            _world.DestroyLoot(corpse.Cast<IKillable>());
            if (corpse != null)
            {
                UnityEngine.Object.DestroyImmediate(corpse);
            }

            _reviving = true;
            _backAt = where;
            _profile = profile;
            Load("patching her up");
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"{Tag}: couldn't get her back up: {ex}");
            StaysDown();
        }
    }

    /// <summary>Patching her up went wrong: she is down for this raid after all, and her report says what she had on her.</summary>
    private static void StaysDown()
    {
        _reviving = false;
        _backAt = null;
        Bot = null;
        Go(Step.In);
        EFT.Communications.NotificationManager.DisplayWarningNotification($"{_name} can't go on. She'll get herself home once the raid is over.");
    }

    /// <summary>From <see cref="Spawned"/>: her new bot is there, where she fell.</summary>
    private static void BackUp(BotOwner bot)
    {
        NoOldBody(bot);
        _reviving = false;
        _backAt = null;
        _down = null;
        _deadSince = -1f;
        _limbsKnown = false;
        RecoverUntil = Time.time + 5f;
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
    private static Profile PatchedProfile(JsonArray items)
    {
        var json = _answer.DeepClone().AsObject();
        json["_id"] = MongoID.Generate().ToString();

        var inventory = json["Inventory"].AsObject();
        var old = inventory["items"].AsArray();
        var under = new HashSet<string> { (string)inventory["equipment"] };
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

        var kept = new JsonArray();
        foreach (var item in old.Where(item => !under.Contains((string)item["_id"])).Concat(items))
        {
            kept.Add(item.DeepClone());
        }

        inventory["items"] = kept;
        inventory["fastPanel"] = new JsonObject();

        if (json["Health"]?["BodyParts"] is JsonObject parts)
        {
            foreach (var limb in _down.Limbs)
            {
                if (parts[limb.Part]?["Health"] is JsonObject health)
                {
                    health["Current"] = Math.Round(Math.Max(limb.Current, limb.Max * PatchedTo));
                }
            }
        }

        return new Profile(json.ToJsonString().ParseJsonTo<ProfileDescriptor>());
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
        Sain.Release(BotOwner);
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
