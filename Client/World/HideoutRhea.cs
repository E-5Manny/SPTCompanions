// Loading a character into the hideout with the game's own model loader, the mannequin's animator on it and the game's
// own "press F" point come from VisitAPI by TricolourSky (Client/HideoutCast.cs and Client/TriggerQuest.cs,
// https://github.com/TricolourSky/VisitAPI), MIT licence: see THIRD-PARTY-NOTICES.md.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using Il2CppInterop.Runtime;
using SPTushonka.Reflection.Patching;
using SPTCompanions.Client.Net;
using SPTCompanions.Client.Patches;
using SPTCompanions.Client.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SPTCompanions.Client.World;

/// <summary>
/// Rhea in the hideout when the player walks around it, and F on her opens her chat. Whether she is there, where, in what pose
/// and how she looks comes from the server (<c>body</c> of the presence state), asked on coming into the hideout, each time
/// the main menu is back and when her chat closes in the menus, so she never changes in front of the player.
/// </summary>
internal static class HideoutRhea
{
    // The game's own mannequin poses, and an equipment item to hang things on
    private const string MannequinController = "Hideout/EquipmentPresetsStand/Mannequin_animator_controller";
    private const string EquipmentTpl = "55d7217a4bdc2d86028b456d";

    private const float Reach = 2f;

    // She doesn't appear on top of the player: they step back from the spot first
    private const float Clear = 1.1f;

    private static bool _inHideout;
    private static bool _wasInMenu;

    // Back in the menus since she was last asked about: only the test setting that has her go round her places wants to know
    private static bool _left;
    private static bool _asking;
    private static bool _askAgain;
    private static bool _wasOpen;
    private static float _next;
    private static int _visit;

    private static HideoutBody _look;

    // Marked with F9: goes before the place the server gives, until the game is closed
    private static (Vector3 At, float Facing)? _marked;
    private static bool _failed;

    private static GameObject _anchor;
    private static PlayerModelLoader _loader;
    private static Il2CppSystem.Threading.Tasks.Task _loading;
    private static Il2CppSystem.Threading.CancellationTokenSource _cancel;
    private static RaidDialogEntryPoint _point;

    // What of her the crosshair can be on, and whether it is
    private static readonly List<BoxCollider> _boxes = new();
    private static bool _aimed;
    private static HideoutPlayerOwner _owner;

    // Beside the player while they work out where she was: goes before every other place
    private static HideoutStand _aside;

    // Nearer than this to where the player works out she is in the way; and where she goes: so far to the side of them, and ahead
    private const float InTheWay = 1.4f;
    private const float Aside = 1.2f;
    private const float Ahead = 0.3f;
    private static RuntimeAnimatorController _poses;
    private static bool _clicks;

    // What moves her once she stands there. Taken over a few frames after her pose is on: the animator has to have run.
    private static HideoutPose _pose;

    // A copy of something of the hideout's in her hands, and what is out of sight while she sits where it lay
    private static GameObject _held;
    private static readonly List<GameObject> _cleared = new();

    // A copy of one of the hideout's chairs, where there is none for her
    private static GameObject _chair;

    // The camera is inside her (the game has one of its own at the radio, for whoever calls there): she isn't drawn. This near to her (metres)
    private const float CameraIn = 0.33f;
    private static bool _unseen;

    // Things lying where she sits: this near to the spot (metres)
    private const float ClearNear = 0.9f;
    private static int _poseAt;

    // The player pressed F on her and her chat is still up: not the chat opened from the menus
    private static bool _spokenTo;

    // The game's own switch for "the UI takes the mouse and the keys just now" is a set of flags: its notes are 1, its
    // console 2. This one is ours.
    private const UIEventSystem.EInputEnabler OurClicks = (UIEventSystem.EInputEnabler)4;

    /// <summary>The patch that catches F on her is in. Without it she gets no F point: the game would open a trader's dialogue.</summary>
    internal static bool Pressable;

    /// <summary>
    /// Her chat is up in the hideout (or closed a moment ago), however it was opened: F on her, or back from her kit screen.
    /// </summary>
    internal static bool Talking => _inHideout && CompanionScreen.BlocksInput;

