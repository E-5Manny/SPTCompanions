using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using EFT;
using EFT.InputSystem;
using EFT.InventoryLogic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTCompanions.Client.Patches;
using SPTCompanions.Client.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// The order wheel: hold its key, move the mouse toward an order, let go to give it (let go in the middle to cancel).
/// Eight orders in a ring with the picked one's name in the middle and, greyed, why it can't be given now. "Meds" turns
/// the ring into Heal me (That's enough while a treatment is under way), Treat Rhea and Stim me, given with a click;
/// Stim me turns it into her injectors, with their pictures: click one and she injects you. While it is up the camera
/// stays still and the gun doesn't fire (<see cref="Patches.InputBlockPatch"/>); the player can still walk.
/// Its own overlay canvas, made the first time it is needed, kept across raids. Also draws the marker of a
/// Go there / Watch there spot, and of the place she wants to stop at when asked ("Where to?").
/// </summary>
internal static class CommandWheel
{
    private const string Tag = "Rhea in raid";
    private const int Slots = 8;
    private const float Radius = 175f;
    private const float SlotSize = 104f;
    // The virtual cursor: clamped to this, and picks a slice once this far out
    private const float CursorMax = 100f;
    private const float PickFrom = 28f;
    private const float Sensitivity = 6f;
    private const float RefreshEvery = 0.2f;
    private const int WaySlot = 5;
    private const int MedsSlot = 4;

    private enum Mode
    {
        Closed,
        Orders,
        Stims,
        Meds,
    }

    // The Meds ring: Heal me (or That's enough), Treat Rhea, Stim me (which turns it into her injectors)
    private const int StimEntry = 2;
    private static int _medsCount;

    private static Mode _mode = Mode.Closed;
    private static Vector2 _cursor;
    private static int _picked = -1;
    private static float _nextRefresh;
    private static Vector2 _fed;
    private static int _fedFrame = -1;
    private static bool _lookLogged;

    // A tap of the key marks an enemy; only a hold shows the wheel
    private const float TapTime = 0.2f;
    private static float _openedAt;
    private static bool _shown;

    // What each slice says and does now
    private sealed class Slot
    {
        internal string Label;
        internal string Why;
        internal Sprite Icon;
        internal Action Give;
    }

    private static readonly Slot[] Current = Enumerable.Range(0, Slots).Select(_ => new Slot()).ToArray();
    private static readonly List<Item> StimList = new List<Item>();

    // The canvas
    private static GameObject _host;
    private static RectTransform _canvas;
    private static RectTransform _root;
    private static readonly Image[] SlotBack = new Image[Slots];
    private static readonly Outline[] SlotEdge = new Outline[Slots];
    private static readonly Image[] SlotIcon = new Image[Slots];
    private static readonly TextMeshProUGUI[] SlotText = new TextMeshProUGUI[Slots];
    private static TextMeshProUGUI _title;
    private static TextMeshProUGUI _name;
    private static TextMeshProUGUI _why;
    private static TextMeshProUGUI _hint;
    private static RectTransform _dot;
    private static RectTransform _marker;
    private static UnityEngine.UI.Image _markerImage;
    private static RectTransform _goal;
    private static TextMeshProUGUI _goalText;

    /// <summary>Up, so the patch on the game's input freezes the camera and the trigger.</summary>
    internal static bool BlocksInput => _mode != Mode.Closed;

    // ---------- input ----------

    /// <summary>From the input patch: this frame's look axes, before they are zeroed.</summary>
    internal static void FeedLook(float x, float y)
    {
        _fed = new Vector2(x, y);
        _fedFrame = Time.frameCount;
        if (!_lookLogged && CompanionsPlugin.RaidTrace.Value)
        {
            _lookLogged = true;
            CompanionsPlugin.Log.LogInfo($"{Tag}: the wheel blocks your look while it is up.");
        }
    }

