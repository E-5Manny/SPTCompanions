using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.InventoryLogic;
using SPTCompanions.Client.Net;
using UnityEngine;
using UnityEngine.AI;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Rhea on the player's raid. When she was asked along, the server answers the raid's start with her
/// bot (a USEC PMC with her look and her kit under fresh ids); she is brought in beside the player through
/// the game's own bot creator, in a group of her own that has the player for an ally (<see cref="Hostility"/>),
/// and followed by a BigBrain layer. A killing hit puts her down: she falls like anyone else (nobody is
/// credited with her) and gets herself home hurt. As the raid stops, what she carries (or what is left on her
/// body), her limbs and her kills go back to the server before the raid's own end.
///
/// Everything here runs from <see cref="Tick"/> on the game's main thread: the server's answer and the loading
/// are looked at each frame rather than awaited, so nothing of hers ever touches the game from another thread.
/// </summary>
internal static partial class Along
{
    private const string Tag = "Rhea in raid";

    private static readonly EBodyPart[] Limbs =
    {
        EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach, EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg,
    };

    private enum Step
    {
        Off,      // not on this raid
        Asking,   // waiting for the server's answer
        Loading,  // her look and kit being loaded
        Ready,    // loaded; waiting for the raid to start
        Bringing, // the game is making her bot
        In,       // in the raid (or down in it)
    }

    private static Step _step;
    private static float _stepFrom;

    /// <summary>Counts raids, so a bot the game finishes making after its raid is over is dropped.</summary>
    private static int _raid;

    /// <summary>Her bot's profile id while she is on this raid (from the server's answer, before she spawns).</summary>
    internal static string ProfileId { get; private set; }

    /// <summary>Her bot once spawned; null before, and again once she has gone down.</summary>
    internal static BotOwner Bot { get; private set; }

    /// <summary>Her own group: no other USEC bot joins it, and the player is its ally.</summary>
    internal static BotsGroup Group { get; private set; }

    /// <summary>The player she follows.</summary>
    internal static Player Main { get; private set; }

    internal static int Kills;

    /// <summary>Her hits on others this raid (not kills): how well her aim works, for the log.</summary>
    internal static int Hits;

    private static string _botId;
    private static string _name = "Rhea";
    private static GameWorld _world;
    private static bool _started;
    private static bool _scav;
    private static string _refusal;
    private static Task<AlongProfileResponse> _asking;
    private static Il2CppSystem.Threading.Tasks.Task _loading;
    private static Il2CppSystem.Threading.Tasks.Task _bringing;
    private static Profile _profile;

    /// <summary>Her bot as the server answered it: what she is made from again when she is patched up.</summary>
    private static JsonNode _answer;

    // Patching her up (Along.PatchUp.cs): where she fell, while her bot is made again
    private static bool _reviving;
    private static Vector3? _backAt;

    // Where she was put as she came in, and until when it is watched that she stays near it
    private const float PutWatch = 10f;
    private const float PutSlack = 25f;
    private static Vector3 _putAt;
    private static float _putUntil = -1f;
    private static float _nextPlace;
    private static bool _waitsForMap;
    private static AlongReportRequest _down;
    private static Corpse _corpse;
    private static bool _reported;

    // Handed to the game: kept, so they are never collected while it holds them
    private static Il2CppSystem.Func<BotOwner, BotZone, BotSpawnBossAndGroupParams, BotsGroup> _makeGroup;
    private static Il2CppSystem.Action<BotOwner> _spawned;

    private static readonly HashSet<string> TracedOnce = new HashSet<string>();
    private static float _traceFrom;
    private static float _traceUntil = -1f;
    private static float _nextLook;
    private static float _nextFight;
    private static float _nextFightLine;
    private static string _lastLayer;
    private static string _lastAction;

    internal static bool Active => ProfileId != null;

    internal static bool IsHer(IPlayer player) => ProfileId != null && player != null && player.ProfileId == ProfileId;

    // Asked of every PMC bot each time its brain looks at our layers, so by pointer once she is in (an id is copied out of the game each time)
    internal static bool IsHer(BotOwner bot) =>
        ProfileId != null && bot != null && (Bot != null ? bot.Pointer == Bot.Pointer : bot.ProfileId == ProfileId);

    internal static bool IsMain(IPlayer player) => player != null && Main != null && player.ProfileId == Main.ProfileId;

    internal static string Name => _name;

    /// <summary>She is down for this raid.</summary>
    internal static bool IsDown => _down != null;

    /// <summary>
    /// From the preload patch, while the raid is still loading: asks the server whether she comes and, if she
    /// does, loads her look and kit, so the raid's start can bring her in at once.
    /// </summary>
    internal static void Preload(GameWorld world, bool scav)
    {
        if (RaidWorld.OnMap(world))
        {
            Ask(world, scav, "while the raid loads");
        }
    }

    /// <summary>From the raid start patch: she can come in now, with the answer asked for while the raid loaded, or it is asked for now.</summary>
    internal static void RaidStarted(GameWorld world)
    {
        if (!RaidWorld.OnRaid(world) || world.MainPlayer == null)
        {
            return;
        }

        if (_world != world || (_step == Step.Off && _refusal == null))
        {
            Ask(world, world.MainPlayer.Side == EPlayerSide.Savage, "as the raid starts");
        }

        Main = world.MainPlayer;
        _started = true;
    }

