using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Utils;
using SPTCompanions.Server.Models;
using SPTCompanions.Server.Services;

namespace SPTCompanions.Server.Routes;

/// <summary>
/// HTTP routes used by the client plugin. All are POST + JSON through SPT's normal request pipeline,
/// so the session id identifies the profile. Errors come back as { ok:false, error, code }.
/// </summary>
[Injectable]
public class CompanionRouter(JsonUtil jsonUtil, CompanionCallbacks cb)
    : StaticRouter(
        jsonUtil,
        [
            new RouteAction<EmptyRequestData>("/companions/bootstrap",
                async (_, _, sessionId, _, _) => await cb.Run(() => cb.Companions.BootstrapAsync(sessionId))),

            new RouteAction<EmptyRequestData>("/companions/attention",
                async (_, _, sessionId, _, _) => await cb.Run(() => cb.Companions.AttentionAsync(sessionId))),

            new RouteAction<CompanionIdRequest>("/companions/get",
                async (_, info, sessionId, _, _) => await cb.Run(async () =>
                    new CompanionResponse { Companion = await cb.Companions.GetAsync(sessionId, info.CompanionId ?? "") })),

            new RouteAction<SaveCompanionRequest>("/companions/save",
                async (_, info, sessionId, _, _) => await cb.Run(async () =>
                    new CompanionResponse
                    {
                        Companion = await cb.Companions.SaveAsync(sessionId, info.Companion ?? throw new ChatException("Missing companion.")),
                    })),

            new RouteAction<CompanionIdRequest>("/companions/delete",
                async (_, info, sessionId, _, _) => await cb.Run(async () =>
                {
                    await cb.Companions.DeleteAsync(sessionId, info.CompanionId ?? "");
                    return new OkResponse();
                })),

            new RouteAction<SavePlayerRequest>("/companions/player/save",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Companions.SavePlayerAsync(sessionId, info.Player))),

            new RouteAction<CompanionIdRequest>("/companions/setActive",
                async (_, info, sessionId, _, _) => await cb.Run(async () =>
                {
                    await cb.Companions.SetActiveAsync(sessionId, info.CompanionId ?? "");
                    return new OkResponse();
                })),

            new RouteAction<CompanionIdRequest>("/companions/portrait/get",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Companions.GetPortraitAsync(sessionId, info.CompanionId ?? ""))),

            new RouteAction<CompanionIdRequest>("/companions/portrait/choices",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Companions.PortraitChoicesAsync(sessionId, info.CompanionId ?? ""))),

            new RouteAction<PickPortraitRequest>("/companions/portrait/pick",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Companions.PickPortraitAsync(sessionId, info.CompanionId ?? "", info.Id))),

            new RouteAction<SetPortraitRequest>("/companions/portrait/set",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Companions.SetPortraitAsync(sessionId, info))),

            new RouteAction<CompanionIdRequest>("/companions/portrait/clear",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Companions.ClearPortraitAsync(sessionId, info.CompanionId ?? ""))),

            new RouteAction<ChatHistoryRequest>("/companions/chat/history",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Chat.GetHistoryAsync(sessionId, info.CompanionId ?? "", info.Limit))),

            new RouteAction<ChatSendRequest>("/companions/chat/send",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Chat.SendAsync(sessionId, info))),

            new RouteAction<ChatPollRequest>("/companions/chat/poll",
                async (_, info, sessionId, _, _) => await cb.Run(() => Task.FromResult(cb.Chat.Poll(sessionId, info)))),

            new RouteAction<ChatPollRequest>("/companions/chat/regenerate",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Chat.RegenerateAsync(sessionId, info))),

            new RouteAction<ChatEditRequest>("/companions/chat/edit",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Chat.EditAsync(sessionId, info))),

            new RouteAction<ChatDeleteRequest>("/companions/chat/delete",
                async (_, info, sessionId, _, _) => await cb.Run(async () =>
                {
                    await cb.Chat.DeleteAsync(sessionId, info);
                    return new OkResponse();
                })),

            new RouteAction<SceneChooseRequest>("/companions/scene/choose",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Chat.ChooseAsync(sessionId, info))),

            new RouteAction<SceneAskRequest>("/companions/scene/ask",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Chat.AskAsync(sessionId, info))),

            new RouteAction<EmptyRequestData>("/companions/scene/raid",
                async (_, _, sessionId, _, _) => await cb.Run(() => cb.Chat.RaidScenesAsync(sessionId))),

            new RouteAction<RaidSceneRequest>("/companions/scene/raid/begin",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Chat.BeginRaidSceneAsync(sessionId, info))),

            new RouteAction<CompanionIdRequest>("/companions/runs/state",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Runs.StateAsync(sessionId, info.CompanionId ?? ""))),

            new RouteAction<RunStartRequest>("/companions/runs/start",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Runs.StartAsync(sessionId, info.CompanionId ?? "", info.Type ?? "", info.Place))),

            new RouteAction<AlongProfileRequest>("/companions/along/profile",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Runs.AlongProfileAsync(sessionId, info))),

            new RouteAction<AlongReportRequest>("/companions/along/report",
                async (_, info, sessionId, _, _) => await cb.Run(() => Task.FromResult(cb.Runs.AlongReport(sessionId, info)))),

            new RouteAction<CompanionIdRequest>("/companions/runs/cancel",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Runs.CancelAsync(sessionId, info.CompanionId ?? ""))),

            new RouteAction<CompanionIdRequest>("/companions/along/sendhome",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Runs.SendHomeAsync(sessionId, info.CompanionId ?? ""))),

            new RouteAction<CompanionIdRequest>("/companions/runs/meds",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Runs.MedsAsync(sessionId, info.CompanionId ?? ""))),

            new RouteAction<RunTreatRequest>("/companions/runs/treat",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Runs.TreatAsync(sessionId, info.CompanionId ?? "", info.ItemId ?? ""))),

            new RouteAction<RunWishRequest>("/companions/runs/wish",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Runs.WishAsync(sessionId, info.CompanionId ?? "", info.Items ?? []))),

            new RouteAction<RunClothesRequest>("/companions/runs/clothes",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Runs.ClothesAsync(sessionId, info.CompanionId ?? "", info.Top, info.Bottom))),

            new RouteAction<RunItemSearchRequest>("/companions/runs/items",
                async (_, info, sessionId, _, _) => await cb.Run(() => Task.FromResult(cb.Runs.SearchItems(info.Query ?? "")))),

            new RouteAction<PresenceStateRequest>("/companions/presence/state",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Presence.StateAsync(sessionId, info.CompanionId ?? "", info.LeftHideout))),

            new RouteAction<CompanionIdRequest>("/companions/presence/rest",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Presence.RestAsync(sessionId, info.CompanionId ?? ""))),

            new RouteAction<CompanionIdRequest>("/companions/presence/wake",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Presence.WakeAsync(sessionId, info.CompanionId ?? ""))),

            new RouteAction<PresenceWorkRequest>("/companions/presence/work",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Presence.WorkAsync(sessionId, info.CompanionId ?? "", info.Area ?? ""))),

            new RouteAction<CompanionIdRequest>("/companions/presence/stop",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Presence.StopWorkAsync(sessionId, info.CompanionId ?? ""))),

            new RouteAction<CompanionIdRequest>("/companions/presence/debrief",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Presence.DebriefAsync(sessionId, info.CompanionId ?? ""))),

            new RouteAction<PresenceSkipRequest>("/companions/presence/skip",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Presence.SkipAsync(sessionId, info.CompanionId ?? "", info.Kind ?? ""))),

            new RouteAction<CatReportRequest>("/companions/cat/report",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Cat.ReportAsync(sessionId, info))),

            new RouteAction<EmptyRequestData>("/companions/cat/pet",
                async (_, _, sessionId, _, _) => await cb.Run(() => cb.Cat.PettedAsync(sessionId))),

            new RouteAction<CompanionIdRequest>("/companions/radio/checkin",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Chat.CheckInAsync(sessionId, info.CompanionId ?? ""))),

            new RouteAction<EmptyRequestData>("/companions/travel/state",
                async (_, _, sessionId, _, _) => await cb.Run(async () =>
                {
                    // Orders that are due come in whenever the taskbar asks where the player is
                    await cb.Orders.DeliverAsync(sessionId);
                    var state = await cb.Travel.StateAsync(sessionId);
                    return state with { Orders = await cb.Orders.OpenAsync(sessionId) };
                })),

            new RouteAction<OrderRequest>("/companions/order/catalogue",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Orders.CatalogueAsync(sessionId, info.Trader))),

            new RouteAction<OrderRequest>("/companions/order/place",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Orders.PlaceAsync(sessionId, info.Trader ?? "", info.Offer ?? "", info.Count))),

            new RouteAction<SendHomeRequest>("/companions/travel/sendable",
                async (_, info, sessionId, _, _) => await cb.Run(() => Task.FromResult(cb.SendHome.Sendable(sessionId, info.Trader ?? "")))),

            new RouteAction<SendHomeRequest>("/companions/travel/sendhome",
                async (_, info, sessionId, _, _) => await cb.Run(() => Task.FromResult(cb.SendHome.Send(sessionId, info.Trader ?? "", info.Items ?? [])))),

            new RouteAction<EmptyRequestData>("/companions/road/state",
                async (_, _, sessionId, _, _) => await cb.Run(() => cb.Road.StateAsync(sessionId))),

            new RouteAction<RoadPictureRequest>("/companions/road/picture",
                async (_, info, sessionId, _, _) => await cb.Run(() => Task.FromResult(cb.Road.Picture(info.Name ?? "")))),

            new RouteAction<RoadSetOutRequest>("/companions/road/setout",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Road.SetOutAsync(sessionId, info.To ?? "", info.Taxi, info.Detour))),

            new RouteAction<RoadChooseRequest>("/companions/road/choose",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Road.ChooseAsync(sessionId, info.Index, info.Place))),

            new RouteAction<EmptyRequestData>("/companions/road/rest",
                async (_, _, sessionId, _, _) => await cb.Run(() => cb.Road.RestAsync(sessionId))),

            new RouteAction<EmptyRequestData>("/companions/road/finish",
                async (_, _, sessionId, _, _) => await cb.Run(() => cb.Road.FinishAsync(sessionId))),

            new RouteAction<RoadSleepRequest>("/companions/road/sleep",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Road.SleepAsync(sessionId, info.Kind ?? "", info.Watch, info.Meal))),

            new RouteAction<CampShareRequest>("/companions/camp/share",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Road.ShareAsync(sessionId, info.Item ?? ""))),

            new RouteAction<EmptyRequestData>("/companions/camp/sit",
                async (_, _, sessionId, _, _) => await cb.Run(() => cb.Chat.SitAsync(sessionId))),

            new RouteAction<EmptyRequestData>("/companions/camp/pitch",
                async (_, _, sessionId, _, _) => await cb.Run(() => cb.Road.CampAsync(sessionId, "pitch"))),

            new RouteAction<EmptyRequestData>("/companions/camp/strike",
                async (_, _, sessionId, _, _) => await cb.Run(() => cb.Road.CampAsync(sessionId, "strike"))),

            new RouteAction<FireTalkRequest>("/companions/camp/talk",
                async (_, info, sessionId, _, _) => await cb.Run(() => cb.Chat.FireTalkAsync(sessionId, info.Id ?? ""))),

            new RouteAction<EmptyRequestData>("/companions/road/nightgear",
                async (_, _, _, _, _) => await cb.Run(() => Task.FromResult(cb.Road.NightGearList()))),

            new RouteAction<ChatResetRequest>("/companions/chat/reset",
                async (_, info, sessionId, _, _) => await cb.Run(async () =>
                {
                    await cb.Chat.ResetAsync(sessionId, info);
                    return new OkResponse();
                })),
        ]
    ) { }

