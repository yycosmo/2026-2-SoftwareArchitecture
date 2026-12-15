using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.Scripting.APIUpdating;

/// <summary>
/// Persistent service와 InGame 씬의 시스템을 연결하고 수명주기를 관리합니다.
/// </summary>
[MovedFrom(true, sourceClassName: "InGameSceneCompositionRoot")]
[DisallowMultipleComponent]
public sealed class InGameManager : MonoBehaviour, ISceneInstaller
{
    [Tooltip("플레이어 생성과 제거를 담당하는 씬 서비스입니다.")]
    [SerializeField] private SessionPlayerSpawnManager spawnManager;

    [FormerlySerializedAs("localPlayerBinder")]
    [FormerlySerializedAs("localClient")]
    [Tooltip("로컬 입력과 카메라를 Input Authority Player에 연결합니다.")]
    [SerializeField] private LocalPlayerManager localPlayerManager;

    [Tooltip("플레이어 생존 상태에 따라 일반 플레이 UI 표시를 관리합니다.")]
    [SerializeField] private PlayerUIVisibilityController playerUIVisibilityController;

    [FormerlySerializedAs("playerHudView")]
    [Tooltip("플레이어 상태와 핫바를 표시하는 UI입니다.")]
    [SerializeField] private PlayerHUDUI playerHudUI;

    [FormerlySerializedAs("backpackView")]
    [Tooltip("가방 상태와 슬롯 입력을 처리하는 UI입니다.")]
    [SerializeField] private BackpackUI backpackUI;

    [FormerlySerializedAs("interactionPromptView")]
    [Tooltip("상호작용 안내를 표시하는 UI입니다.")]
    [SerializeField] private InteractionPromptUI interactionPromptUI;

    [Tooltip("화면 오른쪽 아래에 지금 쓸 수 있는 조작을 표시하는 UI입니다.")]
    [SerializeField] private ControlGuideUI controlGuideUI;

    [Tooltip("화면 중앙 조준점을 표시하는 UI입니다. 연결하지 않으면 조준점 없이 진행합니다.")]
    [SerializeField] private CrosshairUI crosshairUI;

    [FormerlySerializedAs("pauseMenuView")]
    [Tooltip("세션 Pause 메뉴를 처리하는 UI입니다.")]
    [SerializeField] private PauseMenuUI pauseMenuUI;

    [Header("권위 있는 인게임 상태")]
    [FormerlySerializedAs("matchEndSystem")]
    [Tooltip("매치 결과와 로비 복귀 시점을 복제하는 상태입니다.")]
    [SerializeField] private InGameMatchState matchState;

    [Tooltip("낮밤 시간과 위험도를 복제하는 상태입니다.")]
    [SerializeField] private InGameClockState clockState;

    [Tooltip("밤 진행도에 따라 씬의 촛불을 영구 소등합니다.")]
    [FormerlySerializedAs("candleOutageController")]
    [SerializeField] private LightFixtureOutageController lightFixtureOutageController;

    [Header("Application")]
    [Tooltip("매치 종료 후 Scene Authority의 로비 전환을 실행합니다.")]
    [SerializeField] private InGameFlowCoordinator flowCoordinator;

    [Tooltip("탑승과 출발을 복제하는 인게임 차량 상태입니다.")]
    [SerializeField] private VehicleBoardingState escapeVehicle;

    [Header("UI")]
    [FormerlySerializedAs("rewardView")]
    [SerializeField] private RewardUI rewardUI;

    [FormerlySerializedAs("spectatorView")]
    [SerializeField] private SpectatorUI spectatorUI;

    [Tooltip("[사망 화면] 죽어 있고 아군을 관전하지 않는 동안 You Died·All Dead 사망 화면을 켜는 UI입니다.")]
    [SerializeField] private DeathScreenUI deathScreenUI;

    [FormerlySerializedAs("matchResultView")]
    [SerializeField] private MatchResultUI matchResultUI;

    [FormerlySerializedAs("lightingPresenter")]
    [SerializeField] private LightingController lightingController;

    [Tooltip("낮밤 시간에 따라 저택 창문 광원을 갱신합니다.")]
    [SerializeField] private WindowLightingController windowLightingController;

    [Tooltip("[의뢰] InGameManager가 로비 세션의 의뢰 상태를 연결해 진행 중인 의뢰와 수집 여부를 보여 줄 미션 창 UI입니다. 연결하지 않으면 의뢰 표시 없이 진행합니다.")]
    [SerializeField] private RequestMissionUI requestMissionUI;