    private static readonly HashSet<ECommand> Dropped = new HashSet<ECommand>
    {
        ECommand.ToggleShooting, ECommand.ToggleAlternativeShooting, ECommand.ChangeScope, ECommand.ChangeScopeMagnification,
        ECommand.BeginInteracting, ECommand.BeginSpecialInteracting, ECommand.ThrowGrenade, ECommand.PressThrowGrenade,
        ECommand.TryHighThrow, ECommand.TryLowThrow, ECommand.QuickKnifeKick, ECommand.ScrollNext, ECommand.ScrollPrevious,
        ECommand.ToggleAnimBlindFireAbove, ECommand.ToggleAnimBlindFireRight, ECommand.ToggleBlindAbove, ECommand.ToggleBlindRight,
        ECommand.ToggleBreathing, ECommand.ScopeZoomIn, ECommand.ScopeZoomOut, ECommand.ExamineWeapon, ECommand.CheckAmmo,
        ECommand.CheckChamber, ECommand.CheckFireMode, ECommand.ChangeWeaponMode, ECommand.ReloadWeapon, ECommand.QuickReloadWeapon,
        ECommand.ToggleInventory,
    };

    /// <summary>From the input patch: what the game must not do while the wheel is up.</summary>
    internal static void Filter(Il2CppSystem.Collections.Generic.List<ECommand> commands, Il2CppStructArray<float> axes)
    {
        if (axes != null && axes.Length > (int)EAxis.LookY)
        {
            FeedLook(axes[(int)EAxis.TurnX], axes[(int)EAxis.TurnY]);
            axes[(int)EAxis.TurnX] = 0f;
            axes[(int)EAxis.TurnY] = 0f;
            axes[(int)EAxis.LookX] = 0f;
            axes[(int)EAxis.LookY] = 0f;
        }

        for (var i = (commands?.Count ?? 0) - 1; i >= 0; i--)
        {
            if (Dropped.Contains(commands[i]))
            {
                commands.RemoveAt(i);
            }
        }
    }

    // BepInEx's own IsDown refuses while Shift is held (sprinting): read the main key alone unless modifiers are set
    private static bool KeyDown(KeyboardShortcut key) =>
        key.MainKey != KeyCode.None && (key.Modifiers.Any() ? key.IsDown() : Input.GetKeyDown(key.MainKey));

    private static bool KeyHeld(KeyboardShortcut key) =>
        key.MainKey != KeyCode.None && (key.Modifiers.Any() ? key.IsPressed() : Input.GetKey(key.MainKey));

    // ---------- every frame ----------

    internal static void Tick()
    {
        try
        {
            Marker();
#if RHEA_TALKS
            GoalMarker();
#endif
            var key = CompanionsPlugin.RaidWheelKey.Value;
            if (_mode == Mode.Closed)
            {
                if (KeyDown(key) && CanOpen())
                {
                    Open();
                }

                return;
            }

            if (!Support.CanTakeOrders || Support.BagOpen())
            {
                Close();
                return;
            }

            Steer();
            if (_mode == Mode.Orders)
            {
                if (Time.time >= _nextRefresh)
                {
                    Refresh();
                }

                if (!_shown && (Time.time - _openedAt >= TapTime || _cursor.magnitude >= PickFrom))
                {
                    Appear();
                }

                if (_shown)
                {
                    Show();
                }

                if (!KeyHeld(key))
                {
                    if (!_shown)
                    {
                        // A tap: the enemy in the player's sights is marked for her
                        Close();
                        Command.MarkTarget();
                    }
                    else
                    {
                        Release();
                    }
                }
            }
            else
            {
                if (_mode == Mode.Meds && Time.time >= _nextRefresh)
                {
                    FillMeds();
                }

                Show();
                if (Input.GetMouseButtonDown(0))
                {
                    if (_mode == Mode.Meds)
                    {
                        GiveMed();
                    }
                    else
                    {
                        Inject();
                    }
                }
                else if (Input.GetMouseButtonDown(1) || KeyDown(key))
                {
                    Close();
                }
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: the order wheel threw: {ex}");
            Close();
        }
    }

    private static bool CanOpen() => Support.CanTakeOrders && !Support.BagOpen() && CompanionsPlugin.RaidFollow.Value;

    private static void Open()
    {
        if (_host == null)
        {
            Build();
        }

        _mode = Mode.Orders;
        _cursor = Vector2.zero;
        _picked = -1;
        _openedAt = Time.time;
        _shown = false;
        Refresh();
    }

    /// <summary>Held past a tap (or the mouse already moved toward a slice): the wheel comes up.</summary>
    private static void Appear()
    {
        _shown = true;
        _root.gameObject.SetActive(true);
        Show();
        if (CompanionsPlugin.RaidTrace.Value)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: order wheel open.");
        }
    }

    internal static void Close()
    {
        if (_mode == Mode.Closed)
        {
            return;
        }

        _mode = Mode.Closed;
        StimList.Clear();
        if (_root != null)
        {
            _root.gameObject.SetActive(false);
        }

        if (CompanionsPlugin.RaidTrace.Value && _shown)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: order wheel closed.");
        }

