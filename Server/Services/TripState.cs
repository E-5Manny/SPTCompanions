using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// Whether the story character is out with the player on a trip away from home (travel on): asked along,
/// and out of the door with them (<see cref="RunProgress.AlongOut"/>). Plain reads and writes of the save,
/// for code already inside a profile's store scope, so the travel, road, chat and presence code can share it
/// without depending on one another.
/// </summary>
public static class TripState
{
    /// <summary>The run progress of each character who is out with the player (asked along and out of the door).</summary>
    public static IEnumerable<KeyValuePair<string, RunProgress>> Out(CompanionStore.ProfileScope scope) =>
        scope.Data.Runs.Where(r => r.Value.Pending == RunKinds.Along && r.Value.AlongOut);

    /// <summary>True when the player is away from home or on a road, and she is with them.</summary>
    public static bool Together(CompanionStore.ProfileScope scope, bool travelOn) =>
        travelOn && scope.Data.Travel is { } travel && (travel.At != null || travel.Road != null) && Out(scope).Any();

    /// <summary>
    /// The same for a road about to be set out on: also true at home, once she has been asked along (she
    /// goes out of the door with the player).
    /// </summary>
    public static bool OnRoad(CompanionStore.ProfileScope scope) =>
        Together(scope, true)
        || scope.Data.Travel is not { At: not null } and not { Road: not null } && scope.Data.Runs.Values.Any(r => r.Pending == RunKinds.Along);

    /// <summary>The same, for one character: the story character with this card id.</summary>
    public static bool Together(CompanionStore.ProfileScope scope, bool travelOn, string? cardId) =>
        Together(scope, travelOn) && cardId != null && scope.Data.Runs.TryGetValue(cardId, out var progress)
        && progress.Pending == RunKinds.Along && progress.AlongOut;

    /// <summary>The name of whoever is with the player on this trip, or null when nobody is.</summary>
    public static string? Name(CompanionStore.ProfileScope scope, bool travelOn) =>
        !Together(scope, travelOn) ? null
        : Out(scope).Select(o => scope.Data.Companions.FirstOrDefault(c => c.BuiltIn == o.Key)?.Name).FirstOrDefault(n => n != null);

    /// <summary>
    /// The player is home: whoever was out with them is home too. The asking ends (her portrait goes back to
    /// the one she wears at home). Returns how many came home.
    /// </summary>
    public static int EndAtHome(CompanionStore.ProfileScope scope)
    {
        var count = 0;
        foreach (var (cardId, progress) in scope.Data.Runs.Where(r => r.Value.AlongOut).ToList())
        {
            progress.AlongOut = false;
            if (progress.Pending == RunKinds.Along)
            {
                progress.Pending = null;
                progress.PendingPlace = null;
                if (scope.Data.Companions.FirstOrDefault(c => c.BuiltIn == cardId) is { } companion)
                {
                    companion.PortraitVersion++;
                }
            }

            count++;
        }

        if (count > 0)
        {
            scope.MarkDataDirty();
        }

        return count;
    }
}
