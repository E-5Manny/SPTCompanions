using System.Collections.Concurrent;
using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTCompanions.Server.Models;

namespace SPTCompanions.Server.Services;

/// <summary>
/// Persists companion data next to the SPT profiles so it survives mod updates:
///   user/profiles/companions/&lt;profileId&gt;/companions.json
///   user/profiles/companions/&lt;profileId&gt;/chat/&lt;companionId&gt;.json
///   user/profiles/companions/&lt;profileId&gt;/portraits/&lt;companionId&gt;.png|jpg
/// SPT only scans user/profiles/*.json (not subfolders), so this folder never confuses the profile loader.
/// All access for one profile is serialized through a single lock; data is cached in memory.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class CompanionStore(ISptLogger<CompanionStore> logger)
{
    private readonly string _root = Path.GetFullPath(Path.Combine("user", "profiles", "companions"));
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();
    private readonly ConcurrentDictionary<string, CompanionProfileData> _profiles = new();
    private readonly ConcurrentDictionary<string, ChatLog> _chats = new();

    public string RootFolder => _root;

    /// <summary>Runs <paramref name="action"/> with exclusive access to this profile's data.</summary>
    public async Task<T> WithProfileAsync<T>(string sessionId, Func<ProfileScope, T> action, CancellationToken ct = default)
    {
        var gate = _locks.GetOrAdd(SafeId(sessionId), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var scope = new ProfileScope(this, SafeId(sessionId));
            var result = action(scope);
            scope.Flush();
            return result;
        }
        finally
        {
            gate.Release();
        }
    }

    public Task WithProfileAsync(string sessionId, Action<ProfileScope> action, CancellationToken ct = default) =>
        WithProfileAsync<object?>(sessionId, scope =>
        {
            action(scope);
            return null;
        }, ct);

    /// <summary>Unit of work for one profile. Mark things dirty and they are written on exit.</summary>
    public sealed class ProfileScope(CompanionStore store, string profileId)
    {
        private bool _dataDirty;
        private readonly HashSet<string> _dirtyChats = [];

        public string ProfileId => profileId;

        public CompanionProfileData Data => store.LoadProfile(profileId);

        public void MarkDataDirty() => _dataDirty = true;

        public ChatLog Chat(string companionId) => store.LoadChat(profileId, companionId);

        public void MarkChatDirty(string companionId) => _dirtyChats.Add(companionId);

        public Companion? Find(string? companionId) =>
            string.IsNullOrEmpty(companionId) ? null : Data.Companions.FirstOrDefault(c => c.Id == companionId);

        /// <summary>This profile's folder under user/profiles/companions.</summary>
        public string Folder => store.ProfileFolder(profileId);

        public string PortraitFolder => Path.Combine(Folder, "portraits");

        public void DeleteChat(string companionId)
        {
            store._chats.TryRemove(store.ChatKey(profileId, companionId), out _);
            TryDelete(store.ChatPath(profileId, companionId));
            _dirtyChats.Remove(companionId);
        }

        internal void Flush()
        {
            if (_dataDirty)
            {
                store.WriteJson(store.ProfilePath(profileId), Data);
            }

            foreach (var companionId in _dirtyChats)
            {
                StampStoryTime(companionId);
                store.WriteJson(store.ChatPath(profileId, companionId), Chat(companionId));
            }
        }

        /// <summary>
        /// Dates the messages this request added by the story clock as it now stands, so each one shows
        /// the time it was said in the story. Messages from before the save had a clock stay undated.
        /// </summary>
        private void StampStoryTime(string companionId)
        {
            if (Find(companionId)?.BuiltIn is not { } card
                || !Data.Presence.TryGetValue(card, out var presence)
                || presence is not { Clock: { } clock, ClockFrom: { } from })
            {
                return;
            }

            foreach (var message in Chat(companionId).Messages)
            {
                if (message.StoryAt == null && message.CreatedAt >= from)
                {
                    message.StoryAt = clock;
                }
            }
        }
    }

    private string ProfileFolder(string profileId) => Path.Combine(_root, profileId);

    private string ProfilePath(string profileId) => Path.Combine(ProfileFolder(profileId), "companions.json");

    private string ChatPath(string profileId, string companionId) =>
        Path.Combine(ProfileFolder(profileId), "chat", $"{SafeId(companionId)}.json");

    private string ChatKey(string profileId, string companionId) => $"{profileId}/{companionId}";

    private CompanionProfileData LoadProfile(string profileId) =>
        _profiles.GetOrAdd(profileId, id => ReadJson<CompanionProfileData>(ProfilePath(id)) ?? new CompanionProfileData());

    private ChatLog LoadChat(string profileId, string companionId) =>
        _chats.GetOrAdd(ChatKey(profileId, companionId),
            _ => ReadJson<ChatLog>(ChatPath(profileId, companionId)) ?? new ChatLog { CompanionId = companionId });

    private T? ReadJson<T>(string path) where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json.Compact);
        }
        catch (Exception ex)
        {
            // Never silently wipe a player's companion: keep the broken file aside and start fresh.
            var backup = $"{path}.corrupt-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
            logger.Error($"[Companions] Could not read {path} ({ex.Message}). Moved it to {backup}.");
            TryMove(path, backup);
            return null;
        }
    }

    private void WriteJson<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Json.Pretty));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            logger.Error($"[Companions] Failed to save {path}: {ex.Message}");
        }
    }

    /// <summary>Profile ids are Mongo ids; strip anything else so they can never escape the folder.</summary>
    public static string SafeId(string? id)
    {
        var clean = new string((id ?? "").Where(char.IsLetterOrDigit).ToArray());
        return clean.Length == 0 ? "unknown" : clean;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // best effort
        }
    }

    private static void TryMove(string from, string to)
    {
        try
        {
            File.Move(from, to, overwrite: true);
        }
        catch
        {
            // best effort
        }
    }
}