        _shown = false;
    }

    // Unity's own mouse axes (what the game itself reads, in AxisUpdater), or, only if those don't exist, the game's
    // look axes. Never both: the game's have its own sign and sensitivity, and taking whichever was larger each frame
    // flipped the cursor's direction (seen 2026-12-21).
    private static bool _rawMissing;

    /// <summary>The mouse moves the virtual cursor.</summary>
    private static void Steer()
    {
        var delta = Vector2.zero;
        if (!_rawMissing)
        {
            try
            {
                delta = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"));
            }
            catch (Exception ex)
            {
                _rawMissing = true;
                CompanionsPlugin.Log.LogWarning($"{Tag}: no mouse axes to steer the wheel with ({ex.Message}); using the game's look axes.");
            }
        }
        else if (_fedFrame == Time.frameCount)
        {
            delta = _fed;
        }

        _cursor = Vector2.ClampMagnitude(_cursor + delta * Sensitivity, CursorMax);
        if (_cursor.magnitude < PickFrom)
        {
            _picked = -1;
            return;
        }

        // Clockwise from the top
        var angle = Mathf.Atan2(_cursor.x, _cursor.y) * Mathf.Rad2Deg;
        if (angle < 0f)
        {
            angle += 360f;
        }

        var count = _mode == Mode.Stims ? StimList.Count : _mode == Mode.Meds ? _medsCount : Slots;
        var slot = Mathf.RoundToInt(angle / 45f) % Slots;
        _picked = slot < count ? slot : -1;
    }

    // ---------- the orders ----------

    private static void Refresh()
    {
        _nextRefresh = Time.time + RefreshEvery;
        var her = Along.Bot;
        var main = Along.Main;
        if (her == null || main == null)
        {
            return;
        }

        var distance = Vector3.Distance(her.Position, main.Position);

        Set(0, Command.Away ? "Follow me" : "Wait here", null, Command.Away ? Icons.Follow : Icons.Wait,
            Command.Away ? (Action)Command.FollowMe : Command.WaitHere);
        Set(1, "Go there", Command.GoRefusal(out _, out _), Icons.Go, Command.GoThere);
        Set(2, "Watch there", Command.WatchRefusal(out _), Icons.Watch, Command.WatchThere);
        Set(3, "Regroup on me", Command.Current == Command.Stance.Follow && distance < 3f ? "she's with you" : null, Icons.Regroup, Command.Regroup);

        Set(MedsSlot, "Meds  ›", null, Icons.Heal, OpenMeds);

#if RHEA_TALKS
        Set(WaySlot, "Where to?", Talk.WayRefusal(), Icons.Way, Talk.AskTheWay);
#else
        // Her places come back with her talks: until then this slice is a short way to her injectors
        Set(WaySlot, "Stim me  ›", StimWhy(), Icons.Stim, OpenStims);
#endif

        var bagWhy = distance > Support.BagReach ? $"she's {distance:0} m off: get closer" : Support.BagRefusal(distance);
        Set(6, "Open her bag", bagWhy, Icons.Bag, Support.OpenBag);

        var lookWhy = Support.LookTarget(main, out var lookLabel);
        Set(7, lookLabel, lookWhy, Icons.Search, () => Support.SearchWhatYouLookAt(main));
    }

    private static void Set(int i, string label, string why, Sprite icon, Action give)
    {
        var slot = Current[i];
        slot.Label = label;
        slot.Why = why;
        slot.Icon = icon;
        slot.Give = give;
    }

    private static void Release()
    {
        var picked = _picked;
        if (picked < 0)
        {
            Close();
            return;
        }

        // What it says now, not 0.2 s ago
        Refresh();
        var slot = Current[picked];
        if (slot.Why != null)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: wheel: {slot.Label} not given ({slot.Why}).");
            Close();
            return;
        }

        if (CompanionsPlugin.RaidTrace.Value)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: wheel: {slot.Label}.");
        }

        var give = slot.Give;
        if (picked == MedsSlot)
        {
            OpenMeds();
            return;
        }

#if !RHEA_TALKS
        if (picked == WaySlot)
        {
            OpenStims();
            return;
        }
