using System;
using System.Collections.Generic;
using System.Linq;
using SPTCompanions.Client.Net;
using SPTCompanions.Client.Patches;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>
/// Travel: orders from traders away (a road perk, from the intelligence center). At home the player picks
/// a trader who lives on another map, an offer and how many; the server buys it the game's own way, paid
/// from the stash with the perk's markup, and the trader's messenger brings it a while later. What the
/// order took out of the stash comes back in the game's own format and is handed to the game. Opened from
/// the taskbar's "ORDER" at home.
/// </summary>
public class OrderWindow : MonoBehaviour
{
    public OrderWindow(IntPtr pointer) : base(pointer)
    {
    }

    private static OrderWindow Instance;
    private static int _closedFrame = -100;

    private GameObject _canvasRoot;
    private TextMeshProUGUI _intro;
    private RectTransform _traders;
    private TMP_InputField _search;
    private RectTransform _filters;
    private TextMeshProUGUI _sortLabel;
    private RectTransform _list;
    private TextMeshProUGUI _pending;
    private TextMeshProUGUI _picked;
    private TextMeshProUGUI _countText;
    private Button _order;
    private Toast _toast;

    private OrderCatalogueResponse _state;
    private OrderOffer _offer;
    private int _count = 1;
    private string _category;
    private int _sort;

    // The handbook's top categories in the order the game's own handbook lists them; anything else goes last
    private static readonly string[] CategoryOrder =
    {
        "Weapons", "Weapon parts & mods", "Ammo", "Gear", "Medication", "Provisions", "Barter items",
        "Keys", "Maps", "Info items", "Special equipment",
    };

    private static readonly string[] SortNames = { "NAME", "PRICE ↑", "PRICE ↓" };
    private bool _busy;

    public static bool IsOpen => Instance != null && Instance._canvasRoot != null && Instance._canvasRoot.activeSelf;

    public static bool BlocksInput => IsOpen || Time.frameCount - _closedFrame <= 1;

    public static void Open()
    {
        if (Instance == null)
        {
            var go = new GameObject("RheaOrderWindow");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<OrderWindow>();
            Instance.Build();
        }

        Instance._offer = null;
        Instance._count = 1;
        Instance._canvasRoot.SetActive(true);
        Instance.Render();
        Instance.Load(Instance._state?.Trader);
    }

