using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fusion;

public enum SessionLifecycleState
{
    Idle,
    Browsing,
    Starting,
    Active,
    Leaving,

    /// <summary>
    /// [호스트 승계] Host가 떠나 기존 Runner를 끄고 새 Host 기준으로 새 Runner를 시작하는 중입니다.
    /// 세션은 끝나지 않았으므로 메인 메뉴로 돌아가지 않습니다.
    /// </summary>
    Migrating
}

/// <summary>
/// 사용자가 떠나지 않았는데 세션이 끝난 이유입니다. 메인 메뉴 안내에 씁니다.
/// </summary>
public enum SessionEndNotice
{
    None,
    HostLeft,
    ConnectionLost
}

public enum SessionRuntimePhase
{
    Connecting,
    Running,
    Stopping,
    Ended
}

public static class SessionRules
{
    public const int MinimumPlayerCount = 1;
    public const int MaximumPlayerCount = 4;

    /// <summary>
    /// [재접속 유예] 연결이 끊긴 플레이어의 아바타와 소지품을 보존하는 시간(초)입니다.
    /// 이 시간 안에 같은 플레이어 키로 돌아오면 그대로 되찾고, 지나면 소지품을 내려놓고 아바타를 지웁니다.
    /// </summary>
    public const float DisconnectGraceSeconds = 60f;
}

/// <summary>
/// [재접속] 연결이 끊긴 Client가 같은 세션에 다시 참가할 때 필요한 정보입니다. 비밀번호는 해시로만 보관합니다.
/// </summary>
public readonly struct SessionRejoinTicket
{
    public SessionRejoinTicket(string sessionName, bool isPublicSession, byte[] passwordHash)
    {
        SessionName = sessionName ?? string.Empty;
        IsPublicSession = isPublicSession;
        PasswordHash = passwordHash != null ? (byte[])passwordHash.Clone() : null;
    }

    public string SessionName { get; }
    public bool IsPublicSession { get; }
    public byte[] PasswordHash { get; }
    public bool IsValid => !string.IsNullOrEmpty(SessionName);
}

/// <summary>
/// [재접속] 재접속 진행 상태입니다. 메인 메뉴 안내 UI가 이 상태를 보여 줍니다.
/// </summary>
public enum SessionReconnectStatus
{
    /// <summary>다시 참가할 세션이 없습니다.</summary>
    None,

    /// <summary>자동 재시도 사이에서 다음 시도를 기다리고 있습니다.</summary>
    Waiting,

    /// <summary>세션에 다시 참가하고 있습니다.</summary>
    Connecting,

    /// <summary>자동 재시도가 모두 실패해 "다시 참가" 버튼을 기다립니다.</summary>
    Failed
}

/// <summary>
/// [재접속] 연결이 끊긴 Client를 같은 세션에 자동으로 다시 참가시키고, 실패하면 수동 재참가를 받습니다.
/// </summary>
public interface ISessionReconnectService
{
    SessionReconnectStatus Status { get; }

    /// <summary>지금 진행 중이거나 마지막으로 끝난 시도 번호(1부터)입니다.</summary>
    int Attempt { get; }

    /// <summary>자동 재시도 최대 횟수입니다.</summary>
    int MaxAttempts { get; }

    event Action<SessionReconnectStatus> StatusChanged;

    /// <summary>
    /// 자동 재시도가 모두 실패한 뒤, 사용자가 "다시 참가" 버튼으로 한 번 더 시도합니다.
    /// </summary>
    void RequestManualRejoin();

    /// <summary>
    /// 사용자가 재참가를 포기하면 보관한 세션 정보를 버립니다.
    /// </summary>
    void Dismiss();
}

public static class SessionPropertyKeys
{
    public const string HasPassword = "HasPassword";
}

public readonly struct SessionStartResult
{
    public bool IsSuccess { get; }
    public string RoomCode { get; }
    public string ErrorMessage { get; }
    public ShutdownReason FailureReason { get; }

    private SessionStartResult(
        bool isSuccess,
        string roomCode,
        string errorMessage,
        ShutdownReason failureReason)
    {
        IsSuccess = isSuccess;
        RoomCode = roomCode;
        ErrorMessage = errorMessage;
        FailureReason = failureReason;
    }

    public static SessionStartResult Success(string roomCode) =>
        new(true, roomCode, string.Empty, ShutdownReason.Ok);

    public static SessionStartResult Failure(
        string errorMessage,
        ShutdownReason failureReason = ShutdownReason.Error) =>
        new(false, string.Empty, errorMessage, failureReason);
}