#endif

        Close();
        give?.Invoke();
    }

    // ---------- the meds ----------

    private static void OpenMeds()
    {
        _mode = Mode.Meds;
        _cursor = Vector2.zero;
        _picked = -1;
        FillMeds();
    }

    /// <summary>The Meds ring's entries as they stand now: Heal me (That's enough while a treatment is under way), Treat Rhea, Stim me.</summary>
    private static void FillMeds()
    {
        _nextRefresh = Time.time + RefreshEvery;
        if (Support.Treating)
        {
            Set(0, "That's enough", null, Icons.Enough, Support.StopTreating);
        }
        else
        {
            Set(0, "Heal me", Support.HealRefusal(), Icons.Heal, () => Support.Heal(asked: true));
        }

        Set(1, $"Treat {Along.Name}", Support.TreatRefusal(), Icons.Heal, Support.TreatRhea);
        Set(StimEntry, "Stim me  ›", StimWhy(), Icons.Stim, OpenStims);
        _medsCount = 3;
    }

    private static string StimWhy() =>
        Support.StimRefusal() ?? (Along.Bot == null || Support.Stims(Along.Bot).Count == 0 ? "she has no injectors" : null);

    private static void GiveMed()
    {
        if (_picked < 0 || _picked >= _medsCount)
        {
            return;
        }

        FillMeds();
        var slot = Current[_picked];
        if (slot.Why != null)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: wheel: {slot.Label} not given ({slot.Why})."
                + (slot.Label.StartsWith("Treat") && slot.Why.StartsWith("nothing") ? $" Meds: {Support.WhyNot(true)}." : ""));
            Close();
            return;
        }

        if (CompanionsPlugin.RaidTrace.Value)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: wheel: {slot.Label}.");
        }

        if (_picked == StimEntry)
        {
            // The ring turns into her injectors and stays up for another click
            OpenStims();
            return;
        }

        var give = slot.Give;
        Close();
        give?.Invoke();
    }

    // ---------- the injectors ----------

    private static void OpenStims()
    {
        var her = Along.Bot;
        StimList.Clear();
        if (her != null)
        {
            StimList.AddRange(Support.Stims(her).Take(Slots));
        }

        if (StimList.Count == 0)
        {
            Close();
            return;
        }

        _mode = Mode.Stims;
        _cursor = Vector2.zero;
        _picked = -1;
        for (var i = 0; i < Slots; i++)
        {
            SlotIcon[i].sprite = null;
            if (i < StimList.Count)
            {
                var at = i;
                var item = StimList[i];
                Current[i].Label = Short(item);
                Current[i].Why = null;
                Current[i].Icon = null;
                ItemPictures.Load(item.TemplateId, sprite =>
                {
                    if (_mode == Mode.Stims && at < StimList.Count && StimList[at] == item && sprite != null)
                    {
                        Current[at].Icon = sprite;
                    }
                });
            }
        }
    }

    private static void Inject()
    {
        if (_picked < 0 || _picked >= StimList.Count)
        {
            return;
        }

        var item = StimList[_picked];
        if (CompanionsPlugin.RaidTrace.Value)
        {
            CompanionsPlugin.Log.LogInfo($"{Tag}: wheel: Stim me with her {Short(item)}.");
        }

        Close();
        Support.StimMe(item);
    }

    private static string Short(Item item)
    {
        try
        {
            return item.ShortName.Localized();
        }
        catch
        {
            return item?.TemplateId ?? "?";
        }
    }

    // ---------- drawing ----------

    private static void Show()
    {
        var stims = _mode == Mode.Stims;
        var meds = _mode == Mode.Meds;
        for (var i = 0; i < Slots; i++)
        {
            var used = stims ? i < StimList.Count : !meds || i < _medsCount;
            SlotBack[i].gameObject.SetActive(used);
            if (!used)
            {
                continue;
            }

            var slot = Current[i];
            var picked = i == _picked;
            var greyed = slot.Why != null;
            SlotBack[i].color = picked ? (greyed ? Theme.DangerDim : Theme.PanelHover) : Theme.Panel;
            SlotEdge[i].effectColor = picked ? (greyed ? Theme.Danger : Theme.AccentBright) : Theme.AccentDim;
            SlotIcon[i].sprite = slot.Icon;
            SlotIcon[i].enabled = slot.Icon != null;
            SlotIcon[i].preserveAspect = true;
            SlotIcon[i].color = stims ? Color.white : greyed ? new Color(1f, 1f, 1f, 0.3f) : picked ? Theme.AccentBright : Theme.Text;
            SlotText[i].text = slot.Label ?? "";
            SlotText[i].color = greyed ? Theme.TextFaint : picked ? Theme.AccentBright : Theme.TextDim;
        }

        _title.text = stims ? $"{Along.Name.ToUpperInvariant()}'S INJECTORS" : meds ? "MEDS" : Along.Name.ToUpperInvariant();
        if (_picked >= 0)
        {
            _name.text = Current[_picked].Label;
            _why.text = Current[_picked].Why ?? "";
        }
        else
        {
            _name.text = stims || meds ? "Pick one" : "";
            _why.text = "";
        }

        _hint.text = stims ? "Click to inject  ·  right-click to close" : meds ? "Click to give it  ·  right-click to close" : "Let go to give it  ·  let go in the middle to cancel";
        _dot.anchoredPosition = _cursor / CursorMax * (Radius - SlotSize * 0.5f - 12f);
    }

    /// <summary>A diamond over a Go there / Watch there spot for a few seconds after the order.</summary>
    private static void Marker()
    {
        if (Time.time >= Command.MarkerUntil)
        {
            if (_marker != null && _marker.gameObject.activeSelf)
            {
                _marker.gameObject.SetActive(false);
            }

            return;
        }

        if (_host == null)
        {
            Build();
        }

        var camera = Camera.main;
        if (camera == null)
        {
            _marker.gameObject.SetActive(false);
            return;
        }

        _markerImage.color = Command.MarkerRed ? Theme.Danger : Theme.AccentBright;
        var screen = camera.WorldToScreenPoint(Command.MarkerAt + Vector3.up * (Command.MarkerRed ? 1.9f : 0.3f));
        var visible = screen.z > 0f && RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvas, screen, null, out var local);
        _marker.gameObject.SetActive(visible);
        if (visible)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvas, screen, null, out local);
            _marker.anchoredPosition = local;
        }
    }