    private static void Ask(GameWorld world, bool scav, string when)
    {
        _raid++;
        Reset();
        if (!Follow.Ready)
        {
            // Without the follow layer she would wander off as any PMC would: she isn't asked for at all, so the
            // server keeps her asked for the next raid
            CompanionsPlugin.Log.LogInfo($"{Tag}: not asking for her: {Follow.Missing}.");
            return;
        }

        CompanionsPlugin.Log.LogInfo($"{Tag}: asking for her {when} ({world.LocationId}).");
        _world = world;
        _scav = scav;
        _asking = CompanionApi.AlongProfile(world.LocationId, scav);
        Go(Step.Asking);
    }

    private static void Go(Step step)
    {
        _step = step;
        _stepFrom = Time.realtimeSinceStartup;
    }

    private static float Took => Time.realtimeSinceStartup - _stepFrom;

    /// <summary>One look at how far she is on her way in: what is done moves her on, what failed leaves her at home.</summary>
    private static void Come()
    {
        // The save knows she went out: with no report at the end, her kit comes home as it left
        try
        {
            switch (_step)
            {
                case Step.Asking when _asking.IsCompleted:
                    Answered();
                    break;

                case Step.Loading when _loading.IsCompleted:
                    if (_loading.IsFaulted || _loading.IsCanceled)
                    {
                        throw new InvalidOperationException($"her look and kit didn't load: {_loading.Exception?.Message}");
                    }

                    CompanionsPlugin.Log.LogInfo($"{Tag}: her look and kit loaded {(_started ? "in the raid" : "while the raid loads")} ({Took:0.0} s).");
                    Go(Step.Ready);
                    break;

                case Step.Ready when _started:
                    Bring();
                    break;

                case Step.Bringing when _bringing is { IsFaulted: true }:
                    throw new InvalidOperationException($"the game couldn't make her bot: {_bringing.Exception?.Message}");

                case Step.Bringing when Took > 60f:
                    throw new InvalidOperationException("the game hasn't made her bot after a minute");
            }

            if (_refusal != null && _started)
            {
                if (_refusal.Length > 0 && !_scav)
                {
                    EFT.Communications.NotificationManager.DisplayWarningNotification(_refusal);
                }

                _refusal = null;
                _started = false;
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"{Tag}: couldn't bring her into the raid ({_step}): {ex}");
            _raid++;
#if RHEA_ORDERS
            if (_reviving)
            {
                StaysDown();
                return;
            }
#endif
            Reset();
            _refusal = null;
        }
    }

    private static void Answered()
    {
        if (_asking.IsFaulted || _asking.IsCanceled)
        {
            throw new InvalidOperationException($"couldn't ask the server: {_asking.Exception?.GetBaseException().Message}");
        }

        var answer = _asking.Result;
        _asking = null;
        if (answer == null || !answer.Along || answer.Profile == null)
        {
            _refusal = answer?.Reason ?? "";
            CompanionsPlugin.Log.LogInfo($"{Tag}: she isn't coming{(_refusal.Length > 0 ? $": {_refusal}" : ".")}");
            Go(Step.Off);
            return;
        }

        _botId = answer.BotId ?? (string)answer.Profile["_id"];
        _name = string.IsNullOrEmpty(answer.Nickname) ? "Rhea" : answer.Nickname;
        _answer = answer.Profile;
        _profile = new Profile(answer.Profile.ToJsonString().ParseJsonTo<ProfileDescriptor>());
        Load("she's coming");
    }

    private static void Load(string why)
    {
        var paths = new Il2CppSystem.Collections.Generic.List<ResourceKey>(_profile.GetAllPrefabPaths(false));
        _loading = Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(ObjectsFactory.PoolsCategory.Raid, ObjectsFactory.AssemblyType.Local,
            paths.Cast<Il2CppSystem.Collections.Generic.ICollection<ResourceKey>>(), Diz.Jobs.JobYieldPriority.General, null, ObjectsFactory.DefaultCancellationToken);
        CompanionsPlugin.Log.LogInfo($"{Tag}: {why}; loading her look and kit ({paths.Count} thing(s)).");
        Go(Step.Loading);
    }

