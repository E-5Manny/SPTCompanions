using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using SPTCompanions.Client.Net;
using SPTCompanions.Client.Patches;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SPTCompanions.Client.UI;

/// <summary>
/// The LOOT RUNS tab: how she is, what she can be asked to look for and her chances with the kit
/// she has, what that kit is worth, and how her last run went. Everything shown comes from the
/// server; this only draws it and sends the player's choice. The kit itself is changed in the
/// game's own equipment screen (<see cref="KitScreen"/>).
/// </summary>
public class RunsView
{
    private const float TileSize = 78;
    private const float KeySize = 50;
    private const float RemoveSize = 24;
    private const int MaxPlacesPerRow = 6;

    // The run kind that is her coming on the player's raid (the server's RunKinds.Along)
    private const string AlongKind = "along";

    private readonly CompanionScreen _screen;
    private RectTransform _root;
    private RectTransform _content;

    private Companion _loaded;
    private RunsStateResponse _state;

    // The place picked on the page; the order is only sent with Send her
    private string _placeId;
    private int _loadToken;
    private bool _busy;

    public RunsView(CompanionScreen screen)
    {
        _screen = screen;
    }

    public GameObject Root => _root.gameObject;

    public void Build(Transform parent)
    {
        _root = UIKit.Stretch(UIKit.Node("Runs", parent));
        UIKit.VStack(_root, 0);

        var scroll = UIKit.Scroll(_root, out _content);
        UIKit.Layout(scroll, flexibleHeight: 1, flexibleWidth: 1);
        UIKit.VStack(_content, 14, UIKit.Pad(28, 44, 22, 28));
    }

    public async void Load(Companion companion)
    {
        var token = ++_loadToken;
        _loaded = companion;
        _state = null;
        _busy = false;
        _screen.ShowRunsTab(false);
        try
        {
            await KitScreen.SendPendingChanges();
            var state = await CompanionApi.RunsState(companion.Id);
            if (token != _loadToken)
            {
                return;
            }

            _state = state;
            _screen.ShowRunsTab(state.Available);
            _screen.OnPortraitVersion(companion.Id, state.PortraitVersion);
            Render();
        }
        catch (ApiException ex)
        {
            if (token == _loadToken)
            {
                CompanionsPlugin.Log.LogWarning($"Loot runs unavailable: {ex.Message}");
            }
        }
    }

    /// <summary>Sends one of the page's actions and draws the state that comes back.</summary>
    /// <summary>Sends her home from the trip; the screen then follows where she is (the radio, or shut).</summary>
    private async void SendHome()
    {
        if (_busy || _loaded == null)
        {
            return;
        }

        _busy = true;
        try
        {
            var state = await CompanionApi.AlongSendHome(_loaded.Id);
            _screen.OnPortraitVersion(_loaded.Id, state.PortraitVersion);
            if ((state.Said ?? state.Notice) is { Length: > 0 } said)
            {
                _screen.ShowToast(said);
            }

            await Patches.Travel.RefreshAsync();
        }
        catch (ApiException ex)
        {
            _screen.ShowToast(ex.Message, error: true);
            return;
        }
        finally
        {
            _busy = false;
        }

        _screen.AfterSentHome();
    }

    private async void Act(Func<string, Task<RunsStateResponse>> action)
    {
        if (_busy || _loaded == null)
        {
            return;
        }

        var token = _loadToken;
        _busy = true;
        try
        {
            await KitScreen.SendPendingChanges();
            var state = await action(_loaded.Id);
            if (token == _loadToken)
            {
                _state = state;
                _screen.OnPortraitVersion(_loaded.Id, state.PortraitVersion);
                Render();
                if (!string.IsNullOrEmpty(state.Notice))
                {
                    _screen.ShowToast(state.Notice);
                }
            }
        }
        catch (ApiException ex)
        {
            _screen.ShowToast(ex.Message, error: true);
        }
        finally
        {
            _busy = false;
        }
    }

    // ---------- the page ----------

    private void Render()
    {
        for (var i = _content.childCount - 1; i >= 0; i--)
        {
            // Hidden first: destroyed objects stay in the layout until the end of the frame
            _content.GetChild(i).gameObject.SetActive(false);
        }

        UIKit.DestroyChildren(_content);

        var name = _loaded.Name.Split(' ')[0];
        if (!_state.Unlocked)
        {
            UIKit.Text(_content, $"{name} isn't fit to leave the bunker yet. This opens up later in her story.", Theme.FontS, Theme.TextDim);
            return;
        }

        if (!_state.KitReady)
        {
            UIKit.Text(_content, $"{name}'s kit isn't in this save yet. Restart the game once and it will be.", Theme.FontS, Theme.TextDim);
            return;
        }

        var place = Selected();
        RenderStatus(name, place);
        RenderPlaces(name, place);
        RenderTypes(place);
        RenderAlong(name);
        RenderWishes(place);
        RenderKit();
        RenderPerks();
        RenderLastRun();
    }

