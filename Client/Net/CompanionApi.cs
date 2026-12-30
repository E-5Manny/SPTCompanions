using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Text.Json;
using SPTushonka.Common.Http;

namespace SPTCompanions.Client.Net;

public class ApiException : Exception
{
    public string Code { get; }

    public ApiException(string message, string code = "error")
        : base(message)
    {
        Code = code;
    }
}

/// <summary>
/// Calls the Companions server mod through SPT's own request handler (same session, same server).
/// Requests run off the main thread; awaiting them from Unity code resumes on the main thread.
/// </summary>
public static class CompanionApi
{
    // The contract's classes are plain fields (Models.cs). System.Text.Json is what the client's .NET brings: the game's own
    // Newtonsoft.Json is IL2CPP code now, and a second copy of it under the same name would clash with that.
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { IncludeFields = true };

    public static Task<BootstrapResponse> Bootstrap() => Post<BootstrapResponse>("/companions/bootstrap", new { });

    public static Task<AttentionResponse> Attention() => Post<AttentionResponse>("/companions/attention", new { });

    public static Task<TravelStateResponse> TravelState() => Post<TravelStateResponse>("/companions/travel/state", new { });

    public static Task<OrderCatalogueResponse> OrderCatalogue(string trader) =>
        Post<OrderCatalogueResponse>("/companions/order/catalogue", new { trader });

    public static Task<OrderCatalogueResponse> OrderPlace(string trader, string offer, int count) =>
        Post<OrderCatalogueResponse>("/companions/order/place", new { trader, offer, count });

    public static Task<SendableResponse> Sendable(string trader) => Post<SendableResponse>("/companions/travel/sendable", new { trader });

    public static Task<SendHomeResponse> SendHome(string trader, List<string> items) =>
        Post<SendHomeResponse>("/companions/travel/sendhome", new { trader, items });

    public static Task<RoadStateResponse> RoadState() => Post<RoadStateResponse>("/companions/road/state", new { });

    public static Task<RoadPictureResponse> RoadPicture(string name) => Post<RoadPictureResponse>("/companions/road/picture", new { name });

    public static Task<RoadStateResponse> RoadSetOut(string to, bool taxi = false, bool detour = false) =>
        Post<RoadStateResponse>("/companions/road/setout", new { to, taxi, detour });

    public static Task<RoadStateResponse> RoadChoose(int index, string place) =>
        Post<RoadStateResponse>("/companions/road/choose", new { index, place });

    public static Task<RoadStateResponse> RoadRest() => Post<RoadStateResponse>("/companions/road/rest", new { });

    public static Task<RoadStateResponse> RoadFinish() => Post<RoadStateResponse>("/companions/road/finish", new { });

    public static Task<RoadStateResponse> RoadSleep(string kind, string watch = null, string meal = null) =>
        Post<RoadStateResponse>("/companions/road/sleep", new { kind, watch, meal });

    public static Task<RoadStateResponse> CampShare(string item) => Post<RoadStateResponse>("/companions/camp/share", new { item });

    public static Task<ApiResult> CampSit() => Post<ApiResult>("/companions/camp/sit", new { });

    public static Task<RoadStateResponse> CampPitch() => Post<RoadStateResponse>("/companions/camp/pitch", new { });

    public static Task<RoadStateResponse> CampStrike() => Post<RoadStateResponse>("/companions/camp/strike", new { });

    public static Task<FireTalkResponse> CampTalk(string id) => Post<FireTalkResponse>("/companions/camp/talk", new { id });

    public static Task<RadioCheckInResponse> RadioCheckIn(string companionId) =>
        Post<RadioCheckInResponse>("/companions/radio/checkin", new { companionId });

    public static Task<PlayerResponse> SavePlayer(PlayerProfile player) => Post<PlayerResponse>("/companions/player/save", new { player });

    public static Task<CompanionResponse> Get(string companionId) =>
        Post<CompanionResponse>("/companions/get", new { companionId });

