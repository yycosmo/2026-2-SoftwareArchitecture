using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.Scripting.APIUpdating;

[MovedFrom(true, sourceClassName: "LocalPlayerCoordinator")]
[DisallowMultipleComponent]
public sealed class LocalPlayerManager : MonoBehaviour,
    IPlayerStatusReadModel,
    IInteractionPromptReadModel,
    IInventoryReadModel,
    IPlayerCommands,
    ISpectatorTargetReadModel
{
    [Header("로컬 시스템")]
    [Tooltip("Fusion 입력 콜백에 로컬 입력을 전달할 매니저입니다.")]
    [FormerlySerializedAs("networkInputManager")]
    [SerializeField] private NetworkInputGateway networkInputGateway;
    [Tooltip("키보드와 마우스 입력을 읽는 로컬 입력 컨트롤러입니다.")]
    [SerializeField] private LocalInputController inputController;
    [Tooltip("시선 입력을 누적하는 로컬 시선 컨트롤러입니다.")]
    [SerializeField] private LocalLookController lookController;
    [Tooltip("로컬 화면과 입력 잠금 모드를 관리하는 컨트롤러입니다.")]
    [SerializeField] private InputModeController inputModeController;
    [Tooltip("로컬 플레이어 또는 관전 대상을 따라갈 카메라입니다.")]
    [SerializeField] private PlayerCamera playerCamera;
    [Tooltip("세션 나가기 Command를 실행할 컨트롤러입니다.")]
    [SerializeField] private LocalSessionCommandController sessionCommandController;

    private NetworkRunner runner;
    private IPlayerRegistry playerRegistry;
    private ISessionCoordinator sessionService;
    private NetworkObject playerObject;
    private PlayerStatus status;
    private PlayerInventory inventory;
    private PlayerBackpack playerBackpack;
    private PlayerInteractionCoordinator interactionCoordinator;
    private PlayerLook playerLook;
    private LocalBackpackAdapter backpackAdapter;
    private readonly List<PlayerStatus> spectatorStatuses = new();
    private readonly List<SpectatorTargetSnapshot> spectatorTargets = new();
    private LocalPlayerContext activeContext;
    private bool hasActiveBinding;
    private int backpackModeToken;

    public bool HasRequiredReferences =>
        networkInputGateway != null &&
        inputController != null &&
        lookController != null &&
        inputModeController != null &&
        playerCamera != null &&
        sessionCommandController != null;

    public PlayerStatusSnapshot StatusSnapshot { get; private set; }
    public PlayerInventorySnapshot InventorySnapshot { get; private set; }
    public InteractionPromptSnapshot InteractionPromptSnapshot { get; private set; }
    public IReadOnlyList<SpectatorTargetSnapshot> Targets => spectatorTargets;

    public event Action<PlayerStatusSnapshot> StatusSnapshotChanged;
    public event Action<PlayerInventorySnapshot> InventorySnapshotChanged;
    public event Action<InteractionPromptSnapshot> InteractionPromptChanged;
    public event Action<string> InteractionNoticeRaised;
    public event Action TargetsChanged;
    public event Action<LocalPlayerContext> ContextBound;
    public event Action<LocalPlayerContext> ContextUnbinding;

    public bool TryGetContext(out LocalPlayerContext context)
    {
        context = activeContext;
        return hasActiveBinding;
    }

    public void BindSession(
        PersistentServices services,
        NetworkRunner activeRunner,
        RunnerCallbackHub callbacks)
    {
        UnbindSession();
        runner = activeRunner;
        sessionService = services.Session;
        playerRegistry = services.Players;
        if (networkInputGateway != null)
        {
            networkInputGateway.BindCallbacks(callbacks);
        }

        if (playerRegistry == null)
        {
            return;
        }

        playerRegistry.PlayerRegistered += HandlePlayerRegistered;
        playerRegistry.PlayerUnregistered += HandlePlayerUnregistered;
        foreach (RegisteredPlayer player in playerRegistry.Players)
        {
            HandlePlayerRegistered(player);
        }
    }

    public void UnbindSession()
    {
        if (playerRegistry != null)
        {
            playerRegistry.PlayerRegistered -= HandlePlayerRegistered;
            playerRegistry.PlayerUnregistered -= HandlePlayerUnregistered;
        }

        UnbindPlayer();
        if (networkInputGateway != null)
        {
            networkInputGateway.UnbindCallbacks();
        }

        if (sessionCommandController != null)
        {
            sessionCommandController.Unbind();
        }

        playerRegistry = null;
        sessionService = null;
        runner = null;
    }

    private void OnDisable() => UnbindSession();

    private void HandlePlayerRegistered(RegisteredPlayer player)
    {
        NetworkObject registeredObject = player.PlayerObject;
        bool isLocalPlayer =
            runner != null &&
            runner.IsRunning &&
            player.Player == runner.LocalPlayer &&
            registeredObject != null &&
            registeredObject.IsValid &&
            registeredObject.HasInputAuthority;
        if (isLocalPlayer && playerObject != registeredObject)
        {
            BindPlayer(registeredObject);
        }

        RefreshSpectatorTargets();
    }

    private void HandlePlayerUnregistered(RegisteredPlayer player)
    {
        if (playerObject == player.PlayerObject)
        {
            UnbindPlayer();
        }

        RefreshSpectatorTargets();
    }

    private void BindPlayer(NetworkObject localPlayerObject)
    {
        if (runner == null ||
            localPlayerObject == null ||
            !localPlayerObject.IsValid ||
            localPlayerObject.InputAuthority != runner.LocalPlayer ||
            !localPlayerObject.HasInputAuthority)
        {
            return;
        }

        UnbindPlayer();
        if (!localPlayerObject.TryGetComponent(out status) ||
            !localPlayerObject.TryGetComponent(out inventory) ||
            !localPlayerObject.TryGetComponent(out playerBackpack) ||
            !localPlayerObject.TryGetComponent(out interactionCoordinator) ||
            !localPlayerObject.TryGetComponent(out playerLook))
        {
            Debug.LogError(
                $"{nameof(LocalPlayerManager)}: 로컬 플레이어의 상태, 인벤토리, 가방, 상호작용 또는 시선 컴포넌트가 없습니다.",
                localPlayerObject);
            return;
        }

        playerObject = localPlayerObject;
        status.StateChanged += HandleStatusStateChanged;
        inventory.StateChanged += HandleInventoryStateChanged;
        interactionCoordinator.PromptChanged += HandleInteractionPromptChanged;
        interactionCoordinator.NoticeRaised += HandleInteractionNoticeRaised;
        if (inputModeController != null)
        {
            inputModeController.ModeChanged += HandleInputModeChanged;
        }

        StatusSnapshot = PlayerSnapshots.CreateStatus(status);
        InventorySnapshot = PlayerSnapshots.CreateInventory(inventory);
        InteractionPromptSnapshot = interactionCoordinator.PromptSnapshot;
        backpackAdapter = new LocalBackpackAdapter(
            inventory,
            playerBackpack);
        backpackAdapter.BackpackSnapshotChanged +=
            HandleBackpackSnapshotChanged;
        RefreshSpectatorTargets();

        if (playerCamera != null)
        {
            playerCamera.SetTarget(playerObject.transform);
        }

        interactionCoordinator.BindLocalPlayer();
        if (lookController != null)
        {
            lookController.Bind(status, inputModeController);
        }

        playerLook.BindLocalLookSource(lookController);
        if (inputController != null)
        {
            inputController.Bind(
                playerObject.transform,
                status,
                lookController,
                inputModeController,
                this,
                backpackAdapter);
        }

        if (networkInputGateway != null)
        {
            networkInputGateway.BindInputSource(inputController);
        }

        if (sessionCommandController != null)
        {
            sessionCommandController.Bind(sessionService);
        }

        activeContext = new LocalPlayerContext(
            this,
            this,
            this,
            backpackAdapter,
            this,
            backpackAdapter,
            sessionCommandController,
            inputController,
            inputModeController,
            playerCamera,
            this);
        hasActiveBinding = true;
        if (inputModeController != null)
        {
            inputModeController.SetPlayerBound(true);
        }

        NotifyContextBound(activeContext);

        ApplyBackpackMode(backpackAdapter.BackpackSnapshot.IsOpen);
        HandleInputModeChanged(inputModeController != null
            ? inputModeController.CurrentMode
            : LocalInputMode.Gameplay);
    }

    private void UnbindPlayer()
    {
        if (hasActiveBinding)
        {
            NotifyContextUnbinding(activeContext);
            hasActiveBinding = false;
            activeContext = default;
        }

        if (status != null)
        {
            status.StateChanged -= HandleStatusStateChanged;
        }

        if (inventory != null)
        {
            inventory.StateChanged -= HandleInventoryStateChanged;
        }

        if (interactionCoordinator != null)
        {
            interactionCoordinator.PromptChanged -= HandleInteractionPromptChanged;
            interactionCoordinator.NoticeRaised -= HandleInteractionNoticeRaised;
            interactionCoordinator.UnbindLocalPlayer();
        }

        if (inputModeController != null)
        {
            inputModeController.ModeChanged -= HandleInputModeChanged;
        }

        if (backpackAdapter != null)
        {
            backpackAdapter.BackpackSnapshotChanged -=
                HandleBackpackSnapshotChanged;
            backpackAdapter.Dispose();
            backpackAdapter = null;
        }

        UnsubscribeSpectatorStatuses();
        spectatorTargets.Clear();
        if (sessionCommandController != null)
        {
            sessionCommandController.Unbind();
        }

        if (networkInputGateway != null)
        {
            networkInputGateway.UnbindInputSource(inputController);
        }

        if (inputController != null)
        {
            inputController.Unbind();
        }

        if (playerLook != null)
        {
            playerLook.UnbindLocalLookSource(lookController);
        }

        if (lookController != null)
        {
            lookController.Unbind();
        }

        if (playerCamera != null)
        {
            playerCamera.ClearTarget();
        }

        if (inputModeController != null)
        {
            inputModeController.ResetModes();
        }

        if (inputModeController != null)
        {
            inputModeController.SetPlayerBound(false);
        }

        backpackModeToken = 0;
        playerObject = null;
        status = null;
        inventory = null;
        playerBackpack = null;
        interactionCoordinator = null;
        playerLook = null;
        StatusSnapshot = default;
        InventorySnapshot = default;
        InteractionPromptSnapshot = default;
    }

    private void NotifyContextBound(LocalPlayerContext context)
    {
        try
        {
            ContextBound?.Invoke(context);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    private void NotifyContextUnbinding(LocalPlayerContext context)
    {
        try
        {
            ContextUnbinding?.Invoke(context);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    private void HandleStatusStateChanged()
    {
        PlayerStatusSnapshot snapshot = PlayerSnapshots.CreateStatus(status);
        StatusSnapshot = snapshot;
        StatusSnapshotChanged?.Invoke(snapshot);
    }

    private void HandleInventoryStateChanged()
    {
        PlayerInventorySnapshot snapshot = PlayerSnapshots.CreateInventory(inventory);
        InventorySnapshot = snapshot;
        InventorySnapshotChanged?.Invoke(snapshot);
    }

    private void HandleBackpackSnapshotChanged(BackpackSnapshot snapshot)
    {
        ApplyBackpackMode(snapshot.IsOpen);
    }

    private void HandleInteractionPromptChanged(InteractionPromptSnapshot snapshot)
    {
        InteractionPromptSnapshot = snapshot;
        InteractionPromptChanged?.Invoke(snapshot);
    }

    private void HandleInteractionNoticeRaised(string message)
    {
        InteractionNoticeRaised?.Invoke(message);
    }

    private void HandleSpectatorStatusChanged()
    {
        RefreshSpectatorTargets();
    }

    private void RefreshSpectatorTargets()
    {
        UnsubscribeSpectatorStatuses();
        spectatorTargets.Clear();
        if (playerRegistry == null)
        {
            TargetsChanged?.Invoke();
            return;
        }

        foreach (RegisteredPlayer player in playerRegistry.Players)
        {
            NetworkObject registeredObject = player.PlayerObject;
            if (registeredObject == null ||
                !registeredObject.IsValid ||
                !registeredObject.TryGetComponent(out PlayerStatus playerStatus))
            {
                continue;
            }

            spectatorStatuses.Add(playerStatus);
            playerStatus.StateChanged += HandleSpectatorStatusChanged;
            PlayerStatusSnapshot snapshot = PlayerSnapshots.CreateStatus(playerStatus);
            spectatorTargets.Add(new SpectatorTargetSnapshot(
                player.Player.PlayerId,
                playerStatus == status,
                !snapshot.IsDead,
                playerStatus.transform));
        }

        spectatorTargets.Sort((a, b) =>
            a.PlayerId.CompareTo(b.PlayerId));
        TargetsChanged?.Invoke();
    }

    private void UnsubscribeSpectatorStatuses()
    {
        foreach (PlayerStatus playerStatus in spectatorStatuses)
        {
            if (playerStatus != null)
            {
                playerStatus.StateChanged -= HandleSpectatorStatusChanged;
            }
        }

        spectatorStatuses.Clear();
    }

    private void HandleInputModeChanged(LocalInputMode mode)
    {
        interactionCoordinator?.SetLocalInputEnabled(mode == LocalInputMode.Gameplay);
    }

    private void ApplyBackpackMode(bool isOpen)
    {
        if (inputModeController == null)
        {
            return;
        }

        if (isOpen && backpackModeToken == 0)
        {
            backpackModeToken = inputModeController.PushMode(LocalInputMode.Backpack);
        }
        else if (!isOpen && backpackModeToken != 0)
        {
            inputModeController.PopMode(backpackModeToken);
            backpackModeToken = 0;
        }
    }

    public ContextInteractionCapture BeginContextInteraction() =>
        interactionCoordinator != null
            ? interactionCoordinator.BeginInteraction()
            : ContextInteractionCapture.None;
    public void TapContextInteraction() => interactionCoordinator?.TapInteraction();
    public void HoldContextInteraction() => interactionCoordinator?.HoldInteraction();
    public void CancelContextInteraction() => interactionCoordinator?.CancelInteraction();
}
