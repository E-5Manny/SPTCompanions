using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using EFT;
using EFT.UI;
using EFT.UI.Matchmaker;
using HarmonyLib;
using JsonType;
using SPT.Reflection.Patching;
using SPTCompanions.Client.Net;
using SPTCompanions.Client.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.Patches;

/// <summary>
/// The road on the game's map select (travel): for a PMC, the roads from where the player is are drawn
/// on the map as solid gold lines, the place they are at is marked, and picking a place a
/// road goes to shows a WALK button under NEXT, with what the road costs. Raid it or walk to it is one
/// choice on one screen. The road itself plays out on <see cref="RoadScreen"/>; when that closes, the
/// map is drawn again for where the player now is.
/// </summary>
public static class RoadMap
{
    private static readonly FieldInfo AcceptField = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "_acceptButton");
    private static readonly FieldInfo ButtonsField = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "_locationButtonsContainer");
    private static readonly FieldInfo ConditionsField = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "_conditions");
    private static readonly FieldInfo SessionField = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "_session");
    private static readonly FieldInfo SideField = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "_chosenSideType");
    private static readonly FieldInfo ControllerField = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "ScreenController");
    private static readonly FieldInfo HeaderLabelField = AccessTools.Field(typeof(DefaultUIButton), "_headerLabel");

    private static MatchMakerSelectionLocationScreen _screen;
    private static DefaultUIButton _button;
    private static TextMeshProUGUI _line;
    private static RectTransform _conditions;
    private static float _conditionsY;
    private static bool _asking;
    private static int _clickedFrame = -1;
    private static readonly List<GameObject> Drawn = new List<GameObject>();

    /// <summary>The road as the server last said it; the road screen hands over each answer it gets.</summary>
    internal static RoadStateResponse State;

    /// <summary>The map select is on screen.</summary>
    internal static bool Live => _screen != null && _screen.isActiveAndEnabled;

    private static bool Pmc(MatchMakerSelectionLocationScreen screen) =>
        SideField?.GetValue(screen) is ESideType side && side == ESideType.Pmc;

    private static bool On => State is { Enabled: true };

    /// <summary>The road screen got a new answer: the map's button and lines follow it.</summary>
    internal static void Took(RoadStateResponse state)
    {
        State = state;
        if (Live)
        {
            Draw(_screen);
            Update(_screen);
        }
    }

    // ---------- from the patches ----------

    internal static void Shown(MatchMakerSelectionLocationScreen screen)
    {
        _screen = screen;
        Draw(screen);
        Update(screen);
        Ask(screen);
    }

    internal static void Selected(MatchMakerSelectionLocationScreen screen)
    {
        if (screen == _screen)
        {
            Update(screen);
        }
    }

    private static async void Ask(MatchMakerSelectionLocationScreen screen)
    {
        if (_asking || !Pmc(screen) || Travel.State is not { Enabled: true })
        {
            return;
        }

        _asking = true;
        try
        {
            State = await CompanionApi.RoadState();
        }
        catch (ApiException)
        {
            State = null;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Road map: {ex}");
        }
        finally
        {
            _asking = false;
        }

        if (screen == _screen && Live)
        {
            Draw(screen);
            Update(screen);
        }
    }

    /// <summary>The road screen closed while the map is open: the map is shown again for where the player now is.</summary>
    internal static async void AfterRoad()
    {
        if (!Live)
        {
            return;
        }

        try
        {
            var screen = _screen;
            await Travel.RefreshAsync();
            if (screen != _screen || !Live || ControllerField?.GetValue(screen) is not MatchMakerSelectionLocationScreen.SelectionLocationScreenController controller)
            {
                return;
            }

            // The screen's own Show clears everything and draws it again; the map select patch locks from the new place
            screen.Show(controller);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Road map: couldn't redraw the map: {ex}");
        }
    }

    // ---------- the button ----------

    private static void Update(MatchMakerSelectionLocationScreen screen)
    {
        try
        {
            if (!MakeButton(screen))
            {
                return;
            }

            var location = screen.SelectedLocation;
            var road = State?.Road;
            var to = road == null ? Destination(location) : null;
            var show = Pmc(screen) && On && (road != null || to != null);
            _button.gameObject.SetActive(show);
            _line.gameObject.SetActive(show);
            if (show)
            {
                if (road != null)
                {
                    MenuHooks.SetLabel(_button, "CONTINUE THE ROAD ›");
                    _button.Interactable = true;
                    _line.text = $"You're on the road to {road.To.Name}.";
                    _line.color = Theme.AccentBright;
                }
                else
                {
                    MenuHooks.SetLabel(_button, to.Home ? "WALK HOME ›" : $"WALK TO {to.Name.ToUpperInvariant()} ›");
                    _button.Interactable = State.CanSetOut;
                    var cost = State.Cost;
                    _line.text = State.CanSetOut || string.IsNullOrEmpty(State.Reason)
                        ? $"A few hours on foot: −{Math.Round(cost.Energy)} energy, −{Math.Round(cost.Hydration)} hydration "
                          + $"(you have {Math.Round(State.Energy)} / {Math.Round(State.Hydration)})"
                        : State.Reason;
                    _line.color = State.CanSetOut ? Theme.TextDim : Theme.Danger;
                }
            }

            MakeRoom();
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Road map button: {ex}");
        }
    }

    /// <summary>The place a road goes to that this map is part of; null when none (or it is where the player is).</summary>
    private static RoadPlace Destination(LocationSettings.Location location)
    {
        if (location == null || State == null)
        {
            return null;
        }

        return State.Destinations.FirstOrDefault(d => d.Maps.Any(m => string.Equals(m, location.Id, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>A copy of the game's NEXT button under it, and a line under that, in NEXT's column.</summary>
    private static bool MakeButton(MatchMakerSelectionLocationScreen screen)
    {
        if (_button != null && _button.transform.parent != null && _line != null)
        {
            return true;
        }

        if (AcceptField?.GetValue(screen) is not DefaultUIButton accept)
        {
            return false;
        }

        var clone = UnityEngine.Object.Instantiate(accept.gameObject, accept.transform.parent, false);
        clone.name = "RheaWalkButton";
        clone.transform.SetSiblingIndex(accept.transform.GetSiblingIndex() + 1);
        var button = clone.GetComponent<DefaultUIButton>();
        MenuHooks.Retarget(button.OnClick, clone);
        button.OnClick.AddListener(Click);
        foreach (var unityButton in clone.GetComponentsInChildren<Button>(true))
        {
            MenuHooks.Retarget(unityButton.onClick, clone);
            unityButton.onClick.AddListener(Click);
        }

        var font = (HeaderLabelField?.GetValue(accept) as TextMeshProUGUI)?.font;
        var lineGo = new GameObject("RheaWalkLine", typeof(RectTransform));
        lineGo.transform.SetParent(accept.transform.parent, false);
        lineGo.transform.SetSiblingIndex(clone.transform.GetSiblingIndex() + 1);
        Theme.EnsureFont();
        var line = lineGo.AddComponent<TextMeshProUGUI>();
        line.font = font != null ? font : Theme.Font;
        line.fontSize = 15;
        line.alignment = TextAlignmentOptions.Center;
        line.enableWordWrapping = true;
        line.raycastTarget = false;
        var layout = lineGo.AddComponent<LayoutElement>();
        layout.preferredWidth = 640;
        layout.minWidth = 640;

        _button = button;
        _line = line;
        _conditions = (ConditionsField?.GetValue(screen) as Component)?.transform as RectTransform;
        if (_conditions != null)
        {
            _conditionsY = _conditions.anchoredPosition.y;
        }

        return true;
    }

    /// <summary>NEXT's column grows upwards with our button: the weather and time panel above it moves up to make room.</summary>
    private static void MakeRoom()
    {
        if (_conditions == null || _button == null)
        {
            return;
        }

        _conditions.anchoredPosition = new Vector2(_conditions.anchoredPosition.x, _conditionsY);
        if (!_button.gameObject.activeSelf)
        {
            return;
        }

        var column = (RectTransform)_button.transform.parent;
        LayoutRebuilder.ForceRebuildLayoutImmediate(column);
        var columnCorners = new Vector3[4];
        var panelCorners = new Vector3[4];
        column.GetWorldCorners(columnCorners);
        _conditions.GetWorldCorners(panelCorners);
        var gap = 12f * _conditions.lossyScale.y;
        var overlap = columnCorners[1].y + gap - panelCorners[0].y;
        if (overlap > 0 && _conditions.lossyScale.y > 0)
        {
            _conditions.anchoredPosition += new Vector2(0, overlap / _conditions.lossyScale.y);
        }
    }

    private static void Click()
    {
        // The button's own event and its inner button's both fire on one click
        if (_clickedFrame == Time.frameCount || !Live)
        {
            return;
        }

        _clickedFrame = Time.frameCount;
        if (State?.Road != null)
        {
            RoadScreen.Open();
            return;
        }

        if (Destination(_screen.SelectedLocation) is { } to && State.CanSetOut)
        {
            RoadScreen.SetOut(to.Key);
        }
    }

    // ---------- the lines and the mark ----------

    private static void Draw(MatchMakerSelectionLocationScreen screen)
    {
        foreach (var go in Drawn.Where(go => go != null))
        {
            UnityEngine.Object.Destroy(go);
        }

        Drawn.Clear();
        try
        {
            if (!Pmc(screen) || !On || SessionField?.GetValue(screen) is not IEftSession session)
            {
                return;
            }

            var locations = session.LocationSettings?.locations?.Values.Where(l => l != null && l.Enabled).ToList() ?? new List<LocationSettings.Location>();
            LocationSettings.Location Find(string id) => locations.FirstOrDefault(l => string.Equals(l.Id, id, StringComparison.OrdinalIgnoreCase));
            var here = State.Here.Maps.Select(Find).Where(l => l != null).ToList();

            // A road to each place: from the nearest of the maps here to the nearest of that place's maps,
            // a solid line of our own under the map's labels (the game's own transit lines are dotted)
            // On a road, only the road being walked
            var buttons = ButtonsField?.GetValue(screen) as RectTransform;
            if (buttons != null)
            {
                var drawn = 0;
                foreach (var place in State.Road == null ? State.Destinations : new List<RoadPlace> { State.Road.To })
                {
                    var pair = here.SelectMany(from => place.Maps.Select(Find).Where(to => to != null).Select(to => (from, to)))
                        .OrderBy(p => (p.from.RelativeMapPos - p.to.RelativeMapPos).sqrMagnitude)
                        .FirstOrDefault();
                    if (pair.from != null && Line(buttons, pair.from.RelativeMapPos, pair.to.RelativeMapPos) is { } line)
                    {
                        Drawn.Add(line);
                        drawn++;
                    }
                }

                CompanionsPlugin.Log.LogInfo($"Road map: {drawn} road(s) drawn from {State.Here.Name} on a {buttons.rect.width:0}x{buttons.rect.height:0} map");
            }

            // Where the player is: "YOU ARE HERE" (home is two maps; each says HOME)
            if (buttons != null)
            {
                foreach (var map in here.GroupBy(l => l.RelativeMapPos).Select(g => g.First()))
                {
                    Drawn.Add(Mark(buttons, map.RelativeMapPos, State.Here.Home ? "HOME" : "YOU ARE HERE"));
                }
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Road map lines: {ex}");
        }
    }

    /// <summary>A gold line between two points of the map (in its 0..1 space), short of the icons at both ends.</summary>
    private static GameObject Line(RectTransform map, Vector2 from, Vector2 to)
    {
        var size = map.rect.size;
        var span = Vector2.Scale(to - from, size);
        var length = span.magnitude - 2 * 14f;
        if (size.x < 1 || size.y < 1 || length < 4)
        {
            return null;
        }

        var shadow = UIKit.Box(map, "RheaRoad", new Color(0, 0, 0, 0.6f));
        var rt = shadow.rectTransform;
        rt.anchorMin = rt.anchorMax = from;
        rt.pivot = new Vector2(0, 0.5f);
        rt.sizeDelta = new Vector2(length, 6);
        rt.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(span.y, span.x) * Mathf.Rad2Deg);
        rt.anchoredPosition = span.normalized * 14f;
        var gold = UIKit.Box(shadow.transform, "Gold", Theme.AccentBright);
        UIKit.Stretch(gold.rectTransform, 0, 1.5f, 0, 1.5f);
        shadow.transform.SetSiblingIndex(0);
        return shadow.gameObject;
    }

    /// <summary>The game's button for the map at this point, and the name on it ("Button Panel/MapButton").</summary>
    private static (RectTransform root, RectTransform name)? NameOf(Transform buttons, Vector2 at)
    {
        foreach (var button in buttons.GetComponentsInChildren<LocationButton>(false))
        {
            var root = (RectTransform)button.transform;
            if ((root.anchorMin - at).sqrMagnitude < 1e-6f && root.Find("Button Panel/MapButton") is RectTransform name)
            {
                return (root, name);
            }
        }

        return null;
    }

    private static GameObject Mark(Transform parent, Vector2 at, string text)
    {
        Theme.EnsureFont();
        var box = UIKit.Box(parent, "RheaHere", new Color(Theme.Panel.r, Theme.Panel.g, Theme.Panel.b, 0.9f));
        UIKit.Border(box, Theme.Accent);
        var rt = box.rectTransform;

        // Beside the place's own name, where the map is usually clear; under its icon if the name isn't found
        if (NameOf(parent, at) is { } button)
        {
            var corners = new Vector3[4];
            button.name.GetWorldCorners(corners);
            rt.SetParent(button.root, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 0.5f);
            rt.anchoredPosition = new Vector2(button.root.InverseTransformPoint(corners[2]).x + 10, 0);
        }
        else
        {
            rt.anchorMin = rt.anchorMax = at;
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0, -30);
        }

        UIKit.HStack(box, 0, UIKit.Pad(8, 3));
        var fitter = box.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var label = UIKit.Text(box.transform, text, 12, Theme.AccentBright, TextAlignmentOptions.Center, FontStyles.Bold, wrap: false);
        label.characterSpacing = 3f;
        label.raycastTarget = false;
        box.transform.SetAsLastSibling();
        return box.gameObject;
    }
}

/// <summary>After the map select has drawn its maps: the roads, the mark, and the road's state asked for.</summary>
public class RoadMapShownPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(MatchMakerSelectionLocationScreen), nameof(MatchMakerSelectionLocationScreen.ShowInternal));

    [PatchPostfix]
    public static void Postfix(MatchMakerSelectionLocationScreen __instance)
    {
        try
        {
            RoadMap.Shown(__instance);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Road map: {ex}");
        }
    }
}

/// <summary>After the game decides whether NEXT shows for the map picked: our WALK button follows the same pick.</summary>
public class RoadMapSelectedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.PropertySetter(typeof(MatchMakerSelectionLocationScreen), nameof(MatchMakerSelectionLocationScreen.SelectedLocation));

    [PatchPostfix]
    public static void Postfix(MatchMakerSelectionLocationScreen __instance)
    {
        RoadMap.Selected(__instance);
    }
}
