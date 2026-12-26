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
/// road goes to shows a WALK button under NEXT, with what the road costs (and THE LONG WAY when
/// scouting has seen trouble on it). Raid it or walk to it is one
/// choice on one screen. The road itself plays out on <see cref="RoadScreen"/>; when that closes, the
/// map is drawn again for where the player now is.
/// </summary>
public static class RoadMap
{
    private static readonly FieldInfo AcceptField = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "_acceptButton");
    private static readonly FieldInfo ButtonsField = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "_locationButtonsContainer");
    private static readonly FieldInfo ConditionsField = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "_conditions");
    private static readonly FieldInfo SessionField = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "_session");
    private static readonly FieldInfo LockedIconField = AccessTools.Field(typeof(LocationButton), "_lockedIcon");
    private static readonly FieldInfo AvailableIconField = AccessTools.Field(typeof(LocationButton), "_availableIcon");
    private static readonly FieldInfo InfoPanelField = AccessTools.Field(typeof(LocationButton), "_infoPanel");
    private static readonly FieldInfo InfoTextField = AccessTools.Field(typeof(LocationButton), "_infoText");
    private static readonly FieldInfo SideField = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "_chosenSideType");
    private static readonly FieldInfo ControllerField = AccessTools.Field(typeof(MatchMakerSelectionLocationScreen), "ScreenController");
    private static readonly FieldInfo HeaderLabelField = AccessTools.Field(typeof(DefaultUIButton), "_headerLabel");

    private static MatchMakerSelectionLocationScreen _screen;
    private static DefaultUIButton _button;
    private static DefaultUIButton _longButton;
    private static DefaultUIButton _taxiButton;
    private static DefaultUIButton _sleepButton;
    private static TextMeshProUGUI _line;
    private static RectTransform _conditions;
    private static float _conditionsY;
    private static bool _asking;
    private static int _clickedFrame = -1;
    private static bool _sleepingAtHome;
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
            var taxi = road == null ? TaxiTo(location) : null;
            var sleep = Pmc(screen) && On && road == null && State.Tired > 0 && State.Fatigue >= State.Tired;
            var show = Pmc(screen) && On && (road != null || to != null || taxi != null);
            _button.gameObject.SetActive(show && (road != null || to != null));
            _longButton.gameObject.SetActive(show && to?.Detour != null);
            _taxiButton.gameObject.SetActive(show && taxi != null);
            _sleepButton.gameObject.SetActive(sleep);
            _line.gameObject.SetActive(show || sleep);
            if (sleep)
            {
                // Tired: a way to bed from here, whatever map is picked (away the road's sleep row, at home her chat's morning)
                MenuHooks.SetLabel(_sleepButton, State.At == null ? "SLEEP AT HOME ›" : "MAKE CAMP OR FIND A BED ›");
                _sleepButton.Interactable = true;
                if (!show)
                {
                    _line.text = State.Fatigue >= State.Exhausted ? State.Reason ?? "" : TiredLine();
                    _line.color = State.Fatigue >= State.Exhausted ? Theme.Danger : Theme.TextDim;
                }
            }

            if (show)
            {
                if (road != null)
                {
                    MenuHooks.SetLabel(_button, "CONTINUE THE ROAD ›");
                    _button.Interactable = true;
                    _line.text = $"You're on the road to {road.To.Name}.";
                    _line.color = Theme.AccentBright;
                }
                else if (to == null)
                {
                    _line.text = "";
                    _line.color = Theme.TextDim;
                }
                else
                {
                    MenuHooks.SetLabel(_button, to.Home ? "WALK HOME ›" : $"WALK TO {to.Name.ToUpperInvariant()} ›");
                    _button.Interactable = State.CanSetOut;
                    var cost = State.Cost;
                    var night = !to.Night || State.NightGear == null ? ""
                        : State.NightGear.Tier == "none" ? " · a night road, and no light" : $" · a night road, with {State.NightGear.Name}";
                    _line.text = State.CanSetOut || string.IsNullOrEmpty(State.Reason)
                        ? $"Leaves {State.Clock?.Time}{(to.WalkMinutes > 0 ? $" · about {RoadScreen.Duration(to.WalkMinutes)}" : "")} · arrives about {to.Arrive}{night}\n"
                          + $"−{Math.Round(cost.Energy)} energy, −{Math.Round(cost.Hydration)} hydration "
                          + $"(you have {Math.Round(State.Energy)} / {Math.Round(State.Hydration)}) · tiredness {Math.Round(State.Fatigue)}/{Math.Round(State.FatigueMax)}"
                        : State.Reason;
                    if (State.CanSetOut && !string.IsNullOrEmpty(to.Her))
                    {
                        _line.text += $"\n{to.Her}";
                    }
                    else if (State.CanSetOut && RoadScreen.ScoutLine(to.Scouted) is { } scouted)
                    {
                        _line.text += $"\n{scouted}";
                    }

                    if (to.Detour is { } detour)
                    {
                        // Trouble scouted: the long way round, or walk in with a way past it picked out
                        MenuHooks.SetLabel(_longButton, to.Home ? "THE LONG WAY HOME ›" : $"THE LONG WAY TO {to.Name.ToUpperInvariant()} ›");
                        _longButton.Interactable = State.CanSetOut && string.IsNullOrEmpty(detour.Reason);
                        if (State.CanSetOut)
                        {
                            var seen = RoadScreen.ScoutLine(detour.Scouted)?.Replace("Scouted: ", " · on it: ") ?? "";
                            _line.text += !string.IsNullOrEmpty(detour.Reason) ? $"\n{detour.Reason}"
                                : $"\nThe long way: +{RoadScreen.Duration(detour.ExtraMinutes)}"
                                  + (detour.Fatigue > 0 ? $", +{Math.Round(detour.Fatigue)} tiredness" : "")
                                  + $", −{Math.Round(detour.Energy)} / −{Math.Round(detour.Hydration)} more{seen}";
                        }
                    }

                    _line.color = State.CanSetOut ? Theme.TextDim : Theme.Danger;
                }

                if (taxi != null)
                {
                    var ok = taxi.Affordable && string.IsNullOrEmpty(State.TaxiReason);
                    MenuHooks.SetLabel(_taxiButton, taxi.Place.Home ? $"TAXI HOME · {taxi.Price:N0} ₽ ›" : $"TAXI TO {taxi.Place.Name.ToUpperInvariant()} · {taxi.Price:N0} ₽ ›");
                    _taxiButton.Interactable = ok;
                    var cost = State.TaxiCost;
                    var why = !string.IsNullOrEmpty(State.TaxiReason) ? State.TaxiReason
                        : !taxi.Affordable ? $"You don't have {taxi.Price:N0} roubles{(State.At == null ? "" : " on you")}."
                        : $"By car: −{Math.Round(cost.Energy)} energy, −{Math.Round(cost.Hydration)} hydration, nothing on the way";
                    _line.text = string.IsNullOrEmpty(_line.text) ? why : $"{_line.text}\n{why}";
                }
            }

            if (sleep && show && State.Fatigue < State.Exhausted && to != null && State.CanSetOut)
            {
                _line.text += $"\n{TiredLine()}";
            }

            // What the last camp night gave, for the raid on whatever map is picked
            if (Pmc(screen) && road == null && Travel.State?.Conditions is { Count: > 0 } conditions)
            {
                var gives = $"<color=#{Theme.ToHex(Theme.Good)}>Your next raid: {string.Join(" · ", conditions.Select(c => c.Name))}</color>";
                _line.gameObject.SetActive(true);
                _line.text = string.IsNullOrEmpty(_line.text) || !(show || sleep) ? gives : $"{_line.text}\n{gives}";
            }

            MakeRoom();
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Road map button: {ex}");
        }
    }

    private static string TiredLine() =>
        $"You're tired ({Math.Round(State.Fatigue)}/{Math.Round(State.FatigueMax)}): roads take longer and trouble finds you more. "
        + $"At {Math.Round(State.Exhausted)} you can't walk on until you sleep.";

    /// <summary>The place a road goes to that this map is part of; null when none (or it is where the player is).</summary>
    private static RoadPlace Destination(LocationSettings.Location location)
    {
        if (location == null || State == null)
        {
            return null;
        }

        return State.Destinations.FirstOrDefault(d => d.Maps.Any(m => string.Equals(m, location.Id, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>The taxi to the place this map is part of; null when none goes there.</summary>
    private static RoadTaxi TaxiTo(LocationSettings.Location location)
    {
        if (location == null || State?.Taxis == null)
        {
            return null;
        }

        return State.Taxis.FirstOrDefault(t => t.Place.Maps.Any(m => string.Equals(m, location.Id, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Copies of the game's NEXT button under it (walk, taxi), and a line under them, in NEXT's column.</summary>
    private static bool MakeButton(MatchMakerSelectionLocationScreen screen)
    {
        if (_button != null && _button.transform.parent != null && _longButton != null && _taxiButton != null && _sleepButton != null && _line != null)
        {
            return true;
        }

        if (AcceptField?.GetValue(screen) is not DefaultUIButton accept)
        {
            return false;
        }

        var button = MenuHooks.CloneButton(accept, "RheaWalkButton", accept.transform.GetSiblingIndex() + 1, Click);
        var longWay = MenuHooks.CloneButton(accept, "RheaLongWayButton", button.transform.GetSiblingIndex() + 1, LongWayClick);
        var taxi = MenuHooks.CloneButton(accept, "RheaTaxiButton", longWay.transform.GetSiblingIndex() + 1, TaxiClick);
        var sleep = MenuHooks.CloneButton(accept, "RheaSleepButton", taxi.transform.GetSiblingIndex() + 1, SleepClick);
        var clone = sleep.gameObject;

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
        _longButton = longWay;
        _taxiButton = taxi;
        _sleepButton = sleep;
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
        if (!_button.gameObject.activeSelf && !_longButton.gameObject.activeSelf && !_taxiButton.gameObject.activeSelf && !_sleepButton.gameObject.activeSelf)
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

    private static void LongWayClick()
    {
        if (_clickedFrame == Time.frameCount || !Live)
        {
            return;
        }

        _clickedFrame = Time.frameCount;
        if (State?.Road == null && Destination(_screen.SelectedLocation) is { Detour: { } detour } to && State.CanSetOut && string.IsNullOrEmpty(detour.Reason))
        {
            RoadScreen.SetOut(to.Key, detour: true);
        }
    }

    private static void TaxiClick()
    {
        if (_clickedFrame == Time.frameCount || !Live)
        {
            return;
        }

        _clickedFrame = Time.frameCount;
        if (State?.Road == null && TaxiTo(_screen.SelectedLocation) is { } taxi && taxi.Affordable && string.IsNullOrEmpty(State.TaxiReason))
        {
            RoadScreen.SetOut(taxi.Place.Key, taxi: true);
        }
    }

    /// <summary>Away: the camp page, where the camp and the beds are. At home: her chat, where "The next morning" is.</summary>
    private static void SleepClick()
    {
        if (_clickedFrame == Time.frameCount || !Live || State == null || State.Road != null)
        {
            return;
        }

        _clickedFrame = Time.frameCount;
        if (State.At != null)
        {
            RoadScreen.OpenCamp();
            return;
        }

        _sleepingAtHome = true;
        CompanionScreen.Open();
    }

    /// <summary>Her chat closed: if it was opened to sleep at home, the map is shown again with the tiredness gone.</summary>
    internal static void ChatClosed()
    {
        if (_sleepingAtHome)
        {
            _sleepingAtHome = false;
            AfterRoad();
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
                // and where the camp is pitched: beside "YOU ARE HERE" when it is here, else a tag of its own
                var campMaps = Travel.State?.CampMaps ?? new List<string>();
                var campHere = !State.Here.Home && here.Any(l => campMaps.Contains(l.Id, StringComparer.OrdinalIgnoreCase));
                foreach (var map in here.GroupBy(l => l.RelativeMapPos).Select(g => g.First()))
                {
                    Drawn.Add(Mark(buttons, map.RelativeMapPos, State.Here.Home ? "HOME" : campHere ? "YOU ARE HERE  ·  YOUR CAMP" : "YOU ARE HERE"));
                }

                if (!campHere)
                {
                    foreach (var map in campMaps.Select(Find).Where(l => l != null).GroupBy(l => l.RelativeMapPos).Select(g => g.First()))
                    {
                        Drawn.Add(Mark(buttons, map.RelativeMapPos, "YOUR CAMP"));
                    }
                }

                // A place the road reaches but no raid starts on (Factory from home) keeps the game's lock for raids;
                // its button loses the lock icon and says how it can be reached instead
                var roads = State.Road == null ? State.Destinations : new List<RoadPlace> { State.Road.To };
                foreach (var location in roads.SelectMany(p => p.Maps.Select(Find)).Where(MapSelectPatch.LockedByTravel))
                {
                    OnFoot(buttons, location.RelativeMapPos);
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

    /// <summary>The game's button at this point drawn as open, with "ON FOOT" where it says "NOT AVAILABLE" (redrawn by the game on every show).</summary>
    private static void OnFoot(Transform buttons, Vector2 at)
    {
        foreach (var button in buttons.GetComponentsInChildren<LocationButton>(false))
        {
            if ((((RectTransform)button.transform).anchorMin - at).sqrMagnitude >= 1e-6f)
            {
                continue;
            }

            (LockedIconField?.GetValue(button) as GameObject)?.SetActive(false);
            (AvailableIconField?.GetValue(button) as GameObject)?.SetActive(true);
            (InfoPanelField?.GetValue(button) as GameObject)?.SetActive(true);
            if (InfoTextField?.GetValue(button) is TMP_Text info)
            {
                info.text = "ON FOOT";
            }
        }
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