    /// <summary>Has the game make her bot, beside the player as they stand now.</summary>
    private static void Bring()
    {
        var game = Singleton<IBotGame>.Instance;
        var spawner = game?.BotsController?.BotSpawner;
        var creator = spawner?._botCreator?.TryCast<BotCreatorClient>();
        if (creator == null)
        {
            // The bots' side of the raid may still be setting itself up
            if (Took > 60f)
            {
                throw new InvalidOperationException("the game's bot spawner isn't there");
            }

            return;
        }

        // Never off the bots' map: the game puts a bot that stands there somewhere else, 185 m away on Interchange
        if (Time.time < _nextPlace)
        {
            return;
        }

        if (!Place(out var position))
        {
            _nextPlace = Time.time + 0.5f;
            if (!_waitsForMap)
            {
                _waitsForMap = true;
                CompanionsPlugin.Log.LogInfo($"{Tag}: you came in at {Main.Position} on {_world.LocationId}, with none of the bots' map within {NearMap:0} m; "
                                             + "she comes in once you reach it.");
                EFT.Communications.NotificationManager.DisplayMessageNotification($"{_name} catches up with you further in.");
            }

            return;
        }

        var raid = _raid;
        ProfileId = _profile.Id;
        TracedOnce.Clear();
        _putAt = position;
        var zone = spawner.GetClosestZone(position, out _);
        var corePoint = NearestCorePoint(game.BotsController, position);
        _traceFrom = Time.time;
        _traceUntil = CompanionsPlugin.RaidTrace.Value ? Time.time + 30f : -1f;
        _nextLook = Time.time + 1f;
        CompanionsPlugin.Log.LogInfo($"{Tag}: bringing {_name} in on {_world.LocationId}, {Vector3.Distance(position, Main.Position):0.0} m from you "
                                     + $"at {position}{(_waitsForMap ? $", after {Took:0} s off the bots' map" : "")} (zone {zone?.name}, core point {corePoint}).");

        _makeGroup = new Func<BotOwner, BotZone, BotSpawnBossAndGroupParams, BotsGroup>((bot, botZone, _) => MakeGroup(spawner, bot, botZone));
        _spawned = new Action<BotOwner>(bot => Spawned(spawner, bot, raid));
        Go(Step.Bringing);
        _bringing = creator.ActivateBot(_profile, new PositionNote(position, corePoint, false), zone, new BotSpawnBossAndGroupParams(),
            _makeGroup, _spawned, Il2CppSystem.Threading.CancellationToken.None);
    }

    /// <summary>Where she is put: on the bots' map, beside the player, or where she fell when she gets back up. False when there is none near.</summary>
    private static bool Place(out Vector3 position)
    {
        if (_backAt is { } fell)
        {
            if (NavMesh.SamplePosition(fell, out var near, NearMap, NavMesh.AllAreas) && Mathf.Abs(near.position.y - fell.y) < 3f)
            {
                position = near.position;
                return true;
            }
        }

        return TryBeside(Main, out position);
    }

    /// <summary>
    /// Her first seconds in: if the game has moved her far from where she was put, and from the player, she is put
    /// beside them again. Once: the log says from where to where.
    /// </summary>
    private static void KeepPut()
    {
        if (Time.time > _putUntil || Bot == null || Bot.IsDead || IsDown)
        {
            return;
        }

        var at = Bot.Position;
        if (Vector3.Distance(at, _putAt) < PutSlack || Vector3.Distance(at, Main.Position) < PutSlack || !TryBeside(Main, out var to))
        {
            return;
        }

        _putUntil = -1f;
        Bot.Mover.Stop();
        Bot.Mover.Teleport(to);
        CompanionsPlugin.Log.LogWarning($"{Tag}: the game moved her {Vector3.Distance(at, _putAt):0} m, from {_putAt} to {at} (zone {Bot.BotsGroup?.BotZone?.name}); "
                                        + $"put back beside you, now {Vector3.Distance(Bot.Position, Main.Position):0.0} m from you.");
    }

    /// <summary>A group of her own, as the spawner makes one for a boss: no other bot joins it. The player is its ally from the start.</summary>
    private static BotsGroup MakeGroup(BotSpawner spawner, BotOwner bot, BotZone zone)
    {
        Trace("making her group");
        var group = spawner.CreateNewGroup(bot, zone, true);
        try
        {
            Group = group;
            Hostility.Befriend(group, Main);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"{Tag}: couldn't make you her ally: {ex}");
        }

        return group;
    }

