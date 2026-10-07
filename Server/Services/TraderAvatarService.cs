using System.Reflection;
using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Routers;
using SPTCompanions.Server.Config;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// The picture shown for a story character on the trader screen. It is the portrait the player gave
/// them in the Companions screen when there is one, otherwise the placeholder shipped with the card.
/// The file lives in &lt;mod folder&gt;/characters/&lt;id&gt;.avatar.png|jpg.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class TraderAvatarService(ISptLogger<TraderAvatarService> logger, CharacterCatalog characters, CompanionStore store, ImageRouter imageRouter)
{
    private static readonly string[] Extensions = [".png", ".jpg"];

    // card id -> image route (the avatar url without its extension)
    private readonly Dictionary<string, string> _routes = new(StringComparer.OrdinalIgnoreCase);

    private static string Folder => Path.Combine(CompanionConfigRegistration.ModFolder, "characters");

    /// <summary>Serves the card's avatar at the url its trader data names.</summary>
    public void Register(CharacterCard card, string avatarUrl)
    {
        var route = Path.ChangeExtension(avatarUrl, null)!.Replace('\\', '/');
        _routes[card.Id] = route;

        var path = Existing(card.Id) ?? CopyPlayerPortrait(card) ?? WritePlaceholder(card);
        if (path != null)
        {
            imageRouter.AddRoute(route, path);
        }
    }

    /// <summary>Called when the player changes the character's portrait.</summary>
    public void Update(string? cardId, byte[] image, string extension)
    {
        if (cardId == null || !_routes.TryGetValue(cardId, out var route))
        {
            return;
        }

        try
        {
            imageRouter.AddRoute(route, Write(cardId, image, extension));
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not update the trader picture: {ex.Message}");
        }
    }

    /// <summary>
    /// A story character without a portrait on this save gets the picture already chosen for them
    /// (on another save, or dropped into the mod folder), so they don't show up as initials. The
    /// shipped placeholder doesn't count. Returns true when a portrait was given.
    /// </summary>
    public bool GiveDefaultPortrait(CompanionStore.ProfileScope scope, Companion companion)
    {
        if (companion.BuiltIn == null || companion.PortraitFile != null)
        {
            return false;
        }

        try
        {
            var picture = Existing(companion.BuiltIn);
            if (picture == null)
            {
                return false;
            }

            var image = File.ReadAllBytes(picture);
            var placeholder = characters.ReadBytes(companion.BuiltIn, "trader/avatar.png");
            if (placeholder != null && image.AsSpan().SequenceEqual(placeholder))
            {
                return false;
            }

            Directory.CreateDirectory(scope.PortraitFolder);
            var fileName = $"{CompanionStore.SafeId(companion.Id)}{Path.GetExtension(picture).ToLowerInvariant()}";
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

    private static string? Existing(string cardId) =>
        Extensions.Select(ext => Path.Combine(Folder, $"{cardId}.avatar{ext}")).FirstOrDefault(File.Exists);

    private static string Write(string cardId, byte[] image, string extension)
    {
        Directory.CreateDirectory(Folder);
        foreach (var ext in Extensions.Where(ext => ext != extension))
        {
            File.Delete(Path.Combine(Folder, $"{cardId}.avatar{ext}"));
        }

        var path = Path.Combine(Folder, $"{cardId}.avatar{extension}");
        File.WriteAllBytes(path, image);
        return path;
    }

    /// <summary>A portrait set before this character became a trader: use the most recent one.</summary>
    private string? CopyPlayerPortrait(CharacterCard card)
    {
        try
        {
            if (!Directory.Exists(store.RootFolder))
            {
                return null;
            }

            var newest = Directory.GetFiles(store.RootFolder, "companions.json", SearchOption.AllDirectories)
                .Select(file =>
                {
                    var data = JsonSerializer.Deserialize<CompanionProfileData>(File.ReadAllText(file), Json.Compact);
                    var companion = data?.Companions.FirstOrDefault(c =>
                        c.PortraitFile != null && (c.BuiltIn == card.Id || string.Equals(c.Name.Trim(), card.Name, StringComparison.OrdinalIgnoreCase)));
                    return companion == null ? null : Path.Combine(Path.GetDirectoryName(file)!, "portraits", companion.PortraitFile!);
                })
                .Where(portrait => portrait != null && File.Exists(portrait) && Extensions.Contains(Path.GetExtension(portrait).ToLowerInvariant()))
                .OrderByDescending(portrait => File.GetLastWriteTimeUtc(portrait!))
                .FirstOrDefault();

            return newest == null ? null : Write(card.Id, File.ReadAllBytes(newest), Path.GetExtension(newest).ToLowerInvariant());
        }
        catch (Exception ex)
        {
            logger.Warning($"[Companions] Could not reuse the portrait for {card.Name}: {ex.Message}");
            return null;
        }
    }

    private string? WritePlaceholder(CharacterCard card)
    {
        var image = characters.ReadBytes(card.Id, "trader/avatar.png");
        if (image == null)
        {
            logger.Warning($"[Companions] {card.Name} has no trader picture.");
            return null;
        }

        return Write(card.Id, image, ".png");
    }
}