public interface ISceneFlowService
{
    bool IsLoading { get; }
    event Action<SceneId> SceneLoadStarted;
    event Action<SceneId> SceneLoadCompleted;
    void LoadMainMenu();
    void LoadLobby();
    void LoadInGame();
    Task<bool> LoadNetworkInGameAsync();
    Task<bool> LoadNetworkLobbyWhenReadyAsync();

    /// <summary>
    /// Host가 곧 씬을 바꿀 것을 아는 Client가, Host의 로드가 도착해 플레이어가 지워지기 전에 화면을 먼저 덮습니다.
    /// 씬 로드가 끝나면 기존 Runner 콜백 흐름이 화면을 다시 걷습니다.
    /// </summary>
    void FadeOutForHostSceneLoad();

    /// <summary>
    /// 메인 메뉴에서 세션 시작을 누른 뒤, 접속이 끝나기 전에 화면을 먼저 덮습니다.
    /// 이어지는 로비 로드의 페이드는 덮인 화면에서 이어 가므로 따로 걷지 않습니다.
    /// </summary>
    void FadeOutForSessionStart();

    /// <summary>
    /// 세션 시작이 씬 로드 전에 실패하면 FadeOutForSessionStart로 덮은 화면을 다시 걷습니다.
    /// </summary>
    void FadeInAfterSessionStartFailed();

    /// <summary>
    /// 불러온 네트워크 씬에 로컬 플레이어가 연결되어 화면을 보여 줄 준비가 됐음을 알립니다.
    /// 네트워크 씬 전환의 검은 화면은 씬 로드가 끝나고 이 호출이 온 뒤에 걷힙니다.
    /// </summary>
    void NotifySceneReady();
}

public interface ISceneTransitionStateService
{
    bool CaptureCurrentState(out int generation);
    void DiscardCapture(int generation);

    /// <summary>
    /// Spawn 직전에 쓸 수 있도록, 대기 중인 스냅샷의 외형 인덱스를 소비하지 않고 읽습니다.
    /// </summary>
    bool TryPeekAppearance(PlayerRef player, out int appearanceIndex);
    bool TryRestorePlayer(PlayerRef player);

    /// <summary>
    /// 이전 씬에서 출발한 차량 짐칸의 아이템을 새 씬 차량 짐칸에 복원합니다.
    /// </summary>
    void RestoreVehicleCargo();

    /// <summary>
    /// 세션을 떠난 플레이어의 대기 중 스냅샷을 재접속 유예 보관함으로 옮깁니다.
    /// 유예 안에 같은 플레이어 키로 돌아오면 다음 Spawn에서 소지품을 되찾습니다.
    /// </summary>
    void RemovePlayer(PlayerRef player);

    /// <summary>
    /// [재접속] 이 플레이어 키의 소지품 스냅샷을 보관하고 있는지 확인합니다. 매치 중 재입장 허용 판단에 씁니다.
    /// </summary>
    bool HasPlayerSnapshot(PlayerKey key);
    void Clear();
}

public interface ISessionRuntime
{
    SessionRuntimePhase Phase { get; }
    NetworkRunner Runner { get; }
    RunnerCallbackHub Callbacks { get; }
    LobbyPlayerRoster PlayerRoster { get; }
    ISceneTransitionStateService TransitionState { get; }
    LobbySessionRuntime LobbySession { get; }

    event Action<SessionRuntimePhase> PhaseChanged;
    event Action<LobbySessionRuntime> LobbySessionChanged;

    /// <summary>
    /// [로비 시작 안내] 이 세션에서 처음 부르면 true를 돌려주고, 이후로는 false를 돌려줍니다.
    /// 로비 씬은 InGame에서 돌아올 때도 새로 로드되므로, 세션마다 로비 첫 입장에만 컴퓨터 ReadMe를 띄우는 데 씁니다.
    /// </summary>
    bool TryClaimLobbyIntro();
}

public interface ISessionCoordinator
{
    SessionLifecycleState State { get; }
    bool IsBusy { get; }
    bool IsMatchInProgress { get; }
    string CurrentRoomCode { get; }
    ISessionRuntime CurrentRuntime { get; }

    event Action<IReadOnlyList<SessionInfo>> PublicSessionsUpdated;
    event Action<ISessionRuntime> CurrentRuntimeChanged;
    event Action SessionEnded;

    /// <summary>
    /// [호스트 승계] Host가 떠나 새 Host로 넘어가기 시작할 때 발생합니다. "호스트 변경 중" 안내를 켤 때 씁니다.
    /// </summary>
    event Action HostMigrationStarted;