    /// <summary>How she is right now: a badge, one line, what she said, and the one thing to do about it.</summary>
    private void RenderStatus(string name, RunPlace place)
    {
        var strip = Panel("Status", horizontal: true);
        string headline;
        Button action = null;
        var text = UIKit.Node("Text", strip);
        if (_state.Status == RunStatuses.Benched && _state.Injury != null)
        {
            var injury = _state.Injury;
            Badge(strip, "Benched", Theme.Danger).SetAsFirstSibling();
            headline = $"{injury.Name}. Fit again in about {Raids(injury.RaidsLeft)} of yours"
                       + (injury.HideoutBonus > 0 ? $" (your hideout has her healing {injury.HideoutBonus}% faster)." : ".");
            // Never greyed out: when meds can do no more, the dialog is where she says so
            action = UIKit.Button(strip, "Treat her", OpenMeds, ButtonStyle.Secondary, height: 44, width: 170);
        }
        else if (_state.Status == RunStatuses.Asked && _state.Pending == AlongKind && _screen.Together)
        {
            Badge(strip, "With you on the road", Theme.Accent).SetAsFirstSibling();
            headline = $"{name} is out with you, raid after raid and road after road, until you're both home.";
            action = UIKit.Button(strip, "Send her home", () => _screen.Modal.Show("Send her home",
                    $"{name} walks back to the bunker on her own and waits for you there. She won't come on your raids or roads for the rest of this trip.", 640,
                    ("Keep her with you", ButtonStyle.Ghost, null),
                    ("Send her home", ButtonStyle.Primary, SendHome)),
                ButtonStyle.Secondary, height: 44, width: 170);
        }
        else if (_state.Status == RunStatuses.Asked && _state.Pending == AlongKind)
        {
            Badge(strip, "With you", Theme.Accent).SetAsFirstSibling();
            headline = $"{name} comes on your next raid with you, in her own kit, and is back when you are.";
            action = UIKit.Button(strip, "Call it off", () => Act(CompanionApi.RunsCancel), ButtonStyle.Secondary, height: 44, width: 170);
        }
        else if (_state.Status == RunStatuses.Asked)
        {
            Badge(strip, "Going out", Theme.Accent).SetAsFirstSibling();
            var type = _state.Types.FirstOrDefault(t => t.Id == _state.Pending);
            var where = _state.Places.FirstOrDefault(p => p.Id == _state.PendingPlace)?.Name ?? "out";
            headline = $"To {where} for {type?.Name.ToLowerInvariant()}, when you start your next raid. Back when you are.";
            action = UIKit.Button(strip, "Call it off", () => Act(CompanionApi.RunsCancel), ButtonStyle.Secondary, height: 44, width: 170);
        }
        else if (_state.Blocker != null)
        {
            Badge(strip, "Won't go", Theme.Danger).SetAsFirstSibling();
            headline = $"{name} won't go out with the kit as it is.";
        }
        else if (place?.Refuses != null)
        {
            Badge(strip, "Won't go", Theme.Danger).SetAsFirstSibling();
            headline = $"{name} won't go to {place.Name}.";
        }
        else
        {
            Badge(strip, "Ready", Theme.Good).SetAsFirstSibling();
            headline = $"{name} leaves when you start your next raid and is back when you are.";
        }

        UIKit.VStack(text, 4);
        UIKit.Layout(text, flexibleWidth: 1);
        UIKit.Text(text, headline, Theme.FontS, Theme.Text);
        var said = _state.Said ?? _state.Blocker ?? (_state.Status == RunStatuses.Ready ? place?.Refuses : null);
        if (!string.IsNullOrWhiteSpace(said))
        {
            UIKit.Text(text, $"“{said}”", Theme.FontS, Theme.AccentBright).fontStyle = FontStyles.Italic;
        }

        if (action != null)
        {
            action.transform.SetAsLastSibling();
        }
    }

    /// <summary>The place the page is set to: the one picked, else where she is going, else where she last went, else the nearest.</summary>
    private RunPlace Selected()
    {
        var open = _state.Places.Where(p => p.Open).ToList();
        var place = _state.Places.FirstOrDefault(p => p.Id == _placeId && (p.Open || p.Refuses != null))
                    ?? _state.Places.FirstOrDefault(p => p.Id == _state.PendingPlace)
                    ?? open.FirstOrDefault(p => p.Id == _state.Last?.Place)
                    ?? open.FirstOrDefault()
                    ?? _state.Places.FirstOrDefault();
        _placeId = place?.Id;
        return place;
    }