#if RHEA_TALKS
    /// <summary>
    /// Over the place she wants to stop at, for a while after "Where to?": a diamond with the metres left. Off to a side,
    /// above or behind the player it sits at the edge of the screen on that side.
    /// </summary>
    private static void GoalMarker()
    {
        var main = Along.Main;
        var camera = Camera.main;
        if (Time.time >= Talk.GoalUntil || Talk.Goal == null || Talk.BlocksInput || main == null || camera == null)
        {
            if (_goal != null && _goal.gameObject.activeSelf)
            {
                _goal.gameObject.SetActive(false);
            }

            return;
        }

        if (_host == null)
        {
            Build();
        }

        var place = Talk.PlaceOf(Talk.Goal);
        var view = camera.WorldToViewportPoint(place + Vector3.up * 1.2f);
        var from = new Vector2(view.x - 0.5f, view.y - 0.5f);
        if (view.z <= 0f)
        {
            // Behind: mirrored by the projection, and pushed out to the edge
            from = -from;
            from = (from.sqrMagnitude < 0.0001f ? Vector2.down : from.normalized) * 2f;
        }

        const float edgeX = 0.46f;
        const float edgeY = 0.42f;
        var over = Mathf.Max(Mathf.Abs(from.x) / edgeX, Mathf.Abs(from.y) / edgeY);
        if (over > 1f)
        {
            from /= over;
        }

        _goal.anchoredPosition = Vector2.Scale(from, _canvas.rect.size);
        _goalText.text = $"{Vector3.Distance(place, main.Position):0} m";
        _goal.gameObject.SetActive(true);
    }