    private SessionSceneScope sessionScope;
    private ISessionRuntime activeRuntime;
    // [의뢰] InGame에 있는 동안 수집 추적을 켜 둔 의뢰 상태입니다.
    private LobbyRequestBoard boundRequests;
    private InGameEscapeCoordinator escapeCoordinator;
    private InGameRewardService rewardService;
    private SpectatorController spectatorController;
    private SpectatorHUDController spectatorHud;
    private ILocalCameraPort boundCamera;
    private PersistentServices services;

    public void Install(PersistentServices persistentServices)
    {
        services = persistentServices;
        sessionScope = new SessionSceneScope(
            this,
            spawnManager,
            localPlayerManager);
        if (!HasRequiredReferences())
        {
            FailInstallation("씬 Manager 연결이 완전하지 않습니다.");
            return;
        }

        lightingController.BindClock(clockState);
        windowLightingController.BindClock(clockState);
        lightFixtureOutageController.Bind(clockState);
        rewardService = new InGameRewardService();
        escapeCoordinator = new InGameEscapeCoordinator(
            escapeVehicle,
            matchState,
            rewardService,
            services.Players);
        localPlayerManager.ContextBound += HandleContextBound;
        localPlayerManager.ContextUnbinding += HandleContextUnbinding;
        sessionScope.RuntimeBound += HandleRuntimeBound;
        sessionScope.RuntimeUnbound += HandleRuntimeUnbound;
        if (!sessionScope.Begin(services))
        {
            FailInstallation(
                "세션 Runtime이 없거나 InGame scene scope를 시작하지 못했습니다.");
        }
    }

    private void Start()
    {
        if (sessionScope == null || !sessionScope.Installed)
        {
            FailInstallation(
                "Bootstrap 씬을 거치지 않은 직접 실행은 지원하지 않습니다.");
        }
    }

    private void Update()
    {
        spectatorController?.Tick(Time.deltaTime);
    }

    private void OnDisable()
    {
        DisposeManager();
    }

    private void HandleContextBound(LocalPlayerContext context)
    {
        UnbindLocalPlayerUI();

        playerHudUI.Bind(context);
        backpackUI.Bind(context);
        interactionPromptUI.Bind(context);
        controlGuideUI.Bind(context);
        if (crosshairUI != null)
        {
            crosshairUI.Bind(context);
        }

        pauseMenuUI.Bind(context);
        playerUIVisibilityController.Bind(context);
        rewardUI.Bind(rewardService, context);
        matchResultUI.Bind(matchState, context);

        spectatorController = new SpectatorController(context, matchState);
        spectatorUI.Bind(spectatorController);
        deathScreenUI.Bind(context.StatusReadModel, spectatorController);
        spectatorHud = new SpectatorHUDController(
            context,
            spectatorController,
            playerHudUI,
            playerUIVisibilityController);

        boundCamera = context.Camera;
        lightingController.BindLocalCamera(boundCamera);
    }

    private void HandleContextUnbinding(LocalPlayerContext context)
    {
        UnbindLocalPlayerUI();
    }

    private void HandleRuntimeBound(ISessionRuntime runtime)
    {
        flowCoordinator.Bind(
            matchState,
            services.Session,
            services.SceneFlow,
            runtime);

        // [의뢰] 의뢰는 세션 전역 로비 세션에 있으므로 InGame에서도 로비 세션 변경을 받아 연결합니다.
        UnbindRuntimeRequests();
        activeRuntime = runtime;
        activeRuntime.LobbySessionChanged += HandleLobbySessionChanged;
        HandleLobbySessionChanged(activeRuntime.LobbySession);
    }

    private void HandleRuntimeUnbound(ISessionRuntime runtime)
    {
        flowCoordinator.Unbind();
        if (runtime == activeRuntime)
        {
            UnbindRuntimeRequests();
        }
    }

    private void HandleLobbySessionChanged(LobbySessionRuntime lobbySession)
    {
        BindRequests(lobbySession.IsReady ? lobbySession.Requests : null);
    }

    /// <summary>
    /// [의뢰] 미션 창에 의뢰 상태를 연결하고 탐험을 시작합니다. 탐험이 시작되면 납품 완료한 의뢰가 사라지고,
    /// InGame에 있는 동안 플레이어 손·가방과 탈출 차 트렁크의 수집 체크를 켭니다.
    /// null이면 연결을 끊고 수집 체크를 끕니다. 의뢰 상태 변경은 State Authority에서만 동작합니다.
    /// </summary>
    private void BindRequests(LobbyRequestBoard requests)
    {
        if (boundRequests != requests)
        {
            if (boundRequests != null)
            {
                boundRequests.EndExpedition();
            }

            boundRequests = requests;
            if (boundRequests != null)
            {
                VehicleTrunk trunk = escapeVehicle != null ? escapeVehicle.GetComponent<VehicleTrunk>() : null;
                boundRequests.BeginExpedition(trunk);
            }
        }

        if (requestMissionUI != null)
        {
            requestMissionUI.Bind(boundRequests);
        }
    }