    /// <summary>Where she can go: a card each, nearest first. The ones she isn't ready for say how many runs away they are.</summary>
    private void RenderPlaces(string name, RunPlace selected)
    {
        if (_state.Places.Count < 2)
        {
            return;
        }

        // More places than fit side by side with their names whole go on two rows of equal cards
        var perRow = _state.Places.Count > MaxPlacesPerRow ? (_state.Places.Count + 1) / 2 : _state.Places.Count;
        RectTransform row = null;
        var free = _state.Status == RunStatuses.Ready;
        for (var index = 0; index < _state.Places.Count; index++)
        {
            if (index % perRow == 0)
            {
                row = UIKit.Node("Places", _content);
                UIKit.HStack(row, 8, null, expandWidth: true, expandHeight: true, align: TextAnchor.UpperLeft);
            }

            var place = _state.Places[index];
            var picked = place == selected;
            var card = UIKit.Box(row, "Place", Color.white, raycast: true);
            var button = card.gameObject.AddComponent<Button>();
            button.targetGraphic = card;
            UIKit.ApplyStyle(button, ButtonStyle.Secondary);
            UIKit.VStack(card, 6, UIKit.Pad(10, 10, 9, 10));
            UIKit.Layout(card, minWidth: 0, preferredWidth: 0, flexibleWidth: 1);
            if (picked)
            {
                // A button tints everything drawn on its own object, outline included, so the card
                // is marked by its own colour and by a bar that is a separate object
                var colors = button.colors;
                colors.normalColor = colors.highlightedColor = colors.selectedColor = colors.pressedColor = Theme.AccentDim;
                button.colors = colors;

                var bar = UIKit.Box(card.transform, "Picked", Theme.AccentBright);
                bar.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                bar.rectTransform.anchorMin = new Vector2(0, 1);
                bar.rectTransform.anchorMax = new Vector2(1, 1);
                bar.rectTransform.pivot = new Vector2(0.5f, 1);
                bar.rectTransform.sizeDelta = new Vector2(0, 3);
                bar.rectTransform.anchoredPosition = Vector2.zero;
            }

            var title = UIKit.Text(card.transform, place.Name, Theme.FontXS, picked ? Theme.AccentBright : place.Open ? Theme.Text : Theme.TextDim);
            UIKit.Layout(title, minHeight: 36);
            if (place.Open)
            {
                Mini(card.transform, "Risk", place.Risk / 100f, Theme.Danger);
                Mini(card.transform, "Loot", place.Loot / 100f, Theme.Good);
            }
            else
            {
                UIKit.Text(card.transform, place.Refuses != null ? "She won't" : place.RunsToOpen == 1 ? "1 more run" : $"{place.RunsToOpen} more runs", 13, Theme.TextFaint);
            }

            // A place she isn't ready for can't be picked; one she refuses can, to hear her say so
            button.interactable = picked || (free && (place.Open || place.Refuses != null));
            var id = place.Id;
            button.onClick.AddListener(() =>
            {
                if (_placeId == id)
                {
                    return;
                }

                _placeId = id;
                _state.Said = null;
                Render();
            });
        }

        // A short last row is filled out, so its cards are as wide as the ones above
        for (var filler = _state.Places.Count; filler % perRow != 0; filler++)
        {
            UIKit.Layout(UIKit.Node("Filler", row), minWidth: 0, preferredWidth: 0, flexibleWidth: 1);
        }

        var done = _state.RunsDone == 1 ? "1 run" : $"{_state.RunsDone} runs";
        var about = selected?.Refuses != null || selected == null
            ? $"{name} has come home from {done}. She goes further as she gets her nerve back."
            : $"{selected.Blurb}  <color=#{Theme.ToHex(Theme.TextFaint)}>{name} has come home from {done}; she goes further as she gets her nerve back.</color>";
        var hint = UIKit.Text(_content, about, Theme.FontXS, Theme.TextDim);
        if (selected != null && selected.Open && selected.Keys.Count > 0)
        {
            RenderKeys(name, selected, hint, about);
        }
    }

    /// <summary>
    /// The keys that open something at the place picked: the ones in her kit lit, with their uses
    /// left, the rest dim. Pointing at one says which it is in the line above.
    /// </summary>
    private void RenderKeys(string name, RunPlace place, TextMeshProUGUI hint, string idle)
    {
        var row = UIKit.Node("Keys", _content);
        UIKit.HStack(row, 6, null, expandHeight: false);
        UIKit.Layout(UIKit.Text(row, "Keys", 13, Theme.TextFaint, wrap: false), minWidth: 40, preferredWidth: 40);
        foreach (var key in place.Keys)
        {
            var usable = key.Carried && key.Needs == null;
            var tile = Tile(row, new RunItem { Tpl = key.Tpl, Name = "" },
                !key.Carried ? "" : key.Needs != null ? "-" : key.UsesLeft < 0 ? "any" : key.UsesLeft.ToString(), usable ? Theme.Accent : Theme.Border);
            UIKit.Layout(tile.transform, KeySize, KeySize, KeySize, KeySize);
            if (!usable)
            {
                tile.transform.Find("Picture").GetComponent<Image>().color = new Color(1, 1, 1, 0.3f);
            }

            var about = !key.Carried ? $"{key.Name}: {name} doesn't have one. In her kit, it opens a door here: more loot, more danger, one use a run."
                : key.Needs != null ? $"{key.Name}: no use here without the {key.Needs}."
                : key.UsesLeft < 0 ? $"{key.Name}: she will use it here. More loot, more danger."
                : $"{key.Name}: she will use it here. More loot, more danger. {key.UsesLeft} use{(key.UsesLeft == 1 ? "" : "s")} left.";
            UIKit.OnHover(tile, () => hint.text = about, () => hint.text = idle);
        }
    }

    /// <summary>What she can be asked to look for there: a card each, with her chances as meters.</summary>
    private void RenderTypes(RunPlace place)
    {
        var row = UIKit.Node("Types", _content);
        UIKit.HStack(row, 12, null, expandWidth: true, expandHeight: true, align: TextAnchor.UpperLeft);
        var canAsk = _state.Status == RunStatuses.Ready && _state.Blocker == null && place != null && place.Open;
        foreach (var type in _state.Types)
        {
            var asked = _state.Pending == type.Id;
            var chance = place?.Chances.FirstOrDefault(c => c.Type == type.Id) ?? new RunChance();
            var card = UIKit.Box(row, "Type", Theme.PanelRaised);
            UIKit.Border(card, asked ? Theme.Accent : Theme.Border);
            UIKit.VStack(card, 8, UIKit.Pad(14, 14, 12, 14));
            UIKit.Layout(card, minWidth: 0, preferredWidth: 0, flexibleWidth: 1);

            UIKit.Text(card.transform, type.Name, Theme.FontM, asked ? Theme.AccentBright : Theme.Text);
            var blurb = UIKit.Text(card.transform, type.Blurb, Theme.FontXS, Theme.TextDim);
            UIKit.Layout(blurb, minHeight: 40);
            Meter(card.transform, "Haul", chance.HaulChance / 100f, Theme.Good, $"{chance.HaulChance}%");
            Meter(card.transform, "Hurt", chance.HurtChance / 100f, Theme.Danger, $"{chance.HurtChance}%");

            var id = type.Id;
            var where = place?.Id;
            var send = UIKit.Button(card.transform, asked ? "Asked" : "Send her", () => Act(async companion =>
            {
                // Going out stops her work: the game's craft timers hear it at once
                var started = await CompanionApi.RunsStart(companion, id, where);
                CraftSpeed.Refresh();
                return started;
            }),
                asked ? ButtonStyle.Secondary : ButtonStyle.Primary, height: 40, width: 100);
            UIKit.Layout(send, minHeight: 40, preferredHeight: 40, flexibleWidth: 1);
            send.interactable = canAsk;
        }
    }

