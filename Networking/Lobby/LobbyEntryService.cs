using System;
using System.Threading.Tasks;

/// <summary>
/// 메인메뉴의 세션 연결부터 네트워크 로비 진입과 실패 복구까지 한 작업으로 처리합니다.
/// </summary>
public sealed class LobbyEntryService : ILobbyEntryService
{
    private readonly ISessionConnectionService connectionService;
    private readonly ISessionCoordinator sessionService;
    private readonly ISceneFlowService sceneFlowService;

    internal LobbyEntryService(
        ISessionConnectionService connectionService,
        ISessionCoordinator sessionService,
        ISceneFlowService sceneFlowService)
    {
        this.connectionService = connectionService;
        this.sessionService = sessionService;
        this.sceneFlowService = sceneFlowService;
    }

    public Task<SessionStartResult> StartSingleAsync() =>
        EnterLobbyAsync(connectionService.ConnectSingleAsync);

    public Task<SessionStartResult> CreatePrivateAsync() =>
        EnterLobbyAsync(connectionService.HostPrivateAsync);

    public Task<SessionStartResult> CreatePublicAsync(
        string roomName,
        string password) =>
        EnterLobbyAsync(() =>
            connectionService.HostPublicAsync(roomName, password));

    public Task<SessionStartResult> JoinPrivateAsync(string roomCode) =>
        EnterLobbyAsync(() =>
            connectionService.JoinPrivateAsync(roomCode));

    public Task<SessionStartResult> JoinPublicAsync(
        string roomName,
        string password) =>
        EnterLobbyAsync(() =>
            connectionService.JoinPublicAsync(roomName, password));

    /// <summary>
    /// [재접속] 끊긴 세션에 다시 참가합니다. Client는 Host의 현재 씬(로비 또는 인게임)을 그대로 따라 들어갑니다.
    /// </summary>
    public Task<SessionStartResult> RejoinAsync(SessionRejoinTicket ticket) =>
        EnterLobbyAsync(() =>
            connectionService.RejoinAsync(ticket));

    private async Task<SessionStartResult> EnterLobbyAsync(
        Func<Task<SessionStartResult>> connectAsync)
    {
        if (connectAsync == null ||
            sessionService.State != SessionLifecycleState.Idle ||
            sceneFlowService.IsLoading)
        {
            return SessionStartResult.Failure(
                "세션 또는 씬 전환 작업을 처리하고 있습니다.");
        }

        try
        {
            SessionStartResult startResult = await connectAsync();
            if (!startResult.IsSuccess)
            {
                return startResult;
            }

            bool didEnterLobby =
                await sceneFlowService.LoadNetworkLobbyWhenReadyAsync();
            if (didEnterLobby)
            {
                return startResult;
            }

            await sessionService.LeaveSessionAsync();
            return SessionStartResult.Failure(
                "네트워크 로비를 불러오지 못했습니다.");
        }
        catch (Exception)
        {
            await sessionService.LeaveSessionAsync();
            return SessionStartResult.Failure(
                "로비 진입 처리 중 오류가 발생했습니다.");
        }
    }
}
