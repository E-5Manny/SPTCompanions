using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.Utilities;
using HarmonyLib;
using JsonType;
using SPTCompanions.Client.Net;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>
/// Her clothes on her kit screen: the TOP and BOTTOM dropdowns either side of the weight, and a window that shows her
/// as she is dressed there, clothes and kit, following every change the player makes to it. Both are copies of the game's own, taken from the screen that shows another player's profile
/// (nothing is ever loaded in that one's preview until the player opens it). The game's screen is the hideout's Gear
/// rack as well, so all of it is hidden there. Without the copies the kit screen works as before.
/// </summary>
internal static class KitClothes
{
    /// <summary>What she can wear, and how to tell the server what was picked (top, trousers; null for no change).</summary>
    internal class Wardrobe
    {
        public readonly string Name;
        public RunClothes Clothes;
        public readonly Func<string, string, Task<RunsStateResponse>> Dress;

        public Wardrobe(string name, RunClothes clothes, Func<string, string, Task<RunsStateResponse>> dress)
        {
            Name = name;
            Clothes = clothes;
            Dress = dress;
        }
    }

    private const string Tag = "Her clothes";

    // The column of the rig, bag and pouch slots
    private const float SlotsWide = 165f;

    /// <summary>Whose clothes the kit screen is opened with. Null: no dropdowns.</summary>
    internal static Wardrobe Current;

    // Made once for each time the game loads its menus, inside the kit screen
    private static Component _screen;
    private static RectTransform _dropdowns;
    private static DropDownBox _top;
    private static DropDownBox _bottom;
    private static readonly List<Action> Listening = new List<Action>();

    private static RectTransform _window;
    private static PlayerModelView _view;
    private static XCoordRotation _turn;
    private static TextMeshProUGUI _title;
    private static TextMeshProUGUI _note;
    private static TextMeshProUGUI _showLabel;
    private static bool _noPreview;
    private static float _yaw;

    // The player had her in view: she is again the next time they open the screen
    private static bool _wanted;

    // What she holds in the picture: it is put in her hands once, so another gun means drawing her again
    private static string _held;
    private static string _heldNext;
    private static float _nextLook;

    // The last pick: an answer to an earlier one doesn't change what is shown
    private static int _pick;

    /// <summary>The kit screen is up on her kit.</summary>
    internal static void Show(Component screen)
    {
        try
        {
            Hide();
            if (Current?.Clothes == null || Current.Clothes.Tops.Count == 0)
            {
                return;
            }

            if (_screen != screen || _dropdowns == null)
            {
                _screen = screen;
                _noPreview = false;
                Build(screen.transform);
            }

            _dropdowns.gameObject.SetActive(true);
            Fill(_top, Current.Clothes.Tops, garment => Pick(garment, null));
            Fill(_bottom, Current.Clothes.Bottoms, garment => Pick(null, garment));
            if (_wanted)
            {
                Preview(Current);
            }

            Label();
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't put the dropdowns on her kit screen: {ex}");
            Hide();
            if (_dropdowns != null)
            {
                UnityEngine.Object.Destroy(_dropdowns.gameObject);
                _dropdowns = null;
            }
        }
    }

    /// <summary>The screen is going, or it is on the real Gear rack.</summary>
    internal static void Hide()
    {
        try
        {
            foreach (var stop in Listening)
            {
                stop?.Invoke();
            }

            Listening.Clear();
            if (_dropdowns != null && _dropdowns.gameObject.activeSelf)
            {
                _top.Close();
                _bottom.Close();
                _dropdowns.gameObject.SetActive(false);
            }

            ClosePreview();
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: couldn't put them away: {ex.Message}");
        }
    }

    // ---------- the dropdowns ----------