    /// <summary>
    /// Taking her along on the player's own next raid instead of sending her out: one card, with why not
    /// when she can't. Either a run or along, never both.
    /// </summary>
    private void RenderAlong(string name)
    {
        var along = _state.Along;
        if (along == null)
        {
            return;
        }

#if !RHEA_IN_RAID
        // This client can't bring her into a raid, whatever the server would say
        along.Open = false;
        along.Reason = "Not on SPT 5.0 yet: coming into raids with you is still being moved over. Everything else about her works.";
#endif

        var asked = _state.Pending == AlongKind;
        var panel = Panel("Along", horizontal: true);
        if (asked)
        {
            panel.GetComponent<Outline>().effectColor = Theme.Accent;
        }
        var text = UIKit.Node("Text", panel);
        UIKit.VStack(text, 4);
        UIKit.Layout(text, flexibleWidth: 1);
        UIKit.Text(text, along.Name, Theme.FontM, asked ? Theme.AccentBright : Theme.Text);
        UIKit.Text(text, along.Blurb, Theme.FontXS, Theme.TextDim);
        if (!along.Open && !string.IsNullOrEmpty(along.Reason))
        {
            UIKit.Text(text, along.Reason, Theme.FontXS, Theme.Danger);
        }

        var take = UIKit.Button(panel, asked ? "Asked" : "Take her", () => Act(async companion =>
        {
            // Asking her along stops her work, as a run does
            var started = await CompanionApi.RunsStart(companion, AlongKind, null);
            CraftSpeed.Refresh();
            return started;
        }), asked ? ButtonStyle.Secondary : ButtonStyle.Primary, height: 44, width: 170);
        take.interactable = !asked && along.Open && _state.Status == RunStatuses.Ready && _state.Blocker == null;
    }

    /// <summary>
    /// Her wish list: a few named things she keeps an eye out for on every run, each with the chance
    /// she finds it on a haul at the place picked.
    /// </summary>
    private void RenderWishes(RunPlace place)
    {
        if (_state.WishMax <= 0)
        {
            return;
        }

        var panel = Panel("Wishes", horizontal: true);
        var about = UIKit.Node("About", panel);
        UIKit.VStack(about, 4);
        UIKit.Layout(about, minWidth: 200, preferredWidth: 200);
        UIKit.Caption(about, "Wish list");
        UIKit.Text(about, "Things she keeps an eye out for on every run. The dearer, the rarer.", Theme.FontXS, Theme.TextDim);

        var slots = UIKit.Node("Slots", panel);
        UIKit.HStack(slots, 10, null, expandWidth: true, expandHeight: true, align: TextAnchor.UpperLeft);
        UIKit.Layout(slots, flexibleWidth: 1);
        for (var i = 0; i < _state.WishMax; i++)
        {
            var slot = UIKit.Box(slots, "Slot", Theme.InputBg);
            UIKit.Border(slot, Theme.Border);
            UIKit.HStack(slot, 10, i < _state.Wanted.Count ? UIKit.Pad(8, 30, 8, 8) : UIKit.Pad(8), expandHeight: false);
            UIKit.Layout(slot, minWidth: 0, preferredWidth: 0, minHeight: TileSize + 16, flexibleWidth: 1);
            if (i >= _state.Wanted.Count)
            {
                var add = UIKit.Button(slot.transform, "+ Add", OpenSearch, ButtonStyle.Ghost, height: TileSize, width: 100);
                UIKit.Layout(add, minHeight: TileSize, preferredHeight: TileSize, flexibleWidth: 1);
                continue;
            }

            var wish = _state.Wanted[i];
            var tile = Tile(slot.transform, new RunItem { Tpl = wish.Tpl, Name = wish.Name }, "", Theme.Border);
            UIKit.Layout(tile.transform, TileSize, TileSize, TileSize, TileSize);

            var text = UIKit.Node("Text", slot.transform);
            UIKit.VStack(text, 2);
            UIKit.Layout(text, flexibleWidth: 1);
            UIKit.Text(text, wish.Name, Theme.FontXS, Theme.Text).overflowMode = TextOverflowModes.Ellipsis;
            var chance = place?.Wishes.FirstOrDefault(w => w.Tpl == wish.Tpl)?.Chance ?? 0;
            UIKit.Text(text, chance > 0 ? $"{chance}% there" : "not there", Theme.FontXS,
                chance >= 25 ? Theme.Good : chance >= 5 ? Theme.AccentBright : Theme.TextDim, wrap: false);

            // Remove: a small button in the slot's corner, out of the way of the name
            var tpl = wish.Tpl;
            var remove = UIKit.Button(slot.transform, "X", () => Act(companion => CompanionApi.RunsWish(companion, Wanted().Where(t => t != tpl).ToList())),
                ButtonStyle.Secondary, height: RemoveSize, width: RemoveSize);
            remove.GetComponent<LayoutElement>().ignoreLayout = true;
            var corner = (RectTransform)remove.transform;
            corner.anchorMin = corner.anchorMax = corner.pivot = new Vector2(1, 1);
            corner.sizeDelta = new Vector2(RemoveSize, RemoveSize);
            corner.anchoredPosition = new Vector2(-4, -4);

            // A button's label keeps wide margins, which leave no room for a letter in one this small
            var label = remove.transform.Find("Label").GetComponent<TextMeshProUGUI>();
            UIKit.Stretch(label.rectTransform);
            label.fontSize = 13;
            label.characterSpacing = 0;
        }
    }