#endif

    private static void Build()
    {
        Theme.EnsureFont();
        _host = new GameObject("CompanionsOrderWheel");
        UnityEngine.Object.DontDestroyOnLoad(_host);

        _canvas = UIKit.Node("Canvas", _host.transform);
        var canvas = _canvas.gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 485;
        var scaler = _canvas.gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;

        _root = UIKit.Node("Wheel", _canvas);
        Centre(_root, new Vector2(2f * Radius + SlotSize + 40f, 2f * Radius + SlotSize + 40f));

        // A faint ring behind the slices
        var ring = UIKit.Node("Ring", _root);
        Centre(ring, new Vector2(2f * Radius + 24f, 2f * Radius + 24f));
        var ringImage = ring.gameObject.AddComponent<Image>();
        ringImage.sprite = Icons.RingBack;
        ringImage.color = new Color(0f, 0f, 0f, 0.55f);
        ringImage.raycastTarget = false;

        for (var i = 0; i < Slots; i++)
        {
            var angle = i * 45f * Mathf.Deg2Rad;
            var back = UIKit.Box(_root, $"Slot{i}", Theme.Panel);
            var rt = back.rectTransform;
            Centre(rt, new Vector2(SlotSize, SlotSize));
            rt.anchoredPosition = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * Radius;
            SlotBack[i] = back;
            SlotEdge[i] = UIKit.Border(back, Theme.AccentDim);

            var icon = UIKit.Node("Icon", rt);
            Centre(icon, new Vector2(48f, 48f));
            icon.anchoredPosition = new Vector2(0f, 12f);
            SlotIcon[i] = icon.gameObject.AddComponent<Image>();
            SlotIcon[i].raycastTarget = false;

            var text = UIKit.Text(rt, "", 12f, Theme.TextDim, TextAlignmentOptions.Center, FontStyles.Normal, wrap: true);
            var trt = text.rectTransform;
            trt.anchorMin = new Vector2(0f, 0f);
            trt.anchorMax = new Vector2(1f, 0f);
            trt.pivot = new Vector2(0.5f, 0f);
            trt.offsetMin = new Vector2(4f, 6f);
            trt.offsetMax = new Vector2(-4f, 34f);
            text.alignment = TextAlignmentOptions.Bottom;
            SlotText[i] = text;
        }

        // The middle: whose wheel, the order picked, why not, how it works
        var middle = UIKit.Node("Middle", _root);
        Centre(middle, new Vector2(200f, 150f));
        _title = Line(middle, 13f, Theme.Accent, FontStyles.Bold, 48f);
        _title.characterSpacing = 4f;
        _name = Line(middle, 22f, Theme.AccentBright, FontStyles.Bold, 18f);
        _why = Line(middle, 14f, Theme.Danger, FontStyles.Normal, -14f);
        _hint = Line(middle, 11f, Theme.TextFaint, FontStyles.Normal, -48f);

        var dot = UIKit.Box(_root, "Cursor", Theme.AccentBright);
        _dot = dot.rectTransform;
        Centre(_dot, new Vector2(8f, 8f));
        _dot.localRotation = Quaternion.Euler(0f, 0f, 45f);

        var marker = UIKit.Box(_canvas, "Marker", Theme.AccentBright);
        _markerImage = marker;
        _marker = marker.rectTransform;
        Centre(_marker, new Vector2(14f, 14f));
        _marker.localRotation = Quaternion.Euler(0f, 0f, 45f);
        UIKit.Border(marker, Color.black);
        _marker.gameObject.SetActive(false);

        _goal = UIKit.Node("Goal", _canvas);
        Centre(_goal, new Vector2(18f, 18f));
        var goal = UIKit.Box(_goal, "Diamond", Theme.AccentBright);
        Centre(goal.rectTransform, new Vector2(18f, 18f));
        goal.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        UIKit.Border(goal, Color.black);
        var plate = UIKit.Box(_goal, "Back", new Color(0f, 0f, 0f, 0.6f));
        Centre(plate.rectTransform, new Vector2(72f, 22f));
        plate.rectTransform.anchoredPosition = new Vector2(0f, -26f);
        _goalText = UIKit.Text(_goal, "", 16f, Theme.AccentBright, TextAlignmentOptions.Center, FontStyles.Bold, wrap: false);
        Centre(_goalText.rectTransform, new Vector2(120f, 24f));
        _goalText.rectTransform.anchoredPosition = new Vector2(0f, -26f);
        _goal.gameObject.SetActive(false);

        _root.gameObject.SetActive(false);
    }

    private static TextMeshProUGUI Line(RectTransform parent, float size, Color color, FontStyles style, float y)
    {
        var text = UIKit.Text(parent, "", size, color, TextAlignmentOptions.Center, style, wrap: true);
        var rt = text.rectTransform;
        Centre(rt, new Vector2(200f, 40f));
        rt.anchoredPosition = new Vector2(0f, y);
        return text;
    }

    private static void Centre(RectTransform rt, Vector2 size)
    {
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        rt.anchoredPosition = Vector2.zero;
    }

    /// <summary>The wheel's icons, drawn in code as white glyphs (48 px, y up) and tinted by the slice.</summary>
    private static class Icons
    {
        private static Sprite _wait, _follow, _go, _watch, _regroup, _heal, _enough, _stim, _bag, _search, _ring, _way;

        // A signpost: two boards on a pole, one each way
        internal static Sprite Way => _way ??= TaskBarHooks.Glyph("WheelWay", (x, y) =>
        {
            var pole = Rect(x, y, 22f, 6f, 26f, 43f);
            var right = Mathf.Max(Rect(x, y, 16f, 29f, 34f, 38f), Tri(x, y, 34f, 29f, 34f, 38f, 41f, 33.5f));
            var left = Mathf.Max(Rect(x, y, 14f, 16f, 32f, 25f), Tri(x, y, 14f, 16f, 14f, 25f, 7f, 20.5f));
            return Mathf.Max(pole, Mathf.Max(right, left));
        });

        // Two bars: hold
        internal static Sprite Wait => _wait ??= TaskBarHooks.Glyph("WheelWait", (x, y) =>
            Mathf.Max(Rect(x, y, 14f, 10f, 21f, 38f), Rect(x, y, 27f, 10f, 34f, 38f)));

        // Two chevrons up: on me
        internal static Sprite Follow => _follow ??= TaskBarHooks.Glyph("WheelFollow", (x, y) =>
            Mathf.Max(Mathf.Max(Seg(x, y, 11f, 18f, 24f, 31f, 3f), Seg(x, y, 37f, 18f, 24f, 31f, 3f)),
                Mathf.Max(Seg(x, y, 11f, 8f, 24f, 21f, 3f), Seg(x, y, 37f, 8f, 24f, 21f, 3f))));

        // A map pin
        internal static Sprite Go => _go ??= TaskBarHooks.Glyph("WheelGo", (x, y) =>
        {
            var head = Disc(x, y, 24f, 30f, 11f) * (1f - Disc(x, y, 24f, 30f, 4.5f));
            var tail = Tri(x, y, 14.5f, 25f, 33.5f, 25f, 24f, 6f) * (1f - Disc(x, y, 24f, 30f, 4.5f));
            return Mathf.Max(head, tail);
        });

        // An eye
        internal static Sprite Watch => _watch ??= TaskBarHooks.Glyph("WheelWatch", (x, y) =>
        {
            var outer = Lens(x, y, 21.9f);
            var inner = Lens(x, y, 18.9f);
            return Mathf.Max(outer * (1f - inner), Disc(x, y, 24f, 24f, 5.5f));
        });

        // Arrows in to a dot: rally on me
        internal static Sprite Regroup => _regroup ??= TaskBarHooks.Glyph("WheelRegroup", (x, y) =>
        {
            var v = Disc(x, y, 24f, 24f, 4f);
            v = Mathf.Max(v, Seg(x, y, 24f, 42f, 24f, 32f, 2.2f));
            v = Mathf.Max(v, Seg(x, y, 24f, 6f, 24f, 16f, 2.2f));
            v = Mathf.Max(v, Seg(x, y, 6f, 24f, 16f, 24f, 2.2f));
            v = Mathf.Max(v, Seg(x, y, 42f, 24f, 32f, 24f, 2.2f));
            v = Mathf.Max(v, Mathf.Max(Seg(x, y, 20f, 36f, 24f, 32f, 2.2f), Seg(x, y, 28f, 36f, 24f, 32f, 2.2f)));
            v = Mathf.Max(v, Mathf.Max(Seg(x, y, 20f, 12f, 24f, 16f, 2.2f), Seg(x, y, 28f, 12f, 24f, 16f, 2.2f)));
            v = Mathf.Max(v, Mathf.Max(Seg(x, y, 12f, 20f, 16f, 24f, 2.2f), Seg(x, y, 12f, 28f, 16f, 24f, 2.2f)));
            v = Mathf.Max(v, Mathf.Max(Seg(x, y, 36f, 20f, 32f, 24f, 2.2f), Seg(x, y, 36f, 28f, 32f, 24f, 2.2f)));
            return v;
        });

        // A medic's cross
        internal static Sprite Heal => _heal ??= TaskBarHooks.Glyph("WheelHeal", (x, y) =>
            Mathf.Max(Rect(x, y, 19f, 8f, 29f, 40f), Rect(x, y, 8f, 19f, 40f, 29f)));

        // An X: stop
        internal static Sprite Enough => _enough ??= TaskBarHooks.Glyph("WheelEnough", (x, y) =>
            Mathf.Max(Seg(x, y, 12f, 12f, 36f, 36f, 3.5f), Seg(x, y, 12f, 36f, 36f, 12f, 3.5f)));

        // A syringe, needle down-left
        internal static Sprite Stim => _stim ??= TaskBarHooks.Glyph("WheelStim", (x, y) =>
        {
            var barrel = Seg(x, y, 16f, 16f, 31f, 31f, 5f) * (1f - Seg(x, y, 19f, 19f, 28f, 28f, 2f));
            var needle = Seg(x, y, 8f, 8f, 16f, 16f, 1.3f);
            var rod = Seg(x, y, 31f, 31f, 37f, 37f, 1.8f);
            var push = Seg(x, y, 34f, 40f, 40f, 34f, 2f);
            var wings = Seg(x, y, 26f, 36f, 36f, 26f, 1.5f);
            return Mathf.Max(Mathf.Max(barrel, needle), Mathf.Max(Mathf.Max(rod, push), wings));
        });

        // A bag with a handle
        internal static Sprite Bag => _bag ??= TaskBarHooks.Glyph("WheelBag", (x, y) =>
        {
            var body = Rect(x, y, 10f, 8f, 38f, 32f) * (1f - Rect(x, y, 13.5f, 11.5f, 34.5f, 28.5f));
            var handle = Ring(x, y, 24f, 32f, 7f, 3f) * (y > 32f ? 1f : 0f);
            var flap = Rect(x, y, 10f, 22f, 38f, 25f);
            return Mathf.Max(Mathf.Max(body, handle), flap);
        });

        // A magnifier
        internal static Sprite Search => _search ??= TaskBarHooks.Glyph("WheelSearch", (x, y) =>
            Mathf.Max(Ring(x, y, 21f, 27f, 10f, 3.5f), Seg(x, y, 28f, 20f, 39f, 9f, 3.2f)));

        // The ring behind the slices (a soft disc with a hole)
        internal static Sprite RingBack => _ring ??= TaskBarHooks.Glyph("WheelRing", (x, y) =>
            Ring(x, y, 24f, 24f, 18.5f, 9f));

        private static float Disc(float x, float y, float cx, float cy, float r) =>
            Mathf.Clamp01(r - Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) + 0.5f);

        private static float Ring(float x, float y, float cx, float cy, float r, float width) =>
            Mathf.Clamp01(width * 0.5f - Mathf.Abs(Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r) + 0.5f);

        private static float Rect(float x, float y, float x0, float y0, float x1, float y1) =>
            Mathf.Clamp01(Mathf.Min(Mathf.Min(x - x0, x1 - x), Mathf.Min(y - y0, y1 - y)) + 0.5f);

        private static float Seg(float x, float y, float ax, float ay, float bx, float by, float r)
        {
            var dx = bx - ax;
            var dy = by - ay;
            var t = Mathf.Clamp01(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy));
            var px = ax + t * dx - x;
            var py = ay + t * dy - y;
            return Mathf.Clamp01(r - Mathf.Sqrt(px * px + py * py) + 0.5f);
        }

        private static float Tri(float x, float y, float ax, float ay, float bx, float by, float cx, float cy)
        {
            float Edge(float x0, float y0, float x1, float y1)
            {
                var ex = x1 - x0;
                var ey = y1 - y0;
                var length = Mathf.Sqrt(ex * ex + ey * ey);
                return ((x - x0) * ey - (y - y0) * ex) / length;
            }

            // Inside on the same side of all three edges, whichever way round they are given
            var a = Edge(ax, ay, bx, by);
            var b = Edge(bx, by, cx, cy);
            var c = Edge(cx, cy, ax, ay);
            var inside = Mathf.Max(Mathf.Min(a, Mathf.Min(b, c)), Mathf.Min(-a, Mathf.Min(-b, -c)));
            return Mathf.Clamp01(inside + 0.5f);
        }

        // The eye's outline: inside two circles of radius r, 10.9 px above and below the middle, which overlap in a
        // lens shape (r 21.9: 38 px wide, 22 tall)
        private static float Lens(float x, float y, float r)
        {
            const float offset = 10.9f;
            var below = r - Mathf.Sqrt((x - 24f) * (x - 24f) + (y - 24f + offset) * (y - 24f + offset));
            var above = r - Mathf.Sqrt((x - 24f) * (x - 24f) + (y - 24f - offset) * (y - 24f - offset));
            return Mathf.Clamp01(Mathf.Min(below, above) + 0.5f);
        }
    }
}
