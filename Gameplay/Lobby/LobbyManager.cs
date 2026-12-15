using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.Scripting.APIUpdating;

/// <summary>
/// Persistent service와 Lobby 씬의 시스템을 연결하고 수명주기를 관리합니다.
/// </summary>
[MovedFrom(true, sourceClassName: "LobbySceneCompositionRoot")]
[DisallowMultipleComponent]
public sealed class LobbyManager : MonoBehaviour, ISceneInstaller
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

    [FormerlySerializedAs("mapView")]
    [Tooltip("로비 지도 선택 화면과 입력 모드를 관리하는 UI입니다.")]
    [SerializeField] private LobbyMapUI mapUI;

    [Tooltip("로비 월드 버튼 요청을 Application command로 전달합니다.")]
    [SerializeField] private LobbyWorldActionHandler worldActionHandler;

    [Tooltip("로비 차량 출발과 네트워크 씬 전환을 조율합니다.")]
    [SerializeField] private LobbyDepartureCoordinator departureCoordinator;

    [Tooltip("[로비 부활] LobbyManager가 세션 Runner와 플레이어 Registry를 연결해 사망한 플레이어를 되살리게 할 조율자입니다. 로컬 플레이어의 데스캠 표시는 LobbyManager가 만드는 LobbyDeathCameraController가 맡습니다.")]
    [SerializeField] private LobbyRespawnCoordinator respawnCoordinator;

    [Tooltip("[로비 컴퓨터] LobbyManager가 씬의 모니터(LobbyComputerTerminal)와 로컬 플레이어·로비 세션을 연결할 컴퓨터 UI입니다. 일반 플레이 UI(playerUI) 아래에 두지 않습니다. 연결하지 않으면 컴퓨터 없이 진행합니다.")]
    [SerializeField] private LobbyComputerUI computerUI;

    [Tooltip("[의뢰] LobbyManager가 로비 세션의 의뢰 상태를 연결해 진행 중인 의뢰를 보여 줄 미션 창 UI입니다. 연결하지 않으면 의뢰 표시 없이 진행합니다.")]
    [SerializeField] private RequestMissionUI requestMissionUI;

    private SessionSceneScope sessionScope;
    private PersistentServices services;
    private ISessionRuntime activeRuntime;
    // 로컬 플레이어가 연결된 동안만 살아 있는 로비 데스캠 처리입니다.
    private LobbyDeathCameraController deathCameraController;
    // [로비 시작 안내] 로컬 플레이어 UI가 연결되어 있는지입니다. 세션 연결과 순서가 정해져 있지 않아 둘 다 갖춰졌는지 볼 때 씁니다.
    private bool isLocalPlayerBound;

    /// <summary>
    /// 씬에 있으면 사용하고 없으면 관련 기능 없이 진행하는 선택적 참조입니다.
    /// </summary>
    private VehicleBoardingState vehicle;
    private LobbyWorldButton[] worldButtons;

    // [로비 컴퓨터] 씬의 모니터와 마켓 오브젝트입니다. 로비 세션이 준비되면 LobbyMarketGateway에 연결합니다.
    private LobbyComputerTerminal[] computerTerminals;
    private DeliveryDropPoint[] deliveryDropPoints;
    private DeliveryTruckRoute deliveryTruckRoute;
    private ShippingDropZone[] shippingZones;
    private LobbyMarketGateway boundMarket;

    // [의뢰] 이 로비 씬에서 의뢰 생성을 이미 알렸는지 여부입니다. 씬을 새로 불러오면 LobbyManager도 새로 만들어지므로 로비 진입마다 한 번 알립니다.
    private bool hasNotifiedLobbyEntry;

    public void Install(PersistentServices persistentServices)
    {
        services = persistentServices;
        vehicle = FindAnyObjectByType<VehicleBoardingState>();
        worldButtons = FindObjectsByType<LobbyWorldButton>(FindObjectsSortMode.None);
        computerTerminals = FindObjectsByType<LobbyComputerTerminal>(FindObjectsSortMode.None);
        deliveryDropPoints = FindObjectsByType<DeliveryDropPoint>(FindObjectsSortMode.InstanceID);
        deliveryTruckRoute = FindAnyObjectByType<DeliveryTruckRoute>();
        shippingZones = FindObjectsByType<ShippingDropZone>(FindObjectsSortMode.None);
        LogMissingOptionalReferences();

        sessionScope = new SessionSceneScope(
            this,
            spawnManager,
            localPlayerManager);
        if (!HasRequiredReferences())
        {
            FailInstallation("씬 Manager 연결이 완전하지 않습니다.");
            return;
        }

        mapUI.BindCommands(null);
        worldActionHandler.ConfigureButtons(worldButtons);
        worldActionHandler.Bind(null, mapUI);
        departureCoordinator.BindVehicle(vehicle, services.Players);
        foreach (LobbyWorldButton worldButton in worldButtons)
        {
            worldButton.Initialize(worldActionHandler);
        }

        // 컴퓨터 UI가 없으면 모니터는 Start에서 경고 후 상호작용을 끕니다.
        if (computerUI != null)
        {
            computerUI.ConfigureTerminals(computerTerminals);
        }

        localPlayerManager.ContextBound += HandleContextBound;
        localPlayerManager.ContextUnbinding += HandleContextUnbinding;
        sessionScope.RuntimeBound += HandleRuntimeBound;
        sessionScope.RuntimeUnbound += HandleRuntimeUnbound;
        if (!sessionScope.Begin(services))
        {
            FailInstallation(
                "세션 Runtime이 없거나 Lobby scene scope를 시작하지 못했습니다.");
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
        mapUI.BindLocalPlayer(context);
        if (computerUI != null)
        {
            computerUI.BindLocalPlayer(context);
        }
        // 로비 사망 시 데스캠과 부활 후 1인칭 복귀는 로비에만 있는 흐름이라 씬 Manager가 만듭니다.
        deathCameraController = new LobbyDeathCameraController(context);
        isLocalPlayerBound = true;
        TryBeginLobbyIntro();
    }

    /// <summary>
    /// [로비 시작 안내] 로컬 플레이어와 세션이 모두 연결되면, 세션마다 로비 첫 입장에서 한 번만 컴퓨터를 쓰는 상태로 시작해 ReadMe.txt를 엽니다.
    /// InGame에서 돌아오거나 로비에서 부활할 때는 같은 세션이라 다시 열지 않습니다.
    /// 로컬 플레이어 연결(ContextBound)과 세션 연결(RuntimeBound)의 순서가 정해져 있지 않아 양쪽에서 부릅니다.
    /// </summary>
    private void TryBeginLobbyIntro()
    {
        if (computerUI == null ||
            activeRuntime == null ||
            !isLocalPlayerBound ||
            !activeRuntime.TryClaimLobbyIntro())
        {
            return;
        }

        computerUI.BeginStartupReadMe();
    }

    private void HandleContextUnbinding(LocalPlayerContext context)
    {
        UnbindLocalPlayerUI();
    }

    private void HandleRuntimeBound(ISessionRuntime runtime)
    {
        ResetRuntimeBindings();
        activeRuntime = runtime;
        activeRuntime.LobbySessionChanged += HandleLobbySessionChanged;
        departureCoordinator.BindServices(
            services.Session,
            services.SceneFlow,
            activeRuntime);
        // 부활 판정은 State Authority에서만 하므로 Runner와 플레이어 Registry를 넘겨 권한을 확인하게 합니다.
        respawnCoordinator.Bind(activeRuntime.Runner, services.Players);
        HandleLobbySessionChanged(activeRuntime.LobbySession);
        TryBeginLobbyIntro();
    }

    private void HandleRuntimeUnbound(ISessionRuntime runtime)
    {
        if (runtime == activeRuntime)
        {
            ResetRuntimeBindings();
        }
    }

    private void HandleLobbySessionChanged(LobbySessionRuntime runtime)
    {
        ILobbySessionCommands commands = runtime.IsReady
            ? runtime.Commands
            : null;
        if (mapUI != null)
        {
            mapUI.BindCommands(commands);
        }

        worldActionHandler.Bind(commands, mapUI);
        departureCoordinator.BindState(
            runtime.IsReady ? runtime.State : null);

        BindMarketScene(runtime.IsReady ? runtime.Market as LobbyMarketGateway : null);
        if (computerUI != null)
        {
            computerUI.BindSession(runtime.IsReady ? runtime : default);
        }

        BindRequests(runtime.IsReady ? runtime.Requests : null);
    }

    /// <summary>
    /// [의뢰] 미션 창에 의뢰 상태를 연결하고, 로비 진입 시 의뢰 생성을 알립니다. 로비에서는 수집 체크를 하지 않으므로 수집 추적을 끕니다.
    /// </summary>
    private void BindRequests(LobbyRequestBoard requests)
    {
        if (requests != null)
        {
            requests.EndExpedition();

            // 로비에 들어올 때마다(최초 접속, InGame에서 복귀) 한 번 의뢰 생성을 알립니다. 실제 생성은 State Authority만 합니다.
            if (!hasNotifiedLobbyEntry)
            {
                hasNotifiedLobbyEntry = true;
                requests.NotifyLobbyEntered();
            }
        }

        if (requestMissionUI != null)
        {
            requestMissionUI.Bind(requests);
        }
    }

    /// <summary>
    /// [로비 컴퓨터] 로비 마켓에 이 씬의 모니터·배송 지점·배송 트럭 경로·발송 구역·포장대 영역을 연결합니다. null이면 기존 연결만 끊습니다.
    /// </summary>
    private void BindMarketScene(LobbyMarketGateway market)
    {
        if (boundMarket == market)
        {
            return;
        }

        if (boundMarket != null)
        {
            boundMarket.UnbindScene();
        }

        boundMarket = market;
        if (boundMarket != null)
        {
            boundMarket.BindScene(
                computerTerminals,
                deliveryDropPoints,
                deliveryTruckRoute,
                shippingZones);
        }
    }

    private void ResetRuntimeBindings()
    {
        if (activeRuntime != null)
        {
            activeRuntime.LobbySessionChanged -= HandleLobbySessionChanged;
        }

        activeRuntime = null;
        if (mapUI != null)
        {
            mapUI.BindCommands(null);
        }

        if (worldActionHandler != null)
        {
            worldActionHandler.UnbindCommands();
        }

        if (departureCoordinator != null)
        {
            departureCoordinator.UnbindSession();
        }

        if (respawnCoordinator != null)
        {
            respawnCoordinator.Unbind();
        }

        BindMarketScene(null);
        if (computerUI != null)
        {
            computerUI.BindSession(default);
        }

        BindRequests(null);
    }

    // 씬 해제 때는 연결된 UI가 이 Manager보다 먼저 파괴될 수 있습니다.
    // ?.는 Unity 오브젝트의 파괴 여부를 거르지 못하므로 이 클래스는 != null로 확인합니다.
    // 파괴된 UI는 자기 OnDestroy에서 이미 연결을 해제했습니다.
    private void UnbindLocalPlayerUI()
    {
        isLocalPlayerBound = false;
        deathCameraController?.Dispose();
        deathCameraController = null;
        if (computerUI != null)
        {
            computerUI.UnbindLocalPlayer();
        }

        if (mapUI != null)
        {
            mapUI.UnbindLocalPlayer();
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
        if (sessionScope == null ||
            !sessionScope.HasRequiredReferences ||
            playerUIVisibilityController == null ||
            !playerUIVisibilityController.HasRequiredReferences ||
            playerHudUI == null ||
            !playerHudUI.HasRequiredReferences ||
            backpackUI == null ||
            !backpackUI.HasRequiredReferences ||
            interactionPromptUI == null ||
            !interactionPromptUI.HasRequiredReferences ||
            controlGuideUI == null ||
            !controlGuideUI.HasRequiredReferences ||
            pauseMenuUI == null ||
            !pauseMenuUI.HasRequiredReferences ||
            mapUI == null ||
            !mapUI.HasRequiredReferences ||
            worldActionHandler == null ||
            departureCoordinator == null ||
            respawnCoordinator == null ||
            !respawnCoordinator.HasRequiredReferences)
        {
            return false;
        }

        return true;
    }

    private void LogMissingOptionalReferences()
    {
        if (vehicle == null)
        {
            Debug.LogWarning(
                $"[Lobby] 씬에서 {nameof(VehicleBoardingState)}를 찾지 못해 차량 출발 기능 없이 진행합니다.",
                this);
        }

        if (worldButtons.Length == 0)
        {
            Debug.LogWarning(
                $"[Lobby] 씬에서 {nameof(LobbyWorldButton)}을 찾지 못했습니다.",
                this);
        }

        if (computerUI == null && computerTerminals.Length > 0)
        {
            Debug.LogWarning(
                $"[Lobby] 씬에 모니터({nameof(LobbyComputerTerminal)})가 있지만 {nameof(LobbyComputerUI)}가 연결되지 않아 컴퓨터를 쓸 수 없습니다.",
                this);
        }
    }

    private void DisposeManager()
    {
        UnbindLocalPlayerUI();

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

        ResetRuntimeBindings();
        if (departureCoordinator != null)
        {
            departureCoordinator.Unbind();
        }

        if (worldActionHandler != null)
        {
            worldActionHandler.Unbind();
        }

        if (mapUI != null)
        {
            mapUI.Unbind();
        }

        if (computerUI != null)
        {
            computerUI.Unbind();
        }

        services = default;
    }

    private void FailInstallation(string reason)
    {
        Debug.LogError($"{nameof(LobbyManager)}: {reason}", this);
        DisposeManager();
        sessionScope?.Disable();
        enabled = false;
    }
}
