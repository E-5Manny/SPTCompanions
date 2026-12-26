using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using SPT.Reflection.Patching;
using SPTCompanions.Client.Patches;
using SPTCompanions.Client.UI;
using UnityEngine;

namespace SPTCompanions.Client;

[BepInPlugin(Guid, "Rhea Companion", Version)]
[BepInDependency("com.SPT.core", BepInDependency.DependencyFlags.HardDependency)]
[BepInDependency(HideoutCatHooks.CatGuid, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(Raid.Follow.BigBrainGuid, BepInDependency.DependencyFlags.SoftDependency)]
public class CompanionsPlugin : BaseUnityPlugin
{
    public const string Guid = "com.e4manny.rheacompanion";
    public const string Version = "1.0.0";

    internal static ManualLogSource Log;
    internal static ConfigEntry<KeyboardShortcut> OpenShortcut;
    internal static ConfigEntry<bool> ShowMenuButton;
    internal static ConfigEntry<bool> ShowTaskBarButton;
    internal static ConfigEntry<bool> ShowChatBubble;
    internal static ConfigEntry<bool> RaidReshape;
    internal static ConfigEntry<string> RaidReshapePreset;
    internal static ConfigEntry<bool> RaidOrbit;
    internal static ConfigEntry<bool> RaidFollow;
    internal static ConfigEntry<bool> RaidTrace;
    internal static ConfigEntry<bool> RaidCallouts;
    internal static ConfigEntry<Raid.HerAim> RaidAim;
    internal static ConfigEntry<bool> RaidAutoHeal;
    internal static ConfigEntry<KeyboardShortcut> RaidHealKey;
    internal static ConfigEntry<KeyboardShortcut> RaidBagKey;
    internal static ConfigEntry<KeyboardShortcut> RaidSearchKey;
    internal static ConfigEntry<int> RaidLootWorth;
    internal static ConfigEntry<KeyboardShortcut> RaidStimKey;
    internal static ConfigEntry<KeyboardShortcut> RaidWheelKey;
    internal static ConfigEntry<bool> RaidStims;
    internal static ConfigEntry<bool> RaidHealPanel;
    internal static ConfigEntry<KeyboardShortcut> RaidTalkKey;
    internal static ConfigEntry<KeyboardShortcut> SpotKey;
    internal static ConfigEntry<bool> HangDumps;

    /// <summary>Folder players drop their own portrait images into.</summary>
    internal static string PortraitFolder { get; private set; }

    private void Awake()
    {
        Log = Logger;

        OpenShortcut = Config.Bind("General", "Open Companions", new KeyboardShortcut(KeyCode.F7),
            "Opens the Companions screen from the main menu.");
        ShowMenuButton = Config.Bind("General", "Show menu button", true,
            "Adds a COMPANIONS button next to the other main menu buttons.");
        ShowTaskBarButton = Config.Bind("General", "Show taskbar button", true,
            "Adds a COMPANIONS tab to the bottom taskbar, next to HIDEOUT.");

        ShowChatBubble = Config.Bind("General", "Show chat bubble", true,
            "Shows a chat bubble over the menus when a story character is waiting to talk to you. Click it to open the conversation.");

        RaidReshape = Config.Bind("Rhea in raid", "Fem Reshape her like a player", true,
            "With Fem Reshape Everything: her body is reshaped like another player's, with the preset below. Off: Fem Reshape treats her as any PMC bot "
            + "(reshaped only with its \"PMC bots\" switch on).");
        RaidReshapePreset = Config.Bind("Rhea in raid", "Fem Reshape preset for her", "Rhea",
            "With \"Fem Reshape her like a player\" on: the name of a preset saved in Fem Reshape's PRESETS page; her body takes its shape, "
            + "whatever your own sliders are. Empty: she gets Fem Reshape's sliders, as your character does. Read each time she comes in.");
        RaidOrbit = Config.Bind("Rhea in raid", "Keep her out of ORBIT", true,
            "With ORBIT: she is kept out of its squads and never put to sleep. Off: ORBIT handles her as any bot.");
        RaidFollow = Config.Bind("Rhea in raid", "She follows you", true,
            "Off (for testing): she doesn't follow you and acts as any PMC bot on your side.");
        RaidTrace = Config.Bind("Rhea in raid", "Detailed log", true,
            "Writes each step of her first 30 seconds in a raid to the log, to find out what went wrong if something does.");
        RaidCallouts = Config.Bind("Rhea in raid", "She calls out contacts", true,
            "When she spots an enemy she says where it is: a line on screen (direction from where you face, distance) and a voice line.");
        RaidAim = Config.Bind("Rhea in raid", "Her aim", Raid.HerAim.Marksman,
            "Marksman: a tight spread, quick aim, little recoil, sharp eyes, and she goes for the head or chest. "
            + "Sharp: better than a PMC bot, aiming where SAIN would. SAIN: as any impossible PMC. Read as she comes in.");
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
            + "Wait here / Follow me, Go there, Watch there, Regroup on me, Heal me, Stim me (then click one of her injectors), "
            + "Open her bag, Search or take what you look at. Tap it instead to mark the enemy in your sights: she treats them as hostile "
            + "and engages. Mouse3 is the mouse's back side button. Clear it to switch the wheel off.");
        RaidHealPanel = Config.Bind("Rhea in raid", "Healing panel", true,
            "A small panel at the bottom of the screen while she treats you: what she is doing, with what, how far along, and what is next.");

        RaidTalkKey = Config.Bind("Rhea in raid", "Key: talk to her", new KeyboardShortcut(KeyCode.F),
            "Where she has something to say about a place, she comes over and you talk; the raid is paused meanwhile. Also in the menu when you look at her. With something else under the crosshair the key is the game's.");
        SpotKey = Config.Bind("Debug", "Key: note this spot", new KeyboardShortcut(KeyCode.F9),
            "In a raid: writes where you stand and which way you face to BepInEx/RheaSpots.log. For marking where her scenes happen.");

        HangDumps = Config.Bind("Debug", "Dump threads when the game hangs", true,
            "When the game draws no frame for 20 seconds, ask Mono to write every thread's stack to BepInEx/RheaHangDumps "
            + "(at most three times a session). Changes nothing in the game; for finding freezes. Read at game start.");
        if (HangDumps.Value)
        {
            try
            {
                Util.HangWatch.Start(BepInEx.Paths.BepInExRootPath);
                Log.LogInfo($"Hang watch: on; a freeze of 20 s writes thread dumps into {Util.HangWatch.Folder}");
            }
            catch (Exception ex)
            {
                Log.LogWarning($"Hang watch: couldn't start: {ex.Message}");
            }
        }

        var pluginFolder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? BepInEx.Paths.PluginPath;
        PortraitFolder = Path.Combine(pluginFolder, "Portraits");
        Directory.CreateDirectory(PortraitFolder);

        WinterDecalFix.Init();
        new MenuScreenAwakePatch().Enable();
        new MenuTaskBarAwakePatch().Enable();
        new InputBlockPatch().Enable();
        try
        {
            new ProductionEnergyPatch().Enable();
        }
        catch (Exception ex)
        {
            // Crafts only keep their own speed
            Log.LogWarning($"Couldn't hook the hideout's craft timers: {ex.Message}");
        }

        try
        {
            new RaidStartedPatch().Enable();
        }
        catch (Exception ex)
        {
            // Only the story's touches to the maps are lost
            Log.LogWarning($"Couldn't hook the start of a raid: {ex.Message}");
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
        Hook(new QuestHandoverItemsPatch(), "the items a task hand-in offers");
        Hook(new QuestHandoverWeaponsPatch(), "the guns a task hand-in offers");
        Hook(new QuestHandoverMoneyButtonPatch(), "a task's money hand-in button");
        Hook(new FleaSearchAwayPatch(), "the flea market's searches");
        Hook(new FleaOfferAwayPatch(), "an item's flea market offer");
        Hook(new CarryLimitAwayPatch(), "the carry limit of figurines away");
        Hook(new RaidItemLimitAwayPatch(), "the raid item limit away");
        Hook(new TraderTasksOnlyPatch(), "a trader open for tasks only");
        Hook(new QuestHandoverElsewherePatch(), "hand-ins with a trader who isn't here");
        Hook(new InsurersTasksOnlyPatch(), "the insurers list");
        Hook(new SkipInsuranceWithNoInsurersPatch(), "the insurance screen with nobody to insure with");
        Hook(new RepairersTasksOnlyPatch(), "the repairers list");

        HideoutCatHooks.Init();

        // Rhea in raid: each hook on its own; without the death and raid-end hooks she isn't asked for
        Raid.Follow.Register();
        var raidHooks = HookRaid(new Raid.AlongKillPatch(), "her going down")
                        & HookRaid(new Raid.AlongNoCreditPatch(), "nobody credited with her")
                        & HookRaid(new Raid.AlongPatchUpPatch(), "patching her up")
                        & HookRaid(new Raid.AlongRaidStopPatch(), "the raid's end (her report)");
        HookRaid(new Raid.AlongGroupEnemyPatch(), "her group's enemies");
        HookRaid(new Raid.AlongMemoryEnemyPatch(), "her memory's enemies");
        HookRaid(new Raid.AlongNewGroupPatch(), "bots that spawn after her");
        HookRaid(new Raid.AlongPreloadPatch(), "loading her while the raid loads");
        HookRaid(new Raid.AlongSharedEnemyPatch(), "your enemies are hers");
        HookRaid(new Raid.AlongKillCountPatch(), "her kill count");
        HookRaid(new Raid.AlongHitCountPatch(), "her hit count");
        HookRaid(new Raid.AlongAimPartPatch(), "her aiming for the head or chest");
        HookRaid(new Raid.AlongAimSwingPatch(), "her aim not thrown off by turning onto a target");
        HookRaid(new Raid.SupportMenuOnHerPatch(), "the menu when you look at her");
        HookRaid(new Raid.SupportSearchBodyPatch(), "having her search a body");
        HookRaid(new Raid.SupportSearchContainerPatch(), "having her search a container");
        HookRaid(new Raid.SupportHandsGuardPatch(), "keeping the gun in her hands hers");
        HookRaid(new Raid.SupportHerGearSearchedPatch(), "her gear open to you, nothing hidden");
        HookRaid(new Raid.SupportHerGearKnownPatch(), "her gear known to you");
        HookRaid(new Raid.SupportHerContainersSearchedPatch(), "her containers searched");
        HookRaid(new Raid.SupportHerGearExaminedPatch(), "her gear examined");
        Raid.TalkPause.Hooked = HookRaid(new Raid.TalkPauseUpdatePatch(), "pausing the raid while you talk")
                                & HookRaid(new Raid.TalkPauseFixedPatch(), "pausing the raid while you talk (physics)");
        HookRaid(new Raid.TalkPauseBotsPatch(), "pausing the bots while you talk");
        HookRaid(new Raid.TalkPausePosePatch(), "her hands on her gun while you talk");
        HookRaid(new Raid.AlongHitErrorPatch(), "logging hits that throw");
        HookRaid(new Raid.AlongDamageErrorPatch(), "catching her death throwing in the damage code");
        HookRaid(new Raid.AlongGetHitErrorPatch(), "keeping a hit on her heard by SAIN even if her bot's reaction throws");
        HookRaid(new Raid.AlongGameEndTracePatch(), "logging the way back from a raid");
        HookRaid(new Raid.AlongSessionResultTracePatch(), "logging the results screens");
        HookRaid(new Raid.AlongMainMenuTracePatch(), "logging the return to the menu");
        if (!raidHooks)
        {
            Raid.Follow.Disable("a game hook she needs failed");
        }

        Log.LogInfo($"Companions {Version} loaded");
    }

    private static void Hook(ModulePatch patch, string what)
    {
        try
        {
            patch.Enable();
        }
        catch (Exception ex)
        {
            Log.LogWarning($"Travel: couldn't hook {what}: {ex.Message}");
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

    private void Update()
    {
        Util.HangWatch.Beat();
        MenuHooks.SyncWithMenu();
        TaskBarHooks.Sync();
        AttentionBubble.Tick();
        CraftSpeed.Tick();
        Travel.Tick();
        KitScreen.Tick();
        HideoutCatHooks.Tick();
        Raid.Along.Tick();
        Raid.TalkPause.Tick();
        Raid.SpotNotes.Tick();

        if (OpenShortcut.Value.IsDown() && MenuHooks.IsMainMenuVisible && !CompanionScreen.IsOpen)
        {
            CompanionScreen.Open();
        }
    }
}