    public static void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        Instance._canvasRoot.SetActive(false);
        _closedFrame = Time.frameCount;
    }

    private void Update()
    {
        if (IsOpen && Input.GetKeyDown(KeyCode.Escape))
        {
            Close();
        }
    }

    // ---------- building ----------

    private void Build()
    {
        Theme.EnsureFont();
        var canvasRt = UIKit.Node("Canvas", transform);
        _canvasRoot = canvasRt.gameObject;
        var canvas = _canvasRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 500;
        var scaler = _canvasRoot.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
        _canvasRoot.AddComponent<GraphicRaycaster>();

        var dim = UIKit.Box(canvasRt, "Backdrop", new Color(0, 0, 0, 0.72f), raycast: true);
        UIKit.Stretch(dim.rectTransform);

        var panel = UIKit.Box(dim.transform, "Panel", Theme.Panel, raycast: true);
        var panelRt = panel.rectTransform;
        panelRt.anchorMin = panelRt.anchorMax = panelRt.pivot = new Vector2(0.5f, 0.5f);
        UIKit.Border(panel, Theme.AccentDim);
        UIKit.VStack(panel, 12, UIKit.Pad(28, 28, 22, 24));
        var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        UIKit.Layout(panel, preferredWidth: 900);
        panelRt.sizeDelta = new Vector2(900, 0);

        var header = UIKit.Node("Header", panel.transform);
        UIKit.HStack(header, 12, expandHeight: false, align: TextAnchor.MiddleLeft);
        var title = UIKit.Text(header, "ORDERS", Theme.FontL, Theme.AccentBright, wrap: false);
        title.characterSpacing = 3f;
        UIKit.Layout(title, flexibleWidth: 1);
        UIKit.Button(header, "CLOSE", Close, ButtonStyle.Ghost, height: 34);
        UIKit.Rule(panel.transform);

        _intro = UIKit.Text(panel.transform, "", Theme.FontS, Theme.TextDim);
        _traders = UIKit.Node("Traders", panel.transform);
        var grid = _traders.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(162, 36);
        grid.spacing = new Vector2(8, 8);
        var searchRow = UIKit.Node("SearchRow", panel.transform);
        UIKit.HStack(searchRow, 10, expandHeight: false, align: TextAnchor.MiddleLeft);
        _search = UIKit.Input(searchRow, "Search this trader's goods", false, 38);
        _search.onValueChanged.AddListener(_ => RenderOffers());
        var sort = UIKit.Button(searchRow, "SORT: NAME", () =>
        {
            _sort = (_sort + 1) % SortNames.Length;
            _sortLabel.text = $"SORT: {SortNames[_sort]}";
            RenderOffers();
        }, ButtonStyle.Secondary, height: 38, width: 170);
        _sortLabel = sort.GetComponentInChildren<TextMeshProUGUI>(true);

        _filters = UIKit.Node("Filters", panel.transform);
        var filterGrid = _filters.gameObject.AddComponent<GridLayoutGroup>();
        filterGrid.cellSize = new Vector2(130, 30);
        filterGrid.spacing = new Vector2(6, 6);

        var scroll = UIKit.Scroll(panel.transform, out _list);
        UIKit.Layout(scroll, preferredHeight: 400, minHeight: 400);
        UIKit.VStack(_list, 6);

        var footer = UIKit.Node("Footer", panel.transform);
        UIKit.HStack(footer, 10, expandHeight: false, align: TextAnchor.MiddleLeft);
        _picked = UIKit.Text(footer, "", Theme.FontS, Theme.Text, wrap: false);
        UIKit.Layout(_picked, flexibleWidth: 1);
        UIKit.Button(footer, "−10", () => Step(-10), ButtonStyle.Ghost, height: 38, width: 72);
        UIKit.Button(footer, "−", () => Step(-1), ButtonStyle.Ghost, height: 38, width: 44);
        _countText = UIKit.Text(footer, "1", Theme.FontM, Theme.Text, TextAlignmentOptions.Center, wrap: false);
        UIKit.Layout(_countText, preferredWidth: 60, minWidth: 60);
        UIKit.Button(footer, "+", () => Step(1), ButtonStyle.Ghost, height: 38, width: 44);
        UIKit.Button(footer, "+10", () => Step(10), ButtonStyle.Ghost, height: 38, width: 72);
        _order = UIKit.Button(footer, "ORDER", Place, ButtonStyle.Primary, height: 42);

        _pending = UIKit.Text(panel.transform, "", Theme.FontXS, Theme.TextDim);

        _toast = new Toast();
        _toast.Build(canvasRt, this);
        _canvasRoot.SetActive(false);
    }

    // ---------- the server ----------

    private async void Load(string trader)
    {
        try
        {
            await RoadGame.Flush();
            _state = await CompanionApi.OrderCatalogue(trader);
            if (_offer != null && _state.Offers.All(o => o.Offer != _offer.Offer))
            {
                _offer = null;
            }

            Render();
        }
        catch (ApiException ex)
        {
            _toast.Show(ex.Message, error: true);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Orders: {ex}");
            _toast.Show("Something went wrong. See BepInEx/LogOutput.log.", error: true);
        }
    }

    private async void Place()
    {
        if (_busy || _offer == null || _state == null)
        {
            return;
        }

        _busy = true;
        try
        {
            await RoadGame.Flush();
            var placed = await CompanionApi.OrderPlace(_state.Trader, _offer.Offer, _count);
            if (placed.Changes != null)
            {
                RoadGame.ApplyChanges(placed.Changes);
            }

            _state = placed;
            _offer = null;
            _count = 1;
            Render();
            if (!string.IsNullOrEmpty(placed.Notice))
            {
                _toast.Show(placed.Notice);
            }
        }
        catch (ApiException ex)
        {
            _toast.Show(ex.Message, error: true);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogError($"Orders: {ex}");
            _toast.Show("Something went wrong. See BepInEx/LogOutput.log.", error: true);
        }
        finally
        {
            _busy = false;
            UpdateFooter();
        }
    }

    // ---------- drawing ----------

    private void Render()
    {
        UIKit.DestroyChildren(_traders);
        var state = _state;
        if (state == null)
        {
            _intro.text = "Asking the traders...";
            UIKit.DestroyChildren(_list);
            _pending.text = "";
            UpdateFooter();
            return;
        }

        if (!state.Open)
        {
            _intro.text = state.Reason ?? "Orders aren't open.";
        }
        else
        {
            var markup = state.Markup > 0 ? $" with {state.Markup}% on top" : " at the trader's own prices";
            _intro.text = $"Paid from your stash{markup}. It comes by the trader's messenger in about {state.Minutes} minutes."
                          + $"   You have {Money(state, "RUB")} · {Money(state, "USD")} · {Money(state, "EUR")}";
        }

        UIKit.Layout(_traders, preferredHeight: 44 * ((state.Traders.Count + 4) / 5), minHeight: 44 * ((state.Traders.Count + 4) / 5));
        foreach (var trader in state.Traders)
        {
            var id = trader.Id;
            var picked = id == state.Trader;
            var button = UIKit.Button(_traders, trader.Name.ToUpperInvariant(), () =>
            {
                if (id != _state?.Trader)
                {
                    _offer = null;
                    _count = 1;
                    _category = null;
                    Load(id);
                }
            }, picked ? ButtonStyle.Primary : ButtonStyle.Secondary, height: 36);
            button.interactable = state.Open;
        }

        RenderOffers();
        _pending.text = state.Pending.Count == 0 ? ""
            : "On its way:  " + string.Join("   ·   ", state.Pending.Select(p =>
                $"{p.Name} from {p.Trader}, {(p.MinutesLeft <= 0 ? "any moment" : $"{p.MinutesLeft} min")}"));
        UpdateFooter();
    }

    private void RenderOffers()
    {
        UIKit.DestroyChildren(_list);
        UIKit.DestroyChildren(_filters);
        var state = _state;
        if (state == null || !state.Open)
        {
            UIKit.Layout(_filters, preferredHeight: 0, minHeight: 0);
            return;
        }

        RenderFilters(state);
        var search = _search != null ? _search.text.Trim() : "";
        var offers = state.Offers
            .Where(o => _category == null || o.Category == _category)
            .Where(o => search.Length == 0 || o.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);
        offers = _sort switch
        {
            1 => offers.OrderBy(o => InRoubles(o.Price, o.Currency)),
            2 => offers.OrderByDescending(o => InRoubles(o.Price, o.Currency)),
            _ => offers.OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase),
        };
        var list = offers.ToList();
        if (list.Count == 0)
        {
            UIKit.Text(_list, search.Length > 0 || _category != null ? "Nothing like that here." : "Nothing this trader sells for money is open to you.", Theme.FontS, Theme.TextDim);
        }


        // A long list is drawn in part: the filters and the search narrow it
        foreach (var offer in list.Take(150))
        {
            Row(offer);
        }
    }

    /// <summary>ALL, then each category this trader has something in, with how many.</summary>
    private void RenderFilters(OrderCatalogueResponse state)
    {
        var present = state.Offers.GroupBy(o => o.Category)
            .OrderBy(g => Array.IndexOf(CategoryOrder, g.Key) is var i && i >= 0 ? i : CategoryOrder.Length)
            .ThenBy(g => g.Key)
            .ToList();
        if (_category != null && present.All(g => g.Key != _category))
        {
            _category = null;
        }

        var chips = new List<(string Label, string Category)> { ($"ALL ({state.Offers.Count})", null) };
        chips.AddRange(present.Select(g => ($"{Short(g.Key)} ({g.Count()})", g.Key)));
        var rows = (chips.Count + 5) / 6;
        UIKit.Layout(_filters, preferredHeight: rows * 36 - 6, minHeight: rows * 36 - 6);
        foreach (var (label, category) in chips)
        {
            var picked = category == _category;
            var button = UIKit.Button(_filters, label.ToUpperInvariant(), () =>
            {
                _category = category;
                RenderOffers();
            }, picked ? ButtonStyle.Primary : ButtonStyle.Secondary, height: 30);
            if (button.GetComponentInChildren<TextMeshProUGUI>(true) is { } text)
            {
                text.fontSize = Theme.FontXS;
                text.characterSpacing = 0.5f;
            }
        }
    }

    /// <summary>A category's name short enough for a chip.</summary>
    private static string Short(string category) => category switch
    {
        "Weapon parts & mods" => "Mods",
        "Special equipment" => "Special",
        "Barter items" => "Barter",
        "Medication" => "Meds",
        _ => category,
    };

    /// <summary>Close enough to compare prices across currencies when sorting (the game's usual rates).</summary>
    private static double InRoubles(long price, string currency) => currency switch
    {
        "USD" => price * 140d,
        "EUR" => price * 150d,
        _ => price,
    };

    private void Row(OrderOffer offer)
    {
        var picked = _offer?.Offer == offer.Offer;
        var bg = UIKit.Box(_list, "Row", picked ? Theme.AccentDim : Theme.PanelRaised, raycast: true);
        UIKit.Layout(bg, minHeight: 52, preferredHeight: 52);
        UIKit.HStack(bg, 14, UIKit.Pad(10, 4), expandHeight: false, align: TextAnchor.MiddleLeft);

        var picture = UIKit.Node("Picture", bg.transform).gameObject.AddComponent<Image>();
        picture.preserveAspect = true;
        picture.color = new Color(1, 1, 1, 0);
        picture.raycastTarget = false;
        UIKit.Layout(picture, minWidth: 42, minHeight: 42, preferredWidth: 42, preferredHeight: 42);
        ItemPictures.Load(offer.Tpl, sprite =>
        {
            if (picture != null)
            {
                picture.sprite = sprite;
                picture.color = Color.white;
            }
        });

        var name = UIKit.Text(bg.transform, offer.Name, Theme.FontS, offer.Left == 0 ? Theme.TextDim : Theme.Text, wrap: false);
        UIKit.Layout(name, flexibleWidth: 1);
        if (offer.Left != null)
        {
            UIKit.Text(bg.transform, offer.Left == 0 ? "none left" : $"{offer.Left} left", Theme.FontXS, Theme.TextDim, wrap: false);
        }

        UIKit.Text(bg.transform, Price(offer.Price, offer.Currency), Theme.FontS, Theme.AccentBright, TextAlignmentOptions.Right, wrap: false);

        var button = bg.gameObject.AddComponent<Button>();
        button.targetGraphic = bg;
        button.transition = Selectable.Transition.None;
        button.interactable = offer.Left != 0;
        button.onClick.AddListener(() =>
        {
            _offer = offer;
            _count = 1;
            RenderOffers();
            UpdateFooter();
        });
    }

    private void Step(int by)
    {
        if (_offer == null)
        {
            return;
        }

        _count = Math.Max(1, _count + by);
        if (_offer.Left is { } left)
        {
            _count = Math.Min(_count, Math.Max(1, left));
        }

        UpdateFooter();
    }

    private void UpdateFooter()
    {
        _countText.text = _count.ToString();
        if (_offer == null || _state == null)
        {
            _picked.text = _state?.Open == true ? "Pick something to order." : "";
            _picked.color = Theme.TextDim;
            _order.interactable = false;
            return;
        }

        var total = _offer.Price * _count;
        var have = _state.Money.TryGetValue(_offer.Currency, out var money) ? money : 0;
        _picked.text = $"{_offer.Name}: {Price(total, _offer.Currency)}";
        _picked.color = total > have ? Theme.Danger : Theme.Text;
        _order.interactable = !_busy && total <= have;
    }

    private static string Money(OrderCatalogueResponse state, string currency) =>
        Price(state.Money.TryGetValue(currency, out var money) ? money : 0, currency);

    private static string Price(long amount, string currency) => currency switch
    {
        "USD" => $"${amount:N0}",
        "EUR" => $"€{amount:N0}",
        _ => $"{amount:N0} ₽",
    };
}