    internal static void Tick()
    {
        TakeClicks(_inHideout && CompanionScreen.IsOpen);
        Aim();

        if (Time.unscaledTime < _next)
        {
            return;
        }

        _next = Time.unscaledTime + 0.25f;
        var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
        var here = world != null && IsHideout(world);
        if (here != _inHideout)
        {
            _inHideout = here;
            _visit++;
            Remove();
            _look = null;
            _aside = null;
            _owner = null;
            _failed = false;
            if (here)
            {
                Ask();
            }
        }

        if (!here)
        {
            return;
        }

        var inMenu = MenuHooks.IsMainMenuVisible;
        if (inMenu && !_wasInMenu)
        {
            WorkoutOver();
            _left |= _look != null;
            Ask();
        }

        _wasInMenu = inMenu;

        // Whatever she was given to do in the menus: she is at it by the time the player walks in. Told so in the hideout
        // itself, she goes there once they are back in the menus.
        var open = CompanionScreen.IsOpen;
        if (_wasOpen && !open && (TaskBarHooks.Found ? TaskBarHooks.Visible : inMenu))
        {
            Ask();
        }

        _wasOpen = open;

        if (_loading != null && _loading.IsCompleted)
        {
            Finish();
        }
        else if (_anchor == null && !_failed && _look != null && Place() is { } spot && world.MainPlayer is { } main
                 && Vector3.Distance(main.Position, spot.At) > Clear)
        {
            Load(spot.At, spot.Facing);
        }
    }

    /// <summary>After the game's animators, each frame: she breathes, looks up and turns to whoever talks to her.</summary>
    internal static void LateTick()
    {
        if (_spokenTo && !CompanionScreen.IsOpen)
        {
            _spokenTo = false;
        }

        if (_poseAt > 0 && Time.frameCount >= _poseAt)
        {
            _poseAt = 0;
            TakePose();
        }

        if (_pose == null)
        {
            return;
        }

        try
        {
            _pose.Watches = _aside != null;
            _pose.Frame(Time.time, Time.deltaTime, _spokenTo);
            Unsee(CameraInHer());
        }
        catch (Exception ex)
        {
            Freeze($"moving her threw: {ex}");
        }
    }

    private static void TakePose()
    {
        var model = _loader?.ModelPlayerPoser;
        var animator = AnimatorOf(model);
        if (model == null || animator == null || _anchor == null)
        {
            return;
        }

        try
        {
            // The animations it is made of first, one each frame
            var own = OwnPose;
            if (own != null && HideoutMotions.TakeNext(HideoutPose.MotionsOf(own), model.transform, animator))
            {
                _poseAt = Time.frameCount + 1;
                return;
            }

            _pose = HideoutPose.Take(model.transform, _anchor.transform, animator, PoseName, own, Surface, HideoutMotions.Get, out var why, out var found);
            if (_pose == null)
            {
                Freeze(why);
                return;
            }

            Log($"she breathes{(Now?.Asleep == true ? "" : ", and looks up when you come near")}{(found == null ? "" : $"; {found}")}.");
            Hold();
            if (!_pose.Stands)
            {
                Settle(model);
            }
        }
        catch (Exception ex)
        {
            Freeze($"taking over her pose threw: {ex}");
        }
    }

    /// <summary>Sitting or lying: F finds her where she is now, and she isn't left out of the picture when only part of her is in it.</summary>
    private static void Settle(MenuPlayerPoser model)
    {
        foreach (var skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            skin.updateWhenOffscreen = true;
        }

        if (_point == null || _boxes.Count == 0)
        {
            return;
        }

        var (hips, head) = _pose.Trunk;
        _point.transform.position = (hips + head) * 0.5f;
        Cover(_boxes[0], 0.26f, hips, head);
        foreach (var (from, to) in _pose.Limbs)
        {
            Cover(MakeBox(), 0.1f, from, to);
        }
    }

    /// <summary>A box round these points, with so much more on every side.</summary>
    private static void Cover(BoxCollider box, float more, params Vector3[] points)
    {
        var seen = points.Select(p => box.transform.InverseTransformPoint(p)).ToList();
        var least = seen.Aggregate(Vector3.Min);
        var most = seen.Aggregate(Vector3.Max);
        box.center = (least + most) * 0.5f;
        box.size = most - least + Vector3.one * (2f * more);
    }

    private static BoxCollider MakeBox()
    {
        var box = _point.gameObject.AddComponent<BoxCollider>();
        box.isTrigger = false;
        _boxes.Add(box);
        return box;
    }

    // ---------- the crosshair on her ----------