    /// <summary>
    /// [호스트 승계] 새 Host 기준으로 세션이 다시 이어졌으면 true, 실패해 세션이 끝났으면 false로 발생합니다.
    /// </summary>
    event Action<bool> HostMigrationFinished;

    /// <summary>
    /// 예기치 않게 끝난 세션의 이유를 한 번 꺼냅니다. 꺼낸 뒤에는 None으로 돌아갑니다.
    /// </summary>
    SessionEndNotice ConsumeEndNotice();

    /// <summary>
    /// [재접속] 연결이 끊겨 끝난 Client 세션의 재참가 정보를 한 번 꺼냅니다. 꺼낸 뒤에는 비워집니다.
    /// </summary>
    bool TryTakeRejoinTicket(out SessionRejoinTicket ticket);

    Task<bool> RefreshPublicSessionsAsync();
    Task StopPublicRoomBrowserAsync();
    Task<bool> LeaveSessionAsync();
    bool TrySetMatchInProgress(bool isMatchInProgress);
}

internal interface ISessionConnectionService
{
    Task<SessionStartResult> ConnectSingleAsync();
    Task<SessionStartResult> HostPrivateAsync();
    Task<SessionStartResult> HostPublicAsync(string roomName, string password);
    Task<SessionStartResult> JoinPrivateAsync(string roomCode);
    Task<SessionStartResult> JoinPublicAsync(string roomName, string password);

    /// <summary>
    /// [재접속] 보관한 세션 이름과 비밀번호 해시로 같은 세션에 Client로 다시 참가합니다.
    /// </summary>
    Task<SessionStartResult> RejoinAsync(SessionRejoinTicket ticket);
}

public interface ILobbyEntryService
{
    Task<SessionStartResult> StartSingleAsync();
    Task<SessionStartResult> CreatePrivateAsync();
    Task<SessionStartResult> CreatePublicAsync(string roomName, string password);
    Task<SessionStartResult> JoinPrivateAsync(string roomCode);
    Task<SessionStartResult> JoinPublicAsync(string roomName, string password);

    /// <summary>
    /// [재접속] 연결이 끊긴 세션에 같은 플레이어 키로 다시 참가하고, Host가 있는 씬으로 들어갑니다.
    /// </summary>
    Task<SessionStartResult> RejoinAsync(SessionRejoinTicket ticket);
}

public readonly struct RegisteredPlayer
{
    public RegisteredPlayer(PlayerRef player, NetworkObject playerObject)
    {
        Player = player;
        PlayerObject = playerObject;
    }

    public PlayerRef Player { get; }
    public NetworkObject PlayerObject { get; }
}

public interface IPlayerRegistry
{
    event Action<RegisteredPlayer> PlayerRegistered;
    event Action<RegisteredPlayer> PlayerUnregistered;
    IEnumerable<RegisteredPlayer> Players { get; }
    bool TryGet(PlayerRef player, out NetworkObject playerObject);
    bool TryGet(NetworkObject playerObject, out PlayerRef player);
    bool Register(PlayerRef player, NetworkObject playerObject);
    bool Unregister(PlayerRef player, NetworkObject playerObject = null);
    bool Unregister(NetworkObject playerObject);
    void Clear();
}

public readonly struct PersistentServices
{
    public PersistentServices(
        ISessionCoordinator session,
        ISceneFlowService sceneFlow,
        IPlayerRegistry players,
        ILobbyEntryService lobbyEntry,
        ISessionReconnectService reconnect)
    {
        Session = session;
        SceneFlow = sceneFlow;
        Players = players;
        LobbyEntry = lobbyEntry;
        Reconnect = reconnect;
    }

    public ISessionCoordinator Session { get; }
    public ISceneFlowService SceneFlow { get; }
    public IPlayerRegistry Players { get; }
    public ILobbyEntryService LobbyEntry { get; }

    /// <summary>
    /// [재접속] 연결이 끊긴 Client의 자동·수동 재참가를 담당합니다.
    /// </summary>
    public ISessionReconnectService Reconnect { get; }
}

public interface ISceneInstaller
{
    void Install(PersistentServices services);
}

public static class SessionInfoUtility
{
    public static bool HasPassword(SessionInfo session)
    {
        return session != null &&
               session.Properties.TryGetValue(
                   SessionPropertyKeys.HasPassword,
                   out SessionProperty property) &&
               (bool)property;
    }
}