    private List<string> Wanted() => _state.Wanted.Select(w => w.Tpl).ToList();

    /// <summary>A dialog to find an item by name and put it on the wish list.</summary>
    private void OpenSearch()
    {
        var extra = _screen.Modal.Show("Wish list", "Find something she should keep an eye out for.", 760, ("Close", ButtonStyle.Ghost, null));
        var input = UIKit.Input(extra, "Part of a name: salewa, graphics card, bolts...", multiline: false, height: 44, characterLimit: 60);
        var scroll = UIKit.Scroll(extra, out var results);
        UIKit.Layout(scroll, minHeight: 420, preferredHeight: 420, flexibleWidth: 1);
        UIKit.VStack(results, 4, UIKit.Pad(0, 14, 2, 2));
        UIKit.Text(results, "Type at least two letters.", Theme.FontXS, Theme.TextFaint);

        var asked = 0;
        input.onValueChanged.AddListener(async query =>
        {
            // Wait for a pause in the typing, and drop answers to anything but the latest question
            var mine = ++asked;
            await Task.Delay(300);
            if (mine != asked || results == null || _loaded == null)
            {
                return;
            }

            List<RunWish> found;
            try
            {
                found = (await CompanionApi.RunsItems(_loaded.Id, query)).Items;
            }
            catch (ApiException ex)
            {
                _screen.ShowToast(ex.Message, error: true);
                return;
            }

            if (mine != asked || results == null)
            {
                return;
            }

            UIKit.DestroyChildren(results);
            if (found.Count == 0)
            {
                UIKit.Text(results, query.Trim().Length < 2 ? "Type at least two letters." : "Nothing she could bring back goes by that name.", Theme.FontXS, Theme.TextFaint);
            }

            foreach (var item in found)
            {
                SearchResult(results, item);
            }
        });
        input.ActivateInputField();
    }

    private void SearchResult(Transform parent, RunWish item)
    {
        var listed = _state.Wanted.Any(w => w.Tpl == item.Tpl);
        var row = UIKit.Box(parent, "Result", Color.white, raycast: true);
        var button = row.gameObject.AddComponent<Button>();
        button.targetGraphic = row;
        UIKit.ApplyStyle(button, ButtonStyle.Secondary);
        UIKit.HStack(row, 12, UIKit.Pad(6, 12, 6, 6), expandHeight: false);

        var tile = Tile(row.transform, new RunItem { Tpl = item.Tpl, Name = "" }, "", Theme.Border);
        UIKit.Layout(tile.transform, 48, 48, 48, 48);
        UIKit.Layout(UIKit.Text(row.transform, item.Name, Theme.FontS, Theme.Text, wrap: false), flexibleWidth: 1);
        UIKit.Text(row.transform, listed ? "on the list" : Roubles(item.Price), Theme.FontXS, Theme.TextDim, TextAlignmentOptions.TopRight, wrap: false);

        button.interactable = !listed;
        var tpl = item.Tpl;
        button.onClick.AddListener(() =>
        {
            _screen.Modal.Hide();
            Act(companion => CompanionApi.RunsWish(companion, Wanted().Append(tpl).ToList()));
        });
    }

    /// <summary>What her kit is worth: the score, what it lets her bring home, and a bar for each part of it.</summary>
    private void RenderKit()
    {
        var panel = Panel("Kit", horizontal: true);

        var summary = UIKit.Node("Summary", panel);
        UIKit.VStack(summary, 6);
        UIKit.Layout(summary, minWidth: 270, preferredWidth: 270);
        UIKit.Caption(summary, "Kit");
        UIKit.Text(summary, $"{_state.Score}<size=50%><color=#{Theme.ToHex(Theme.TextDim)}> / 100</color></size>", Theme.FontXL, Theme.AccentBright, wrap: false);
        Stat(summary, "Room for loot", $"{_state.FreeCells} cells");
        Stat(summary, "Best find", Roubles(_state.TopPrice));
        UIKit.Layout(UIKit.Node("Gap", summary), minHeight: 6, preferredHeight: 6);
        UIKit.Button(summary, "Change her kit", OpenKit, ButtonStyle.Secondary, height: 42, width: 250);
        RenderOutfit(summary);

        var parts = UIKit.Node("Parts", panel);
        UIKit.VStack(parts, 7);
        UIKit.Layout(parts, flexibleWidth: 1);
        const string idle = "Point at a bar to see what it counted.";
        TextMeshProUGUI hint = null;
        foreach (var part in _state.Parts)
        {
            var row = UIKit.Box(parts, "Part", new Color(0, 0, 0, 0), raycast: true);
            UIKit.HStack(row, 12, null, expandHeight: false);
            UIKit.Layout(UIKit.Text(row.transform, part.Label, Theme.FontXS, part.Points > 0 ? Theme.Text : Theme.TextFaint, wrap: false), minWidth: 130, preferredWidth: 130);
            Bar(row.transform, part.Max <= 0 ? 0 : part.Points / part.Max, Theme.Accent);
            UIKit.Layout(UIKit.Text(row.transform, $"{Number(part.Points)} / {Number(part.Max)}", Theme.FontXS, Theme.TextDim, TextAlignmentOptions.TopRight, wrap: false),
                minWidth: 76, preferredWidth: 76);

            var detail = $"{part.Label}: {part.Note}";
            UIKit.OnHover(row.gameObject, () => hint.text = detail, () => hint.text = idle);
        }

        hint = UIKit.Text(parts, idle, Theme.FontXS, Theme.TextFaint);
        UIKit.Layout(hint, minHeight: 40);
    }

