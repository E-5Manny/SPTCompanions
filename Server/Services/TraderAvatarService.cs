using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using Quest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;
using SPTarkov.Server.Core.Routers;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// The pictures of a story character the game shows: the trader photo, the pictures on their quests,
/// and the portrait a save starts with in the Companions screen. All three ship with the card
/// (<c>trader/avatar.png</c>, <c>trader/images/</c>, <c>portrait.jpg</c>). The game serves pictures
/// from files, so the shipped ones are written into &lt;mod folder&gt;/characters/ at server start.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class TraderAvatarService(ISptLogger<TraderAvatarService> logger, CharacterCatalog characters, ImageRouter imageRouter)
{
    private static readonly string[] Extensions = [".png", ".jpg"];

    private static string Folder => Path.Combine(CompanionConfigRegistration.ModFolder, "characters");

    /// <summary>
    /// Serves the trader photo at the url the trader data names: the shipped picture, or a
    /// &lt;id&gt;.trader.png|jpg the player put in the characters folder to replace it.
    /// </summary>
    public void Register(CharacterCard card, string avatarUrl)
    {
        var path = Existing($"{card.Id}.trader") ?? Shipped(card, "trader/avatar.png", $"{card.Id}.shipped-trader.png");
        if (path == null)
        {
            logger.Warning($"[Companions] {card.Name} has no trader picture.");
            return;
        }

        imageRouter.AddRoute(Route(avatarUrl), path);
    }

    /// <summary>
    /// Serves another trader's photo shipped with the card (the roadside post's) at its url. False when
    /// the card ships none, so the url is left to whatever already serves it.
    /// </summary>
    public bool RegisterShipped(CharacterCard card, string avatarUrl, string path, string fileName)
    {
        if (Shipped(card, path, fileName) is not { } file)
        {
            return false;
        }

        imageRouter.AddRoute(Route(avatarUrl), file);
        return true;
    }

    /// <summary>Serves each picture the card's quests name that the card ships under trader/images/.</summary>
    public void RegisterQuestImages(CharacterCard card, IEnumerable<Quest> quests)
    {
        foreach (var url in quests.Select(q => q.Image).Where(u => !string.IsNullOrWhiteSpace(u)).Distinct())
        {
            var name = Path.GetFileName(url!);
            var path = Shipped(card, $"trader/images/{name}", $"{card.Id}.quest-{name}");
            if (path != null)
            {
                imageRouter.AddRoute(Route(url!), path);
            }
        }
    }

    /// <summary>
    /// Called when the player changes the character's portrait: remembered, so the next save they
    /// meet the character in starts with the same face. The trader photo stays as it is.
    /// </summary>
    public void Update(string? cardId, byte[] image, string extension)
    {
        if (cardId == null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Folder);
            foreach (var ext in Extensions.Where(ext => ext != extension))
            {
                File.Delete(Path.Combine(Folder, $"{cardId}.avatar{ext}"));
            }

            File.WriteAllBytes(Path.Combine(Folder, $"{cardId}.avatar{extension}"), image);
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not remember the portrait: {ex.Message}");
        }
    }

    /// <summary>
    /// A story character without a portrait on this save gets one: the picture the player chose for
    /// them on another save, otherwise the one shipped with the card. Returns true when one was given.
    /// </summary>
    public bool GiveDefaultPortrait(CompanionStore.ProfileScope scope, Companion companion)
    {
        if (companion.BuiltIn == null || companion.PortraitFile != null)
        {
            return false;
        }

        try
        {
            var chosen = Existing($"{companion.BuiltIn}.avatar");
            var image = chosen != null ? File.ReadAllBytes(chosen) : characters.ReadBytes(companion.BuiltIn, "portrait.jpg");
            if (image == null)
            {
                return false;
            }

            Directory.CreateDirectory(scope.PortraitFolder);
            var extension = chosen != null ? Path.GetExtension(chosen).ToLowerInvariant() : ".jpg";
            var fileName = $"{CompanionStore.SafeId(companion.Id)}{extension}";
            File.WriteAllBytes(Path.Combine(scope.PortraitFolder, fileName), image);
            companion.PortraitFile = fileName;
            companion.PortraitVersion++;
            scope.MarkDataDirty();
            return true;
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not give {companion.Name} a portrait: {ex.Message}");
            return false;
        }
    }

    /// <summary>An image route is the url without its extension.</summary>
    private static string Route(string url) => Path.ChangeExtension(url, null)!.Replace('\\', '/');

    private static string? Existing(string name) =>
        Extensions.Select(ext => Path.Combine(Folder, name + ext)).FirstOrDefault(File.Exists);

    /// <summary>Writes a picture shipped with the card into the characters folder (every start, so a new version's shows) and returns its path.</summary>
    private string? Shipped(CharacterCard card, string path, string fileName)
    {
        var image = characters.ReadBytes(card.Id, path);
        if (image == null)
        {
            return null;
        }

        try
        {
            Directory.CreateDirectory(Folder);
            var target = Path.Combine(Folder, fileName);
            File.WriteAllBytes(target, image);
            return target;
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not write {card.Name}'s picture {fileName}: {ex.Message}");
            return null;
        }
    }
}
