using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.UI.DragAndDrop;
using SPTushonka.Reflection.Il2Cpp;
using UnityEngine;

namespace SPTCompanions.Client.UI;

/// <summary>
/// The game's own picture of an item, from nothing but its template id: the game builds the item
/// (with its default attachments, where it has a preset) and renders the same icon it shows in the
/// stash. Pictures are kept for the session. Anything that goes wrong just means no picture; the
/// caller shows the item's name instead.
/// </summary>
public static class ItemPictures
{
    private static readonly Dictionary<string, Sprite> Ready = new Dictionary<string, Sprite>();
    private static readonly Dictionary<string, List<Action<Sprite>>> Waiting = new Dictionary<string, List<Action<Sprite>>>();
    private static readonly HashSet<string> Failed = new HashSet<string>();

    private static bool _reported;

    /// <summary>Calls <paramref name="ready"/> with the picture once there is one. It may never be called.</summary>
    public static async void Load(string tpl, Action<Sprite> ready)
    {
        if (string.IsNullOrEmpty(tpl) || Failed.Contains(tpl))
        {
            return;
        }

        if (Ready.TryGetValue(tpl, out var known))
        {
            ready(known);
            return;
        }

        if (Waiting.TryGetValue(tpl, out var others))
        {
            others.Add(ready);
            return;
        }

        Waiting[tpl] = new List<Action<Sprite>> { ready };
        Sprite sprite = null;
        try
        {
            var item = Singleton<ItemFactory>.Instance?.GetPresetItem(tpl);
            if (item != null)
            {
                sprite = await ItemViewFactory.GetItemSpriteAsync(item, 1).AsManaged();
            }
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"No picture for item {tpl}: {ex.Message}");
        }

        var callbacks = Waiting[tpl];
        Waiting.Remove(tpl);
        if (sprite == null)
        {
            Failed.Add(tpl);
            if (!_reported)
            {
                _reported = true;
                CompanionsPlugin.Log.LogWarning($"The game gave no picture for item {tpl}; showing names instead.");
            }

            return;
        }

        if (!_reported)
        {
            _reported = true;
            CompanionsPlugin.Log.LogInfo("Item pictures work.");
        }

        Ready[tpl] = sprite;
        foreach (var callback in callbacks)
        {
            callback(sprite);
        }
    }
}