    /// <summary>What she wears on raids. Changed in her kit screen.</summary>
    private void RenderOutfit(Transform summary)
    {
        if (_state.Clothes is { } clothes)
        {
            UIKit.Text(summary, $"<color=#{Theme.ToHex(Theme.TextDim)}>Wearing</color>  {clothes.Wearing}", Theme.FontXS, Theme.Text);
        }
    }

    /// <summary>What the story has given her that makes every run go better, one line each. Nothing until it has.</summary>
    private void RenderPerks()
    {
        if (_state.Perks == null || _state.Perks.Count == 0)
        {
            return;
        }

        var panel = Panel("Perks", horizontal: false);
        UIKit.Caption(panel, "In her favour");
        foreach (var perk in _state.Perks)
        {
            UIKit.Text(panel, $"{perk.Name}  <color=#{Theme.ToHex(Theme.TextDim)}>{perk.Blurb}</color>", Theme.FontXS, Theme.Text);
        }
    }

    /// <summary>The last run as a result card: how it went, what she said, what she found and what it cost her kit, as pictures.</summary>
    private void RenderLastRun()
    {
        var last = _state.Last;
        if (last == null)
        {
            return;
        }

        var panel = Panel("LastRun", horizontal: false);
        var head = UIKit.Node("Head", panel);
        UIKit.HStack(head, 12, null, expandHeight: false);
        var type = _state.Types.FirstOrDefault(t => t.Id == last.Type)?.Name ?? "Run";
        if (_state.Places.FirstOrDefault(p => p.Id == last.Place) is { } went)
        {
            type = $"{went.Name}, {type.ToLowerInvariant()}";
        }

        if (last.Outcome == RunOutcomes.Haul)
        {
            Badge(head, "Haul", Theme.Good);
            UIKit.Text(head, $"{type}, worth about {Roubles(last.Value)}. It is waiting in your messages.", Theme.FontS, Theme.Text, wrap: false);
        }
        else if (last.Outcome == RunOutcomes.Hurt)
        {
            Badge(head, "Hurt", Theme.Danger);
            UIKit.Text(head, $"{type}. {last.Injury}, and nothing brought home.", Theme.FontS, Theme.Text, wrap: false);
        }
        else
        {
            Badge(head, last.Outcome == RunOutcomes.Empty ? "Nothing" : "Stayed", Theme.TextFaint);
            UIKit.Text(head, $"{type}.", Theme.FontS, Theme.Text, wrap: false);
        }

        if (!string.IsNullOrWhiteSpace(last.Line))
        {
            UIKit.Text(panel, $"“{last.Line}”", Theme.FontS, Theme.AccentBright).fontStyle = FontStyles.Italic;
        }

        const string idle = "Point at a picture to see what it is.";
        var hint = UIKit.Text(panel, idle, Theme.FontXS, Theme.TextFaint);
        void Tiles(string caption, IEnumerable<(RunItem Item, string Tag, string About, Color Edge)> tiles)
        {
            var list = tiles.ToList();
            if (list.Count == 0)
            {
                return;
            }

            UIKit.Caption(panel, caption);
            var grid = UIKit.Node("Tiles", panel).gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(TileSize, TileSize);
            grid.spacing = new Vector2(6, 6);
            grid.startAxis = GridLayoutGroup.Axis.Horizontal;
            grid.childAlignment = TextAnchor.UpperLeft;
            foreach (var (item, tag, about, edge) in list)
            {
                var tile = Tile(grid.transform, item, tag, edge);
                UIKit.OnHover(tile, () => hint.text = about, () => hint.text = idle);
            }
        }

        Tiles("Found", last.Found.Select(i => i.Note == "asked for"
            ? (i, i.Count > 1 ? $"x{i.Count}" : "", $"{Counted(i)}, which you asked for", Theme.AccentBright)
            : (i, i.Count > 1 ? $"x{i.Count}" : "", string.IsNullOrEmpty(i.Note) ? Counted(i) : $"{Counted(i)}, from {i.Note}", string.IsNullOrEmpty(i.Note) ? Theme.Border : Theme.Accent)));
        Tiles("What it cost her kit",
            last.Lost.Select(i => (i, "Lost", $"Lost: {Counted(i)}" + (string.IsNullOrEmpty(i.Note) ? "" : $" {i.Note}"), Theme.Danger))
                .Concat(last.Used.Select(i => (i, i.Count > 1 ? $"x{i.Count}" : string.IsNullOrEmpty(i.Note) ? "Used" : i.Note,
                    $"Used: {Counted(i)}" + (string.IsNullOrEmpty(i.Note) ? "" : $" ({i.Note})"), Theme.Border)))
                .Concat(last.Worn.Select(i => (i, After(i.Note), $"Worn: {i.Name}, from {i.Note}", Theme.Border))));
        hint.transform.SetAsLastSibling();
    }