    private static void Spawned(BotSpawner spawner, BotOwner bot, int raid)
    {
        // Called by the game: nothing may get out of here
        try
        {
            Trace("the game made her bot");
            if (raid != _raid)
            {
                bot.LeaveData.RemoveFromMap();
                return;
            }

            // What the spawner gives every bot it makes (ActivateBotCallback) and this path skips. On 4.1 every hit on
            // her threw without it, and nothing that listens for hits (cover, healing) ever heard she was hit.
            if (bot.SpawnProfileData == null)
            {
                var settings = bot.Profile.Info.Settings;
                bot.SpawnProfileData = new GetProfileDataParams(EPlayerSide.Usec, settings.Role, settings.BotDifficulty, 999f, new BotSpawnParams())
                    .Cast<IGetProfileData>();
            }

            Bot = bot;
            _putUntil = Time.time + PutWatch;
            Go(Step.In);

            // What the spawner does for its own bots, so its count and its despawn stay right
            spawner._bots.Add(bot);
            spawner._allBotsCount += 1;
            spawner.AfterCreation(bot);

            // A PMC bot leaves the raid by itself after a while; she goes when the player goes
            if (bot.Exfiltration is { } leaving)
            {
                leaving._timeToExfiltration = float.MaxValue;
                leaving._leaveTime = float.MaxValue;
            }

            OwnSettings(bot);

#if RHEA_FIGHTS
            SharpenAim(bot);
#endif
            CompanionsPlugin.Log.LogInfo($"{Tag}: {_name} is in the raid (bot {bot.ProfileId}, {bot.Profile.Info.Settings.Role}, "
                                         + $"{bot.Profile.Info.Settings.BotDifficulty}, a group of her own, {Took:0.0} s).");
            World.HeadCheck.Log(Tag, bot.GetPlayer.PlayerBody);
#if RHEA_ORDERS
            View.Start();
            if (_reviving)
            {
                BackUp(bot);
                return;
            }
#endif
            EFT.Communications.NotificationManager.DisplayMessageNotification($"{_name} is with you.");
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"{Tag}: bringing her in went wrong: {ex}");
        }
    }

    /// <summary>A point on the walkable ground a couple of metres behind the player, or where they stand.</summary>
    /// <summary>
    /// The game gives all bots of one role and difficulty the same settings objects (its copy of a bot's settings
    /// only copies the box they are in), so what is changed for her would change them for every such bot. She gets
    /// copies of the two we write to. And the snipers over a flare extract and the map's edge leave her to the
    /// player: they shoot any bot that follows them in, flare or not.
    /// </summary>
    private static void OwnSettings(BotOwner bot)
    {
        try
        {
            var files = bot.Settings.FileSettings;
            files.Aiming = files.Aiming.MemberwiseClone().Cast<BotGlobalAimingSettings>();
            files.Mind = files.Mind.MemberwiseClone().Cast<BotGlobalsMindSettings>();
            files.Mind.SNIPER_FIRE_IMMUNE = true;
            CompanionsPlugin.Log.LogInfo($"{Tag}: her settings are her own; border snipers leave her alone.");
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't give her settings of her own: {ex.Message}");
        }
    }

    /// <summary>How far from the player she may be put when the bots' map doesn't reach where they stand, in metres.</summary>
    internal const float NearMap = 8f;

    /// <summary>
    /// <see cref="Beside"/>, or the nearest bit of the bots' map on the player's level when they stand off it.
    /// False when there is none near: a bot put off the map doesn't stay there.
    /// </summary>
    internal static bool TryBeside(Player main, out Vector3 spot)
    {
        if (NavMesh.SamplePosition(main.Position, out _, 2f, NavMesh.AllAreas))
        {
            spot = Beside(main);
            return true;
        }

        if (NavMesh.SamplePosition(main.Position, out var near, NearMap, NavMesh.AllAreas)
            && Mathf.Abs(near.position.y - main.Position.y) < 3f)
        {
            spot = near.position;
            return true;
        }

        spot = main.Position;
        return false;
    }

    /// <summary>
    /// A spot a couple of metres from the player that she can walk to from where they stand: on the same
    /// floor (a roof or a balcony right above them is on the walkable surface too, but out of her reach),
    /// joined to the player's own spot by a path not much longer than the straight line. Behind them first.
    /// </summary>
    internal static Vector3 Beside(Player main)
    {
        if (!NavMesh.SamplePosition(main.Position, out var mine, 2f, NavMesh.AllAreas))
        {
            return main.Position;
        }

        var forward = main.Transform.forward;
        forward.y = 0f;
        forward = forward.sqrMagnitude > 0.01f ? forward.normalized : Vector3.forward;
        var path = new NavMeshPath();
        foreach (var angle in new[] { 180f, 150f, -150f, 120f, -120f, 90f, -90f, 60f, -60f, 30f, -30f, 0f })
        {
            foreach (var distance in new[] { 2.5f, 1.5f, 3.5f })
            {
                var want = mine.position + Quaternion.Euler(0f, angle, 0f) * forward * distance;
                if (!NavMesh.SamplePosition(want, out var hit, 1f, NavMesh.AllAreas)
                    || Mathf.Abs(hit.position.y - mine.position.y) > 1f
                    || !NavMesh.CalculatePath(mine.position, hit.position, NavMesh.AllAreas, path)
                    || path.status != NavMeshPathStatus.PathComplete
                    || Length(path) > Vector3.Distance(mine.position, hit.position) * 1.5f + 1f)
                {
                    continue;
                }

                return hit.position;
            }
        }

        // Nowhere to the side: on the player's own spot, which she can at least walk away from
        return mine.position;
    }

    /// <summary>Whether the player could see her now: in front of their camera and nothing solid between.</summary>
    internal static bool SeenBy(Player main, Player her)
    {
        var camera = Camera.main;
        if (camera == null || her == null)
        {
            return false;
        }

        var eye = camera.transform.position;
        var head = her.Position + Vector3.up * 1.5f;
        var to = head - eye;
        if (to.magnitude > 120f || Vector3.Angle(camera.transform.forward, to) > 65f)
        {
            return false;
        }

        return !Physics.Linecast(eye, head, LayerMask.GetMask("HighPolyCollider", "Terrain"), QueryTriggerInteraction.Ignore);
    }

    internal static float Length(NavMeshPath path)
    {
        var corners = path.corners;
        var length = 0f;
        for (var i = 1; i < corners.Length; i++)
        {
            length += Vector3.Distance(corners[i - 1], corners[i]);
        }

        return length;
    }

    private static int NearestCorePoint(BotsController controller, Vector3 position)
    {
        var points = controller?.CoversData?.AICorePointsHolder?.CorePoints;
        if (points == null || points.Count == 0)
        {
            return 0;
        }

        var best = points[0];
        var bestDistance = float.MaxValue;
        foreach (var point in points)
        {
            var distance = (point.Position - position).sqrMagnitude;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = point;
            }
        }

        return best.Id;
    }

    // The player's lead: where they were each second for the last few, so a push toward the enemy can be told
    private static readonly Vector3[] PlayerTrail = new Vector3[6];
    private static int _trailAt;
    private static int _trailCount;
    private static float _nextTrail;
    private static bool _leading;
    private static float _nextLeadLine;

    private static void TrackPlayer()
    {
        if (Main == null || Time.time < _nextTrail)
        {
            return;
        }

        _nextTrail = Time.time + 1f;
        PlayerTrail[_trailAt] = Main.Position;
        _trailAt = (_trailAt + 1) % PlayerTrail.Length;
        _trailCount = Math.Min(_trailCount + 1, PlayerTrail.Length);
    }

    // A push is only a push at close range: at 140 m, being a few metres nearer the enemy than her (taking cover on
    // the rocks a step ahead of her) sent her walking out into the open field toward Raiders. Being ahead of her
    // isn't leading either: she follows a few metres behind, so the player is always nearer an enemy in front of
    // them (in the Scav base that sent her out after a Scav). Leading is moving toward it. Once leading, it
    // holds a few seconds, so a step sideways doesn't flip her between pushing and holding.
    private const float LeadWithin = 50f;
    private const float LeadMoved = 6f;
    private const float LeadHold = 5f;
    private static float _leadUntil;
    // She never takes point: a push stops before she is this much nearer the enemy than the player
    private const float PointMargin = 2f;
    // Falling back: the player has moved this far away from the enemy in the last five seconds
    private const float BackMoved = 4f;
    private const float BackHold = 6f;
    private static float _backUntil;
    private static bool _fallingBack;
    private static float _nextBackLine;

    /// <summary>
    /// The player is leading toward that spot (an enemy's last known place, within 50 m of them): they have moved
    /// toward it in the last five seconds. Then she pushes in with them, behind them; otherwise she holds and covers.
    /// </summary>
    internal static bool PlayerLeads(Vector3 target)
    {
        var her = Bot;
        // Holding a spot she fights from it: nobody's push takes her off it
        if (Main == null || her == null || Command.Holding)
        {
            return false;
        }

        var now = Vector3.Distance(Main.Position, target);
        var leads = false;
        if (now <= LeadWithin && _trailCount == PlayerTrail.Length)
        {
            // The oldest sample is about five seconds ago
            var then = Vector3.Distance(PlayerTrail[_trailAt], target);
            leads = then - now >= LeadMoved;
        }

        if (leads)
        {
            _leadUntil = Time.time + LeadHold;
        }
        else if (_leading && now <= LeadWithin && Time.time < _leadUntil)
        {
            leads = true;
        }

        if (leads != _leading)
        {
            _leading = leads;
            if (CompanionsPlugin.RaidTrace.Value && Time.time >= _nextLeadLine)
            {
                _nextLeadLine = Time.time + 2f;
                CompanionsPlugin.Log.LogInfo($"{Tag}: {(leads ? "you're leading; she pushes with you" : "you've stopped pushing; she holds and covers")} "
                                             + $"(you {now:0} m from the enemy's last place, she {Vector3.Distance(her.Position, target):0} m).");
            }
        }

        return leads;
    }

    /// <summary>
    /// A push toward that spot would put her ahead of the player: she is already about as near it as they are.
    /// The player always takes point (the user's rule for her: support, never the one going in first).
    /// </summary>
    internal static bool TakesPoint(Vector3 target)
    {
        var her = Bot;
        if (Main == null || her == null)
        {
            return false;
        }

        return Vector3.Distance(her.Position, target) < Vector3.Distance(Main.Position, target) + PointMargin;
    }

    /// <summary>
    /// The player is falling back from that spot: they have moved 4 m or more away from it in the last five
    /// seconds. Then she goes with them instead of holding where she is (holds a few seconds once on).
    /// </summary>
    internal static bool PlayerFallsBack(Vector3 target)
    {
        var her = Bot;
        if (Main == null || her == null || Command.Holding)
        {
            return false;
        }

        var back = false;
        if (_trailCount == PlayerTrail.Length)
        {
            var then = Vector3.Distance(PlayerTrail[_trailAt], target);
            back = Vector3.Distance(Main.Position, target) - then >= BackMoved;
        }

        if (back)
        {
            _backUntil = Time.time + BackHold;
        }
        else if (_fallingBack && Time.time < _backUntil)
        {
            back = true;
        }

        if (back != _fallingBack)
        {
            _fallingBack = back;
            if (CompanionsPlugin.RaidTrace.Value && Time.time >= _nextBackLine)
            {
                _nextBackLine = Time.time + 2f;
                CompanionsPlugin.Log.LogInfo($"{Tag}: {(back ? "you're falling back; she comes with you" : "you've stopped falling back")} "
                                             + $"({Vector3.Distance(Main.Position, her.Position):0} m from you).");
            }
        }

        return back;
    }

    /// <summary>She was hit in the last few seconds (by the game's memory of her being hit).</summary>
    internal static bool HitRecently(BotOwner bot, float seconds)
    {
        try
        {
            var memory = bot?.Memory;
            return memory != null && memory.LastTimeHit > 0f && Time.time - memory.LastTimeHit < seconds;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Where the enemy her brain is after was last known to be, or null with none.</summary>
    internal static Vector3? EnemyPlace(BotOwner bot) => EnemyPlace(bot, out _);

    /// <summary>
    /// Where her enemy is or was last known to be, and how many seconds ago (0 when she sees them): with none in
    /// sight, whoever the player is shooting at; then SAIN's own knowledge (seen, heard, or told by the group), else the game's last sighting. Null with none.
    /// </summary>
    internal static Vector3? EnemyPlace(BotOwner bot, out float age)
    {
        age = float.MaxValue;
        try
        {
            var enemy = bot?.Memory?.GoalEnemy;
            if (enemy?.Person != null && enemy.IsVisible)
            {
                age = 0f;
                return enemy.Person.Position;
            }

            // The player's own fight comes before one she has only heard: they were shooting Scavs in front of them while
            // she kept her eyes on somebody else, or on nobody (2026-12-31)
            if (!Command.Holding && YourTarget(out var yours, out age))
            {
                return yours;
            }

            if (Sain.Known(bot, out var known, out age))
            {
                return known;
            }

            if (enemy?.Person == null || !enemy.HaveSeen)
            {
                return null;
            }

            age = Time.time - enemy.TimeLastSeenReal;
            return enemy.EnemyLastPositionReal;
        }
        catch
        {
            return null;
        }
    }

    // Dead by her health, seen from Tick: the game's own death method can't be patched on 5.0 (it is copied into its callers)
    private static float _deadSince = -1f;

    /// <summary>
    /// She has gone down when her health says so. The game lets her fall like anyone else; what she had and how
    /// she was are noted then. She stays down for this raid, and is home, hurt, after it.
    /// </summary>
    private static void Watch()
    {
        var her = Bot;
        if (her == null || _down != null)
        {
            return;
        }

        var player = her.GetPlayer;
        if (player == null || player.HealthController == null || player.HealthController.IsAlive)
        {
            _deadSince = -1f;
            return;
        }

        if (_deadSince < 0f)
        {
            _deadSince = Time.time;
        }

        // The game makes her body in the same hit or the frame after; a second is plenty
        if (player.Corpse == null && Time.time - _deadSince < 1f)
        {
            return;
        }

        Fell(player);
    }

    private static readonly float[] LimbWas = new float[Limbs.Length];
    private static bool _limbsKnown;

    /// <summary>With the detailed log on: each hit on her, by which limb lost how much, who did it and from how far.</summary>
    private static void HitTrace()
    {
        var player = Bot?.GetPlayer;
        if (!CompanionsPlugin.RaidTrace.Value || _down != null || player == null || player.HealthController is not { } health)
        {
            return;
        }

        string lost = null;
        for (var i = 0; i < Limbs.Length; i++)
        {
            var value = health.GetBodyPartHealth(Limbs[i]);
            // Bleeding takes a little at a time; a hit takes more at once
            if (_limbsKnown && LimbWas[i] - value.Current >= 3f)
            {
                lost = (lost == null ? "" : lost + ", ") + $"{Limbs[i]} -{LimbWas[i] - value.Current:0} ({value.Current:0}/{value.Maximum:0})";
            }

            LimbWas[i] = value.Current;
        }

        _limbsKnown = true;
        if (lost != null)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: she is hit: {lost}{By(player)}.");
        }
    }

    /// <summary>Who hurt her last, for the log.</summary>
    private static string By(Player player)
    {
        try
        {
            var who = player.LastAggressor;
            return who == null ? $", by {player.LastDamageType}"
                : $", by {(IsMain(who) ? "YOU" : who.Profile?.Info?.Settings?.Role.ToString() ?? "someone")} {Vector3.Distance(player.Position, who.Position):0} m off ({player.LastDamageType})";
        }
        catch (Exception ex)
        {
            return $" (by whom is unknown: {ex.GetType().Name})";
        }
    }

    private static void Fell(Player player)
    {
        var her = Bot;
        _down = Report("withdrew", player.Profile.Inventory.Equipment, player.HealthController);
        _corpse = player.Corpse;
        Bot = null;
        CompanionsPlugin.Log.LogInfo($"{Tag}: {_name} is down ({player.LastDamageType}); {_down.Items?.Count ?? 0} item(s) on her, "
                                     + $"{Kills} kill(s){(_corpse == null ? "; the game made no body" : "")}. "
                                     + $"Limbs: {string.Join(", ", _down.Limbs.Select(l => $"{l.Part} {l.Current:0}/{l.Max:0}"))}{By(player)}.");
#if RHEA_ORDERS
        Command.Reset();
        EFT.Communications.NotificationManager.DisplayMessageNotification(_corpse == null
            ? $"{_name} is down. She'll get herself home once the raid is over."
            : $"{_name} is down. Patch her up with a med kit, or she'll get herself home once the raid is over.");
#else
        EFT.Communications.NotificationManager.DisplayMessageNotification($"{_name} is down. She'll get herself home once the raid is over.");
#endif
        if (_corpse != null)
        {
            return;
        }

        // Dead with no body: the game's death broke off half-way, and she would stand there frozen
        try
        {
            her.LeaveData.RemoveFromMap();
            CompanionsPlugin.Log.LogInfo($"{Tag}: no body was made, so she is taken off the map.");
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't take her off the map: {ex.Message}");
        }
    }

    /// <summary>A line in the log during her first seconds in a raid, with the time since she was brought in.</summary>
    internal static void Trace(string what)
    {
        if (Time.time <= _traceUntil)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag} [+{Time.time - _traceFrom:0.00}s]: {what}");
        }
    }

    /// <summary>A trace line only the first time it comes up after she is brought in.</summary>
    internal static void TraceOnce(string what)
    {
        if (TracedOnce.Add(what))
        {
            Trace(what);
        }
    }

    private static float _threwAt = -100f;

    internal static void Tick()
    {
        if (_step == Step.Off && _refusal == null)
        {
            return;
        }

#if RHEA_TALKS
        if (_step == Step.In && Talk.BlocksInput)
        {
            // The raid stands still while they talk: nothing else of hers runs
            Talk.Tick();
            return;
        }
#endif

        Come();
        if (_step != Step.In)
        {
            return;
        }

        try
        {
            TrackPlayer();
            HitTrace();
            Watch();
            KeepPut();
            Hostility.Tick();
            OffMap.Tick();
#if RHEA_FIGHTS
            Callouts();
            CountHits();
            KeepAim();
#endif
#if RHEA_ORDERS
            Command.Tick();
            CommandWheel.Tick();
            Support.Tick();
#endif
#if RHEA_TALKS
            Talk.Tick();
#endif
            FightTrace();
            StateTrace();
        }
        catch (Exception ex)
        {
            if (Time.time - _threwAt > 10f)
            {
                _threwAt = Time.time;
                CompanionsPlugin.Log.LogWarning($"{Tag}: keeping up with her threw: {ex}");
            }
        }
    }

    private static void StateTrace()
    {
        // Its first moments she has no brain running yet, and the game throws when asked for its layer
        if (Time.time > _traceUntil || Time.time < _nextLook || (Bot != null && Bot.Brain?.BaseBrain == null))
        {
            return;
        }

        _nextLook = Time.time + 1f;
        var her = Bot;
        Trace(her == null ? "no bot"
            : $"{her.BotState}, {(her.IsDead ? "dead" : "alive")}, {Vector3.Distance(her.Position, Main.Position):0.0} m from you, "
              + $"layer {her.Brain?.ActiveLayerName() ?? "none"}");
    }

    /// <summary>
    /// With the detailed log on, all raid long: a line each time her brain changes layer or action, and every
    /// three seconds while it is out of our own layers (a fight): what she is doing, how far from the player,
    /// her enemy, whether she sees it and can shoot it, and her rounds.
    /// </summary>
    private static void FightTrace()
    {
        var her = Bot;
        if (!CompanionsPlugin.RaidTrace.Value || her == null || her.Brain?.BaseBrain == null || Main == null || Time.time < _nextFight)
        {
            return;
        }

        _nextFight = Time.time + 0.5f;
        try
        {
            var layer = her.Brain?.ActiveLayerName() ?? "none";
            var action = Follow.ActionName(her);
            var ours = layer.StartsWith("Rhea", StringComparison.Ordinal);
            var changed = layer != _lastLayer || action != _lastAction;
            if (!changed && (ours || Time.time < _nextFightLine))
            {
                return;
            }

            _lastLayer = layer;
            _lastAction = action;
            _nextFightLine = Time.time + 3f;

            var enemy = her.Memory?.GoalEnemy;
            var who = enemy?.Person == null ? "no enemy"
                : $"enemy {enemy.Person.Profile?.Info?.Settings?.Role.ToString() ?? enemy.Person.Side.ToString()} {Vector3.Distance(her.Position, enemy.Person.Position):0} m, "
                  + $"sees {(enemy.IsVisible ? "yes" : "no")}, can shoot {(enemy.CanShoot ? "yes" : "no")}";
            var rounds = "?";
            try
            {
                rounds = her.WeaponManager?.HaveBullets == true ? "has rounds" : "OUT OF ROUNDS";
            }
            catch
            {
                // Not every bot has its weapon manager ready
            }

            CompanionsPlugin.Log.LogInfo($"{Tag}: {(changed ? "now" : "still")} {layer} / {action}, "
                                         + $"{Vector3.Distance(her.Position, Main.Position):0.0} m from you, {who}, {rounds}{Looking(her)}"
                                         + (Command.Current == Command.Stance.Follow ? "" : $", told to {Command.Current.ToString().ToLowerInvariant()}"
                                            + (Command.Holding ? $" ({Vector3.Distance(her.Position, Command.Spot):0.0} m from her spot)" : ""))
                                         + ".");
        }
        catch (Exception ex)
        {
            Trace($"couldn't read her fight: {ex.Message}");
            _nextFight = Time.time + 10f;
        }
    }

    /// <summary>For the log: how far off she looks from the enemy she should be watching, and whether she is in front of the player.</summary>
    private static string Looking(BotOwner her) => EnemyPlace(her, out var age) is { } place && age <= 30f
        ? $", looking {Vector3.Angle(Flat(her.LookDirection), Flat(place - her.Position)):0}° off the enemy's place, {Ahead(place)}"
        : "";

    /// <summary>
    /// From the raid stop hook, before the game builds the raid's end: her report, sent and waited for.
    /// Nothing is sent when she never made it into the raid (the server keeps her kit as it left).
    /// </summary>
    internal static void RaidStopping()
    {
        // An answer or a spawn still under way belongs to a raid that is over; her first-seconds trace ends too
        _raid++;
        _traceUntil = -1f;
        if (!Active || _reported)
        {
            Reset();
            return;
        }

        _reported = true;
        try
        {
            // Killed in the very moment the raid ends (a grenade for the two of them): not seen by Tick yet
            if (Bot?.GetPlayer is { } player && player.HealthController is { IsAlive: false })
            {
                Fell(player);
            }

            var report = _corpse != null ? BodyReport()
                : _down != null ? DownReport()
                : Bot != null ? Report("out", Bot.Profile.Inventory.Equipment, Bot.GetPlayer.HealthController)
                : null;
            if (report == null)
            {
                CompanionsPlugin.Log.LogWarning($"{Tag}: the raid ended before {_name} was in it; nothing to report.");
                return;
            }

#if RHEA_FIGHTS
            SainFight.Summary();
#endif
            var sent = CompanionApi.AlongReportNow(report);
            CompanionsPlugin.Log.LogInfo($"{Tag}: report {(sent ? "sent" : "NOT sent")}: {report.Outcome}, {report.Items?.Count ?? 0} item(s), "
                                         + $"{Math.Round(report.Limbs.Sum(l => l.Current))}/{Math.Round(report.Limbs.Sum(l => l.Max))} health, {report.Kills} kill(s), {Hits} hit(s).");
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"{Tag}: her report failed: {ex}");
        }
        finally
        {
            Reset();
        }
    }

    /// <summary>An item and everything in it, in the game's own flat form.</summary>
    private static JsonArray Flat(Item item) => JsonNode.Parse(Singleton<ItemFactory>.Instance.TreeToFlatItems(item).ToJson())!.AsArray();

    /// <summary>What she has on her and how she is, as the server wants it.</summary>
    private static AlongReportRequest Report(string outcome, Item equipment, IHealthController health)
    {
        var report = new AlongReportRequest { BotId = _botId, Outcome = outcome, Kills = Kills };
        report.Items = Flat(equipment);
        foreach (var part in Limbs)
        {
            var value = health.GetBodyPartHealth(part);
            report.Limbs.Add(new AlongLimb { Part = part.ToString(), Current = value.Current, Max = value.Maximum });
        }

        return report;
    }

    /// <summary>
    /// Down at the raid's end: what is still on her body (the player may have taken things off it, and
    /// those are theirs now), with her limbs as she fell.
    /// </summary>
    private static AlongReportRequest BodyReport()
    {
        var report = _down;
        try
        {
            report.Items = Flat(_corpse.ItemOwner.RootItem);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't read her body, so what she had as she fell goes in the report: {ex.Message}");
        }

        report.Kills = Kills;
        return report;
    }

    /// <summary>Down with no body left to read: what she had as she fell.</summary>
    private static AlongReportRequest DownReport()
    {
        _down.Kills = Kills;
        return _down;
    }

    private static void Reset()
    {
#if RHEA_TALKS
        // First: it lets go of the pause and of the camera
        Talk.Reset();
#endif
        OffMap.Reset();
        _deadSince = -1f;
        _limbsKnown = false;
        _trailCount = 0;
        _trailAt = 0;
        _fallingBack = false;
        _backUntil = 0f;
        _leading = false;
        _leadUntil = 0f;
        _step = Step.Off;
        _world = null;
        _started = false;
        _refusal = null;
        _asking = null;
        _loading = null;
        _bringing = null;
        _profile = null;
        _answer = null;
        _reviving = false;
        _backAt = null;
        _putUntil = -1f;
        _nextPlace = 0f;
        _waitsForMap = false;
        ProfileId = null;
        Bot = null;
        Group = null;
        Main = null;
        Kills = 0;
        Hits = 0;
        _botId = null;
        _down = null;
        _corpse = null;
        _reported = false;
        _lastLayer = null;
        _lastAction = null;
        Hostility.Reset();
        ResetYourFight();
#if RHEA_FIGHTS
        ResetFight();
#endif
#if RHEA_ORDERS
        View.Stop();
        RecoverUntil = 0f;
        Support.Reset();
        Command.Reset();
        CommandWheel.Close();
#endif
    }
}
