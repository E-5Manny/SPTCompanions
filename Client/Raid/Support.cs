using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using Diz.LanguageExtensions;
using EFT;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using SPTushonka.Reflection.Il2Cpp;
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
        Pickup,
        Stim,
        Treat,
        Talk,
    }

    /// <summary>An order she is carrying out, or null.</summary>
    internal sealed class Order
    {
        internal Kind Kind;
        internal bool Asked;
        internal float Since;
        internal LootableContainer Container;
        internal Corpse Body;
        internal LootItem Loose;
        internal Item Stim;
        internal string What;

        /// <summary>The bit of it the player saw as they gave the order (see <see cref="Reach"/>).</summary>
        internal Vector3 Seen;

        internal Vector3 Where => Container != null ? Container.transform.position : Body != null ? BodyPosition(Body)
            : Loose != null ? Loose.transform.position : default;

        internal bool Gone => Kind == Kind.Pickup ? Loose == null || Loose.Item == null || Loose.Item.Parent?.GetOwnerOrNull() is not { } owner || !owner.Same(Loose.ItemOwner)
            : Container == null && Body == null;
    }

    internal static Order Current { get; private set; }

    // Healing: a step is one med on one limb, as the game's own med effect, on the player, with her item
    private static IHealthEffect _effect;
    private static float _effectFrom;
    private const float StepAtMost = 20f;
    private const int StepsAtMost = 16;
    private static string _lastStep;
    private static readonly List<string> Used = new List<string>();

    // Treating her (the player's order): her own meds first, then the player's; her wounds only under 90% (her limbs
    // are 750, a scratch would use up every kit)
    private const float HerWoundsBelow = 0.9f;
    private static int _yoursUsed;

    /// <summary>A treatment under way: her on the player (Heal, Stim) or the player on her (Treat).</summary>
    internal static bool Treating => Current != null && (Current.Kind == Kind.Heal || Current.Kind == Kind.Stim || Current.Kind == Kind.Treat);

    // What the panel and the step lines show: the step under way, how long its med takes, what is left
    private static string _stepWhat;
    private static float _stepTakes;
    private static List<string> _stepsLeft = new List<string>();

    // Injectors: a stim is never used twice on the same hurt, and the last-resort healing stim once per treatment
    private static readonly HashSet<string> StimTried = new HashSet<string>();

    // A limb's wounds for as long as it helps: the limb's health before the last med on it, and whether the one before
    // that had done nothing (a drain like poison would have her top it up for ever). Only of the treatment under way:
    // counts left over from the player's own leg once had the game's wheel say there was nothing for hers.
    private static readonly Dictionary<EBodyPart, (float Before, bool Useless)> WoundsDone = new Dictionary<EBodyPart, (float, bool)>();
    private const float Helped = 3f;

    // The game takes no med from somebody whose hands are busy (a gun going away, a magazine going in), and says so
    // the same way as for a med that doesn't fit: such a moment is waited out, this long at most
    private const float HandsWait = 3f;
    private static float _handsBusyFrom = -1f;

    // How long she waits for an antidote to clear the poison before she moves on to wounds
    private static float _antidoteAt = -100f;
    private const float AntidoteWait = 10f;
    private static bool _healStimGiven;
    private static bool _stimGiven;
    private const float LastResortBelow = 0.5f;

    // She is beside the player (not walking over): the panel says so, and her gun is away
    internal static bool Arrived;
    private static bool _handsAway;
    private static float _gunBackFrom;
    private static float _nextGunBack;
    private static int _gunBackTries;
    private static bool _gunLow;
    private static float _gestureUntil;

    // The key's stim picker: her injectors, the one picked, and until when it stays up
    private static readonly List<Item> Picker = new List<Item>();
    private static int _picked;
    private static float _pickerUntil;
    private const float PickerFor = 6f;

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
        _moreFor = null;
        Used.Clear();
        Forget();
        _antidoteAt = -100f;
        Picker.Clear();
        _pickerUntil = 0f;
        Arrived = false;
        _handsAway = false;
        _gunBackFrom = 0f;
        _gunLow = false;
        _gestureUntil = 0f;
        _stepWhat = null;
        RefusalLogged.Clear();
        HealPanel.Hide();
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

        HealMore();
        HandsBack();
        Patrol(Along.Bot, false);
        Gesture(false);
        Forget();
        Current = null;
        _effect = null;
        _stepWhat = null;
        Arrived = false;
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

            HealPanel.Hide();
            return;
        }

        if (_gunLow && Current?.Kind != Kind.Talk)
        {
            // Another order took over from the talk
            Patrol(her, false);
        }

        Keys(main);
        Watch(main);
        if (Current == null && CompanionsPlugin.RaidAutoHeal.Value && Time.time >= _nextAuto && Quiet(her, main))
        {
            // Twice a second is plenty for a look at the player's wounds
            _nextAuto = Time.time + 0.5f;
            if (WorthHealing(main))
            {
                _nextAuto = Time.time + AutoAgain;
                Heal(asked: false);
            }
        }

        GunBack(her);

        if (_gestureUntil > 0f && Time.time >= _gestureUntil)
        {
            Gesture(false);
        }

        ShowPanel(her);
    }

    /// <summary>What the panel shows this frame: the stim picker, her treatment, or nothing.</summary>
    private static void ShowPanel(BotOwner her)
    {
        if (!CompanionsPlugin.RaidHealPanel.Value || BagOpen())
        {
            HealPanel.Hide();
            return;
        }

        if (Time.time < _pickerUntil && Picker.Count > 0)
        {
            var lines = Picker.Select((item, i) => (i == _picked ? "<color=#C5B48A>› " : "<color=#8C897D>  ") + $"{Localized(item)}</color>").ToList();
            HealPanel.Show($"{Along.Name.ToUpperInvariant()}'S INJECTORS",
                string.Join("\n", lines),
                -1f,
                $"[{CompanionsPlugin.RaidStimKey.Value}] next   ·   [{CompanionsPlugin.RaidHealKey.Value}] inject it");
            return;
        }

        if (!Treating)
        {
            HealPanel.Hide();
            return;
        }

        var onHer = Current.Kind == Kind.Treat;
        var title = onHer ? $"TREATING {Along.Name.ToUpperInvariant()}" : $"{Along.Name.ToUpperInvariant()} IS TREATING YOU";
        if (!Arrived)
        {
            HealPanel.Show(title, onHer ? "Coming over." : "On my way.", -1f, Current.Kind == Kind.Stim ? $"Injecting: {Current.What}" : Current.What);
            return;
        }

        var progress = -1f;
        if (_effect != null && _stepTakes > 0.1f)
        {
            progress = Mathf.Clamp01((Time.time - _effectFrom) / _stepTakes);
        }

        var next = _stepsLeft.Count > 0 ? "Next: " + string.Join(", ", _stepsLeft.Take(4)) + (_stepsLeft.Count > 4 ? ", ..." : "") : "";
        var count = Current.Kind != Kind.Stim && Used.Count > 0 ? $"Step {Used.Count}" + (next.Length > 0 ? "   ·   " : "") : "";
        HealPanel.Show(title, _stepWhat ?? "Having a look.", progress, count + next);
    }

    private static void Keys(Player main)
    {
        // Not while a screen (her bag, the player's inventory) or the chat takes the keyboard
        if (BagOpen())
        {
            return;
        }

        if (Time.time < _pickerUntil && Picker.Count > 0)
        {
            // The stim picker is up: its key moves down the list, the heal key gives the one picked
            if (CompanionsPlugin.RaidStimKey.Value.IsDown())
            {
                _picked = (_picked + 1) % Picker.Count;
                _pickerUntil = Time.time + PickerFor;
            }
            else if (CompanionsPlugin.RaidHealKey.Value.IsDown())
            {
                var item = Picker[_picked];
                _pickerUntil = 0f;
                Picker.Clear();
                StimMe(item);
            }

            return;
        }

        if (CompanionsPlugin.RaidStimKey.Value.IsDown())
        {
            OpenPicker();
        }
        else if (CompanionsPlugin.RaidHealKey.Value.IsDown())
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
    internal static IEnumerable<Hurt> Hurts(Player main, float woundsBelow = 1f)
    {
        var health = main.ActiveHealthController;
        if (health == null)
        {
            yield break;
        }

        var effects = health.GetAllActiveEffects().ToManagedList().ToList();
        foreach (var part in Limbs)
        {
            if (effects.Any(e => e.BodyPart == part && e.Is<IHeavyBleeding>()))
            {
                yield return new Hurt { Part = part, Effect = EDamageEffectType.HeavyBleeding, What = $"heavy bleeding ({Name(part)})" };
            }
        }

        foreach (var part in Limbs)
        {
            if (effects.Any(e => e.BodyPart == part && e.Is<ILightBleeding>()))
            {
                yield return new Hurt { Part = part, Effect = EDamageEffectType.LightBleeding, What = $"bleeding ({Name(part)})" };
            }
        }

        // Poison sits on the stomach, wherever it came in; right after the bleeds, because it drains everything
        if (effects.Any(e => e.Is<ILethalIntoxication>()))
        {
            yield return new Hurt { Part = EBodyPart.Stomach, Effect = EDamageEffectType.LethalIntoxication, What = "poison" };
        }
        else if (effects.Any(e => e.Is<IIntoxication>()))
        {
            yield return new Hurt { Part = EBodyPart.Stomach, Effect = EDamageEffectType.Intoxication, What = "poison" };
        }

        foreach (var part in Limbs)
        {
            if (effects.Any(e => e.BodyPart == part && e.Is<IFracture>()))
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
            if (!health.IsBodyPartDestroyed(part) && value.Maximum - value.Current >= 1f && value.Current < woundsBelow * value.Maximum)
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
        Il.Under(her.GetPlayer.Inventory.Equipment).Where(i => (i.Is<MedKit>() || i.Is<Medical>() || i.Is<Stimulator>()) && i.GetItemComponent<HealthEffectsComponent>() != null);

    /// <summary>The player's meds, for treating her once hers run out: what they carry, not their secure container.</summary>
    private static IEnumerable<Item> PlayerMeds(Player main)
    {
        var secure = main.Inventory.Equipment.GetSlot(EquipmentSlot.SecuredContainer).ContainedItem;
        return Il.Under(main.Inventory.Equipment).Where(i => (i.Is<MedKit>() || i.Is<Medical>() || i.Is<Stimulator>())
            && i.GetItemComponent<HealthEffectsComponent>() != null
            && (secure == null || !i.GetAllParentItems().ToManagedList().Any(at => at.Same(secure))));
    }

    /// <summary>Her injectors, one of each kind, for the "Stim me" order.</summary>
    internal static List<Item> Stims(BotOwner her) =>
        Il.Under(her.GetPlayer.Inventory.Equipment).Where(i => i.Is<Stimulator>() && i.GetItemComponent<HealthEffectsComponent>() != null)
            .GroupBy(i => i.StringTemplateId).Select(g => g.First()).ToList();

    // Hurts a stim may be used on, when nothing else she carries covers them
    private static readonly HashSet<EDamageEffectType> StimHurts = new HashSet<EDamageEffectType>
    {
        EDamageEffectType.Intoxication, EDamageEffectType.LethalIntoxication, EDamageEffectType.HeavyBleeding, EDamageEffectType.LightBleeding,
    };

    // A healing stim when the game's buff table can't be read: Propital, eTG-c, PNB, Adrenaline
    private static readonly string[] HealingStimsKnown =
    {
        "5c0e530286f7747fa1419862", "5c0e534186f7747fa1419867", "637b6179104668754b72f8f5", "5c10c8fd86f7743d7d706df3",
    };

    /// <summary>
    /// How much a stim heals: the health its buffs regenerate (rate times duration), from the game's buff table; 0 for
    /// a stim that doesn't heal or that also drains health (Obdolbos, M.U.L.E.).
    /// </summary>
    private static float Heals(Item stim)
    {
        try
        {
            var name = stim.GetItemComponent<HealthEffectsComponent>()?.StimulatorBuffs;
            var table = Singleton<GlobalConfiguration>.Instance?.Health?.Effects?.Stimulator?.Buffs;
            if (table != null && !string.IsNullOrEmpty(name) && table.TryGetValue(name, out var buffs))
            {
                var rates = buffs.Where(b => b.BuffType == EStimulatorBuffType.HealthRate).ToList();
                return rates.Count == 0 || rates.Any(b => b.Value <= 0f) ? 0f : rates.Sum(b => b.Value * Mathf.Max(1f, b.Duration));
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: couldn't read the stim buff table ({ex.Message}); she goes by the usual healing stims.");
        }

        return HealingStimsKnown.Contains(stim.StringTemplateId) ? 1f : 0f;
    }

    // A med kit on her heals the share of the limb it would heal on anybody: her limbs hold many times an ordinary
    // one's health (runs.json, limbHealth), and a kit's use gives as much as ever, so it hardly showed on her
    private static ActiveHealthController _moreFor;
    private static EBodyPart _morePart;
    private static float _moreFrom;

    /// <summary>What a limb holds on anybody else.</summary>
    private static float Ordinary(EBodyPart part) => part switch
    {
        EBodyPart.Head => 35f,
        EBodyPart.Chest => 85f,
        EBodyPart.Stomach => 70f,
        EBodyPart.LeftArm or EBodyPart.RightArm => 60f,
        _ => 65f,
    };

    /// <summary>The med on her is over, or was stopped: what it healed counts for as much of the limb as on anybody. No more of the med is used.</summary>
    private static void HealMore()
    {
        var health = _moreFor;
        _moreFor = null;
        if (health == null)
        {
            return;
        }

        try
        {
            var limb = health.GetBodyPartHealth(_morePart);
            var healed = limb.Current - _moreFrom;
            var more = Mathf.Min(healed * (limb.Maximum / Ordinary(_morePart) - 1f), limb.Maximum - limb.Current);
            if (!health.IsAlive || health.IsBodyPartDestroyed(_morePart) || healed <= 0f || more <= 0f)
            {
                return;
            }

            health.ChangeHealth(_morePart, more, DamageHelper.MedKitUse);
            CompanionsPlugin.Log.LogInfo($"{Tag}: it healed {healed:0} of her {Name(_morePart)}, made {healed + more:0} "
                + $"({health.GetBodyPartHealth(_morePart).Current:0}/{limb.Maximum:0} now).");
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't have the med heal more on her: {ex.Message}");
        }
    }

    /// <summary>What a treatment remembers of its own steps; nothing of it may reach the next one.</summary>
    private static void Forget()
    {
        StimTried.Clear();
        WoundsDone.Clear();
        _handsBusyFrom = -1f;
    }

    /// <summary>For the log, when nothing goes on a hurt: the meds there are, what is left in them, and the game's word on each.</summary>
    internal static string WhyNot(bool forHer)
    {
        try
        {
            if (!Ready(out var her, out var main))
            {
                return "";
            }

            var health = (forHer ? her.GetPlayer : main).ActiveHealthController;
            var lines = new List<string>();
            foreach (var (whose, meds) in forHer ? new[] { ("her", Meds(her)), ("your", PlayerMeds(main)) } : new[] { ("her", Meds(her)) })
            {
                lines.AddRange(meds.Take(12).Select(m => $"{whose} {m.ShortName.Localized()} {m.GetItemComponent<MedKitComponent>()?.HpResource ?? 0f:0} ("
                    + $"{health.ReadyToApplyItem(m)?.Error ?? "ready"})"));
            }

            return lines.Count == 0 ? "no meds found" : string.Join(", ", lines);
        }
        catch (Exception ex)
        {
            return $"unknown ({ex.Message})";
        }
    }

    /// <summary>Whether their hands are in the middle of something, which has the game refuse every med on them.</summary>
    private static bool HandsBusy(ActiveHealthController health)
    {
        try
        {
            return health.Player.InventoryController.HasAnyHandsAction();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Where a med goes on the player: the limb itself, or for a stim wherever the game takes it.</summary>
    private static bool ApplyTo(ActiveHealthController health, Item item, EBodyPart want, out EBodyPart part)
    {
        part = want;
        try
        {
            // An injector goes in where the game takes one: the head comes first, as it did on 4.1
            foreach (var at in item.Is<Stimulator>()
                         ? new[] { EBodyPart.Head, want, EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.Chest }
                         : new[] { want })
            {
                if (health.CanApplyItem(item, at))
                {
                    part = at;
                    return true;
                }
            }

            // Busy hands are no reason not to: whether the med fits the limb is asked without them
            if (HandsBusy(health))
            {
                return item.Is<Stimulator>() || health.CanApplyToBodyPart(item.GetItemComponent<HealthEffectsComponent>(),
                    item.GetItemComponent<MedKitComponent>(), want, health.GetItemResourceUsageMultiplier(item));
            }
        }
        catch
        {
            // The game refused to say: not this item
        }

        return false;
    }

    /// <summary>
    /// Whether a stim cures this: listed in its damage effects (Perfotoran, Zagustin), or by a buff the game gives it
    /// (the xTG-12 cures poison only through its "Antidote" buff; "RemoveAllBloodLosses" stops every bleed).
    /// </summary>
    private static bool Cures(Item stim, HealthEffectsComponent effects, EDamageEffectType hurt)
    {
        if (effects.DamageEffects.ContainsKey(hurt))
        {
            return true;
        }

        var want = hurt switch
        {
            EDamageEffectType.Intoxication or EDamageEffectType.LethalIntoxication => EStimulatorBuffType.Antidote,
            EDamageEffectType.HeavyBleeding or EDamageEffectType.LightBleeding => EStimulatorBuffType.RemoveAllBloodLosses,
            _ => (EStimulatorBuffType?)null,
        };
        if (want == null)
        {
            return false;
        }

        try
        {
            var table = Singleton<GlobalConfiguration>.Instance?.Health?.Effects?.Stimulator?.Buffs;
            return table != null && !string.IsNullOrEmpty(effects.StimulatorBuffs) && table.TryGetValue(effects.StimulatorBuffs, out var buffs)
                && buffs.Any(b => b.BuffType == want.Value);
        }
        catch
        {
            return want == EStimulatorBuffType.Antidote && stim.StringTemplateId == AntidoteId;
        }
    }

    private const string AntidoteId = "5fca138c2a7b221b2852a5c6";

    /// <summary>What she would use on this: a dedicated item before a med kit, the least used up first.</summary>
    private static Item Pick(IEnumerable<Item> meds, Player main, Hurt hurt, out EBodyPart applyTo)
    {
        var health = main.ActiveHealthController;
        Item best = null;
        var bestScore = float.MaxValue;
        applyTo = hurt.Part;
        foreach (var item in meds)
        {
            var effects = item.GetItemComponent<HealthEffectsComponent>();
            var kit = item.GetItemComponent<MedKitComponent>();
            if (item.Is<Stimulator>())
            {
                // Only for poison or a bleed she has nothing else for, once per hurt, and only if the player allows it
                if (!CompanionsPlugin.RaidStims.Value || hurt.Effect is not { } stimFor || !StimHurts.Contains(stimFor)
                    || !Cures(item, effects, stimFor) || StimTried.Contains(hurt.What))
                {
                    continue;
                }

                if (ApplyTo(health, item, hurt.Part, out var stimPart) && 100000f < bestScore)
                {
                    best = item;
                    bestScore = 100000f;
                    applyTo = stimPart;
                }

                continue;
            }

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

            if (!ApplyTo(health, item, hurt.Part, out var part))
            {
                continue;
            }

            if (score < bestScore)
            {
                best = item;
                bestScore = score;
                applyTo = part;
            }
        }

        return best;
    }

    /// <summary>The next thing she can treat, with what, or nothing. <paramref name="lacking"/>: what she has nothing for.</summary>
    internal static bool NextStep(BotOwner her, Player main, out Hurt hurt, out Item item, out List<string> lacking) =>
        NextStep(her, main, false, out hurt, out item, out _, out lacking, out _);

    /// <summary>
    /// The next thing to treat and with what. On the player (<paramref name="forHer"/> false): her meds. On her: her
    /// own meds first, then the player's (<paramref name="yours"/>).
    /// </summary>
    private static bool NextStep(BotOwner her, Player main, bool forHer, out Hurt hurt, out Item item, out EBodyPart applyTo, out List<string> lacking, out bool yours)
    {
        lacking = new List<string>();
        applyTo = default;
        yours = false;
        var poisoned = false;
        var patient = forHer ? her.GetPlayer : main;
        foreach (var h in Hurts(patient, forHer ? HerWoundsBelow : 1f))
        {
            if (h.Effect == null && (poisoned || WoundsDone.TryGetValue(h.Part, out var last) && last.Useless
                    && patient.ActiveHealthController.GetBodyPartHealth(h.Part).Current < last.Before + Helped))
            {
                // Health topped up while poison drains it, or meds that do nothing for the limb: it never ends, so not now
                if (!lacking.Contains(h.What))
                {
                    lacking.Add(h.What);
                }

                continue;
            }

            var with = Pick(Meds(her), patient, h, out var part);
            var theirs = false;
            if (with == null && forHer)
            {
                with = Pick(PlayerMeds(main), patient, h, out part);
                theirs = with != null;
            }

            if (with != null)
            {
                hurt = h;
                item = with;
                applyTo = part;
                yours = theirs;
                return true;
            }

            if (h.Effect is EDamageEffectType.Intoxication or EDamageEffectType.LethalIntoxication)
            {
                poisoned = true;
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

        if (Treating)
        {
            // Her med is busy on the player mid-treatment, so the game would refuse it: she isn't out of meds
            return Current.Kind == Kind.Treat ? "you're treating her" : "she's on it";
        }

        if (!Hurts(main).Any())
        {
            return "you're fine";
        }

        return NextStep(her, main, out _, out _, out List<string> _) ? null : "she has nothing for it";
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
            if (Current.Kind == Kind.Heal || Current.Kind == Kind.Treat)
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

        if (Current != null && Current.Kind == Kind.Stim)
        {
            return;
        }

        Current = new Order { Kind = Kind.Heal, Asked = asked, Since = Time.time, What = string.Join(", ", hurts.Select(h => h.What)) };
        Used.Clear();
        Forget();
        _antidoteAt = -100f;
        _healStimGiven = false;
        _effect = null;
        _effectFrom = Time.time; // a med of the patient's own still running (SAIN's on her) is waited for, not taken as "nothing for it"
        _lastStep = null;
        _stepWhat = null;
        _stepsLeft = hurts.Select(h => h.What).ToList();
        Arrived = false;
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
        var forHer = Current?.Kind == Kind.Treat;
        var patient = forHer ? her.GetPlayer : main;
        if (_effect != null)
        {
            if ((_effect.State == EEffectState.Added || _effect.State == EEffectState.Started) && Time.time - _effectFrom < StepAtMost)
            {
                return false;
            }

            _effect = null;
            _effectFrom = Time.time;
        }

        // Not over the patient's own med (the player treating themselves, or her SAIN healing), nor over the tail of one
        if (patient.ActiveHealthController.GetAllActiveEffects().ToManagedList().Any(e => e.Is<IMedEffect>()) && Time.time - _effectFrom < StepAtMost)
        {
            return false;
        }

        HealMore();
        if (HandsBusy(patient.ActiveHealthController))
        {
            if (_handsBusyFrom < 0f)
            {
                _handsBusyFrom = Time.time;
            }

            if (Time.time - _handsBusyFrom < HandsWait)
            {
                return false;
            }
        }
        else
        {
            _handsBusyFrom = -1f;
        }

        if (Used.Count >= StepsAtMost)
        {
            Say(forHer ? $"That'll do. {UsedLine()}" : $"That's enough for now. Used {Join(Used)}.");
            CompanionsPlugin.Log.LogInfo(forHer ? $"{Tag}: you stop after {Used.Count} meds on her: {UsedLine()}" : $"{Tag}: she stops after {Used.Count} meds on you: {Join(Used)}.");
            return true;
        }

        if (!NextStep(her, main, forHer, out var hurt, out var item, out var applyTo, out var lacking, out var yours))
        {
            // The antidote is in and the poison not gone yet: wait for it, then the wounds will hold
            if (Time.time - _antidoteAt < AntidoteWait && lacking.Contains("poison"))
            {
                _stepWhat = "Waiting for the antidote to work";
                return false;
            }

            // Nothing more she can use: a healing stim, once, if the player is still badly hurt
            if (!forHer && LastResort(her, main))
            {
                return false;
            }

            if (forHer)
            {
                var stillHurt = Hurts(patient, HerWoundsBelow).Any();
                Say(Used.Count == 0 ? (stillHurt ? $"Nothing between us for {string.Join(", ", lacking)}." : "I'm fine.")
                    : stillHurt ? $"That's all we've got for it. {UsedLine()} Still {string.Join(", ", lacking)}."
                    : _yoursUsed > 0 ? $"Thanks. Don't make it a habit. {UsedLine()}" : $"That'll hold. {UsedLine()}");
                if (Used.Count > 0)
                {
                    Voice(EPhraseTrigger.GoodWork);
                }

                CompanionsPlugin.Log.LogInfo($"{Tag}: treated; used {Join(Used)} ({_yoursUsed} of yours)" + (stillHurt ? $"; nothing for {string.Join(", ", lacking)}: {WhyNot(true)}" : "") + ".");
                return true;
            }

            var left = Hurts(main).Any();
            Say(Used.Count == 0 ? (left ? $"I've got nothing for {string.Join(", ", lacking)}." : "You're fine.")
                : left ? $"That's what I can do. Used {Join(Used)}. Still {string.Join(", ", lacking)}."
                : $"Done. Used {Join(Used)}.");
            CompanionsPlugin.Log.LogInfo($"{Tag}: she has patched you up; used {Join(Used)}" + (left ? $"; nothing for {string.Join(", ", lacking)}: {WhyNot(false)}" : "") + ".");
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
        if (item.Is<Stimulator>())
        {
            StimTried.Add(hurt.What);
            if (hurt.Effect is EDamageEffectType.Intoxication or EDamageEffectType.LethalIntoxication)
            {
                _antidoteAt = Time.time;
            }
        }
        else if (hurt.Effect == null)
        {
            var now = patient.ActiveHealthController.GetBodyPartHealth(hurt.Part).Current;
            WoundsDone[hurt.Part] = (now, WoundsDone.TryGetValue(hurt.Part, out var last) && now < last.Before + Helped);
        }

        var line = forHer ? HerStepLine(hurt, yours) : StepLine(hurt, item);
        if (!Apply(patient, item, applyTo, line, $"{hurt.What}", yours))
        {
            return true;
        }

        if (yours)
        {
            _yoursUsed++;
        }

        _stepsLeft = Hurts(patient, forHer ? HerWoundsBelow : 1f).Select(h => h.What).Where(w => w != hurt.What).Distinct().ToList();
        if (Used.Count == 1)
        {
            Voice(EPhraseTrigger.StartHeal);
        }

        return false;
    }

    /// <summary>One med from her kit on the player, as the game's own med effect: the step line, the gesture, the panel.</summary>
    private static bool Apply(Player patient, Item item, EBodyPart part, string line, string what, bool yours = false)
    {
        var onHer = patient != Along.Main;
        try
        {
            var name = item.ShortName.Localized();
            _effectFrom = Time.time;
            var before = patient.ActiveHealthController.GetBodyPartHealth(part).Current;
            _effect = patient.ActiveHealthController.DoMedEffect(item, part, new Il2CppSystem.Nullable<float>());
            if (_effect == null)
            {
                CompanionsPlugin.Log.LogWarning($"{Tag}: the game wouldn't take {(yours ? "your" : "her")} {name} for {what}{(onHer ? " on her" : "")}.");
                Say("Can't do it here.");
                return false;
            }

            if (onHer && item.GetItemComponent<MedKitComponent>() is { HpResourceRate: > 0f })
            {
                _moreFor = patient.ActiveHealthController;
                _morePart = part;
                _moreFrom = before;
            }

            Used.Add(name);
            _stepTakes = Takes(item, part);
            _stepWhat = onHer ? $"{Capital(what)}   ·   {name} ({(yours ? "yours" : "hers")})" : $"{Capital(what)}   ·   {name}";
            Say(line);
            Gesture(true);
            CompanionsPlugin.Log.LogInfo(onHer ? $"{Tag}: {(yours ? "your" : "her")} {name} on her {what} ({part})."
                : item.Is<Stimulator>() ? $"{Tag}: she injects her {name} into your {part} ({what})." : $"{Tag}: she treats {what} with her {name} ({part}).");
            return true;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: treating {(onHer ? "her" : "you")} threw: {ex}");
            Say("Can't do it here.");
            return false;
        }
    }

    /// <summary>What she says as the player treats her: whose med it is, in her words.</summary>
    private static string HerStepLine(Hurt hurt, bool yours)
    {
        var what = hurt.Effect switch
        {
            EDamageEffectType.HeavyBleeding => "the bleed first",
            EDamageEffectType.LightBleeding => "that bleed",
            EDamageEffectType.Fracture => $"the {Name(hurt.Part)}. Splint it",
            EDamageEffectType.DestroyedPart => $"my {Name(hurt.Part)}",
            EDamageEffectType.Intoxication or EDamageEffectType.LethalIntoxication => "the poison",
            _ => $"my {Name(hurt.Part)}",
        };
        return yours ? $"Out of mine. Use yours on {what}." : $"Mine's in the rig. {Capital(what)}.";
    }

    private static string UsedLine() =>
        _yoursUsed > 0 ? $"Used {Join(Used)}, {_yoursUsed} of yours." : $"Used {Join(Used)}.";

    /// <summary>For the wheel and her menu: whether the player can treat her now, and why not.</summary>
    internal static string TreatRefusal()
    {
        if (!Ready(out var her, out var main))
        {
            return Along.IsDown ? "she's down: patch her up" : "she can't";
        }

        if (Treating)
        {
            return Current.Kind == Kind.Treat ? "you're on it" : "she's treating you";
        }

        if (!Hurts(her.GetPlayer, HerWoundsBelow).Any())
        {
            return "she's fine";
        }

        return NextStep(her, main, true, out _, out _, out _, out var lacking, out _) ? null : $"nothing for {string.Join(", ", lacking)}";
    }

    /// <summary>The player treats her: she comes over and holds still; her own meds first, then the player's.</summary>
    internal static void TreatRhea()
    {
        var why = TreatRefusal();
        if (why != null || !Ready(out var her, out _))
        {
            if (why != null && why != "you're on it")
            {
                Say(why == "she's fine" ? "I'm fine. Save it." : why.StartsWith("nothing") ? $"Nothing between us for {why.Substring(12)}." : $"Not now: {why}.");
            }

            return;
        }

        var hurts = Hurts(her.GetPlayer, HerWoundsBelow).ToList();
        Current = new Order { Kind = Kind.Treat, Asked = true, Since = Time.time, What = string.Join(", ", hurts.Select(h => h.What)) };
        Used.Clear();
        Forget();
        _yoursUsed = 0;
        _antidoteAt = -100f;
        _effect = null;
        _effectFrom = Time.time;
        _lastStep = null;
        _stepWhat = null;
        _stepsLeft = hurts.Select(h => h.What).ToList();
        Arrived = false;
        Voice(EPhraseTrigger.Roger);
        Say(UnityEngine.Random.value < 0.5f ? "Fine. Make it quick." : "My kit first.");
        CompanionsPlugin.Log.LogInfo($"{Tag}: you treat her (asked): {Current.What}.");
    }

    /// <summary>How long a med takes on a limb, for the panel's bar (it ends early when the game's effect does).</summary>
    private static float Takes(Item item, EBodyPart part)
    {
        try
        {
            var effects = item.GetItemComponent<HealthEffectsComponent>();
            return effects == null ? 0f : Mathf.Max(effects.UseTimeFor(part), effects.UseTime);
        }
        catch
        {
            return 0f;
        }
    }

    private static string Capital(string text) => string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    /// <summary>What she says as she starts on a hurt.</summary>
    private static string StepLine(Hurt hurt, Item item)
    {
        if (item.Is<Stimulator>())
        {
            return hurt.Effect is EDamageEffectType.Intoxication or EDamageEffectType.LethalIntoxication ? "Something for the poison. Stim going in." : "Stim going in.";
        }

        var limb = Name(hurt.Part);
        var kit = item.GetItemComponent<MedKitComponent>();
        return hurt.Effect switch
        {
            EDamageEffectType.HeavyBleeding when kit == null => $"Tourniquet on your {limb}.",
            EDamageEffectType.HeavyBleeding => $"Stopping the bleed, {limb}.",
            EDamageEffectType.LightBleeding => $"Dressing that bleed, {limb}.",
            EDamageEffectType.Fracture => $"Setting your {limb}.",
            EDamageEffectType.DestroyedPart => $"Fixing up your {limb}.",
            EDamageEffectType.Intoxication or EDamageEffectType.LethalIntoxication => "Something for the poison.",
            _ => $"Patching your {limb}.",
        };
    }

    private static float HealthShare(Player main)
    {
        var health = main.ActiveHealthController;
        float current = 0f, max = 0f;
        foreach (var part in Limbs)
        {
            var value = health.GetBodyPartHealth(part);
            current += value.Current;
            max += value.Maximum;
        }

        return max > 0f ? current / max : 1f;
    }

    /// <summary>Her meds have run out on what is left and the player is still under half health: one healing stim.</summary>
    private static bool LastResort(BotOwner her, Player main)
    {
        if (_healStimGiven || !CompanionsPlugin.RaidStims.Value)
        {
            return false;
        }

        var share = HealthShare(main);
        if (share >= LastResortBelow)
        {
            return false;
        }

        _healStimGiven = true;
        var stim = Meds(her).Where(i => i.Is<Stimulator>()).Select(i => (item: i, heals: Heals(i))).Where(x => x.heals > 0f)
            .OrderByDescending(x => x.heals).Select(x => x.item).FirstOrDefault();
        if (stim == null || !ApplyTo(main.ActiveHealthController, stim, EBodyPart.LeftArm, out var part))
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: you're at {share:P0} and she has no healing stim for it.");
            return false;
        }

        CompanionsPlugin.Log.LogInfo($"{Tag}: she injects you with her {Localized(stim)} (last resort: {share:P0} health).");
        return Apply(main, stim, part, "You're in bad shape. Stim going in.", "a healing stim");
    }

    // ---------- injectors on order ----------

    /// <summary>The key: her injectors on screen, the first one picked.</summary>
    private static void OpenPicker()
    {
        if (!Ready(out var her, out _))
        {
            return;
        }

        Picker.Clear();
        Picker.AddRange(Stims(her).Take(9));
        if (Picker.Count == 0)
        {
            Say("No stims on me.");
            return;
        }

        _picked = 0;
        _pickerUntil = Time.time + PickerFor;
    }

    internal static string StimRefusal()
    {
        if (!Ready(out _, out _))
        {
            return "she can't";
        }

        return Treating ? (Current.Kind == Kind.Treat ? "you're treating her" : "she's on it") : null;
    }

    /// <summary>"Stim me": she comes over and injects the player with that stim of hers.</summary>
    internal static void StimMe(Item stim)
    {
        if (!Ready(out var her, out _) || stim == null)
        {
            return;
        }

        if (StimRefusal() != null)
        {
            Say("One thing at a time.");
            return;
        }

        if (Current != null)
        {
            Done("a stim order instead");
        }

        Current = new Order { Kind = Kind.Stim, Asked = true, Since = Time.time, Stim = stim, What = Localized(stim) ?? "a stim" };
        Used.Clear();
        _effect = null;
        _stimGiven = false;
        _stepWhat = null;
        _stepsLeft = new List<string>();
        Arrived = false;
        Voice(EPhraseTrigger.Roger);
        Say($"{Current.What}. Coming.");
        CompanionsPlugin.Log.LogInfo($"{Tag}: she comes to inject you with her {Current.What} (asked).");
    }

    /// <summary>Beside the player: the stim goes in; true when it is done (or can't be).</summary>
    internal static bool StimStep(BotOwner her, Player main)
    {
        if (_effect != null)
        {
            if ((_effect.State == EEffectState.Added || _effect.State == EEffectState.Started) && Time.time - _effectFrom < StepAtMost)
            {
                return false;
            }

            Say("Done.");
            return true;
        }

        if (_stimGiven)
        {
            return true;
        }

        _stimGiven = true;
        var stim = Current?.Stim;
        if (stim == null || !stim.Parent?.GetOwnerOrNull().Same(her.GetPlayer.InventoryController) == true)
        {
            Say("I don't have it anymore.");
            return true;
        }

        if (!ApplyTo(main.ActiveHealthController, stim, EBodyPart.LeftArm, out var part))
        {
            Say("Can't use that on you now.");
            CompanionsPlugin.Log.LogInfo($"{Tag}: the game won't take her {Current.What} on you now.");
            return true;
        }

        CompanionsPlugin.Log.LogInfo($"{Tag}: she injects you with her {Current.What} (asked).");
        return !Apply(main, stim, part, "Stim going in.", "as asked");
    }

    // ---------- what she looks like doing it ----------

    /// <summary>Her rifle away while she works on the player, so it reads as treatment; back when she is done.</summary>
    internal static void HandsAway(BotOwner her)
    {
        if (_handsAway)
        {
            return;
        }

        _handsAway = true;
        try
        {
            her.GetPlayer.SetEmptyHands(result =>
            {
                if (result.Failed)
                {
                    CompanionsPlugin.Log.LogInfo($"{Tag}: her gun stayed out: {result.Error}");
                }
            });
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: her gun stayed out: {ex.Message}");
        }
    }

    /// <summary>Her gun stays in her hands, held low the way the game's patrols do, while the two of them talk.</summary>
    internal static void LowerGun(BotOwner her) => Patrol(her, true);

    private static void Patrol(BotOwner her, bool on)
    {
        if (_gunLow == on)
        {
            return;
        }

        _gunLow = on;
        try
        {
            if (her != null && her.GetPlayer != null && her.GetPlayer.HealthController.IsAlive)
            {
                her.GetPlayer.MovementContext.SetPatrol(on);
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: her gun wouldn't go {(on ? "down" : "up")}: {ex.Message}");
        }
    }

    /// <summary>The order to come over and talk (<see cref="Talk"/>).</summary>
    internal static void ComeAndTalk() => Current = new Order { Kind = Kind.Talk, Asked = true, Since = Time.time, What = "talk" };

    /// <summary>How long ago the player was last hurt, in seconds.</summary>
    internal static float SincePlayerHurt => Time.time - _playerHurtAt;

    private static void HandsBack()
    {
        if (!_handsAway)
        {
            return;
        }

        _handsAway = false;
        _gunBackFrom = Time.time;
        _gunBackTries = 0;
        _nextGunBack = Time.time + 1.5f;
        TakeGun(Along.Bot, first: true);
    }

    private static void TakeGun(BotOwner her, bool first)
    {
        try
        {
            if (her == null || her.GetPlayer == null || !her.GetPlayer.HealthController.IsAlive)
            {
                return;
            }

            var selector = her.WeaponManager.Selector;
            if (!first)
            {
                // The player may have changed her guns in her bag: have the game look again at what she has
                selector.UpdateWeaponsList();
            }

            if (!selector.TakePrevWeapon() && !first)
            {
                selector.TakeMainWeapon();
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: couldn't hand her gun back: {ex.Message}");
        }
    }

    /// <summary>
    /// After an order her gun has to be in her hands again. The game refuses a change while another is under way (an
    /// order called off as her hands empty), so her hands are looked at again until she holds something.
    /// </summary>
    private static void GunBack(BotOwner her)
    {
        if (_gunBackFrom <= 0f || _handsAway || Time.time < _nextGunBack)
        {
            return;
        }

        _nextGunBack = Time.time + 1.5f;
        var hands = her.GetPlayer.HandsController;
        if (hands != null && hands.TryCast<Player.EmptyHandsController>() == null)
        {
            if (_gunBackTries > 0)
            {
                CompanionsPlugin.Log.LogInfo($"{Tag}: her gun is back in her hands after {Time.time - _gunBackFrom:0.0} s.");
            }

            _gunBackFrom = 0f;
            return;
        }

        if (++_gunBackTries > 6)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: her hands stayed empty after her last order.");
            _gunBackFrom = 0f;
            return;
        }

        CompanionsPlugin.Log.LogInfo($"{Tag}: her hands are still empty; she takes her gun again.");
        TakeGun(her, first: false);
    }

    /// <summary>The game's "take item" reach with her hands, for each med on the player and each thing she picks up.</summary>
    internal static void Gesture(bool on)
    {
        var her = Along.Bot?.GetPlayer;
        if (on)
        {
            _gestureUntil = Time.time + 0.9f;
        }
        else if (_gestureUntil <= 0f)
        {
            return;
        }
        else
        {
            _gestureUntil = 0f;
        }

        try
        {
            her?.MovementContext?.SetPickupInHands(on);
        }
        catch
        {
            // A gesture is never worth an error
        }
    }

    /// <summary>"That's enough": the player calls the treatment off.</summary>
    internal static void StopTreating() => Interrupt("Alright.");

    /// <summary>The player walked off or the fight came back: the med under way stops, as when you move your own.</summary>
    internal static void Interrupt(string why)
    {
        try
        {
            if (_effect.As<ActiveHealthController.Effect>() is { } effect && (effect.State == EEffectState.Added || effect.State == EEffectState.Started))
            {
                effect.ForceResidue();
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't stop the med under way: {ex.Message}");
        }

        if (Treating)
        {
            Say(Used.Count > 0 ? (Current.Kind == Kind.Treat ? $"Stopped. {UsedLine()}" : $"Stopped. Used {Join(Used)}.") : why);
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

    /// <summary>
    /// Whether an item (at this address) is in her gear. Her gear is open to the player as it is: nothing in it is
    /// hidden, unsearched or unexamined to them (the game treats a live player's gear as off limits, and a body's as
    /// to be searched and examined piece by piece).
    /// </summary>
    internal static bool IsHers(ItemAddress address)
    {
        var her = Along.Bot?.GetPlayer;
        if (her == null || address == null)
        {
            return false;
        }

        try
        {
            return address.GetOwnerOrNull().Same(her.InventoryController);
        }
        catch
        {
            return false;
        }
    }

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
            owner.ShowInventoryScreenLoot(her.GetPlayer.Inventory.Equipment, new Action(() => { }));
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

    internal const float SearchFrom = 35f;

    /// <summary>The key (or the wheel): the body or container the player is looking at (out to <see cref="SearchFrom"/> m).</summary>
    internal static void SearchWhatYouLookAt(Player main)
    {
        LookingAt(main, out var container, out var body, out var loose);
        if (container != null)
        {
            Search(container, null);
        }
        else if (body != null)
        {
            Search(null, body);
        }
        else if (loose != null)
        {
            PickUp(loose);
        }
        else
        {
            Say("Search what? Look at a body, a container or something on the ground.");
        }
    }

    /// <summary>
    /// For the wheel: what the search slice would do now ("Search that", "Take that") and why it can't (or null).
    /// </summary>
    internal static string LookTarget(Player main, out string label)
    {
        label = "Search that";
        if (!Ready(out _, out _))
        {
            return "she can't";
        }

        LookingAt(main, out var container, out var body, out var loose);
        if (loose != null)
        {
            label = "Take that";
            return PickUpRefusal(loose);
        }

        if (container == null && body == null)
        {
            return "nothing in your sights";
        }

        var where = container != null ? container.transform.position : BodyPosition(body);
        if (Vector3.Distance(where, main.Position) > SearchFrom)
        {
            return $"too far: {SearchFrom:0} m at most";
        }

        return SearchRefusal(container, body);
    }

    /// <summary>Whether she can be handed an order at all (in the raid, up, the player alive).</summary>
    internal static bool CanTakeOrders => Ready(out _, out _);

    private static void LookingAt(Player main, out LootableContainer container, out Corpse body, out LootItem loose)
    {
        container = main.InteractableObject.As<LootableContainer>();
        body = main.InteractableObject.As<Corpse>();
        loose = body == null ? main.InteractableObject.As<LootItem>() : null;
        if (container == null && body == null && loose == null)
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
                    loose = body == null ? hit.collider.GetComponentInParent<LootItem>() : null;
                    break;
                }
            }
            catch (Exception ex)
            {
                CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't see what you point at: {ex.Message}");
            }
        }
    }

    internal static string SearchRefusal(LootableContainer container, Corpse body)
    {
        if (!Ready(out _, out _))
        {
            return "she can't";
        }

        if (body != null && Along.IsHerBody(body))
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

        if (Current?.Kind == Kind.Heal || Current?.Kind == Kind.Treat)
        {
            Interrupt("search order");
        }

        order.Seen = Reach.Seen(main, order.Where);
        Current = order;
        Voice(body != null ? EPhraseTrigger.LootBody : EPhraseTrigger.LootContainer);
        Say($"On it. Checking {order.What}.");
        CompanionsPlugin.Log.LogInfo($"{Tag}: she goes to search {order.What}, {Vector3.Distance(her.Position, order.Where):0.0} m from her.");
    }

    internal static string PickUpRefusal(LootItem loose)
    {
        if (!Ready(out _, out _))
        {
            return "she can't";
        }

        var item = loose?.Item;
        if (item == null || item.QuestItem || item.Template.QuestItem)
        {
            return "no";
        }

        return Fits(Along.Bot, item) ? null : "no room in her bag";
    }

    /// <summary>Something on the ground: she goes over and puts it in her bag.</summary>
    internal static void PickUp(LootItem loose)
    {
        if (!Ready(out var her, out var main))
        {
            return;
        }

        var refusal = PickUpRefusal(loose);
        if (refusal == "no room in her bag")
        {
            Say("No room in my bag for that.");
            return;
        }

        if (refusal != null)
        {
            return;
        }

        var order = new Order { Kind = Kind.Pickup, Asked = true, Since = Time.time, Loose = loose, What = Localized(loose.Item) ?? "that" };
        if (Vector3.Distance(order.Where, main.Position) > SearchFrom)
        {
            Say("Too far. Get me closer.");
            return;
        }

        if (Current?.Kind == Kind.Heal || Current?.Kind == Kind.Treat)
        {
            Interrupt("pick-up order");
        }

        order.Seen = Reach.Seen(main, order.Where);
        Current = order;
        Voice(EPhraseTrigger.Roger);
        Say($"Getting the {order.What}.");
        CompanionsPlugin.Log.LogInfo($"{Tag}: she goes to pick up {order.What}, {Vector3.Distance(her.Position, order.Where):0.0} m from her.");
    }

    /// <summary>At the thing: into her bag, or "no room".</summary>
    internal static void PickedUp(BotOwner her, Order order)
    {
        var item = order.Loose?.Item;
        if (item == null || order.Gone)
        {
            Say("Someone got there first.");
            CompanionsPlugin.Log.LogInfo($"{Tag}: {order.What} was gone when she got there.");
            return;
        }

        var count = item.StackObjectsCount;
        if (Put(her, item))
        {
            Voice(EPhraseTrigger.LootGeneric);
            Say(count > 1 ? $"Got it: {order.What} ({count})." : $"Got the {order.What}.");
            CompanionsPlugin.Log.LogInfo($"{Tag}: she picked up {order.What}" + (count > 1 ? $" ({count})" : "") + ".");
        }
        else
        {
            Voice(EPhraseTrigger.LootNothing);
            Say("No room in my bag for that.");
            CompanionsPlugin.Log.LogInfo($"{Tag}: no room in her bag for {order.What}.");
        }
    }

    private static List<CompoundItem> Bags(BotOwner her)
    {
        var equipment = her.GetPlayer.Inventory.Equipment;
        return new[] { EquipmentSlot.Backpack, EquipmentSlot.TacticalVest, EquipmentSlot.Pockets }
            .Select(slot => equipment.GetSlot(slot).ContainedItem.As<CompoundItem>()).Where(c => c != null).ToList();
    }

    // The game's own pick-up into a bot's gear, without equipping anything: stacks onto what she has, else a free spot
    private const ItemManipulator.EMoveItemOrder IntoBags = ItemManipulator.EMoveItemOrder.Apply;

    private static readonly Dictionary<string, float> RefusalLogged = new Dictionary<string, float>();
    private static string _fitsFor;
    private static bool _fitsWas;
    private static float _fitsAt;

    /// <summary>
    /// Where an item would go in her gear, planned and not done (in this game a simulated move is already undone inside
    /// the move itself: never roll a plan back again). The game's bot pick-up first (her equipment as the target, as
    /// <c>BotItemTaker</c> does); if that refuses, her backpack, rig and pockets grid by grid, stacking first.
    /// </summary>
    private static IOperationResult Plan(BotOwner her, Item item, out string why)
    {
        var controller = her.GetPlayer.InventoryController;
        why = null;
        try
        {
            var into = new Il2CppSystem.Collections.Generic.List<CompoundItem>();
            into.Add(controller.Inventory.Equipment);
            var plan = ItemManipulator.QuickFindAppropriatePlace(item, controller,
                into.Cast<Il2CppSystem.Collections.Generic.IEnumerable<CompoundItem>>(), IntoBags, true);
            if (plan.Succeeded && plan.Value.As<IOperationResult>() is { } found && controller.CanExecute(found))
            {
                return found;
            }

            why = plan.Failed ? Why(plan.Error) : "the game won't run that move";
        }
        catch (Exception ex)
        {
            why = $"the game's pick-up threw: {ex.Message}";
        }

        foreach (var bag in Bags(her))
        {
            foreach (var grid in bag.Grids)
            {
                try
                {
                    if (item.StackMaxSize > 1)
                    {
                        foreach (var stack in grid.Items.ToManagedList().Where(i => !i.Same(item) && i.StringTemplateId == item.StringTemplateId
                                                                                   && i.StackObjectsCount + item.StackObjectsCount <= i.StackMaxSize))
                        {
                            var merge = ItemManipulator.Merge(item, stack, controller, true);
                            if (merge.Succeeded)
                            {
                                return merge.Value.Cast<IOperationResult>();
                            }

                            why = Why(merge.Error);
                        }
                    }

                    var address = grid.FindLocationForItem(item);
                    if (address == null)
                    {
                        continue;
                    }

                    var move = ItemManipulator.Move(item, address, controller, true);
                    if (move.Succeeded)
                    {
                        return move.Value.Cast<IOperationResult>();
                    }

                    why = Why(move.Error);
                }
                catch (Exception ex)
                {
                    why = $"{ex.GetType().Name}: {ex.Message}";
                }
            }
        }

        return null;
    }

    private static string Why(Error error) => error == null ? "no reason given" : $"{error.GetIl2CppType().Name}: {error.ToString()}";

    private static void LogRefusal(Item item, string why)
    {
        var key = item?.Id.ToString() ?? "?";
        if (RefusalLogged.TryGetValue(key, out var at) && Time.time - at < 10f)
        {
            return;
        }

        RefusalLogged[key] = Time.time;
        CompanionsPlugin.Log.LogInfo($"{Tag}: her bag refused the {Localized(item) ?? "item"}: {why ?? "no free spot in her backpack, rig or pockets"}.");
    }

    /// <summary>For the menu (asked every frame): whether it would fit, remembered for half a second.</summary>
    private static bool Fits(BotOwner her, Item item)
    {
        var key = item.Id.ToString();
        if (key == _fitsFor && Time.time - _fitsAt < 0.5f)
        {
            return _fitsWas;
        }

        var plan = Plan(her, item, out var why);
        _fitsFor = key;
        _fitsAt = Time.time;
        _fitsWas = plan != null;
        if (!_fitsWas)
        {
            LogRefusal(item, why);
        }

        return _fitsWas;
    }

    /// <summary>One item into her bags the way the game's own pick-up does it: a planned move run as her transaction.</summary>
    private static bool Put(BotOwner her, Item item)
    {
        var controller = her.GetPlayer.InventoryController;
        try
        {
            var plan = Plan(her, item, out var why);
            if (plan == null)
            {
                LogRefusal(item, why);
                return false;
            }

            _fitsFor = null;
            controller.TryRunNetworkTransaction(new OperationResult(plan));
            Gesture(true);
            if (item.Is<Meds>())
            {
                her.AITaskManager?.RegisterDelayedTask(her, 0.5f, her.Medecine.RefreshCurMeds);
            }

            return true;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: putting {Localized(item)} in her bag threw: {ex}");
            return false;
        }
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
    // The best thing the last search saw, and how many it looked at, for the log
    private static string _bestSeen;
    private static int _looked;

    internal static List<Item> Candidates(Order order)
    {
        var found = new List<Item>();
        _bestSeen = null;
        _looked = 0;
        var bestWorth = -1f;
        var root = order.Container != null ? order.Container.ItemOwner?.RootItem : order.Body?.ItemOwner?.RootItem;
        if (root.As<CompoundItem>() is not { } compound)
        {
            return found;
        }

        IEnumerable<CompoundItem> containers;
        if (root.As<InventoryEquipment>() is { } equipment)
        {
            // A body: what is in its bags, not what it wears or holds
            containers = new[] { EquipmentSlot.Backpack, EquipmentSlot.TacticalVest, EquipmentSlot.Pockets }
                .Select(slot => equipment.GetSlot(slot).ContainedItem.As<CompoundItem>()).Where(c => c != null);
        }
        else
        {
            containers = new[] { compound };
        }

        foreach (var container in containers)
        {
            foreach (var grid in container.Grids)
            {
                foreach (var item in grid.Items.ToManagedList())
                {
                    if (item.QuestItem || item.Template.QuestItem || item.GetItemComponent<DogtagComponent>() != null)
                    {
                        continue;
                    }

                    var worth = Worth(item);
                    _looked++;
                    if (worth > bestWorth)
                    {
                        bestWorth = worth;
                        _bestSeen = $"{Localized(item)} at {worth:0} a cell";
                    }

                    if (worth >= CompanionsPlugin.RaidLootWorth.Value)
                    {
                        found.Add(item);
                    }
                }
            }
        }

        return found.OrderByDescending(Worth).ToList();
    }

    /// <summary>
    /// Roughly what an item is worth per cell it takes up: the game's handbook price of it and everything on it (the
    /// item templates' own CreditsPrice is empty in this game's data).
    /// </summary>
    internal static float Worth(Item item)
    {
        var size = item.CalculateCellSize();
        var cells = Mathf.Max(1, size.X * size.Y);
        var handbook = Singleton<EFT.HandBook.Handbook>.Instantiated ? Singleton<EFT.HandBook.Handbook>.Instance : null;
        double price = 0;
        foreach (var part in Il.Under(item))
        {
            double each = 0;
            try
            {
                each = handbook?.GetBasePrice(part.TemplateId) ?? 0;
            }
            catch
            {
                // Not in the handbook (a quest item, a mod's oddity)
            }

            if (each <= 0)
            {
                each = part.Template.CreditsPrice;
            }

            price += each * Mathf.Max(1, part.StackObjectsCount);
        }

        return (float)(price / cells);
    }

    /// <summary>Everything worth carrying that fits goes into her bag (backpack, then rig, then pockets), the best first.</summary>
    internal static void Take(BotOwner her, Order order)
    {
        var candidates = Candidates(order);
        var taken = new List<string>();
        var full = false;
        foreach (var item in candidates.Take(12))
        {
            var name = item.StackObjectsCount > 1 ? $"{item.ShortName.Localized()} ({item.StackObjectsCount})" : item.ShortName.Localized();
            if (Put(her, item))
            {
                taken.Add(name);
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

        CompanionsPlugin.Log.LogInfo($"{Tag}: she searched {order.What}: looked at {_looked}, best {_bestSeen ?? "nothing"}; {candidates.Count} thing(s) worth {CompanionsPlugin.RaidLootWorth.Value}+ a cell, took {taken.Count}" + (taken.Count > 0 ? $" ({string.Join(", ", taken)})" : "") + (full ? ", bag full" : "") + ".");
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
        var state = new AvailableInteractionState { Actions = new Il2CppSystem.Collections.Generic.List<InteractionAction>() };
#if RHEA_TALKS
        if (Raid.Talk.Offered)
        {
            state.Actions.Add(new InteractionAction { Name = $"Talk to {Along.Name}", Disabled = false, Action = new Action(Raid.Talk.Start) });
        }
#endif

        state.Actions.Add(new InteractionAction
        {
            Name = heal == null ? "Heal me" : $"Heal me ({heal})",
            Disabled = heal != null,
            Action = new Action(() => Heal(asked: true)),
        });
        var treat = TreatRefusal();
        if (!(Current?.Kind == Kind.Treat))
        {
            state.Actions.Add(new InteractionAction
            {
                Name = treat == null ? $"Treat {Along.Name}" : $"Treat {Along.Name} ({treat})",
                Disabled = treat != null,
                Action = new Action(TreatRhea),
            });
        }

        if (Treating)
        {
            state.Actions.Add(new InteractionAction { Name = "That's enough", Disabled = false, Action = new Action(StopTreating) });
        }
        else
        {
            var stimRefusal = StimRefusal();
            foreach (var stim in Stims(her).Take(6))
            {
                var picked = stim;
                state.Actions.Add(new InteractionAction
                {
                    Name = stimRefusal == null ? $"Stim me: {Localized(stim)}" : $"Stim me: {Localized(stim)} ({stimRefusal})",
                    Disabled = stimRefusal != null,
                    Action = new Action(() => StimMe(picked)),
                });
            }
        }

        state.Actions.Add(new InteractionAction
        {
            Name = bag == null ? $"Open {Along.Name}'s bag" : $"Open {Along.Name}'s bag ({bag})",
            Disabled = bag != null,
            Action = new Action(OpenBag),
        });
        return state;
    }
}