    // ---------- pieces ----------

    private RectTransform Panel(string name, bool horizontal)
    {
        var box = UIKit.Box(_content, name, Theme.PanelRaised);
        UIKit.Border(box, Theme.Border);
        if (horizontal)
        {
            UIKit.HStack(box, 18, UIKit.Pad(18, 18, 14, 14), expandHeight: false, align: TextAnchor.MiddleLeft);
        }
        else
        {
            UIKit.VStack(box, 10, UIKit.Pad(18, 18, 14, 16));
        }

        return box.rectTransform;
    }

    private static Transform Badge(Transform parent, string text, Color color)
    {
        var badge = UIKit.Box(parent, "Badge", color);
        UIKit.HStack(badge, 0, UIKit.Pad(12, 12, 5, 5));
        var label = UIKit.Text(badge.transform, text, Theme.FontXS, Theme.TextOnAccent, TextAlignmentOptions.Center, FontStyles.UpperCase, wrap: false);
        label.characterSpacing = 6f;
        return badge.transform;
    }

    /// <summary>A labelled bar with its value at the end.</summary>
    private static void Meter(Transform parent, string label, float value, Color color, string shown)
    {
        var row = UIKit.Node("Meter", parent);
        UIKit.HStack(row, 10, null, expandHeight: false);
        UIKit.Layout(UIKit.Text(row, label, Theme.FontXS, Theme.TextDim, wrap: false), minWidth: 40, preferredWidth: 40);
        Bar(row, value, color);
        UIKit.Layout(UIKit.Text(row, shown, Theme.FontXS, color, TextAlignmentOptions.TopRight, wrap: false), minWidth: 44, preferredWidth: 44);
    }

    /// <summary>A small bar with a short label, for a place card.</summary>
    private static void Mini(Transform parent, string label, float value, Color color)
    {
        var row = UIKit.Node("Mini", parent);
        UIKit.HStack(row, 6, null, expandHeight: false);
        UIKit.Layout(UIKit.Text(row, label, 13, Theme.TextFaint, wrap: false), minWidth: 32, preferredWidth: 32);
        Bar(row, value, color);
    }

    private static void Bar(Transform parent, float value, Color color)
    {
        var track = UIKit.Box(parent, "Bar", Theme.Divider);
        UIKit.Layout(track, minHeight: 8, preferredHeight: 8, flexibleWidth: 1);
        var fill = UIKit.Box(track.transform, "Fill", color).rectTransform;
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = new Vector2(Mathf.Clamp01(value), 1);
        fill.offsetMin = Vector2.zero;
        fill.offsetMax = Vector2.zero;
    }

    private static void Stat(Transform parent, string label, string value)
    {
        var row = UIKit.Node("Stat", parent);
        UIKit.HStack(row, 8, null, expandHeight: false);
        UIKit.Layout(UIKit.Text(row, label, Theme.FontXS, Theme.TextDim, wrap: false), flexibleWidth: 1);
        UIKit.Text(row, value, Theme.FontXS, Theme.Text, TextAlignmentOptions.TopRight, wrap: false);
    }

    /// <summary>One item as a square: the game's own picture of it (its name until that arrives) and a short tag.</summary>
    private static GameObject Tile(Transform parent, RunItem item, string tag, Color edge)
    {
        var tile = UIKit.Box(parent, "Tile", Theme.InputBg, raycast: true);
        UIKit.Border(tile, edge);

        var name = UIKit.Text(tile.transform, item.Name, 11, Theme.TextDim, TextAlignmentOptions.Center);
        UIKit.Stretch(name.rectTransform, 4, 4, 4, 4);
        name.overflowMode = TextOverflowModes.Ellipsis;

        var picture = UIKit.Box(tile.transform, "Picture", Color.white);
        UIKit.Stretch(picture.rectTransform, 5, 5, 5, 5);
        picture.preserveAspect = true;
        picture.enabled = false;
        ItemPictures.Load(item.Tpl, sprite =>
        {
            // The page may have been redrawn while the picture was being made
            if (picture != null)
            {
                picture.sprite = sprite;
                picture.enabled = true;
                name.enabled = false;
            }
        });

        if (!string.IsNullOrEmpty(tag))
        {
            var strip = UIKit.Box(tile.transform, "Tag", new Color(0, 0, 0, 0.72f)).rectTransform;
            strip.anchorMin = Vector2.zero;
            strip.anchorMax = new Vector2(1, 0);
            strip.pivot = new Vector2(0.5f, 0);
            strip.sizeDelta = new Vector2(0, 18);
            strip.anchoredPosition = Vector2.zero;
            var label = UIKit.Text(strip, tag, 12, Theme.Text, TextAlignmentOptions.Center, wrap: false);
            UIKit.Stretch(label.rectTransform, 2, 0, 2, 0);
        }

        return tile.gameObject;
    }

    private static string Counted(RunItem item) => item.Count > 1 ? $"{item.Name} x{item.Count}" : item.Name;