    private static void Build(Transform screen)
    {
        var bar = screen.Find("Items Panel/Left Panel") ?? throw new MissingMemberException("the kit screen's left panel");
        var game = Source()._clothingPanel;
        if (game == null)
        {
            throw new MissingMemberException("the game's clothing dropdowns");
        }

        if (_dropdowns != null)
        {
            UnityEngine.Object.Destroy(_dropdowns.gameObject);
        }

        // Off while it is put together, so nothing in the copies starts before it is ours
        _dropdowns = UIKit.Node("Rhea's clothes", bar);
        _dropdowns.gameObject.SetActive(false);
        _dropdowns.anchorMin = Vector2.zero;
        _dropdowns.anchorMax = new Vector2(1f, 0f);
        _dropdowns.pivot = new Vector2(0.5f, 0f);
        _dropdowns.offsetMin = Vector2.zero;
        _dropdowns.offsetMax = new Vector2(0f, 105f);
        _top = Half(game, game._upperButtonDropDown, "TOP", 0f);
        _bottom = Half(game, game._lowerButtonDropDown, "BOTTOM", 1f);

        // Over the weight, between the two
        var show = UIKit.Button(_dropdowns, "Show her", Toggle, height: 26, width: 124);
        var place = (RectTransform)show.transform;
        place.anchorMin = place.anchorMax = new Vector2(0.5f, 0f);
        place.pivot = new Vector2(0.5f, 0.5f);
        place.sizeDelta = new Vector2(124f, 26f);
        place.anchoredPosition = new Vector2(0f, 88f);
        _showLabel = show.GetComponentInChildren<TextMeshProUGUI>(true);
    }

    /// <summary>One half of the game's panel (the icon and its dropdown), at the left or right end of the bar.</summary>
    private static DropDownBox Half(InventoryClothingSelectionPanel panel, DropDownBox box, string caption, float side)
    {
        var half = box.transform;
        while (half.parent != panel.transform)
        {
            half = half.parent ?? throw new MissingMemberException("the half of the clothing panel its dropdown is in");
        }

        var copy = (RectTransform)UnityEngine.Object.Instantiate(half.gameObject, _dropdowns, false).transform;
        copy.gameObject.SetActive(true);
        copy.anchorMin = copy.anchorMax = new Vector2(side, 0f);
        copy.pivot = new Vector2(side, 0.5f);
        copy.sizeDelta = new Vector2(226f, 40f);
        copy.anchoredPosition = new Vector2(side < 0.5f ? 4f : -4f, 42f);

        var label = UIKit.Text(copy, caption, 12f, Theme.TextDim, TextAlignmentOptions.BottomLeft, wrap: false).rectTransform;
        label.anchorMin = new Vector2(0f, 1f);
        label.anchorMax = Vector2.one;
        label.pivot = new Vector2(0f, 0f);
        label.offsetMin = new Vector2(46f, 0f);
        label.offsetMax = new Vector2(0f, 16f);
        return copy.GetComponentInChildren<DropDownBox>(true);
    }

    private static void Fill(DropDownBox box, List<RunGarment> garments, Action<RunGarment> picked)
    {
        box.Show(garments.Select(Name));
        box.UpdateValue(Math.Max(0, garments.FindIndex(g => g.Worn)), sendCallback: false);
        box.Interactable = garments.Count > 1;
        Listening.Add(box.OnValueChanged.Subscribe(index =>
        {
            if (index >= 0 && index < garments.Count)
            {
                picked(garments[index]);
            }
        }));
    }

    /// <summary>The game's name for it, in the player's language; hers go by ours.</summary>
    private static string Name(RunGarment garment)
    {
        if (garment.Hers)
        {
            return $"{garment.Name} (hers)";
        }

        var key = $"{garment.Id} Name";
        var name = key.Localized();
        return string.IsNullOrWhiteSpace(name) || name == key ? garment.Name : name;
    }

    private static async void Pick(RunGarment top, RunGarment bottom)
    {
        var wardrobe = Current;
        if (wardrobe == null)
        {
            return;
        }

        var pick = ++_pick;
        var before = wardrobe.Clothes;
        Mark(before.Tops, top);
        Mark(before.Bottoms, bottom);
        _wanted = true;
        Preview(wardrobe);
        Say("Counts from the next raid.", Theme.TextDim);
        try
        {
            var state = await wardrobe.Dress(top?.Id, bottom?.Id);
            if (state.Clothes != null && pick == _pick && wardrobe == Current)
            {
                wardrobe.Clothes = state.Clothes;
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"{Tag}: the change wasn't kept: {ex.Message}");
            if (pick == _pick)
            {
                Say("That wasn't kept. Pick it again.", Theme.Danger);
            }
        }
    }

    private static void Mark(List<RunGarment> garments, RunGarment picked)
    {
        if (picked != null)
        {
            garments.ForEach(g => g.Worn = g.Id == picked.Id);
        }
    }

    // ---------- the preview ----------