    /// <summary>
    /// The game looks for her with a ray of its own, short of <see cref="Reach"/>, and when that finds nothing it offers the hideout area she is in.
    /// With the crosshair on her and her in reach it is always her.
    /// </summary>
    private static void Aim()
    {
        var aimed = _inHideout && _aside == null && AimedAt();
        if (aimed == _aimed)
        {
            return;
        }

        _aimed = aimed;
        if (_owner == null && Singleton<GameWorld>.Instantiated && Singleton<GameWorld>.Instance.MainPlayer is { } main && main != null)
        {
            _owner = main.GetComponent<HideoutPlayerOwner>();
        }

        if (_owner != null)
        {
            _owner.InteractionsChangedHandler();
        }
    }

    private static bool AimedAt()
    {
        if (_point == null || CompanionScreen.BlocksInput || TaskBarHooks.Visible || MenuHooks.IsMainMenuVisible)
        {
            return false;
        }

        var camera = Camera.main;
        if (camera == null)
        {
            return false;
        }

        var ray = new Ray(camera.transform.position, camera.transform.forward);
        var far = float.MaxValue;
        foreach (var box in _boxes)
        {
            if (box != null && box.Raycast(ray, out var on, Reach))
            {
                far = Math.Min(far, on.distance);
            }
        }

        // Not through a wall
        return far < float.MaxValue && (far < 0.1f
            || !Physics.Raycast(ray, out var before, far - 0.05f, Furniture, QueryTriggerInteraction.Ignore) || before.transform.IsChildOf(_anchor.transform)
            || (_chair != null && before.transform.IsChildOf(_chair.transform)));
    }

    /// <summary>What F is for: with the crosshair on her, her, whatever the game found.</summary>
    internal static void Offer(ref IInteractive offered)
    {
        if (_aimed && _point != null)
        {
            offered = _point.Cast<IInteractive>();
        }
    }

    // ---------- the player's workout ----------

    /// <summary>The player sits down to work out, the screen still black: she gets up if that is where she is, and stands by.</summary>
    internal static void WorkoutFrom(Vector3 at, Vector3 turned)
    {
        if (!_inHideout || _anchor == null || _aside != null)
        {
            return;
        }

        var off = _anchor.transform.position - at;
        off.y = 0f;
        if (off.magnitude > InTheWay)
        {
            return;
        }

        // Beside them, a little ahead, on the side with more room
        var facing = Quaternion.Euler(0f, turned.y, 0f);
        var floor = _anchor.transform.position.y;
        var (spot, high) = new[] { 1f, -1f }
            .Select(side => at + facing * new Vector3(side * Aside, 0f, Ahead))
            .Select(to => new Vector3(to.x, floor, to.z))
            .Select(to => (Spot: to, High: new[] { Vector3.zero, Vector3.right, Vector3.left, Vector3.forward, Vector3.back }
                .Max(way => HeightAt(to + way * 0.25f, 1.9f) ?? 0f)))
            .OrderBy(found => found.High > 0.1f ? found.High : 0f).First();
        _aside = new HideoutStand
        {
            X = spot.x,
            Y = spot.y,
            Z = spot.z,
            Facing = MathF.Atan2(at.x - spot.x, at.z - spot.z) * (180f / MathF.PI),
            Pose = "arms",
        };
        Log(FormattableString.Invariant($"you work out where she was ({at.x:0.00}, {at.z:0.00}, facing {turned.y:0}): she stands by at {spot.x:0.00}, {spot.z:0.00}{(high > 0.1f ? $", with something {high:0.00} m high there" : "")}."));
        Move();
    }

    internal static void WorkoutOver()
    {
        if (_aside == null)
        {
            return;
        }

        _aside = null;
        Log("your workout is over: she goes back to where she was.");
        Move();
    }

    /// <summary>The same model at another place, at once. One still on its way is loaded there instead.</summary>
    private static void Move()
    {
        var model = _loader?.ModelPlayerPoser;
        if (_loading != null || _anchor == null || model == null || Place() is not { } spot)
        {
            Remove();
            return;
        }

        try
        {
            PutBack();
            _pose?.LetGo();
            _pose = null;
            _spokenTo = false;
            Unsee(false);
            _anchor.transform.SetPositionAndRotation(spot.At, Quaternion.Euler(0f, spot.Facing - 180f, 0f));
            if (_point != null)
            {
                UnityEngine.Object.Destroy(_point.gameObject);
            }

            _point = null;
            _boxes.Clear();
            ClearSeat();
            SetChair();
            Stand(model);
            if (_aside == null)
            {
                AddPoint();
            }
        }
        catch (Exception ex)
        {
            Fail($"moving her to another place threw: {ex}");
        }
    }