    public static Task<PortraitResponse> GetPortrait(string companionId) =>
        Post<PortraitResponse>("/companions/portrait/get", new { companionId });

    public static Task<PortraitChoicesResponse> PortraitChoices(string companionId) =>
        Post<PortraitChoicesResponse>("/companions/portrait/choices", new { companionId });

    /// <summary>An empty id: her portrait goes with her clothes.</summary>
    public static Task<PortraitResponse> PickPortrait(string companionId, string id) =>
        Post<PortraitResponse>("/companions/portrait/pick", new { companionId, id });

    public static Task<ChatHistoryResponse> History(string companionId, int limit = 120) =>
        Post<ChatHistoryResponse>("/companions/chat/history", new { companionId, limit });

    public static Task<ChatJobResponse> Send(string companionId, string clientMessageId, string text) =>
        Post<ChatJobResponse>("/companions/chat/send", new { companionId, clientMessageId, text });

    public static Task<ChatJobResponse> Poll(string companionId, string clientMessageId) =>
        Post<ChatJobResponse>("/companions/chat/poll", new { companionId, clientMessageId });

    public static Task<ChatJobResponse> Regenerate(string companionId, string clientMessageId) =>
        Post<ChatJobResponse>("/companions/chat/regenerate", new { companionId, clientMessageId });

    public static Task<SceneChooseResponse> ChooseReply(string companionId, SceneView scene, string choiceId) =>
        Post<SceneChooseResponse>("/companions/scene/choose", new { companionId, sceneId = scene.SceneId, nodeId = scene.NodeId, choiceId });

    // Something the player brings up with her at home (PresenceResponse.Asks)
    public static Task<SceneChooseResponse> SceneAsk(string companionId, string sceneId) =>
        Post<SceneChooseResponse>("/companions/scene/ask", new { companionId, sceneId });

    // In the raid: the scenes she has for it, and starting one at its spot
    public static Task<RaidScenesResponse> RaidScenes() => Post<RaidScenesResponse>("/companions/scene/raid", new { });

    public static Task<SceneChooseResponse> RaidSceneBegin(string sceneId) =>
        Post<SceneChooseResponse>("/companions/scene/raid/begin", new { sceneId });

    public static Task<ChatMessageResponse> EditMessage(string companionId, string messageId, string text) =>
        Post<ChatMessageResponse>("/companions/chat/edit", new { companionId, messageId, text });

    public static Task<ApiResult> DeleteMessage(string companionId, string messageId) =>
        Post<ApiResult>("/companions/chat/delete", new { companionId, messageId });

    public static Task<ApiResult> ResetChat(string companionId, bool clearMemory) =>
        Post<ApiResult>("/companions/chat/reset", new { companionId, clearMemory });

    public static Task<RunsStateResponse> RunsState(string companionId) =>
        Post<RunsStateResponse>("/companions/runs/state", new { companionId });

    public static Task<RunsStateResponse> RunsStart(string companionId, string type, string place) =>
        Post<RunsStateResponse>("/companions/runs/start", new { companionId, type, place });

    public static Task<RunsStateResponse> RunsCancel(string companionId) =>
        Post<RunsStateResponse>("/companions/runs/cancel", new { companionId });

    /// <summary>Sends her home from a trip; refused at home or when she isn't with the player.</summary>
    public static Task<RunsStateResponse> AlongSendHome(string companionId) =>
        Post<RunsStateResponse>("/companions/along/sendhome", new { companionId });

    public static Task<RunMedsResponse> RunsMeds(string companionId) =>
        Post<RunMedsResponse>("/companions/runs/meds", new { companionId });

    public static Task<RunsStateResponse> RunsTreat(string companionId, string itemId) =>
        Post<RunsStateResponse>("/companions/runs/treat", new { companionId, itemId });

    public static Task<RunsStateResponse> RunsWish(string companionId, List<string> items) =>
        Post<RunsStateResponse>("/companions/runs/wish", new { companionId, items });

