using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fusion;
using UnityEngine;

/// <summary>
/// Fusion NetworkRunner를 생성하고 싱글·비공개·공개 세션의 생성과 참가를 처리합니다.
/// Host가 이탈하거나 Client의 연결이 끊기면 세션이 끝나고 해당 플레이어는 메인 메뉴로 돌아갑니다.
/// [재접속] Client의 연결이 끊긴 경우에는 다시 참가할 세션 정보(SessionRejoinTicket)를 남겨, SessionReconnectService가 같은 세션에 다시 붙습니다.
/// 모든 접속 토큰에는 이 기기의 플레이어 키를 실어, Host가 돌아온 플레이어에게 기존 아바타를 돌려줄 수 있게 합니다.
/// </summary>
public sealed class SessionCoordinator : MonoBehaviour, ISessionCoordinator
{
    public SessionLifecycleState State { get; private set; } = SessionLifecycleState.Idle;
    public bool IsBusy => State == SessionLifecycleState.Browsing ||
                          State == SessionLifecycleState.Starting ||
                          State == SessionLifecycleState.Leaving ||
                          State == SessionLifecycleState.Migrating;
    public bool IsMatchInProgress { get; private set; }
    public string CurrentRoomCode { get; private set; } = string.Empty;
    public ISessionRuntime CurrentRuntime => currentRuntime;

    [Header("씬 전환 상태")]
    [Tooltip("씬 사이에서 복원할 아이템 ID와 네트워크 프리팹 카탈로그입니다.")]
    [SerializeField] private ItemPersistenceCatalog itemPersistenceCatalog;

    [Header("로비 세션 상태")]
    [Tooltip("세션 전체에서 공동 자금과 목적지를 복제할 Fusion 네트워크 프리팹입니다.")]
    [SerializeField] private NetworkObject lobbySessionPrefab;

    public event Action<IReadOnlyList<SessionInfo>> PublicSessionsUpdated;
    public event Action<ISessionRuntime> CurrentRuntimeChanged;

    /// <summary>
    /// 애플리케이션 종료 이외의 이유로 현재 게임 세션 Runner가 종료되었을 때 발생합니다.
    /// </summary>
    public event Action SessionEnded;

    public event Action HostMigrationStarted;
    public event Action<bool> HostMigrationFinished;

    private NetworkRunner publicRoomBrowserRunner;
    private RunnerCallbackHub publicRoomBrowserHub;
    private int publicRoomBrowserGeneration;
    private bool isVisibleInLobby;
    private bool isApplicationExitRequested;
    private Transform runnerRoot;
    private IPlayerRegistry playerRegistry;
    private SessionRuntime currentRuntime;
    private ISessionConnectionService connectionService;
    // 예기치 않게 끝난 세션의 이유입니다. 메인 메뉴가 한 번 꺼내 안내로 보여 줍니다.
    private SessionEndNotice pendingEndNotice;

    // [재접속] 지금 참가 중인 Client 세션의 재참가 정보입니다. 세션이 끝나면 비웁니다.
    private SessionRejoinTicket activeRejoinTicket;

    // [재접속] 연결이 끊겨 끝난 Client 세션의 재참가 정보입니다. SessionReconnectService가 한 번 꺼내 씁니다.
    private SessionRejoinTicket pendingRejoinTicket;

    // [호스트 승계] 승계 직전에 복사해 둔 씬 오브젝트 상태입니다. 새 Host가 씬 오브젝트를 다시 등록하면 되돌려 씁니다.
    private SceneNetworkStateCache pendingSceneStates;

    internal ISessionConnectionService ConnectionService =>
        connectionService ??= new SessionConnectionAdapter(this);

    public void Initialize(Transform persistentRoot, IPlayerRegistry players)
    {
        if (runnerRoot != null)
        {
            return;
        }

        runnerRoot = persistentRoot;
        playerRegistry = players;
        Application.wantsToQuit += HandleApplicationWantsToQuit;
    }

    public bool ValidateConfiguration(out string errorMessage)
    {
        if (itemPersistenceCatalog == null)
        {
            errorMessage = "ItemPersistenceCatalog이 연결되지 않았습니다.";
            return false;
        }

        if (!itemPersistenceCatalog.TryValidateCatalog(out errorMessage))
        {
            return false;
        }

        if (lobbySessionPrefab == null ||
            !lobbySessionPrefab.TryGetComponent<LobbySessionState>(out _) ||
            !lobbySessionPrefab.TryGetComponent(
                out LobbySessionGateway gateway))
        {
            errorMessage =
                "LobbySessionPrefab에 NetworkObject, LobbySessionState, LobbySessionGateway 구성이 필요합니다.";
            return false;
        }

        return gateway.TryValidateConfiguration(out errorMessage);
    }

    private void OnDestroy()
    {
        Application.wantsToQuit -= HandleApplicationWantsToQuit;

        if (publicRoomBrowserHub != null)
        {
            publicRoomBrowserHub.SessionListUpdated -= HandlePublicSessionsUpdated;
            if (publicRoomBrowserRunner != null)
            {
                publicRoomBrowserRunner.RemoveCallbacks(publicRoomBrowserHub);
            }
        }

        if (currentRuntime != null)
        {
            RemoveRunnerCallbacks(
                currentRuntime.Runner,
                currentRuntime.Callbacks);
            currentRuntime.End();
        }

        // 서비스가 제거되면 Coordinator가 소유한 Runner 객체도 함께 정리합니다.
        if (publicRoomBrowserRunner != null)
        {
            Destroy(publicRoomBrowserRunner.gameObject);
        }

        if (currentRuntime?.Runner != null)
        {
            Destroy(currentRuntime.Runner.gameObject);
        }
    }

    private bool HandleApplicationWantsToQuit()
    {
        isApplicationExitRequested = true;
        return true;
    }