    private static bool Shown => _window != null && _window.gameObject.activeSelf;

    private static void Toggle()
    {
        _wanted = !Shown;
        if (_wanted && Current != null)
        {
            _noPreview = false;
            Preview(Current);
            Say("Drag to turn her.", Theme.TextDim);
        }
        else
        {
            ClosePreview();
        }

        Label();
    }

    private static void Label()
    {
        if (_showLabel != null)
        {
            _showLabel.text = Shown ? "Hide her" : "Show her";
        }
    }

    /// <summary>What she wears redraws itself; what she holds doesn't, so that is looked at now and then.</summary>
    internal static void Tick()
    {
        if (!Shown || Current == null || Time.unscaledTime < _nextLook)
        {
            return;
        }

        _nextLook = Time.unscaledTime + 0.25f;
        try
        {
            var held = Held(Kit());
            if (held != _held && held == _heldNext)
            {
                Preview(Current);
            }

            _heldNext = held;
        }
        catch (Exception ex)
        {
            NoPreview(ex);
        }
    }

    /// <summary>The kit on the screen, the real one.</summary>
    private static InventoryEquipment Kit() =>
        AccessTools.Field(_screen.GetType(), "_currentEquipment")?.GetValue(_screen) as InventoryEquipment
        ?? throw new MissingMemberException("her kit on this screen");

    /// <summary>The gun the game puts in her hands (the first she has, as its loader picks it) and everything on it.</summary>
    private static string Held(InventoryEquipment kit)
    {
        var gun = new[] { EquipmentSlot.FirstPrimaryWeapon, EquipmentSlot.SecondPrimaryWeapon, EquipmentSlot.Holster, EquipmentSlot.Scabbard }
            .Select(slot => kit.GetSlot(slot).ContainedItem).FirstOrDefault(item => item != null);
        return gun == null ? "" : string.Join(" ", gun.GetAllItems().Where(item => !(item is Ammo)).Select(item => item.Id));
    }

    private static void Preview(Wardrobe wardrobe)
    {
        if (_noPreview)
        {
            return;
        }

        try
        {
            if (_window == null)
            {
                BuildWindow(_screen.transform);
            }

            // The real kit, not a copy: the game's body draws a slot again whenever what is in it changes
            var kit = Kit();
            var top = wardrobe.Clothes.Tops.FirstOrDefault(g => g.Worn);
            var bottom = wardrobe.Clothes.Bottoms.FirstOrDefault(g => g.Worn);
            if (top?.Body == null || top.Hands == null || bottom?.Feet == null)
            {
                return;
            }

            var look = new BodyCustomization
            {
                [EBodyModelPart.Head] = wardrobe.Clothes.Head,
                [EBodyModelPart.Body] = top.Body,
                [EBodyModelPart.Hands] = top.Hands,
                [EBodyModelPart.Feet] = bottom.Feet,
            };
            var info = new PlayerInfo { Nickname = wardrobe.Name, Side = EPlayerSide.Usec, Level = 1 };
            _title.text = wardrobe.Name.ToUpperInvariant();
            _window.gameObject.SetActive(true);
            _window.SetAsLastSibling();
            _view.Close();
            _held = _heldNext = Held(kit);
            Load(new PlayerVisualRepresentation(info, look, kit));
            Label();
        }
        catch (Exception ex)
        {
            NoPreview(ex);
        }
    }

    private static async void Load(PlayerVisualRepresentation shown)
    {
        try
        {
            await _view.Show(shown, null, () =>
            {
                if (_view != null && _view.ModelPlayerPoser != null)
                {
                    // Another pick keeps the side she was turned to
                    _turn.Init(_view.ModelPlayerPoser.transform);
                    if (_yaw >= 0f)
                    {
                        _turn.SetRotation(_yaw);
                    }
                }
            });
        }
        catch (Exception ex)
        {
            NoPreview(ex);
        }
    }

    private static void NoPreview(Exception ex)
    {
        _noPreview = true;
        CompanionsPlugin.Log.LogWarning($"{Tag}: she can't be shown in them here; the dropdowns still work: {ex}");
        ClosePreview();
    }

    private static void ClosePreview()
    {
        _yaw = -1f;
        if (_window != null && _window.gameObject.activeSelf)
        {
            _view.Close();
            _window.gameObject.SetActive(false);
        }

        Label();
    }

