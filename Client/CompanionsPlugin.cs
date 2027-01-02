using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Attributes;
using SPTushonka.Reflection.Patching;
using SPTCompanions.Client.Patches;
using SPTCompanions.Client.UI;
using UnityEngine;

namespace SPTCompanions.Client;

// The name is in the Forge's form: username, one dash, mod name
[BepInPlugin(Guid, "e4manny-RheaCompanion", Version)]
[BepInDependency("com.sptushonka.core", BepInDependency.DependencyFlags.HardDependency)]
[BepInDependency(HideoutCatHooks.CatGuid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(Raid.Follow.BigBrainGuid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(Raid.Follow.SainGuid, BepInDependency.DependencyFlags.SoftDependency)]
#if RHEA_TALKS
[BepInDependency(Raid.MapMarks.MapGuid, BepInDependency.DependencyFlags.SoftDependency)]
#endif
public class CompanionsPlugin : BasePlugin
{
    public const string Guid = "com.e4manny.rheacompanion";
    public const string Version = "1.1.0";

    internal static new ManualLogSource Log;
    internal static ConfigEntry<KeyboardShortcut> OpenShortcut;
    internal static ConfigEntry<bool> ShowMenuButton;
    internal static ConfigEntry<bool> ShowTaskBarButton;
    internal static ConfigEntry<bool> ShowChatBubble;
    internal static ConfigEntry<KeyboardShortcut> SpotKey;
    internal static ConfigEntry<bool> RaidFollow;
    internal static ConfigEntry<bool> RaidTrace;
#if RHEA_FIGHTS
    internal static ConfigEntry<bool> RaidCallouts;
    internal static ConfigEntry<Raid.HerAim> RaidAim;
#endif
#if RHEA_ORDERS
    internal static ConfigEntry<bool> RaidAutoHeal;
    internal static ConfigEntry<KeyboardShortcut> RaidHealKey;
    internal static ConfigEntry<KeyboardShortcut> RaidBagKey;
    internal static ConfigEntry<KeyboardShortcut> RaidSearchKey;
    internal static ConfigEntry<int> RaidLootWorth;
    internal static ConfigEntry<KeyboardShortcut> RaidStimKey;
    internal static ConfigEntry<KeyboardShortcut> RaidWheelKey;
    internal static ConfigEntry<bool> RaidStims;
    internal static ConfigEntry<bool> RaidHealPanel;
#endif
#if RHEA_TALKS
    internal static ConfigEntry<KeyboardShortcut> RaidTalkKey;
#endif

    public override void Load()
    {
        Log = base.Log;

        OpenShortcut = Config.Bind("General", "Open Companions", new KeyboardShortcut(KeyCode.F7),
            "Opens the Companions screen from the main menu.");
        ShowMenuButton = Config.Bind("General", "Show menu button", true,
            "Adds a COMPANIONS button next to the other main menu buttons.");
        ShowTaskBarButton = Config.Bind("General", "Show taskbar button", true,
            "Adds a COMPANIONS tab to the bottom taskbar, next to HIDEOUT.");

        ShowChatBubble = Config.Bind("General", "Show chat bubble", true,
            "Shows a chat bubble over the menus when a story character is waiting to talk to you. Click it to open the conversation.");

        RaidFollow = Config.Bind("Rhea in raid", "She follows you", true,
            "Off (for testing): she doesn't follow you and acts as any PMC bot on your side.");
        RaidTrace = Config.Bind("Rhea in raid", "Detailed log", false,
            "Writes what she does in a raid to the log (each step of her first 30 seconds, then every change), to find out what went wrong if something does.");
#if RHEA_FIGHTS
        RaidCallouts = Config.Bind("Rhea in raid", "She calls out contacts", true,
            "When she spots an enemy she says where it is: a line on screen (direction from where you face, distance) and a voice line.");
        RaidAim = Config.Bind("Rhea in raid", "Her aim", Raid.HerAim.Marksman,
            "Marksman: a tight spread, quick aim, little recoil, sharp eyes, and she goes for the head or chest. "
            + "Sharp: better than a PMC bot, aiming where SAIN would. SAIN: as any impossible PMC. Read as she comes in.");
#endif
#if RHEA_ORDERS
        RaidAutoHeal = Config.Bind("Rhea in raid", "She patches you up by herself", true,
            "When you are bleeding, broken or hurt and it has been quiet for a while (no enemy, you standing still), she comes over and treats you with her own kit's meds.");
        RaidHealKey = Config.Bind("Rhea in raid", "Key: heal me", new KeyboardShortcut(KeyCode.Insert),
            "Asks her to come and patch you up now, with her own kit's meds. Also in the menu when you look at her.");
        RaidBagKey = Config.Bind("Rhea in raid", "Key: open her bag", new KeyboardShortcut(KeyCode.Home),
            "Opens her gear to you when she is within 3 m: take from it and give to it. What she carries comes home in her kit. Also in the menu when you look at her.");
        RaidSearchKey = Config.Bind("Rhea in raid", "Key: search that", new KeyboardShortcut(KeyCode.PageUp),
            "Sends her to search the body or container you are looking at, or to pick up the thing on the ground you are looking at (out to 35 m). What she takes goes in her bag. Also in the menu of the body, container or item.");
        RaidLootWorth = Config.Bind("Rhea in raid", "What she thinks worth carrying", 2000,
            new ConfigDescription("When she searches, she takes only things worth at least this many roubles a cell (the game's base price).",
                new AcceptableValueRange<int>(0, 100000)));
        RaidStimKey = Config.Bind("Rhea in raid", "Key: stim me", new KeyboardShortcut(KeyCode.End),
            "Shows the injectors she carries: press it again to move down the list, and the heal key to have her inject you with the one picked. Also in the menu when you look at her.");
        RaidStims = Config.Bind("Rhea in raid", "She uses injectors on you", true,
            "While treating you she may use her stims: one for poison (Perfotoran), one for a bleed she has nothing else for, and a healing stim as a last resort when you are still under half health. Off: only when you ask (Stim me).");
        RaidWheelKey = Config.Bind("Rhea in raid", "Key: order wheel", new KeyboardShortcut(KeyCode.Mouse3),
            "Hold to open the order wheel, move the mouse toward an order, let go to give it; let go in the middle to cancel. "
            + "Wait here / Follow me, Go there, Watch there, Regroup on me, Meds (Heal me, Treat her, Stim me with one of her injectors), "
            + "Where to? (when she has something to say on this map: the way there, and a mark on screen), Open her bag, Search or take what you look at. Tap it instead to mark the enemy in your sights: she treats them as hostile "
            + "and engages. Mouse3 is the mouse's back side button. Clear it to switch the wheel off.");
        RaidHealPanel = Config.Bind("Rhea in raid", "Healing panel", true,
            "A small panel at the bottom of the screen while she treats you: what she is doing, with what, how far along, and what is next.");
#endif
#if RHEA_TALKS
        RaidTalkKey = Config.Bind("Rhea in raid", "Key: talk to her", new KeyboardShortcut(KeyCode.F),
            "Where she has something to say about a place, she comes over and you talk; the raid is paused meanwhile. Also in the menu when you look at her. With something else under the crosshair the key is the game's.");
#endif
        SpotKey = Config.Bind("Debug", "Key: note this spot", KeyboardShortcut.Empty,
            "Not set; for making the mod. In a raid or the hideout: writes where you stand and which way you face to BepInEx/RheaSpots.log. For marking where her scenes happen. "
            + "In the hideout she comes to stand there, facing the way you did.");

        WinterDecalFix.Init();
        Hook(new MenuScreenAwakePatch(), "the main menu (the hotkey still opens her screen)");
        Hook(new MenuTaskBarAwakePatch(), "the taskbar");
        Hook(new InputBlockPatch(), "the game's hotkeys (typing to her may trigger them)");
        Hook(new ProductionEnergyPatch(), "the hideout's craft timers (crafts keep their own speed)");
        Hook(new RaidStartedPatch(), "the start of a raid (the story's touches to the maps are lost)");

        World.HideoutRhea.Pressable = Hook(new World.HideoutRheaPressPatch(), "talking to her in the hideout (she stands there, F does nothing)");
        Hook(new World.HideoutRheaOfferPatch(), "F on her in the hideout (F may be the hideout area's when she is in front of it)");
        if (Hook(new World.HideoutWorkoutEndPatch(), "the end of a workout (she stays where she is during one)"))
        {
            Hook(new World.HideoutWorkoutStartPatch(), "the start of a workout (she stays where she is during one)");
        }

        // Travel: each hook on its own, so one the game has changed doesn't take the others with it
        Hook(new TraderScreenOpenPatch(), "the trader screen");
        Hook(new MerchantsListPostPatch(), "the traders' overview");
        Hook(new PostTradeClosedPatch(), "the trader screen closing");
        Hook(new NewItemsInBagsPatch(), "items a trade puts in a bag");
        Hook(new MapSelectPatch(), "the map select");
        Hook(new RoadMapShownPatch(), "the roads on the map select");
        Hook(new RoadMapSelectedPatch(), "the map select's walk button");
        Hook(new ScavSidePatch(), "the Scav side");
        Hook(new NoStashAwayPatch(), "the character screen");
        Hook(new CarriedAutoFillPatch(), "the trade screen's auto fill");
        Hook(new CarriedMoneyPatch(), "the trade screen's money");
        Hook(new CarriedTradeGridsPatch(), "the trade screen's gear");
        Hook(new CarriedTradeGridsClosePatch(), "the trade screen closing");
        Hook(new QuestHandoverSourcePatch(), "where a task hand-in looks for items");
        Hook(new QuestHandoverWeaponsPatch(), "the guns a task hand-in offers");
        Hook(new QuestHandoverWeaponButtonPatch(), "a gun hand-in's button");
        Hook(new FleaSearchAwayPatch(), "the flea market's searches");
        Hook(new FleaOfferAwayPatch(), "an item's flea market offer");
        Hook(new CarryLimitAwayPatch(), "the carry limit of figurines away");
        Hook(new RaidItemLimitAwayPatch(), "the raid item limit away");
        Hook(new TraderTasksOnlyPatch(), "a trader open for tasks only");
        Hook(new QuestHandoverElsewherePatch(), "hand-ins with a trader who isn't here");
        Hook(new InsurersTasksOnlyPatch(), "the insurers list");
        Hook(new RepairersTasksOnlyPatch(), "the repairers list");

        HideoutCatHooks.Init();

        // Rhea in raid: each hook on its own; without the ones for a death and the raid's end she isn't asked for
        Raid.Follow.Register();
        var raidHooks = HookRaid(new Raid.AlongKilledPatch(), "nobody credited with her, and her kills")
                        & HookRaid(new Raid.AlongRaidStopPatch(), "the raid's end (her report)");
        HookRaid(new Raid.AlongPreloadPatch(), "loading her while the raid loads");
        HookRaid(new Raid.AlongYourShotPatch(), "your shots (she won't look where you are shooting)");
        if (Raid.SainExtractPatch.Possible)
        {
            HookRaid(new Raid.SainExtractPatch(), "SAIN's extract (she might walk to an exit alone)");
        }

#if RHEA_FIGHTS
        HookRaid(new Raid.AlongAimSwingPatch(), "her aim not thrown off by turning onto a target");
        if (Raid.SainFight.Present)
        {
            var (hooked, all) = (0, 0);
            foreach (var (patch, what) in Raid.SainFight.Hooks())
            {
                all++;
                hooked += HookRaid(patch, what) ? 1 : 0;
            }

            Log.LogInfo($"Rhea in raid: {hooked} of {all} hooks on SAIN in: how she fights beside you.");
        }
#endif
#if RHEA_ORDERS
        HookRaid(new Raid.SupportMenuOnHerPatch(), "the menu when you look at her");
        HookRaid(new Raid.SupportMenusPatch(), "patching her up, and having her search or take something");
        HookRaid(new Raid.SupportHerGearSearchedPatch(), "her gear open to you, nothing hidden");
        HookRaid(new Raid.SupportHerGearKnownPatch(), "her gear known to you");
        HookRaid(new Raid.SupportHerContainersSearchedPatch(), "her containers searched");
        HookRaid(new Raid.SupportHerGearExaminedPatch(), "her gear examined");
#endif
#if RHEA_TALKS
        Raid.MapMarks.Hook();
        Raid.TalkPause.Hooked = HookRaid(new Raid.TalkPauseUpdatePatch(), "pausing the raid while you talk")
                                & HookRaid(new Raid.TalkPauseFixedPatch(), "pausing the raid while you talk (physics)");
        HookRaid(new Raid.TalkPauseBotsPatch(), "pausing the bots while you talk");
        HookRaid(new Raid.TalkPausePosePatch(), "her hands on her gun while you talk");
#endif
        if (!raidHooks)
        {
            Raid.Follow.Disable("a game hook she needs failed");
        }

        // Everything that runs each frame: a plugin is no Unity component any more, so it has one of its own
        AddComponent<Heart>();

        Log.LogInfo($"Companions {Version} loaded");
    }

    private static bool Hook(ModulePatch patch, string what)
    {
        try
        {
            patch.Enable();
            return true;
        }
        catch (Exception ex)
        {
            Log.LogWarning($"Couldn't hook {what}: {ex.Message}");
            return false;
        }
    }

    private static bool HookRaid(ModulePatch patch, string what)
    {
        try
        {
            patch.Enable();
            return true;
        }
        catch (Exception ex)
        {
            Log.LogWarning($"Rhea in raid: couldn't hook {what}: {ex.Message}");
            return false;
        }
    }

    /// <summary>Runs every frame, from <see cref="Heart"/>.</summary>
    internal static void Tick()
    {
        MenuHooks.SyncWithMenu();
        TaskBarHooks.Sync();
        AttentionBubble.Tick();
        CraftSpeed.Tick();
        Travel.Tick();
        KitScreen.Tick();
        HideoutCatHooks.Tick();
        World.HideoutRhea.Tick();
        Raid.Along.Tick();
#if RHEA_TALKS
        Raid.TalkPause.Tick();
#endif
        Raid.SpotNotes.Tick();

        if (OpenShortcut.Value.IsDown() && MenuHooks.IsMainMenuVisible && !CompanionScreen.IsOpen)
        {
            CompanionScreen.Open();
        }
    }
}

/// <summary>The mod's one always-running component. An error is logged once per message, not once per frame.</summary>
public class Heart : MonoBehaviour
{
    private string _last;

    public Heart(IntPtr pointer) : base(pointer)
    {
    }

    private void Update() => Run(CompanionsPlugin.Tick);

    // After the game's animators
    private void LateUpdate() => Run(LateTick);

    [HideFromIl2Cpp]
    private static void LateTick()
    {
#if RHEA_TALKS
        // The keepalive's answer is taken after everything's Update: set right here, nothing that counts time sees it
        Raid.TalkPause.KeepClock();
#endif
        World.HideoutRhea.LateTick();
    }

    [HideFromIl2Cpp]
    private void Run(Action tick)
    {
        try
        {
            tick();
        }
        catch (Exception ex)
        {
            if (_last != ex.Message)
            {
                _last = ex.Message;
                CompanionsPlugin.Log.LogError($"Each frame: {ex}");
            }
        }
    }
}