    private void UnbindRuntimeRequests()
    {
        if (activeRuntime != null)
        {
            activeRuntime.LobbySessionChanged -= HandleLobbySessionChanged;
            activeRuntime = null;
        }

        BindRequests(null);
    }

    // 씬 해제 때는 연결된 UI·조명이 이 Manager보다 먼저 파괴될 수 있습니다.
    // ?.는 Unity 오브젝트의 파괴 여부를 거르지 못하므로 이 클래스는 != null로 확인합니다.
    // 파괴된 UI는 자기 OnDestroy에서 이미 연결을 해제했습니다.
    private void UnbindLocalPlayerUI()
    {
        if (boundCamera != null)
        {
            if (lightingController != null)
            {
                lightingController.UnbindLocalCamera(boundCamera);
            }

            boundCamera = null;
        }

        if (spectatorUI != null)
        {
            spectatorUI.Unbind();
        }

        if (deathScreenUI != null)
        {
            deathScreenUI.Unbind();
        }

        // 관전 컨트롤러가 정리되며 알리는 관전 종료로 해제 중인 HUD를 다시 연결하지 않도록 먼저 풉니다.
        spectatorHud?.Dispose();
        spectatorHud = null;
        spectatorController?.Dispose();
        spectatorController = null;

        if (matchResultUI != null)
        {
            matchResultUI.Unbind();
        }

        if (rewardUI != null)
        {
            rewardUI.Unbind();
        }

        if (pauseMenuUI != null)
        {
            pauseMenuUI.Unbind();
        }

        if (crosshairUI != null)
        {
            crosshairUI.Unbind();
        }

        if (interactionPromptUI != null)
        {
            interactionPromptUI.Unbind();
        }

        if (controlGuideUI != null)
        {
            controlGuideUI.Unbind();
        }

        if (backpackUI != null)
        {
            backpackUI.Unbind();
        }

        if (playerHudUI != null)
        {
            playerHudUI.Unbind();
        }

        if (playerUIVisibilityController != null)
        {
            playerUIVisibilityController.Unbind();
        }
    }

    private bool HasRequiredReferences()
    {
        return sessionScope != null &&
               sessionScope.HasRequiredReferences &&
               playerUIVisibilityController != null &&
               playerUIVisibilityController.HasRequiredReferences &&
               playerHudUI != null &&
               playerHudUI.HasRequiredReferences &&
               backpackUI != null &&
               backpackUI.HasRequiredReferences &&
               interactionPromptUI != null &&
               interactionPromptUI.HasRequiredReferences &&
               controlGuideUI != null &&
               controlGuideUI.HasRequiredReferences &&
               pauseMenuUI != null &&
               pauseMenuUI.HasRequiredReferences &&
               matchState != null &&
               clockState != null &&
               clockState.HasRequiredReferences &&
               lightFixtureOutageController != null &&
               flowCoordinator != null &&
               escapeVehicle != null &&
               rewardUI != null &&
               rewardUI.HasRequiredReferences &&
               spectatorUI != null &&
               spectatorUI.HasRequiredReferences &&
               deathScreenUI != null &&
               deathScreenUI.HasRequiredReferences &&
               matchResultUI != null &&
               lightingController != null &&
               lightingController.HasRequiredReferences &&
               windowLightingController != null &&
               windowLightingController.HasRequiredReferences;
    }

    private void DisposeManager()
    {
        UnbindLocalPlayerUI();
        escapeCoordinator?.Dispose();
        escapeCoordinator = null;
        rewardService = null;

        if (localPlayerManager != null)
        {
            localPlayerManager.ContextBound -= HandleContextBound;
            localPlayerManager.ContextUnbinding -= HandleContextUnbinding;
        }

        if (sessionScope != null)
        {
            sessionScope.Dispose();
            sessionScope.RuntimeBound -= HandleRuntimeBound;
            sessionScope.RuntimeUnbound -= HandleRuntimeUnbound;
        }

        if (flowCoordinator != null)
        {
            flowCoordinator.Unbind();
        }

        UnbindRuntimeRequests();
        if (lightFixtureOutageController != null)
        {
            lightFixtureOutageController.Unbind();
        }

        if (windowLightingController != null)
        {
            windowLightingController.UnbindClock();
        }

        if (lightingController != null)
        {
            lightingController.UnbindClock();
        }

        services = default;
    }

    private void FailInstallation(string reason)
    {
        Debug.LogError($"{nameof(InGameManager)}: {reason}", this);
        DisposeManager();
        sessionScope?.Disable();
        enabled = false;
    }
}