    /// <summary>
    /// Fusion ClientServer 로비에 접속하여 공개 세션 목록 수신을 시작합니다.
    /// </summary>
    public async Task<bool> RefreshPublicSessionsAsync()
    {
        if (State != SessionLifecycleState.Idle ||
            currentRuntime != null ||
            runnerRoot == null ||
            playerRegistry == null)
        {
            return false;
        }

        int requestGeneration = ++publicRoomBrowserGeneration;
        State = SessionLifecycleState.Browsing;

        try
        {
            await StopPublicRoomBrowserInternalAsync();

            if (requestGeneration != publicRoomBrowserGeneration)
            {
                return false;
            }

            GameObject browserObject = new GameObject("PublicRoomBrowserRunner");
            NetworkRunner browserRunner = browserObject.AddComponent<NetworkRunner>();
            RunnerCallbackHub browserHub = browserObject.AddComponent<RunnerCallbackHub>();
            browserObject.AddComponent<SessionRunnerContext>()
                .Initialize(browserHub, playerRegistry);
            browserHub.SessionListUpdated += HandlePublicSessionsUpdated;
            browserRunner.AddCallbacks(browserHub);

            publicRoomBrowserRunner = browserRunner;
            publicRoomBrowserHub = browserHub;

            StartGameResult result = await browserRunner.JoinSessionLobby(SessionLobby.ClientServer);
            if (requestGeneration != publicRoomBrowserGeneration ||
                browserRunner != publicRoomBrowserRunner ||
                !result.Ok)
            {
                if (browserRunner == publicRoomBrowserRunner)
                {
                    await StopPublicRoomBrowserInternalAsync();
                }
                return false;
            }

            return true;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
            if (requestGeneration == publicRoomBrowserGeneration)
            {
                await StopPublicRoomBrowserInternalAsync();
            }
            return false;
        }
        finally
        {
            if (requestGeneration == publicRoomBrowserGeneration &&
                State == SessionLifecycleState.Browsing)
            {
                State = SessionLifecycleState.Idle;
            }
        }
    }

    /// <summary>
    /// 공개 방 목록 조회에 사용한 Fusion Runner의 연결과 객체를 정리합니다.
    /// </summary>
    public async Task StopPublicRoomBrowserAsync()
    {
        publicRoomBrowserGeneration++;
        if (State == SessionLifecycleState.Browsing)
        {
            State = SessionLifecycleState.Idle;
        }

        await StopPublicRoomBrowserInternalAsync();
    }

    private async Task StopPublicRoomBrowserInternalAsync()
    {
        NetworkRunner browserRunner = publicRoomBrowserRunner;
        RunnerCallbackHub browserHub = publicRoomBrowserHub;
        publicRoomBrowserRunner = null;
        publicRoomBrowserHub = null;

        if (browserHub != null)
        {
            browserHub.SessionListUpdated -= HandlePublicSessionsUpdated;
            if (browserRunner != null)
            {
                browserRunner.RemoveCallbacks(browserHub);
            }
        }

        if (browserRunner == null)
        {
            return;
        }

        try
        {
            await browserRunner.Shutdown();
        }
        catch (Exception exception)
        {
            // 이미 종료 중인 Runner여도 객체 정리까지 이어질 수 있도록 예외만 기록합니다.
            Debug.LogException(exception, this);
        }

        if (browserRunner != null)
        {
            Destroy(browserRunner.gameObject);
        }
    }

    /// <summary>
    /// 현재 게임 세션을 종료하고 Runner 참조와 세션 정보를 정리합니다.
    /// </summary>
    public async Task<bool> LeaveSessionAsync()
    {
        if (State != SessionLifecycleState.Active &&
            State != SessionLifecycleState.Starting)
        {
            return currentRuntime == null &&
                   State == SessionLifecycleState.Idle;
        }

        SessionRuntime activeRuntime = currentRuntime;
        if (activeRuntime == null)
        {
            return true;
        }

        State = SessionLifecycleState.Leaving;
        activeRuntime.MarkStopping();

        try
        {
            await activeRuntime.Runner.Shutdown();

            // Shutdown 콜백을 받지 못한 비정상 종료에도 세션 참조가 남지 않게 정리합니다.
            EndSessionIfCurrent(activeRuntime.Runner);
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
            EndSessionIfCurrent(activeRuntime.Runner);
            return false;
        }
        finally
        {
            if (State == SessionLifecycleState.Leaving)
            {
                State = currentRuntime == null
                    ? SessionLifecycleState.Idle
                    : SessionLifecycleState.Active;
            }
        }
    }

    /// <summary>
    /// 무작위 6자리 코드를 사용하는 비공개 Host 세션을 생성합니다.
    /// </summary>
    internal Task<SessionStartResult> HostPrivateAsync()
    {
        string roomCode = RoomCodeUtility.Generate();
        return StartSessionAsync(
            new SessionRuntimeConfig(GameMode.Host, roomCode, false, null));
    }