    /// <summary>"202 to 191.5" as the state it is in now, for a tile's tag.</summary>
    private static string After(string note)
    {
        var at = (note ?? "").LastIndexOf(" to ", StringComparison.Ordinal);
        return at < 0 ? note : note.Substring(at + 4);
    }

    private static string Number(float value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static string Roubles(long value) => value.ToString("N0", CultureInfo.InvariantCulture) + " roubles";

    private static string Raids(int count) => count == 1 ? "1 raid" : $"{count} raids";

    /// <summary>A dialog to pick what she is handed for her injury, out of the player's stash and her own kit.</summary>
    private async void OpenMeds()
    {
        if (_busy || _loaded == null)
        {
            return;
        }

        var token = _loadToken;
        RunMedsResponse meds;
        _busy = true;
        try
        {
            await KitScreen.SendPendingChanges();
            meds = await CompanionApi.RunsMeds(_loaded.Id);
        }
        catch (ApiException ex)
        {
            _screen.ShowToast(ex.Message, error: true);
            return;
        }
        finally
        {
            _busy = false;
        }

        if (token != _loadToken || _loaded == null)
        {
            return;
        }

        var name = _loaded.Name.Split(' ')[0];
        var about = $"Fit again in about {Raids(meds.RaidsLeft)} of yours. "
                    + (meds.Meds.Count == 0 ? ""
                        : meds.RaidsByMeds > 0 ? $"Meds can take about {Raids(meds.RaidsByMeds)} off that, the rest is time. "
                        : "Meds can still take a little off that, the rest is time. ")
                    + (meds.Meds.Count == 0 ? "" : "What you hand her is used up whole.");
        var extra = _screen.Modal.Show($"Treat {name}", about.Trim(), 760, ("Close", ButtonStyle.Ghost, null));
        if (!string.IsNullOrWhiteSpace(meds.Said))
        {
            UIKit.Text(extra, $"“{meds.Said}”", Theme.FontS, Theme.AccentBright).fontStyle = FontStyles.Italic;
        }

        if (meds.Meds.Count == 0)
        {
            return;
        }

        var scroll = UIKit.Scroll(extra, out var list);
        var height = Mathf.Min(420, meds.Meds.Count * 64 + 4);
        UIKit.Layout(scroll, minHeight: height, preferredHeight: height, flexibleWidth: 1);
        UIKit.VStack(list, 4, UIKit.Pad(0, 14, 2, 2));
        foreach (var med in meds.Meds)
        {
            MedRow(list, med);
        }
    }

    private void MedRow(Transform parent, RunMed med)
    {
        var row = UIKit.Box(parent, "Med", Color.white, raycast: true);
        var button = row.gameObject.AddComponent<Button>();
        button.targetGraphic = row;
        UIKit.ApplyStyle(button, ButtonStyle.Secondary);
        UIKit.HStack(row, 12, UIKit.Pad(6, 12, 6, 6), expandHeight: false);

        var tile = Tile(row.transform, new RunItem { Tpl = med.Tpl, Name = "" }, "", Theme.Border);
        UIKit.Layout(tile.transform, 48, 48, 48, 48);

        var text = UIKit.Node("Text", row.transform);
        UIKit.VStack(text, 2);
        UIKit.Layout(text, flexibleWidth: 1);
        UIKit.Text(text, med.Name + (med.Count > 1 ? $"  x{med.Count}" : ""), Theme.FontS, Theme.Text, wrap: false).overflowMode = TextOverflowModes.Ellipsis;
        UIKit.Text(text, $"{med.Note}, in {(med.InKit ? "her kit" : "your stash")}" + (med.Over ? ". More than she can use" : ""),
            Theme.FontXS, Theme.TextDim, wrap: false);

        var helps = med.Fit ? "fit at once" : med.Raids > 0 ? $"{Raids(med.Raids)} sooner" : "a little sooner";
        UIKit.Text(row.transform, helps, Theme.FontXS, med.Fit || med.Raids > 0 ? Theme.Good : Theme.TextDim, TextAlignmentOptions.TopRight, wrap: false);

        button.onClick.AddListener(() =>
        {
            _screen.Modal.Hide();
            Give(med);
        });
    }

    /// <summary>
    /// Hands her one med: the game destroys the item as it does anything discarded, then the server,
    /// which listed it, counts it towards her injury.
    /// </summary>
    private void Give(RunMed med)
    {
        if (_busy || _loaded == null)
        {
            return;
        }

        var problem = KitScreen.Discard(med.Id);
        if (problem != null)
        {
            _screen.ShowToast(problem, error: true);
            return;
        }

        Act(async companion =>
        {
            try
            {
                return await CompanionApi.RunsTreat(companion, med.Id);
            }
            catch (ApiException ex) when (ex.Code == "run_med_kept")
            {
                // The game was still telling the server the item is gone: once more, a moment later
                await Task.Delay(1500);
                await KitScreen.SendPendingChanges();
                return await CompanionApi.RunsTreat(companion, med.Id);
            }
        });
    }

    private void OpenKit()
    {
        if (_state == null || _loaded == null)
        {
            return;
        }

        var companionId = _loaded.Id;
        var problem = KitScreen.Open(_state.KitArea, $"{_loaded.Name.Split(' ')[0]}'s kit", () => CompanionScreen.OpenToRuns(companionId),
            new KitClothes.Wardrobe(_loaded.Name.Split(' ')[0], _state.Clothes, (top, bottom) => CompanionApi.RunsClothes(companionId, top, bottom)));
        if (problem != null)
        {
            _screen.ShowToast(problem, error: true);
        }
    }
}