    private static void Say(string text, Color color)
    {
        if (_note != null)
        {
            _note.text = text;
            _note.color = color;
        }
    }

    private static void BuildWindow(Transform screen)
    {
        var source = Source()._playerModelView;
        var picture = source == null ? null : source.GetComponentInParent<CameraImage>(true);
        if (picture == null)
        {
            throw new MissingMemberException("the game's player preview");
        }

        // Over what her rig, pockets and bag hold. The slots themselves stay clear of it, on its left, and the scrollbar on its right
        var over = screen.Find("Items Panel/Containers Panel") as RectTransform ?? throw new MissingMemberException("the kit screen's containers panel");
        _window = UIKit.Node("Rhea's preview", over.parent);
        _window.gameObject.SetActive(false);
        _window.anchorMin = over.anchorMin;
        _window.anchorMax = over.anchorMax;
        _window.pivot = over.pivot;
        _window.sizeDelta = over.sizeDelta;
        _window.anchoredPosition = over.anchoredPosition;
        _window.offsetMin += new Vector2(SlotsWide, 0f);
        _window.offsetMax -= new Vector2(14f, 0f);
        var back = UIKit.Box(_window, "Back", Theme.Panel, raycast: true);
        UIKit.Stretch(back.rectTransform);
        UIKit.Border(back, Theme.Border);

        var view = (RectTransform)UnityEngine.Object.Instantiate(picture.gameObject, _window, false).transform;
        foreach (var name in new[] { "IconsContainer", "BottomField" })
        {
            if (view.Find(name) is { } extra)
            {
                UnityEngine.Object.DestroyImmediate(extra.gameObject);
            }
        }

        UIKit.Stretch(view, 4, 44, 4, 40);
        view.gameObject.SetActive(true);
        _view = view.GetComponentInChildren<PlayerModelView>(true);
        _turn = view.GetComponentInChildren<XCoordRotation>(true);
        var drag = view.GetComponentInChildren<DragTrigger>(true);
        if (_view == null || _turn == null || drag == null)
        {
            throw new MissingMemberException("a part of the game's player preview");
        }

        drag.onDrag += Turn;

        _title = UIKit.Text(_window, "", Theme.FontS, Theme.AccentBright, TextAlignmentOptions.Left, wrap: false);
        Edge(_title.rectTransform, top: true, left: 14f, right: 60f);
        _note = UIKit.Text(_window, "", Theme.FontXS, Theme.TextDim, TextAlignmentOptions.Center, wrap: false);
        Edge(_note.rectTransform, top: false, left: 14f, right: 14f);
        var close = (RectTransform)UIKit.Button(_window, "X", Toggle, height: 32, width: 40).transform;
        close.anchorMin = close.anchorMax = close.pivot = Vector2.one;
        close.sizeDelta = new Vector2(40f, 32f);
        close.anchoredPosition = new Vector2(-6f, -6f);
        CompanionsPlugin.Log.LogInfo($"{Tag}: the preview is up.");
    }

    private static void Turn(PointerEventData pointer)
    {
        _turn.Rotate(pointer.delta.x);
        _yaw = _turn.CurrentYaw;
    }

    private static void Edge(RectTransform line, bool top, float left, float right)
    {
        var y = top ? 1f : 0f;
        line.anchorMin = new Vector2(0f, y);
        line.anchorMax = new Vector2(1f, y);
        line.pivot = new Vector2(0.5f, y);
        line.offsetMin = new Vector2(left, top ? -40f : 6f);
        line.offsetMax = new Vector2(-right, top ? -6f : 36f);
    }

    /// <summary>The game's window with a player, their clothes and their stats, the one for other players' profiles if it is there.</summary>
    private static InventoryPlayerModelWithStatsWindow Source() =>
        Resources.FindObjectsOfTypeAll<InventoryPlayerModelWithStatsWindow>()
            .Where(w => w != null && w.gameObject.scene.IsValid() && w._clothingPanel != null && w._playerModelView != null)
            .OrderBy(w => w._playerModelView.PlayerBody == null ? 0 : 1)
            .ThenBy(w => w.transform.parent != null && w.transform.parent.name == "InventoryOtherPlayerProfile" ? 0 : 1)
            .FirstOrDefault()
        ?? throw new MissingMemberException("the game's character window");
}