    /// <summary>
    /// 사용자가 지정한 이름과 선택 비밀번호로 검색 가능한 공개 Host 세션을 생성합니다.
    /// </summary>
    internal Task<SessionStartResult> HostPublicAsync(
        string roomName,
        string password)
    {
        string normalizedRoomName = roomName != null ? roomName.Trim() : string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedRoomName))
        {
            return Task.FromResult(SessionStartResult.Failure("방 이름을 입력해야 합니다."));
        }

        // 원문 비밀번호를 저장하지 않고 비교용 해시만 Host 메모리와 접속 토큰에 유지합니다.
        byte[] passwordHash = SessionConnectionToken.CreatePasswordHash(password);
        return StartSessionAsync(
            new SessionRuntimeConfig(GameMode.Host, normalizedRoomName, true, passwordHash));
    }

    /// <summary>
    /// 외부 참가를 허용하지 않는 싱글 플레이 Runner와 1인 로스터를 준비합니다.
    /// </summary>
    internal Task<SessionStartResult> ConnectSingleAsync()
    {
        return StartSessionAsync(
            new SessionRuntimeConfig(GameMode.Single, string.Empty, false, null));
    }

    /// <summary>
    /// 6자리 방 코드에 해당하는 비공개 세션에 참가합니다.
    /// </summary>
    internal Task<SessionStartResult> JoinPrivateAsync(string roomCode)
    {
        string normalizedRoomCode = RoomCodeUtility.Normalize(roomCode);
        if (!RoomCodeUtility.IsValid(normalizedRoomCode))
        {
            return Task.FromResult(SessionStartResult.Failure("룸 코드는 숫자 6자리여야 합니다."));
        }

        return StartSessionAsync(
            new SessionRuntimeConfig(GameMode.Client, normalizedRoomCode, false, null));
    }

    /// <summary>
    /// 공개 방 이름과 비밀번호를 접속 토큰으로 전달해 해당 세션 참가를 요청합니다.
    /// </summary>
    internal Task<SessionStartResult> JoinPublicAsync(
        string roomName,
        string password)
    {
        string normalizedRoomName = roomName != null ? roomName.Trim() : string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedRoomName))
        {
            return Task.FromResult(SessionStartResult.Failure("방 이름을 입력해야 합니다."));
        }

        byte[] passwordHash = SessionConnectionToken.CreatePasswordHash(password);
        return StartSessionAsync(
            new SessionRuntimeConfig(GameMode.Client, normalizedRoomName, true, passwordHash));
    }

    /// <summary>
    /// [재접속] 연결이 끊긴 세션에 같은 이름과 비밀번호 해시로 Client 참가를 다시 요청합니다.
    /// 접속 토큰에 같은 플레이어 키가 실리므로 Host가 기존 아바타를 돌려줍니다.
    /// </summary>
    internal Task<SessionStartResult> RejoinAsync(SessionRejoinTicket ticket)
    {
        if (!ticket.IsValid)
        {
            return Task.FromResult(SessionStartResult.Failure("다시 참가할 세션 정보가 없습니다."));
        }

        return StartSessionAsync(
            new SessionRuntimeConfig(
                GameMode.Client,
                ticket.SessionName,
                ticket.IsPublicSession,
                ticket.PasswordHash));
    }

    /// <summary>
    /// [재접속] 연결이 끊겨 끝난 Client 세션의 재참가 정보를 한 번 꺼냅니다.
    /// </summary>
    public bool TryTakeRejoinTicket(out SessionRejoinTicket ticket)
    {
        ticket = pendingRejoinTicket;
        pendingRejoinTicket = default;
        return ticket.IsValid;
    }

    /// <summary>
    /// 지정한 접속 설정으로 Fusion Runner를 시작합니다.
    /// </summary>
    private async Task<SessionStartResult> StartSessionAsync(SessionRuntimeConfig config)
    {
        if (State != SessionLifecycleState.Idle)
        {
            return SessionStartResult.Failure("세션 연결을 처리하고 있습니다.");
        }

        if (currentRuntime != null)
        {
            return SessionStartResult.Failure("이미 세션에 연결되어 있습니다.");
        }

        State = SessionLifecycleState.Starting;

        // 실제 세션을 시작하기 전에 목록 조회 전용 Photon 연결을 종료합니다.
        await StopPublicRoomBrowserAsync();

        if (runnerRoot == null || playerRegistry == null)
        {
            State = SessionLifecycleState.Idle;
            return SessionStartResult.Failure("영구 서비스가 초기화되지 않았습니다.");
        }

        SessionRuntime runtime = CreateRuntime(
            config,
            out GameObject runnerObject,
            out NetworkSceneManagerDefault sceneManager);
        RegisterRuntime(
            runtime,
            config.IsSinglePlayer ? string.Empty : config.RoomName,
            !config.IsSinglePlayer && config.IsPublicSession);

        try
        {
            // Host가 만드는 공개 방만 방 목록에 노출되며, Client의 노출 설정은 Fusion이 사용하지 않습니다.
            bool advertisesSession =
                config.GameMode == GameMode.Host && config.IsPublicSession;
            StartGameArgs startGameArgs = new StartGameArgs
            {
                GameMode = config.GameMode,
                SceneManager = sceneManager,
                ObjectProvider = runnerObject.GetComponent<SessionNetworkObjectProvider>(),
                PlayerCount = config.IsSinglePlayer
                    ? SessionRules.MinimumPlayerCount
                    : SessionRules.MaximumPlayerCount,
                IsOpen = !config.IsSinglePlayer,
                IsVisible = advertisesSession,
                EnableClientSessionCreation = false,
                // 플레이어 키와 공개 방 비밀번호 해시(없으면 생략)를 접속 토큰으로 보냅니다.
                // Host는 비밀번호를 검증하고, 키로 재접속한 플레이어를 알아봅니다.
                ConnectionToken = SessionConnectionToken.Create(
                    config.PasswordHash,
                    PlayerIdentity.Local),
                // 방 목록에는 비밀번호 원문 대신 설정 여부만 공개합니다.
                SessionProperties = advertisesSession
                    ? CreateSessionProperties(config)
                    : null
            };

            if (!config.IsSinglePlayer)
            {
                startGameArgs.SessionName = config.RoomName;
            }

            NetworkRunner newRunner = runtime.Runner;
            StartGameResult startResult = await newRunner.StartGame(startGameArgs);
            if (!startResult.Ok)
            {
                await CleanupRuntimeAsync(runtime, runnerObject);
                return SessionStartResult.Failure(
                    GetFailureMessage(config.GameMode, startResult),
                    startResult.ShutdownReason);
            }

            if (runtime != currentRuntime ||
                newRunner == null ||
                !newRunner.IsRunning)
            {
                await CleanupRuntimeAsync(runtime, runnerObject);
                return SessionStartResult.Failure(
                    "세션 연결이 완료되기 전에 종료되었습니다.");
            }

            runtime.MarkRunning();
            if (newRunner.IsServer && !TrySpawnLobbySession(newRunner))
            {
                await CleanupRuntimeAsync(runtime, runnerObject);
                return SessionStartResult.Failure(
                    "로비 세션 상태를 생성하지 못했습니다.");
            }

            if (!await runtime.WaitForLobbyReadyAsync() ||
                runtime != currentRuntime ||
                runtime.Phase != SessionRuntimePhase.Running)
            {
                await CleanupRuntimeAsync(runtime, runnerObject);
                return SessionStartResult.Failure(
                    "로비 세션 상태 동기화를 준비하지 못했습니다.");
            }

            State = SessionLifecycleState.Active;

            // [재접속] 멀티플레이 세션이면 끊긴 뒤 같은 세션에 Client로 다시 붙을 수 있습니다.
            // Host가 끊겨도 호스트 승계로 세션이 이어졌다면, 원래 Host도 Client로 돌아와 자기 아바타를 되찾습니다.
            activeRejoinTicket = config.GameMode != GameMode.Single
                ? new SessionRejoinTicket(
                    config.RoomName,
                    config.IsPublicSession,
                    config.PasswordHash)
                : default;

            return SessionStartResult.Success(CurrentRoomCode);
        }
        catch (Exception exception)
        {
            await CleanupRuntimeAsync(runtime, runnerObject);
            Debug.LogException(exception, this);
            return SessionStartResult.Failure("세션 연결 중 오류가 발생했습니다.");
        }
        finally
        {
            if (State == SessionLifecycleState.Starting)
            {
                State = SessionLifecycleState.Idle;
            }
        }
    }

    /// <summary>
    /// 세션 Runner와 함께 생성·종료되는 콜백 허브, 컨텍스트, 로스터, 씬 전환 상태를 한 번에 구성합니다.
    /// </summary>
    private SessionRuntime CreateRuntime(
        SessionRuntimeConfig config,
        out GameObject runnerObject,
        out NetworkSceneManagerDefault sceneManager)
    {
        runnerObject = new GameObject("LobbyNetworkRunner");
        NetworkRunner newRunner = runnerObject.AddComponent<NetworkRunner>();
        RunnerPhysicsConfiguration.Configure3D(newRunner);
        newRunner.ProvideInput = true;
        RunnerCallbackHub callbackHub = runnerObject.AddComponent<RunnerCallbackHub>();
        SessionRunnerContext runnerContext =
            runnerObject.AddComponent<SessionRunnerContext>();
        runnerContext.Initialize(callbackHub, playerRegistry);
        newRunner.AddCallbacks(callbackHub);
        callbackHub.Shutdown += HandleRunnerShutdown;
        callbackHub.PlayerLeft += HandlePlayerLeft;
        callbackHub.SceneLoadStarted += HandleSceneLoadStarted;
        callbackHub.SceneLoadCompleted += HandleSceneLoadCompleted;
        callbackHub.HostMigration += HandleHostMigration;
        sceneManager = runnerObject.AddComponent<NetworkSceneManagerDefault>();

        // [호스트 승계] 승계로 Runner를 바꿀 때 씬 오브젝트를 파괴하지 않도록 세션 전용 공급자를 씁니다(StartGameArgs.ObjectProvider).
        runnerObject.AddComponent<SessionNetworkObjectProvider>();
        SceneTransitionStateService newTransitionStateService =
            new SceneTransitionStateService(
                new FusionPlayerLoadoutTransitionAdapter(
                    newRunner,
                    itemPersistenceCatalog));

        // [재접속] 플레이어 키로 아바타를 다시 연결하는 서비스입니다. 스폰 매니저보다 먼저 PlayerJoined를 구독하도록 여기서 초기화합니다.
        PlayerRebindService rebindService = runnerObject.AddComponent<PlayerRebindService>();
        rebindService.Initialize(newRunner, callbackHub, newTransitionStateService);
        LobbyPlayerRoster newPlayerRoster = runnerObject.AddComponent<LobbyPlayerRoster>();

        // Runner 시작 전에 콜백과 비밀번호 검증 해시를 등록해 첫 접속부터 검증합니다.
        newPlayerRoster.Initialize(
            newRunner,
            this,
            callbackHub,
            rebindService,
            config.PasswordHash);
        return new SessionRuntime(
            newRunner,
            callbackHub,
            runnerContext,
            newPlayerRoster,
            newTransitionStateService,
            config);
    }

    private void RegisterRuntime(
        SessionRuntime runtime,
        string roomCode,
        bool isVisible)
    {
        currentRuntime = runtime;
        CurrentRoomCode = roomCode;
        IsMatchInProgress = false;
        isVisibleInLobby = isVisible;
        NotifyCurrentRuntimeChanged(currentRuntime);
    }

    /// <summary>
    /// Host에서 세션 전역 로비 상태 오브젝트를 생성합니다.
    /// </summary>
    private bool TrySpawnLobbySession(NetworkRunner runner)
    {
        NetworkObject sessionObject = runner.Spawn(
            lobbySessionPrefab,
            Vector3.zero,
            Quaternion.identity,
            PlayerRef.None,
            flags: NetworkSpawnFlags.DontDestroyOnLoad);
        return sessionObject != null;
    }

    /// <summary>
    /// 시작에 실패했거나 더 이상 쓰지 않는 Runtime을 종료하고 Runner 객체를 제거합니다.
    /// </summary>
    private async Task CleanupRuntimeAsync(
        SessionRuntime runtime,
        GameObject runnerObject)
    {
        NetworkRunner runner = runtime.Runner;
        RemoveRunnerCallbacks(runner, runtime.Callbacks);
        runtime.MarkStopping();

        try
        {
            if (runner != null && runner.IsRunning)
            {
                await runner.Shutdown();
            }
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
        finally
        {
            EndRuntime(runtime);
            if (runnerObject != null)
            {
                Destroy(runnerObject);
            }
        }
    }

    /// <summary>
    /// Host가 인게임 진행 여부에 맞춰 신규 참가와 공개 방 노출을 전환합니다.
    /// </summary>
    public bool TrySetMatchInProgress(bool isMatchInProgress)
    {
        NetworkRunner runner = currentRuntime?.Runner;
        if (runner == null ||
            !runner.IsRunning ||
            !runner.IsServer)
        {
            return false;
        }

        if (runner.GameMode == GameMode.Single)
        {
            IsMatchInProgress = isMatchInProgress;
            return true;
        }

        SessionInfo sessionInfo = runner.SessionInfo;
        if (sessionInfo == null || !sessionInfo.IsValid)
        {
            return false;
        }

        // 매치 중에는 목록에서 숨겨 새 플레이어가 찾지 못하게 합니다.
        // [재접속] 방은 열어 둬야 끊긴 플레이어가 이름으로 다시 들어올 수 있습니다.
        // 모르는 플레이어의 접속은 LobbyPlayerRoster가 플레이어 키를 보고 거절합니다.
        sessionInfo.IsOpen = true;
        sessionInfo.IsVisible =
            !isMatchInProgress && isVisibleInLobby;
        IsMatchInProgress = isMatchInProgress;
        return true;
    }

    /// <summary>
    /// 방 목록에 비밀번호 원문 대신 설정 여부만 공개하는 세션 속성을 만듭니다.
    /// </summary>
    private static Dictionary<string, SessionProperty> CreateSessionProperties(
        SessionRuntimeConfig config)
    {
        return new Dictionary<string, SessionProperty>
        {
            { SessionPropertyKeys.HasPassword, config.PasswordHash != null }
        };
    }

    private static string GetFailureMessage(GameMode gameMode, StartGameResult result)
    {
        if (gameMode == GameMode.Single)
        {
            return $"싱글 플레이를 시작하지 못했습니다. ({result.ShutdownReason})";
        }

        if (gameMode == GameMode.Client)
        {
            return $"세션에 참가하지 못했습니다. 방 이름 또는 비밀번호를 확인해주세요. ({result.ShutdownReason})";
        }

        return $"세션을 생성하지 못했습니다. ({result.ShutdownReason})";
    }

    /// <summary>
    /// 브라우저가 받은 최신 공개 세션 목록을 구독 중인 UI에 전달합니다.
    /// </summary>
    private void HandlePublicSessionsUpdated(
        NetworkRunner networkRunner,
        IReadOnlyList<SessionInfo> sessions)
    {
        if (networkRunner == publicRoomBrowserRunner)
        {
            PublicSessionsUpdated?.Invoke(sessions);
        }
    }

    /// <summary>
    /// Fusion이 현재 세션 Runner의 종료를 알리면 세션 상태를 비우고, 애플리케이션 종료 중이 아니면 UI에 알립니다.
    /// Host와의 연결이 끊긴 Client도 Fusion이 Runner를 종료하므로 이 경로로 세션이 끝납니다.
    /// </summary>
    private void HandleRunnerShutdown(
        NetworkRunner networkRunner,
        ShutdownReason shutdownReason)
    {
        SessionRuntime runtime = currentRuntime;

        // [호스트 승계] 승계 때문에 내려가는 Runner는 세션 종료가 아닙니다. 승계 흐름(HandleHostMigration)이 새 Runner로 이어 갑니다.
        if (shutdownReason == ShutdownReason.HostMigration &&
            runtime != null &&
            networkRunner == runtime.Runner)
        {
            Debug.Log($"{nameof(SessionCoordinator)}: 호스트 승계로 Runner가 내려갑니다. 세션은 유지합니다.", this);
            return;
        }

        if (runtime != null &&
            networkRunner == runtime.Runner &&
            State == SessionLifecycleState.Active)
        {
            // 사용자가 세션을 떠나지 않았는데 Runner가 내려간 경우입니다.
            RecordUnexpectedEnd(runtime.Config, shutdownReason);
        }

        EndSessionIfCurrent(networkRunner);
    }

    /// <summary>
    /// [호스트 승계] Host가 떠나 Photon Cloud가 새 Host를 정했다는 알림을 받으면 승계를 시작합니다.
    /// 세션이 활성 상태일 때만 처리하며, 사용자가 떠나는 중이면 무시합니다.
    /// </summary>
    private void HandleHostMigration(NetworkRunner networkRunner, HostMigrationToken token)
    {
        SessionRuntime runtime = currentRuntime;
        if (runtime == null ||
            networkRunner != runtime.Runner ||
            State != SessionLifecycleState.Active)
        {
            Debug.LogWarning(
                $"{nameof(SessionCoordinator)}: 세션이 활성 상태가 아니어서 호스트 승계 알림을 무시합니다. ({State})",
                this);
            return;
        }

        MigrateAsync(runtime, token);
    }

    /// <summary>
    /// [호스트 승계] 기존 Runner를 끄고, 토큰으로 새 Runner를 시작해 같은 세션을 이어 갑니다.
    /// 1) 기존 Runner의 콜백을 떼고 ShutdownReason.HostMigration으로 종료 → 세션 종료(메인 메뉴) 흐름을 타지 않습니다.
    /// 2) 같은 방 이름·비밀번호·플레이어 키로 새 Runtime을 만들고 StartGame에 승계 토큰을 넘깁니다.
    ///    새 Host가 된 피어에서는 Fusion이 HostMigrationResumer.Resume을 불러 스냅샷의 오브젝트를 되살립니다.
    /// 3) 로비 세션 상태가 준비되면 승계 완료. 실패하면 예전처럼 "Host가 떠남"으로 세션을 끝냅니다.
    /// </summary>
    private async void MigrateAsync(SessionRuntime oldRuntime, HostMigrationToken token)
    {
        // [호스트 승계] 씬을 불러오는 도중에 Host가 떠났다면 스냅샷과 열린 씬이 어긋나므로, 승계하지 않고 예전처럼 세션을 끝냅니다.
        // (정책: 씬 전환 중 이탈은 지원하지 않고 메인 메뉴로 돌아감)
        NetworkRunner transitioningRunner = oldRuntime.Runner;
        if (transitioningRunner != null && transitioningRunner.IsSceneManagerBusy)
        {
            Debug.LogWarning(
                $"{nameof(SessionCoordinator)}: 씬 전환 중에 Host가 떠나 승계하지 않고 세션을 끝냅니다.",
                this);
            pendingEndNotice = SessionEndNotice.HostLeft;
            pendingRejoinTicket = default;
            RemoveRunnerCallbacks(transitioningRunner, oldRuntime.Callbacks);
            try
            {
                if (transitioningRunner.IsRunning)
                {
                    await transitioningRunner.Shutdown();
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }

            EndRuntime(oldRuntime);
            if (transitioningRunner != null)
            {
                Destroy(transitioningRunner.gameObject);
            }

            NotifyHostMigration(false);
            return;
        }

        State = SessionLifecycleState.Migrating;
        float startedAt = Time.realtimeSinceStartup;
        SessionRuntimeConfig oldConfig = oldRuntime.Config;
        string roomCode = CurrentRoomCode;
        bool wasVisibleInLobby = isVisibleInLobby;
        SessionRejoinTicket rejoinTicket = activeRejoinTicket;
        Debug.Log(
            $"{nameof(SessionCoordinator)}: 호스트 승계를 시작합니다. 이 피어의 새 역할은 {token.GameMode}입니다.",
            this);
        NotifyHostMigration(HostMigrationStarted);

        // 콜백을 먼저 떼어, 기존 Runner의 OnShutdown이 세션 종료로 처리되지 않게 합니다.
        NetworkRunner oldRunner = oldRuntime.Runner;
        RemoveRunnerCallbacks(oldRunner, oldRuntime.Callbacks);

        // 씬은 그대로 열려 있으므로, 씬 오브젝트를 파괴하지 않고 남겨 새 Runner가 같은 씬을 넘겨받으며 다시 등록하게 합니다.
        if (oldRunner != null &&
            oldRunner.TryGetComponent(out SessionNetworkObjectProvider oldProvider))
        {
            oldProvider.KeepSceneObjectsOnShutdown = true;
        }

        // 씬 오브젝트의 최신 상태를 기존 Runner가 꺼지기 전에 복사해 둡니다. 새 Host가 되면 다시 등록된 씬 오브젝트에 되돌려 씁니다.
        pendingSceneStates = token.GameMode == GameMode.Host
            ? SceneNetworkStateCache.Capture(oldRunner)
            : null;
        Debug.Log(
            $"[호스트 승계] 씬 오브젝트 상태 {pendingSceneStates?.Count ?? 0}개를 복사해 두었습니다.",
            this);
        oldRuntime.MarkStopping();
        try
        {
            if (oldRunner != null && oldRunner.IsRunning)
            {
                await oldRunner.Shutdown(true, ShutdownReason.HostMigration);
            }
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }

        ReleaseRuntimeForMigration(oldRuntime);
        if (oldRunner != null)
        {
            Destroy(oldRunner.gameObject);
        }

        SessionRuntimeConfig config = new SessionRuntimeConfig(
            token.GameMode,
            oldConfig.RoomName,
            oldConfig.IsPublicSession,
            oldConfig.PasswordHash);
        SessionRuntime runtime = CreateRuntime(
            config,
            out GameObject runnerObject,
            out NetworkSceneManagerDefault sceneManager);
        RegisterRuntime(runtime, roomCode, wasVisibleInLobby);

        bool isMigrated = false;
        try
        {
            // 방 이름·게임 모드는 승계 토큰에 들어 있어 따로 넘기지 않습니다(피어는 Photon Cloud 연결을 유지한 채 이어 갑니다).
            StartGameArgs startGameArgs = new StartGameArgs
            {
                SceneManager = sceneManager,
                ObjectProvider = runnerObject.GetComponent<SessionNetworkObjectProvider>(),
                HostMigrationToken = token,
                HostMigrationResume = HostMigrationResumer.Resume,
                ConnectionToken = SessionConnectionToken.Create(
                    config.PasswordHash,
                    PlayerIdentity.Local)
            };

            // 승계 스냅샷에는 씬 정보가 실리지 않으므로, 새 Host는 지금 열려 있는 씬을 시작 씬으로 넘깁니다.
            // 씬 매니저가 이 씬을 다시 불러오지 않고 넘겨받아(take over), 남겨 둔 씬 오브젝트를 새 Runner에 다시 등록합니다.
            // Client는 새 Host의 씬 정보를 받아 같은 방식으로 자기 씬을 넘겨받습니다.
            if (token.GameMode == GameMode.Host)
            {
                int activeSceneIndex = UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex;
                if (activeSceneIndex >= 0)
                {
                    NetworkSceneInfo sceneInfo = new NetworkSceneInfo();
                    sceneInfo.AddSceneRef(
                        SceneRef.FromIndex(activeSceneIndex),
                        UnityEngine.SceneManagement.LoadSceneMode.Single,
                        UnityEngine.SceneManagement.LocalPhysicsMode.None,
                        true);
                    startGameArgs.Scene = sceneInfo;
                }
            }

            NetworkRunner newRunner = runtime.Runner;
            StartGameResult startResult = await newRunner.StartGame(startGameArgs);
            if (!startResult.Ok ||
                runtime != currentRuntime ||
                newRunner == null ||
                !newRunner.IsRunning)
            {
                Debug.LogWarning(
                    $"{nameof(SessionCoordinator)}: 승계한 Runner를 시작하지 못했습니다. ({startResult.ShutdownReason})",
                    this);
            }
            else
            {
                runtime.MarkRunning();
                isMigrated =
                    await runtime.WaitForLobbyReadyAsync() &&
                    runtime == currentRuntime &&
                    runtime.Phase == SessionRuntimePhase.Running;

                // 스냅샷이 지금 열린 씬이 아니라 이전 씬에서 찍혔다면(새 씬에 도착한 직후 Host가 떠남) 월드를 맞게 되살릴 수 없으므로 실패로 봅니다.
                if (isMigrated &&
                    newRunner.IsServer &&
                    !IsSnapshotFromActiveScene(out int snapshotSceneIndex, out int activeSceneIndex))
                {
                    Debug.LogWarning(
                        $"{nameof(SessionCoordinator)}: 승계 스냅샷이 다른 씬(빌드 번호 {snapshotSceneIndex})에서 찍혀 지금 씬({activeSceneIndex})을 이어 갈 수 없습니다.",
                        this);
                    isMigrated = false;
                }
            }
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }

        if (!isMigrated)
        {
            // 승계에 실패하면 예전처럼 Host가 떠난 것으로 안내하고 세션을 끝냅니다(메인 메뉴로 돌아감).
            pendingEndNotice = SessionEndNotice.HostLeft;
            pendingRejoinTicket = default;
            Debug.LogWarning($"{nameof(SessionCoordinator)}: 호스트 승계에 실패해 세션을 끝냅니다.", this);
            await CleanupRuntimeAsync(runtime, runnerObject);
            NotifyHostMigration(false);
            return;
        }

        State = SessionLifecycleState.Active;

        // 새 Host가 됐든 Client로 남았든 같은 세션이므로, 나중에 끊기면 같은 정보로 다시 참가합니다.
        activeRejoinTicket = rejoinTicket;

        // 매치 중 여부는 Host 메모리에만 있던 값이라, 새 Host는 지금 씬으로 다시 정합니다.
        if (runtime.Runner.IsServer)
        {
            TrySetMatchInProgress(FindAnyObjectByType<InGameManager>() != null);
        }

        Debug.Log(
            $"{nameof(SessionCoordinator)}: 호스트 승계를 마쳤습니다. ({Time.realtimeSinceStartup - startedAt:0.0}초, 새 역할 {token.GameMode})",
            this);
        LogSceneObjectRegistration(runtime.Runner, "승계 직후");
        EnsureSceneObjectsResumedAsync(runtime);
        NotifyHostMigration(true);
    }

    /// <summary>
    /// [호스트 승계] 되살린 세션 상태에 기록된 "스냅샷을 찍은 씬"이 지금 열린 씬과 같은지 확인합니다. 기록이 없으면(0) 같다고 봅니다.
    /// </summary>
    private static bool IsSnapshotFromActiveScene(out int snapshotSceneIndex, out int activeSceneIndex)
    {
        activeSceneIndex = UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex;
        LobbySessionState sessionState = FindAnyObjectByType<LobbySessionState>();
        snapshotSceneIndex =
            sessionState != null && sessionState.Object != null && sessionState.Object.IsValid
                ? sessionState.ActiveSceneIndex
                : 0;
        return snapshotSceneIndex == 0 || snapshotSceneIndex == activeSceneIndex;
    }

    /// <summary>
    /// [호스트 승계] 세션 종료 알림 없이 기존 Runtime만 정리합니다. 방 정보와 메인 메뉴 안내는 그대로 둡니다.
    /// </summary>
    private void ReleaseRuntimeForMigration(SessionRuntime runtime)
    {
        if (runtime == null || runtime != currentRuntime)
        {
            return;
        }

        runtime.TransitionState?.Clear();
        runtime.End();
        currentRuntime = null;
        playerRegistry?.Clear();
        NotifyCurrentRuntimeChanged(null);
    }

    private void NotifyHostMigration(Action handler)
    {
        try
        {
            handler?.Invoke();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    private void NotifyHostMigration(bool isMigrated)
    {
        try
        {
            HostMigrationFinished?.Invoke(isMigrated);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    /// <summary>
    /// 사용자가 떠나지 않았는데 끝난 세션의 이유를 메인 메뉴 안내용으로 남깁니다.
    /// Client에서 방이 사라졌거나 닫힌 사유로 끝났다면 Host가 떠난 것으로 봅니다.
    /// </summary>
    private void RecordUnexpectedEnd(SessionRuntimeConfig config, ShutdownReason reason)
    {
        bool isRoomGone =
            reason == ShutdownReason.GameNotFound ||
            reason == ShutdownReason.GameClosed ||
            reason == ShutdownReason.DisconnectedByPluginLogic;
        pendingEndNotice = config.GameMode == GameMode.Client && isRoomGone
            ? SessionEndNotice.HostLeft
            : SessionEndNotice.ConnectionLost;

        // [재접속] 방이 사라진 게 아니라 이 피어의 연결만 끊긴 경우에 같은 세션에 다시 붙어 봅니다.
        // Host였다면 남은 플레이어 중 한 명이 승계해 세션이 이어졌을 때만 성공하고, 아니면 재시도가 실패로 끝납니다.
        pendingRejoinTicket =
            config.GameMode != GameMode.Single &&
            pendingEndNotice == SessionEndNotice.ConnectionLost
                ? activeRejoinTicket
                : default;
        Debug.Log(
            $"{nameof(SessionCoordinator)}: 세션이 예기치 않게 끝났습니다. ({config.GameMode}, {reason}) → {pendingEndNotice}",
            this);
    }

    public SessionEndNotice ConsumeEndNotice()
    {
        SessionEndNotice notice = pendingEndNotice;
        pendingEndNotice = SessionEndNotice.None;
        return notice;
    }

    private void HandlePlayerLeft(NetworkRunner networkRunner, PlayerRef player)
    {
        SessionRuntime runtime = currentRuntime;
        if (runtime != null && networkRunner == runtime.Runner)
        {
            runtime.TransitionState?.RemovePlayer(player);
            playerRegistry?.Unregister(player);
        }
    }

    private void HandleSceneLoadStarted(NetworkRunner networkRunner)
    {
        if (currentRuntime != null &&
            networkRunner == currentRuntime.Runner)
        {
            playerRegistry?.Clear();
        }
    }

    /// <summary>
    /// [호스트 승계] 씬 로드가 끝나면 플레이어가 스폰될 시간을 둔 뒤 새 씬 상태로 승계 스냅샷을 바로 올립니다.
    /// 자동 업로드(5초 간격)만 기다리면, 그 사이 Host가 떠났을 때 이전 씬의 스냅샷으로 복원될 수 있기 때문입니다.
    /// </summary>
    private async void HandleSceneLoadCompleted(NetworkRunner networkRunner)
    {
        if (currentRuntime == null ||
            networkRunner != currentRuntime.Runner ||
            !networkRunner.IsServer)
        {
            return;
        }

        // [호스트 승계] 승계한 Runner가 열려 있던 씬을 넘겨받아 씬 오브젝트를 다시 등록했다면, 이제 스냅샷 상태를 덮어씁니다.
        TryRestoreResumedSceneObjects(networkRunner, "씬 로드 완료");
        if (networkRunner.GameMode != GameMode.Host)
        {
            return;
        }

        // [호스트 승계] 다 불러온 씬을 세션 상태에 기록합니다. 이후 스냅샷에 실려, 승계 때 스냅샷이 찍힌 씬을 알려 줍니다.
        LobbySessionState sessionState = FindAnyObjectByType<LobbySessionState>();
        if (sessionState != null &&
            sessionState.Object != null &&
            sessionState.Object.IsValid)
        {
            sessionState.SetActiveSceneIndex(
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
        }

        await Task.Delay(TimeSpan.FromSeconds(2));
        await PushHostMigrationSnapshotAsync(networkRunner, "씬 로드 완료");
    }

    /// <summary>
    /// [호스트 승계] 새 Host에서 아직 씬 오브젝트 복원이 끝나지 않았으면 지금 스냅샷 상태를 덮어쓰고, 복원 완료로 표시합니다.
    /// </summary>
    private void TryRestoreResumedSceneObjects(NetworkRunner runner, string reason)
    {
        if (runner == null ||
            !runner.IsResume ||
            !runner.IsServer ||
            !runner.TryGetComponent(out PlayerRebindService rebindService) ||
            rebindService.IsSceneRestoreCompleted)
        {
            return;
        }

        // Fusion 스냅샷으로 짝이 맞는 씬 오브젝트가 있으면 먼저 덮고, 이어서 승계 직전에 복사해 둔 최신 상태를 되돌려 씁니다.
        System.Text.StringBuilder details = new();
        int snapshotRestoredCount = HostMigrationResumer.RestoreSceneObjects(runner, details);
        int cachedRestoredCount = 0;
        int skippedCount = 0;
        if (pendingSceneStates != null)
        {
            cachedRestoredCount = pendingSceneStates.Restore(runner, out skippedCount);
            pendingSceneStates = null;
        }

        rebindService.MarkSceneRestoreCompleted();
        Debug.Log(
            $"[호스트 승계] 씬 오브젝트 복원({reason}): 스냅샷 {snapshotRestoredCount}개, 직전 상태 {cachedRestoredCount}개(건너뜀 {skippedCount}개)\n{details}",
            this);
    }

    /// <summary>
    /// [호스트 승계] 승계를 마친 뒤 씬 오브젝트가 새 Runner에 다시 등록돼 스냅샷 상태를 받았는지 확인합니다.
    /// 씬을 다시 불러오면(Single) Fusion이 복원한 런타임 오브젝트까지 파괴하므로 여기서 씬을 불러오지는 않습니다.
    /// 잠시 기다려도 복원이 끝나지 않으면 생성기들이 영영 기다리지 않도록 복원 완료로 표시하고 경고를 남깁니다.
    /// </summary>
    private async void EnsureSceneObjectsResumedAsync(SessionRuntime runtime)
    {
        NetworkRunner runner = runtime.Runner;
        float deadline = Time.realtimeSinceStartup + 5f;
        while (Time.realtimeSinceStartup < deadline)
        {
            await Task.Yield();
            if (runtime != currentRuntime || runner == null || !runner.IsRunning)
            {
                return;
            }

            if (runner.IsServer &&
                runner.TryGetComponent(out PlayerRebindService completedService) &&
                completedService.IsSceneRestoreCompleted)
            {
                break;
            }
        }

        LogSceneObjectRegistration(runner, "승계 확인");
        if (!runner.IsServer ||
            !runner.TryGetComponent(out PlayerRebindService rebindService))
        {
            return;
        }

        if (!rebindService.IsSceneRestoreCompleted)
        {
            Debug.LogWarning("[호스트 승계] 씬 로드 완료 알림 없이 시간이 지나 지금 씬 오브젝트 복원을 시도합니다.", this);
            TryRestoreResumedSceneObjects(runner, "시간 초과");
        }
    }

    /// <summary>
    /// [호스트 승계] 진단용: 지금 씬의 NetworkObject 중 Runner에 등록된(유효한) 것과 아닌 것의 수를 남깁니다.
    /// </summary>
    private void LogSceneObjectRegistration(NetworkRunner runner, string label)
    {
        UnityEngine.SceneManagement.Scene activeScene =
            UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        int registered = 0;
        int detached = 0;
        foreach (NetworkObject networkObject in FindObjectsByType<NetworkObject>(
                     FindObjectsInactive.Include,
                     FindObjectsSortMode.None))
        {
            if (networkObject.gameObject.scene != activeScene)
            {
                continue;
            }

            if (networkObject.IsValid)
            {
                registered++;
            }
            else
            {
                detached++;
            }
        }

        bool hasSceneInfo = runner.TryGetSceneInfo(out NetworkSceneInfo sceneInfo);
        Debug.Log(
            $"[호스트 승계] {label}: 씬 '{activeScene.name}' NetworkObject 등록 {registered}개, 미등록 {detached}개, 씬 정보 {(hasSceneInfo ? sceneInfo.ToString() : "없음")}",
            this);
    }

    /// <summary>
    /// [호스트 승계] Host에서 지금 상태로 승계 스냅샷을 Photon Cloud에 올립니다. Host 모드가 아니면 아무것도 하지 않습니다.
    /// </summary>
    internal static async Task PushHostMigrationSnapshotAsync(NetworkRunner runner, string reason)
    {
        if (runner == null ||
            !runner.IsRunning ||
            !runner.IsServer ||
            runner.GameMode != GameMode.Host)
        {
            return;
        }

        try
        {
            bool isPushed = await runner.PushHostMigrationSnapshot();
            Debug.Log($"[호스트 승계] 스냅샷 업로드({reason}): {(isPushed ? "성공" : "실패")}, Tick {runner.Tick}");
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    private void EndSessionIfCurrent(NetworkRunner networkRunner)
    {
        SessionRuntime runtime = currentRuntime;
        if (networkRunner == null ||
            runtime == null ||
            networkRunner != runtime.Runner)
        {
            return;
        }

        RemoveRunnerCallbacks(networkRunner, runtime.Callbacks);
        EndRuntime(runtime);

        // 종료된 Runner가 다음 메뉴까지 남지 않도록 세션과 함께 제거합니다.
        if (networkRunner != null)
        {
            Destroy(networkRunner.gameObject);
        }
    }

    private void EndRuntime(SessionRuntime runtime)
    {
        if (runtime == null || runtime != currentRuntime)
        {
            return;
        }

        runtime.MarkStopping();
        runtime.TransitionState?.Clear();
        runtime.End();
        currentRuntime = null;
        activeRejoinTicket = default;
        CurrentRoomCode = string.Empty;
        IsMatchInProgress = false;
        isVisibleInLobby = false;
        State = SessionLifecycleState.Idle;

        playerRegistry?.Clear();
        NotifyCurrentRuntimeChanged(null);
        NotifySessionEnded();
    }

    private void NotifySessionEnded()
    {
        // 애플리케이션 종료 중에는 씬을 전환하지 않고 세션 정리만 완료합니다.
        if (isApplicationExitRequested)
        {
            return;
        }

        try
        {
            SessionEnded?.Invoke();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    private void NotifyCurrentRuntimeChanged(ISessionRuntime runtime)
    {
        try
        {
            CurrentRuntimeChanged?.Invoke(runtime);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    private void RemoveRunnerCallbacks(
        NetworkRunner networkRunner,
        RunnerCallbackHub callbackHub)
    {
        if (callbackHub == null)
        {
            return;
        }

        callbackHub.Shutdown -= HandleRunnerShutdown;
        callbackHub.PlayerLeft -= HandlePlayerLeft;
        callbackHub.SceneLoadStarted -= HandleSceneLoadStarted;
        callbackHub.SceneLoadCompleted -= HandleSceneLoadCompleted;
        callbackHub.HostMigration -= HandleHostMigration;
        if (networkRunner != null)
        {
            networkRunner.RemoveCallbacks(callbackHub);
        }
    }

    private sealed class SessionConnectionAdapter : ISessionConnectionService
    {
        private readonly SessionCoordinator coordinator;

        public SessionConnectionAdapter(SessionCoordinator coordinator)
        {
            this.coordinator = coordinator;
        }

        public Task<SessionStartResult> ConnectSingleAsync() =>
            coordinator.ConnectSingleAsync();

        public Task<SessionStartResult> HostPrivateAsync() =>
            coordinator.HostPrivateAsync();

        public Task<SessionStartResult> HostPublicAsync(
            string roomName,
            string password) =>
            coordinator.HostPublicAsync(roomName, password);

        public Task<SessionStartResult> JoinPrivateAsync(string roomCode) =>
            coordinator.JoinPrivateAsync(roomCode);

        public Task<SessionStartResult> JoinPublicAsync(
            string roomName,
            string password) =>
            coordinator.JoinPublicAsync(roomName, password);

        public Task<SessionStartResult> RejoinAsync(SessionRejoinTicket ticket) =>
            coordinator.RejoinAsync(ticket);
    }
}