    /// <summary>A copy of the hideout's own mug or book, where her pose has it. Without one her hands stay empty.</summary>
    private static void Hold()
    {
        if (_pose.Held is not { } place || Now?.Holds is not { Length: > 0 } name)
        {
            return;
        }

        if (Things(name).OrderBy(t => Vector3.Distance(t.transform.position, _anchor.transform.position)).FirstOrDefault() is not { } source)
        {
            Warn($"no '{name}' in the hideout; her hands stay empty");
            return;
        }

        try
        {
            var drawn = Copy(source, place.On, "RheaHolds", out _held);
            foreach (var solid in _held.GetComponentsInChildren<Collider>(true))
            {
                UnityEngine.Object.Destroy(solid);
            }

            // Her pose says how the model lies, and that may be turned within its object (the book's is, a quarter)
            var at = _held.transform;
            var model = drawn.transform;
            at.localScale = source.transform.lossyScale;
            at.localRotation = place.Turn * Quaternion.Inverse(Quaternion.Inverse(at.rotation) * model.rotation);
            at.position += place.On.TransformPoint(place.At) - model.position;
            _held.SetActive(true);
            Log($"she has a copy of '{name}' in her hands ({drawn.name}).");
        }
        catch (Exception ex)
        {
            Warn($"'{name}' couldn't be put in her hands, so they stay empty: {ex.Message}");
            if (_held != null)
            {
                UnityEngine.Object.Destroy(_held);
            }

            _held = null;
        }
    }

    /// <summary>A copy of something of the hideout's. Of its models only the finest is drawn, near or far, and that one is what comes back.</summary>
    private static MeshFilter Copy(GameObject source, Transform parent, string name, out GameObject copy)
    {
        copy = UnityEngine.Object.Instantiate(source, parent, false);
        copy.name = name;

        // The other models are for a distance or for shadows, and the game may have had them all off when the copy was made
        foreach (var levels in copy.GetComponentsInChildren<LODGroup>(true))
        {
            UnityEngine.Object.DestroyImmediate(levels);
        }

        MeshFilter drawn = null;
        foreach (var renderer in copy.GetComponentsInChildren<MeshRenderer>(true))
        {
            renderer.enabled = false;
            var mesh = renderer.GetComponent<MeshFilter>();
            if (renderer.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly && mesh != null && mesh.sharedMesh != null
                && (drawn == null || mesh.sharedMesh.vertexCount > drawn.sharedMesh.vertexCount))
            {
                drawn = mesh;
            }
        }

        if (drawn == null)
        {
            throw new InvalidOperationException("it has no model to draw");
        }

        drawn.GetComponent<MeshRenderer>().enabled = true;
        drawn.gameObject.SetActive(true);
        return drawn;
    }

    /// <summary>A chair for her where the hideout has none, solid like the others. Without it she stands there.</summary>
    private static void SetChair()
    {
        if (_marked != null && _aside == null || Now?.Chair is not { Copy: { Length: > 0 } name } place)
        {
            return;
        }

        if (Things(name).FirstOrDefault() is not { } source)
        {
            Warn($"no '{name}' in the hideout to copy; nothing to sit on");
            return;
        }

        try
        {
            var drawn = Copy(source, null, "RheaSitsOn", out _chair);
            MoveToHideoutScene(_chair);
            _chair.transform.SetPositionAndRotation(new Vector3(place.X, place.Y, place.Z), Quaternion.Euler(0f, place.Facing, 0f));
            _chair.transform.localScale = source.transform.lossyScale;

            // A shadow of its own: the models made for that are off with the rest
            drawn.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            _chair.SetActive(true);

            // Found by the rays that look for her seat, this very frame if need be
            Physics.SyncTransforms();
            Log(FormattableString.Invariant($"a chair for her at {place.X:0.00}, {place.Z:0.00} (a copy of '{name}')."));
        }
        catch (Exception ex)
        {
            Warn($"'{name}' couldn't be copied, so there is nothing to sit on: {ex.Message}");
            if (_chair != null)
            {
                UnityEngine.Object.Destroy(_chair);
            }

            _chair = null;
        }
    }

    private static bool CameraInHer()
    {
        var camera = Camera.main;
        if (camera == null || _pose == null)
        {
            return false;
        }

        var at = camera.transform.position;
        var (hips, head) = _pose.Trunk;
        var line = head - hips;
        var way = Math.Clamp(Vector3.Dot(at - hips, line) / Math.Max(line.sqrMagnitude, 0.0001f), 0f, 1f);
        return Vector3.Distance(at, hips + line * way) < CameraIn;
    }

