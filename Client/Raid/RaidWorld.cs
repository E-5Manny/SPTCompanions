using System;
using Comfort.Common;
using EFT;

namespace SPTCompanions.Client.Raid;

/// <summary>
/// Whether a game world is a raid's. The hideout starts one of its own, and the training ground too. (On IL2CPP C#'s
/// own "is" only sees the type an object was handed over as, so what it really is has to be asked with TryCast.)
/// </summary>
internal static class RaidWorld
{
    internal static bool OnMap(GameWorld world) =>
        world != null && world.TryCast<HideoutGameWorld>() == null && !string.IsNullOrEmpty(world.LocationId)
        && !string.Equals(world.LocationId, "hideout", StringComparison.OrdinalIgnoreCase);

    internal static bool OnRaid(GameWorld world) =>
        OnMap(world) && Singleton<IBotGame>.Instantiated && Singleton<IBotGame>.Instance?.TryCast<LocalGame>() != null;
}