[Injectable(InjectionType.Singleton)]
public class CompanionCallbacks(ISptLogger<CompanionCallbacks> logger, CompanionService companions, ChatService chat, RunService runs, PresenceService presence, TravelService travel, RoadService road, SendHomeService sendHome, OrderService orders, CatService cat)
{
    public CatService Cat => cat;
    public CompanionService Companions => companions;
    public ChatService Chat => chat;
    public RunService Runs => runs;
    public PresenceService Presence => presence;
    public TravelService Travel => travel;
    public RoadService Road => road;
    public SendHomeService SendHome => sendHome;
    public OrderService Orders => orders;

    /// <summary>Runs a handler and serializes its result, turning exceptions into a JSON error.</summary>
    public async ValueTask<string> Run<T>(Func<Task<T>> handler)
    {
        try
        {
            return Json.Serialize(await handler());
        }
        catch (ChatException ex)
        {
            return Json.Serialize(new ApiError { Error = ex.Message, Code = ex.Code });
        }
        catch (CompanionNotFoundException ex)
        {
            return Json.Serialize(new ApiError { Error = ex.Message, Code = "not_found" });
        }
        catch (Exception ex)
        {
            logger.Error($"[Companions] Request failed: {ex}");
            return Json.Serialize(new ApiError { Error = "Server error. See the SPT server console for details." });
        }
    }
}