    private static void Unsee(bool unseen)
    {
        if (unseen == _unseen)
        {
            return;
        }

        _unseen = unseen;
        if (_loader?.ModelPlayerPoser is not { } model || model == null)
        {
            return;
        }

        foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            renderer.forceRenderingOff = unseen;
        }
    }

    /// <summary>What lies where she sits, out of sight until she has left.</summary>
    private static void ClearSeat()
    {
        foreach (var name in _marked == null ? Now?.Clears ?? new List<string>() : new List<string>())
        {
            foreach (var thing in Things(name))
            {
                if (thing.activeSelf && Vector3.Distance(thing.transform.position, _anchor.transform.position) < ClearNear)
                {
                    thing.SetActive(false);
                    _cleared.Add(thing);
                }
            }
        }
    }

    /// <summary>The things of this name in the hideout's scene, those of a level that isn't built included.</summary>
    private static List<GameObject> Things(string name)
    {
        var things = new List<GameObject>();
        foreach (var found in Resources.FindObjectsOfTypeAll(Il2CppType.Of<LODGroup>()))
        {
            if (found.name == name && found.TryCast<LODGroup>() is { } group && group.gameObject.scene.isLoaded)
            {
                things.Add(group.gameObject);
            }
        }

        return things;
    }

    /// <summary>Hands empty, and everything back where it lay.</summary>
    private static void PutBack()
    {
        if (_held != null)
        {
            // Not left hanging on her model: the game keeps that for the next character
            _held.transform.SetParent(null, false);
            UnityEngine.Object.Destroy(_held);
        }

        _held = null;
        if (_chair != null)
        {
            UnityEngine.Object.Destroy(_chair);
        }

        _chair = null;
        foreach (var thing in _cleared)
        {
            if (thing != null)
            {
                thing.SetActive(true);
            }
        }

        _cleared.Clear();
    }

    /// <summary>Back to standing in the game's own pose, without moving.</summary>
    private static void Freeze(string why)
    {
        _pose?.LetGo();
        _pose = null;
        PutBack();
        Warn($"{why}; she stands still instead");
        if (AnimatorOf(_loader?.ModelPlayerPoser) is { } animator && animator != null)
        {
            animator.enabled = true;
            animator.Play(PoseName);
        }
    }

    // What isn't furniture: people (the player, and what bullets hit on anybody) and what F finds
    private static readonly string[] NotFurniture = { "Player", "PlayerCollisionTest", "HitCollider", "Deadbody", "PlayerSpiritAura", "Interactive" };

    /// <summary>
    /// How high over her floor the first thing is, so far to her right and so far ahead of her. Looked for from the
    /// a height down (the highest a table or a seat can be), so a shelf or a lamp over it doesn't count, and neither does her own body.
    /// </summary>
    private static float? Surface(float aside, float ahead, float from)
    {
        var her = _anchor.transform;

        // The model is turned half round inside its parent
        return HeightAt(her.position - her.right * aside - her.forward * ahead, from);
    }

    private static int Furniture => Physics.DefaultRaycastLayers & ~LayerMask.GetMask(NotFurniture);

    /// <summary>The same for a point on the floor.</summary>
    private static float? HeightAt(Vector3 floor, float from)
    {
        var above = floor + Vector3.up * from;
        var mask = Furniture;
        for (var tries = 0; tries < 8; tries++)
        {
            var left = above.y - floor.y;
            if (left <= 0f || !Physics.Raycast(above, Vector3.down, out var hit, left, mask, QueryTriggerInteraction.Ignore))
            {
                return null;
            }

            if (!hit.transform.IsChildOf(_anchor.transform))
            {
                return hit.point.y - floor.y;
            }

            // Her own: on from just under it
            above.y = hit.point.y - 0.005f;
        }

        return null;
    }

    /// <summary>The game's own pose; under one of ours, its "standing".</summary>
    private static string PoseName => Now?.Pose is { Length: > 0 } pose && !HideoutPose.IsOwn(pose) ? pose : "standing";

    private static string OwnPose => Now?.Pose is { } name && HideoutPose.IsOwn(name) ? name : null;

    private static Animator AnimatorOf(MenuPlayerPoser model)
    {
        if (model == null)
        {
            return null;
        }

        var animator = model.PlayerAnimatorController;
        return animator != null ? animator : model.GetComponent<Animator>();
    }

    private static (Vector3 At, float Facing)? Place() =>
        _aside == null && _marked != null ? _marked : Now is { } stand ? (new Vector3(stand.X, stand.Y, stand.Z), stand.Facing) : null;

    /// <summary>Her place and pose just now. A place marked with F9 has the pose of the one she would have.</summary>
    private static HideoutStand Now => _aside ?? _look?.Stand;

    private static bool IsHideout(GameWorld world) =>
        world is HideoutGameWorld || (world.LocationId ?? "").IndexOf("hideout", StringComparison.OrdinalIgnoreCase) >= 0;

    /// <summary>In the hideout: she stands here from now on, facing this way. Says so for the player, null outside the hideout.</summary>
    internal static string TryStandAt(Vector3 at, float facing)
    {
        if (!_inHideout)
        {
            return null;
        }

        Remove();
        _failed = false;
        _marked = (at, facing);
        return _look != null ? $"{_look.Name} will stand here: step back." : "Rhea isn't up and about right now, so nobody will stand here.";
    }

    private static async void Ask()
    {
        if (_asking)
        {
            _askAgain = true;
            return;
        }

        _asking = true;
        _askAgain = false;
        var visit = _visit;
        try
        {
            var left = _left;
            _left = false;
            var look = (await CompanionApi.PresenceState("", left)).Body;
            if (visit == _visit && !Same(look, _look))
            {
                Remove();
                _look = look;
                _failed = false;
                Log(look == null ? "she isn't to be seen now."
                    : $"she is about{(look.FaceCover != null ? ", masked (her own head isn't installed)" : "")}{(Place() == null ? "; there is no place for her yet (F9 where she should stand)" : _marked != null ? "; at the place marked with F9" : $"; her place: {(string.IsNullOrEmpty(look.Stand.Area) ? "the usual one" : look.Stand.Area)}")}.");
            }
        }
        catch (ApiException)
        {
            // An older server mod, or no story character
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Rhea in the hideout: {ex}");
        }
        finally
        {
            _asking = false;
            if ((_askAgain || visit != _visit) && _inHideout)
            {
                Ask();
            }
        }
    }

    private static bool Same(HideoutBody a, HideoutBody b) =>
        a == null || b == null
            ? a == b
            : a.Head == b.Head && a.Body == b.Body && a.Hands == b.Hands && a.Feet == b.Feet && a.FaceCover == b.FaceCover && a.Headwear == b.Headwear
              && SamePlace(a.Stand, b.Stand);

    private static bool SamePlace(HideoutStand a, HideoutStand b) =>
        a == null || b == null ? a == b : a.X == b.X && a.Y == b.Y && a.Z == b.Z && a.Facing == b.Facing && a.Pose == b.Pose
            && a.Holds == b.Holds && a.Asleep == b.Asleep;

    // ---------- her model ----------

    private static void Load(Vector3 at, float facing)
    {
        try
        {
            var solver = Singleton<CustomizationSolver>.Instance;
            foreach (var part in new[] { _look.Head, _look.Body, _look.Hands, _look.Feet })
            {
                MongoID id = part;
                if (solver.GetBundle(id) is null)
                {
                    Fail($"the game has no body part {part}");
                    return;
                }
            }

            _anchor = new GameObject();
            _anchor.name = "RheaInTheHideout";
            _anchor.transform.position = at;

            // The game turns the model half round inside its parent
            _anchor.transform.rotation = Quaternion.Euler(0f, facing - 180f, 0f);
            MoveToHideoutScene(_anchor);

            _loader = new PlayerModelLoader();
            _cancel = new Il2CppSystem.Threading.CancellationTokenSource();
            var filter = ThirdPersonCustomizationFilter.Default ?? new ThirdPersonCustomizationFilter();
            _loading = _loader.Load(Visual(), null, 0f, filter.Cast<ICustomizationFilter>(), null, _cancel.Token, Vector3.zero, _anchor.transform, 0,
                false, null, false, true);
            Log(FormattableString.Invariant($"loading her at {at.x:0.00}, {at.y:0.00}, {at.z:0.00}, facing {facing:0}."));
        }
        catch (Exception ex)
        {
            Fail($"loading her threw: {ex}");
        }
    }

    private static PlayerVisualRepresentation Visual()
    {
        MongoID head = _look.Head, body = _look.Body, hands = _look.Hands, feet = _look.Feet;
        var parts = new BodyCustomization();
        parts.Add(EBodyModelPart.Head, head);
        parts.Add(EBodyModelPart.Body, body);
        parts.Add(EBodyModelPart.Hands, hands);
        parts.Add(EBodyModelPart.Feet, feet);

        // Never null, even with nothing on: the game makes a view for each of its slots
        var gear = Make(EquipmentTpl)?.TryCast<InventoryEquipment>() ?? throw new InvalidOperationException("couldn't make an equipment for her");
        PutOn(gear, EquipmentSlot.FaceCover, _look.FaceCover);
        PutOn(gear, EquipmentSlot.Headwear, _look.Headwear);
        return new PlayerVisualRepresentation(new JsonType.PlayerInfo { Side = EPlayerSide.Usec }, parts, gear);
    }

    private static Item Make(string tpl) =>
        Singleton<ItemFactory>.Instance.CreateItem("6a7" + Guid.NewGuid().ToString("N").Substring(0, 21), tpl, null);

    private static void PutOn(InventoryEquipment gear, EquipmentSlot slot, string tpl)
    {
        if (string.IsNullOrEmpty(tpl))
        {
            return;
        }

        if (Make(tpl) is not { } item)
        {
            Warn($"the game couldn't make item {tpl}; she goes without it");
            return;
        }

        gear.GetSlot(slot).AddWithoutRestrictions(item);
        if (gear.GetSlot(slot).ContainedItem == null)
        {
            Warn($"item {tpl} didn't go on her {slot}");
        }
    }

    /// <summary>Into the hideout's own scene, so she goes with it when it is unloaded.</summary>
    private static void MoveToHideoutScene(GameObject anchor)
    {
        foreach (var found in Resources.FindObjectsOfTypeAll(Il2CppType.Of<EFT.Hideout.HideoutArea>()))
        {
            var area = found.TryCast<EFT.Hideout.HideoutArea>();
            if (area != null && area.gameObject.scene.IsValid() && area.gameObject.scene.isLoaded)
            {
                SceneManager.MoveGameObjectToScene(anchor, area.gameObject.scene);
                return;
            }
        }
    }

    private static void Finish()
    {
        var loading = _loading;
        _loading = null;
        try
        {
            if (loading.IsFaulted || loading.IsCanceled)
            {
                Fail($"the game couldn't load her model ({loading.Status}): {loading.Exception?.Message}");
                return;
            }

            var model = _loader.ModelPlayerPoser;
            if (model == null || _anchor == null)
            {
                Fail("her model was gone right after loading");
                return;
            }

            ClearSeat();
            SetChair();
            Stand(model);
            if (_aside == null)
            {
                AddPoint();
            }

            HeadCheck.Log("Rhea in the hideout", model.GetComponentInChildren<PlayerBody>(true));
            Log($"she is there ({(_point != null ? "F opens her chat" : _aside != null ? "watching you work out" : "no F point")}).");
        }
        catch (Exception ex)
        {
            Fail($"finishing her model threw: {ex}");
        }
    }

    private static void Stand(MenuPlayerPoser model)
    {
        var animator = AnimatorOf(model);
        if (_poses == null)
        {
            _poses = Resources.Load(MannequinController, Il2CppType.Of<RuntimeAnimatorController>())?.TryCast<RuntimeAnimatorController>();
        }

        if (animator == null || _poses == null)
        {
            Warn($"no {(animator == null ? "animator on her model" : "mannequin poses in the game")}; she keeps the menus' pose");
            return;
        }

        animator.runtimeAnimatorController = _poses;
        animator.enabled = true;
        animator.Play(PoseName);
        _poseAt = Time.frameCount + 2;
    }

    /// <summary>What the crosshair finds on her: the game's own dialogue point, whose F <see cref="HideoutRheaPressPatch"/> takes.</summary>
    private static void AddPoint()
    {
        if (!Pressable)
        {
            return;
        }

        // Off until its fields are set: the component reads them as it wakes up
        var go = new GameObject();
        go.name = "RheaTalkPoint";
        go.SetActive(false);
        go.transform.SetParent(_anchor.transform, false);
        go.layer = LayerMask.NameToLayer("Interactive");
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = false;
        box.size = new Vector3(0.5f, 1.05f, 0.4f);
        box.center = new Vector3(0f, 1.27f, 0f);
        _boxes.Clear();
        _boxes.Add(box);

        var point = go.AddComponent<RaidDialogEntryPoint>();
        point._traderId = _look.Trader;
        point._pointId = "rhea-in-the-hideout";
        point._entryPoint = EFT.Dialogs.EDialogEntryPoint.InRaid;
        point._isEnabled = true;
        point._alwaysAvailable = true;
        point._actionNameLocaleKey = $"Talk to {_look.Name}";
        point._interactionDistance = Reach + 0.6f;
        point._interactionDistanceSqr = (Reach + 0.6f) * (Reach + 0.6f);
        go.SetActive(true);
        _point = point;
    }

    /// <summary>F on her: her chat. False when the point isn't hers (the game's, or another mod's).</summary>
    internal static bool Pressed(RaidDialogEntryPoint point)
    {
        if (_point == null || point == null || point.Pointer != _point.Pointer)
        {
            return false;
        }

        if (!CompanionScreen.IsOpen && _look != null)
        {
            CompanionScreen.OpenTo(_look.CompanionId);
            TakeClicks(CompanionScreen.IsOpen);
            _spokenTo = CompanionScreen.IsOpen;
        }

        return true;
    }

    /// <summary>
    /// Walking around, the game's battle screen switches the whole UI's mouse and keyboard off, so her chat would show and
    /// take nothing. The game's own way round that, for as long as the chat is open; what the battle screen set stays as it is.
    /// </summary>
    private static void TakeClicks(bool take)
    {
        if (!take && !_clicks)
        {
            return;
        }

        var ui = UIEventSystem.Instance;
        if (ui == null)
        {
            return;
        }

        // Does nothing when it is already so
        ui.SetTemporaryStatus(OurClicks, take);
        if (take != _clicks)
        {
            _clicks = take;
            Log(take
                ? $"her chat is open; clicks and typing {(ui.EventSystem?.enabled == true ? "on" : "are STILL OFF")} (the game had them {(ui._isEnabled ? "on" : "off")})."
                : "her chat is closed; clicks and typing are the game's again.");
        }
    }

    private static void Fail(string why)
    {
        Remove();
        _failed = true;
        Warn($"{why}; she isn't shown this time");
    }

    private static void Remove()
    {
        try
        {
            PutBack();
            Unsee(false);
            _pose?.LetGo();
            if (_loader?.ModelPlayerPoser is { } model && model != null)
            {
                foreach (var skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    skin.updateWhenOffscreen = false;
                }
            }

            // The game clears up after itself when a load is cancelled
            if (_loading is { IsCompleted: false })
            {
                _cancel?.Cancel();
            }
            else
            {
                _loader?.Clear();
            }
        }
        catch (Exception ex)
        {
            Warn($"letting go of her model threw: {ex.Message}");
        }

        if (_anchor != null)
        {
            UnityEngine.Object.Destroy(_anchor);
        }

        _pose = null;
        _unseen = false;
        _poseAt = 0;
        _spokenTo = false;
        _anchor = null;
        _loader = null;
        _loading = null;
        _cancel = null;
        _point = null;
        _boxes.Clear();
    }

    private static void Log(string text) => CompanionsPlugin.Log.LogInfo($"Rhea in the hideout: {text}");

    private static void Warn(string text) => CompanionsPlugin.Log.LogWarning($"Rhea in the hideout: {text}.");
}

/// <summary>What F does on a dialogue point of the game's: on hers, her chat instead of a trader's dialogue.</summary>
public class HideoutRheaPressPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(RaidDialogEntryPoint), nameof(RaidDialogEntryPoint._InteractionStates_b__9_0));

    [PatchPrefix]
    public static bool Prefix(RaidDialogEntryPoint __instance)
    {
        try
        {
            return !HideoutRhea.Pressed(__instance);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Rhea in the hideout: {ex}");
            return true;
        }
    }
}


/// <summary>F with the crosshair on her: her, not the hideout area behind her.</summary>
public class HideoutRheaOfferPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(InteractionContextHelper), nameof(InteractionContextHelper.GetAvailableHideoutActions));

    [PatchPrefix]
    public static void Prefix(ref IInteractive interactive)
    {
        try
        {
            HideoutRhea.Offer(ref interactive);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Rhea in the hideout: {ex}");
        }
    }
}

/// <summary>The player sits down to work out, the screen still black.</summary>
public class HideoutWorkoutStartPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(HideoutPlayerOwner), nameof(HideoutPlayerOwner.PrepareWorkout));

    [PatchPostfix]
    public static void Postfix(Vector3 playerPosition, Vector3 playerRotation)
    {
        try
        {
            HideoutRhea.WorkoutFrom(playerPosition, playerRotation);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Rhea in the hideout: {ex}");
        }
    }
}

/// <summary>The workout is over, the screen black again.</summary>
public class HideoutWorkoutEndPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(HideoutPlayerOwner), nameof(HideoutPlayerOwner.StopWorkout));

    [PatchPostfix]
    public static void Postfix()
    {
        try
        {
            HideoutRhea.WorkoutOver();
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Rhea in the hideout: {ex}");
        }
    }
}