    public static Task<RunsStateResponse> RunsClothes(string companionId, string top, string bottom) =>
        Post<RunsStateResponse>("/companions/runs/clothes", new { companionId, top, bottom });

    public static Task<RunItemSearchResponse> RunsItems(string companionId, string query) =>
        Post<RunItemSearchResponse>("/companions/runs/items", new { companionId, query });

    // Whether Tarkin's Hideout Cat is loaded, and its coat; and when the player pets the cat
    public static Task<ApiResult> CatReport(bool present, string coat) =>
        Post<ApiResult>("/companions/cat/report", new { present, coat });

    public static Task<ApiResult> CatPetted() =>
        Post<ApiResult>("/companions/cat/pet", new { });

    // An empty companion id means the story character
    public static Task<PresenceResponse> PresenceState(string companionId, bool leftHideout = false) =>
        Post<PresenceResponse>("/companions/presence/state", new { companionId, leftHideout });

    public static Task<PresenceResponse> PresenceRest(string companionId) =>
        Post<PresenceResponse>("/companions/presence/rest", new { companionId });

    public static Task<PresenceResponse> PresenceWake(string companionId) =>
        Post<PresenceResponse>("/companions/presence/wake", new { companionId });

    public static Task<PresenceResponse> PresenceWork(string companionId, string area) =>
        Post<PresenceResponse>("/companions/presence/work", new { companionId, area });

    public static Task<PresenceResponse> PresenceStop(string companionId) =>
        Post<PresenceResponse>("/companions/presence/stop", new { companionId });

    public static Task<PresenceResponse> PresenceDebrief(string companionId) =>
        Post<PresenceResponse>("/companions/presence/debrief", new { companionId });

    public static Task<PresenceResponse> PresenceSkip(string companionId, string kind) =>
        Post<PresenceResponse>("/companions/presence/skip", new { companionId, kind });

    // Taking her along: whether she comes on the raid starting now (and her bot), and her report as it ends
    public static Task<AlongProfileResponse> AlongProfile(string location, bool scav) =>
        Post<AlongProfileResponse>("/companions/along/profile", new AlongProfileRequest { Location = location, Scav = scav });

    /// <summary>
    /// Sent while the raid is stopping, so it is waited for: the server must have it before the game
    /// sends the raid's own end. Never throws.
    /// </summary>
    public static bool AlongReportNow(AlongReportRequest report)
    {
        try
        {
            var raw = RequestHandler.PostJson("/companions/along/report", JsonSerializer.Serialize(report, Json));
            var result = JsonSerializer.Deserialize<ApiResult>(raw, Json);
            return result != null && result.Ok;
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Request /companions/along/report failed: {ex.Message}");
            return false;
        }
    }

    public static string NewClientId() => Guid.NewGuid().ToString("N");

    private static async Task<T> Post<T>(string path, object body)
        where T : ApiResult
    {
        string raw;
        try
        {
            var json = JsonSerializer.Serialize(body, Json);
            raw = await Task.Run(() => RequestHandler.PostJsonAsync(path, json));
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Request {path} failed: {ex.Message}");
            throw new ApiException("Can't reach the SPT server. Is the Companions server mod installed?", "network");
        }

        T result;
        try
        {
            result = JsonSerializer.Deserialize<T>(raw, Json);
        }
        catch (Exception ex)
        {
            CompanionsPlugin.Log.LogWarning($"Bad response from {path}: {ex.Message}\n{raw}");
            throw new ApiException("The server sent an unexpected response. Is the Companions server mod up to date?", "bad_response");
        }

        if (result == null)
        {
            throw new ApiException("Empty response from the server.", "bad_response");
        }

        if (!result.Ok)
        {
            throw new ApiException(string.IsNullOrEmpty(result.Error) ? "Request failed." : result.Error, result.Code ?? "error");
        }

        return result;
    }
}
