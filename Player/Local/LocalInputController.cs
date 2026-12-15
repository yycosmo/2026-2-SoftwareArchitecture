using System;
using Fusion;
using UnityEngine;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerInput))]
public sealed class LocalInputController : MonoBehaviour,
    INetworkInputSource,
    ILocalInputEvents,
    IInteractionBindingDisplay
{
    public const float LongPressThreshold = 0.6f;

    /// <summary>
    /// 짧게 누르기와 길게 누르기를 모두 실행할 수 있는 대상에서, 짧게 누른 것으로 판정하는 구간(초)입니다.
    /// 이 구간 안에서는 홀드 진행도를 채우지 않아 짧게 한 번 눌렀을 때 게이지가 깜빡이지 않습니다.
    /// </summary>
    public const float TapWindow = 0.2f;

    private PlayerInput playerInput;
    private InputAction moveAction;
    private InputAction sprintAction;
    private InputAction crouchAction;
    private InputAction jumpAction;
    private InputAction interactAction;
    private InputAction dropItemAction;
    private InputAction useItemAction;
    private InputAction slot1Action;
    private InputAction slot2Action;
    private InputAction slot3Action;
    private InputAction slot4Action;
    private InputAction openBackpackAction;
    // 마우스 휠 세로값(<Mouse>/scroll/y)입니다. 입력 에셋에 없으면 null이며 휠 전환만 쓰지 않습니다.
    private InputAction hotbarScrollAction;
    private InputAction pauseMenuAction;
    private InputAction previousAction;
    private InputAction nextAction;
    private InputAction danceAction;

    private Transform playerTransform;
    private PlayerStatus status;
    private ILocalLookSource lookSource;
    private IInputModeService inputModeController;
    private IPlayerCommands commandSink;
    private IBackpackCommands backpackCommandSink;
    // 지금 눌려 있는 것으로 보는 버튼입니다. 조작이 허용된 동안 시작된 누름만 이어서 눌림으로 보므로,
    // 메뉴나 가방 창에서 누른 채 게임 조작으로 돌아와도 누름으로 잡히지 않습니다.
    private NetworkButtons heldButtons;
    // 다음 네트워크 입력으로 보낼 버튼입니다. 틱 사이에 눌렀다 뗀 짧은 누름도 한 번은 보내도록 OR로 모읍니다.
    private NetworkButtons accumulatedButtons;
    // 입력을 보낸 뒤 다음 Update에서 모은 버튼을 비우라는 표시입니다.
    // 바로 비우지 않으므로 한 프레임에 틱이 여러 번 돌아도 같은 버튼을 보냅니다.
    private bool resetAccumulatedButtons;
    // 다음 네트워크 입력으로 보낼 휠 칸 수입니다. 틱 사이에 여러 번 굴린 만큼 모아 두고, 한 바퀴(핫바 칸 수)를 넘지 않게 자릅니다.
    private int pendingHotbarScrollSteps;
    private float pressStartTime = -1f;
    // 이번 누름의 탭 판정 구간입니다. 길게 누르기만 실행할 수 있는 대상은 0입니다.
    private float tapWindow;

    public event Action PauseRequested;
    // [로비 컴퓨터] Pause 키를 눌렀지만 Pause 메뉴를 열지 않는 컴퓨터 모드에서 발생합니다. LobbyComputerUI가 창 닫기·나가기에 씁니다.
    public event Action MenuBackRequested;
    public event Action PreviousSpectatorRequested;
    public event Action NextSpectatorRequested;

    public float ContextHoldProgress => pressStartTime < 0f
        ? 0f
        : Mathf.Clamp01(
            (Time.time - pressStartTime - tapWindow) /
            (LongPressThreshold - tapWindow));

    private bool HasBoundPlayer =>
        playerTransform != null &&
        status != null &&
        status.StateBufferIsValid;

    private void Awake()
    {
        playerInput = GetComponent<PlayerInput>();
        moveAction = playerInput.actions["Move"];
        sprintAction = playerInput.actions["Sprint"];
        crouchAction = playerInput.actions["Crouch"];
        jumpAction = playerInput.actions["Jump"];
        interactAction = playerInput.actions["Interact"];
        dropItemAction = playerInput.actions["DropItem"];
        useItemAction = playerInput.actions["UseItem"];
        slot1Action = playerInput.actions["Slot1"];
        slot2Action = playerInput.actions["Slot2"];
        slot3Action = playerInput.actions["Slot3"];
        slot4Action = playerInput.actions["Slot4"];
        openBackpackAction = playerInput.actions["OpenBackpack"];
        hotbarScrollAction = playerInput.actions.FindAction("HotbarScroll");
        if (hotbarScrollAction == null)
        {
            Debug.LogWarning(
                $"{nameof(LocalInputController)}: 입력 에셋에 'HotbarScroll' 액션이 없어 마우스 휠 핫바 전환을 사용하지 않습니다.",
                this);
        }

        pauseMenuAction = playerInput.actions["PauseMenu"];
        previousAction = playerInput.actions["Previous"];
        nextAction = playerInput.actions["Next"];
        danceAction = playerInput.actions["Dance"];
    }

    private void OnEnable()
    {
        if (playerInput != null)
        {
            playerInput.enabled = true;
        }
    }

    private void OnDisable()
    {
        ResetPendingInput(true);
    }

    private void Update()
    {
        if (resetAccumulatedButtons)
        {
            resetAccumulatedButtons = false;
            accumulatedButtons = default;
        }

        HandlePauseInput();

        if (!HasBoundPlayer || inputModeController == null)
        {
            ResetPendingInput(true);
            return;
        }

        if (inputModeController.AllowsSpectatorInput)
        {
            ResetPendingInput(true);
            HandleSpectatorInput();
            return;
        }

        bool allowsMovement = false;
        bool allowsItems = false;
        bool allowsVehicleHorn = false;
        if (inputModeController.AllowsBackpackInput)
        {
            ResetInteractionPress();
            HandleBackpackInput();
            // 가방 창이 열려 있어도 걷고 달리고 점프하고 웅크릴 수 있습니다.
            allowsMovement = true;
        }
        else if (inputModeController.AllowsGameplayInput && !status.IsDead)
        {
            // 상호작용 키의 탭·홀드 판정 중이거나 탑승·붙잡힘 중에는 다른 게임플레이 버튼을 보내지 않습니다.
            bool isCapturingInteraction = HandleContextInteractionInput();
            allowsMovement = !isCapturingInteraction &&
                             !status.IsBoarded &&
                             !status.IsHeld;
            allowsItems = allowsMovement;
            // [차량 경적] 탑승 중에는 아이템 사용 키(좌클릭)를 경적 버튼으로 보냅니다. 운전석인지는 받는 VehicleHorn이 판정합니다.
            allowsVehicleHorn = !isCapturingInteraction &&
                                status.IsBoarded &&
                                !status.IsHeld;
            if (allowsItems && openBackpackAction.WasPressedThisFrame())
            {
                backpackCommandSink?.RequestOpenBackpack();
            }
        }
        else
        {
            ResetInteractionPress();
        }

        TrackButton(PlayerInputButton.Crouch, crouchAction, allowsMovement);
        TrackButton(PlayerInputButton.Jump, jumpAction, allowsMovement);
        // 섬광탄처럼 누르는 동안 준비하고 떼면 쓰는 아이템은 받는 쪽이 이 버튼의 뗌으로 판정합니다.
        TrackButton(PlayerInputButton.UseItem, useItemAction, allowsItems);
        TrackButton(PlayerInputButton.DropItem, dropItemAction, allowsItems);
        TrackButton(PlayerInputButton.Dance, danceAction, allowsItems);
        TrackButton(PlayerInputButton.Slot1, slot1Action, allowsItems);
        TrackButton(PlayerInputButton.Slot2, slot2Action, allowsItems);
        TrackButton(PlayerInputButton.Slot3, slot3Action, allowsItems);
        TrackButton(PlayerInputButton.Slot4, slot4Action, allowsItems);
        TrackButton(PlayerInputButton.VehicleHorn, useItemAction, allowsVehicleHorn);
        if (allowsItems)
        {
            QueueHotbarScroll();
        }
        else
        {
            pendingHotbarScrollSteps = 0;
        }
    }

    public void Bind(
        Transform localPlayerTransform,
        PlayerStatus localStatus,
        ILocalLookSource localLookSource,
        IInputModeService modeController,
        IPlayerCommands localCommandSink,
        IBackpackCommands localBackpackCommandSink)
    {
        playerTransform = localPlayerTransform;
        status = localStatus;
        lookSource = localLookSource;
        inputModeController = modeController;
        commandSink = localCommandSink;
        backpackCommandSink = localBackpackCommandSink;
        ResetPendingInput(true);
    }

    public void Unbind()
    {
        ResetPendingInput(true);
        playerTransform = null;
        status = null;
        lookSource = null;
        inputModeController = null;
        commandSink = null;
        backpackCommandSink = null;
    }

    public NetworkInputData ConsumeNetworkInput()
    {
        // 모은 버튼은 다음 Update에서 비웁니다. 휠 칸 수는 한 번만 적용돼야 하므로 보낸 즉시 비웁니다.
        resetAccumulatedButtons = true;
        int hotbarScrollSteps = pendingHotbarScrollSteps;
        pendingHotbarScrollSteps = 0;

        if (!HasBoundPlayer || inputModeController == null)
        {
            return default;
        }

        // 가방 창이나 일시정지처럼 조작이 막힌 동안에도 시선은 계속 보내 몸 방향이 초기화되지 않게 합니다.
        NetworkInputData data = default;
        if (lookSource != null)
        {
            data.lookYaw = lookSource.RawYaw;
            data.lookPitch = lookSource.Pitch;
            data.hasLook = true;
        }

        bool allowsGameplayInput = inputModeController.AllowsGameplayInput;
        if ((!allowsGameplayInput && !inputModeController.AllowsBackpackInput) ||
            status.IsDead ||
            status.IsHeld)
        {
            return data;
        }

        // [차량 경적] 탑승 중에는 이동·아이템 버튼 없이 경적 버튼만 보냅니다.
        if (status.IsBoarded)
        {
            if (allowsGameplayInput)
            {
                data.buttons.Set(
                    PlayerInputButton.VehicleHorn,
                    accumulatedButtons.IsSet(PlayerInputButton.VehicleHorn));
            }

            return data;
        }

        // 가방 창이 열려 있는 동안에는 이동 계열 버튼만 모이고, 아이템 사용과 칸 전환 같은 나머지는 모이지 않습니다.
        data.moveInput = moveAction.ReadValue<Vector2>();
        NetworkButtons buttons = accumulatedButtons;
        // [달리기 제한] 섬광탄 눈부심 등으로 LocalSprintBlock이 막고 있으면 달리기 키를 눌러도 걷기로 보냅니다.
        buttons.Set(
            PlayerInputButton.Sprint,
            sprintAction.IsPressed() && !LocalSprintBlock.IsBlocked);
        data.buttons = buttons;
        if (allowsGameplayInput)
        {
            data.hotbarScrollSteps = (sbyte)hotbarScrollSteps;
        }

        return data;
    }

    public string GetBindingDisplay(InteractionSlot slot)
    {
        InputAction action = slot == InteractionSlot.Item
            ? dropItemAction
            : interactAction;
        string display = action?.GetBindingDisplayString();
        return string.IsNullOrWhiteSpace(display) ? "Unbound" : display;
    }

    private void HandlePauseInput()
    {
        if (inputModeController == null ||
            !pauseMenuAction.WasPressedThisFrame())
        {
            return;
        }

        // [가방 창 ESC 닫기] 가방 창이 열려 있으면 Pause 메뉴 대신 가방 창만 닫습니다(Tab·4번·상호작용 키로 닫는 것과 같은 요청).
        if (inputModeController.AllowsBackpackInput)
        {
            backpackCommandSink?.RequestCloseBackpack();
            return;
        }

        if (inputModeController.AllowsPauseInput)
        {
            PauseRequested?.Invoke();
            return;
        }

        // 컴퓨터 화면은 Pause 메뉴를 열지 않고 같은 키를 뒤로 가기(창 닫기 → 컴퓨터 나가기)로 씁니다.
        if (inputModeController.CurrentMode == LocalInputMode.Computer)
        {
            MenuBackRequested?.Invoke();
        }
    }

    private void HandleSpectatorInput()
    {
        if (previousAction.WasPressedThisFrame())
        {
            PreviousSpectatorRequested?.Invoke();
        }
        else if (nextAction.WasPressedThisFrame())
        {
            NextSpectatorRequested?.Invoke();
        }
    }

    // 가방 창은 Tab, 4번 키와, 다른 플레이어의 가방을 열 때 쓴 상호작용 키로 닫습니다.
    private void HandleBackpackInput()
    {
        if (openBackpackAction.WasPressedThisFrame() ||
            slot4Action.WasPressedThisFrame() ||
            interactAction.WasPressedThisFrame())
        {
            backpackCommandSink?.RequestCloseBackpack();
        }
    }

    /// <summary>
    /// 버튼의 눌림 상태를 갱신하고 다음 네트워크 입력에 모읍니다.
    /// 허용된 동안 누르기 시작한 경우에만 뗄 때까지 눌림으로 보고, 허용되지 않으면 뗀 것으로 봅니다.
    /// </summary>
    private void TrackButton(PlayerInputButton button, InputAction action, bool allowed)
    {
        bool isDown = allowed &&
                      (action.WasPressedThisFrame() ||
                       (heldButtons.IsSet(button) && action.IsPressed()));
        heldButtons.Set(button, isDown);
        if (isDown)
        {
            accumulatedButtons.Set(button, true);
        }
    }

    private bool HandleContextInteractionInput()
    {
        if (status.IsAttacking)
        {
            ResetInteractionPress();
            return false;
        }

        if (interactAction.WasPressedThisFrame())
        {
            // 길게 누르기를 실행할 수 있는 대상을 잡았을 때만 tap/hold 판정을 기다립니다.
            // 촛불이나 줍기처럼 누르는 즉시 끝나는 동작 뒤에는 다른 입력을 막지 않습니다.
            ContextInteractionCapture capture = commandSink?.BeginContextInteraction()
                ?? ContextInteractionCapture.None;
            if (capture != ContextInteractionCapture.None)
            {
                pressStartTime = Time.time;
                tapWindow = capture == ContextInteractionCapture.TapOrHold
                    ? TapWindow
                    : 0f;
            }

            return true;
        }

        if (pressStartTime < 0f)
        {
            return false;
        }

        // 뗀 엣지(WasReleasedThisFrame)가 아니라 눌림 상태를 봅니다. 누른 프레임에서 바로 반환하므로
        // 누름과 뗌이 같은 프레임에 처리되면 엣지를 놓쳐, 버튼이 올라가 있는데도 길게 누른 것이 됩니다.
        bool isPressed = interactAction.IsPressed();
        float pressDuration = Time.time - pressStartTime;
        if (isPressed && pressDuration < LongPressThreshold)
        {
            // Context 입력의 tap/hold 판정이 끝날 때까지 Item 입력과
            // 같은 프레임의 다른 게임플레이 명령을 잠급니다.
            return true;
        }

        pressStartTime = -1f;
        if (isPressed)
        {
            // 누른 시간이 아니라 눌림 상태로 홀드를 가릅니다. 프레임이 한 번에 0.6초를 넘겨 버려도
            // 이미 뗀 짧은 누름이 차량 출발이나 영역 전환으로 실행되지 않게 합니다.
            commandSink?.HoldContextInteraction();
        }
        else if (pressDuration < tapWindow)
        {
            commandSink?.TapContextInteraction();
        }
        else
        {
            // 홀드 진행도가 차오르기 시작한 뒤에 뗐으므로 아무 동작도 실행하지 않습니다.
            commandSink?.CancelContextInteraction();
        }

        return true;
    }

    /// <summary>
    /// 이번 프레임의 마우스 휠 입력을 한 칸 단위로 모읍니다.
    /// 휠을 올리면 +1(핫바 번호 증가), 내리면 -1(번호 감소)입니다.
    /// 휠 한 칸의 값은 플랫폼마다 달라서 크기는 쓰지 않고 방향만 봅니다.
    /// </summary>
    private void QueueHotbarScroll()
    {
        if (hotbarScrollAction == null)
        {
            return;
        }

        float scroll = hotbarScrollAction.ReadValue<float>();
        if (Mathf.Approximately(scroll, 0f))
        {
            return;
        }

        pendingHotbarScrollSteps = Mathf.Clamp(
            pendingHotbarScrollSteps + (scroll > 0f ? 1 : -1),
            -PlayerInventory.HotbarSlotCount,
            PlayerInventory.HotbarSlotCount);
    }

    private void ResetPendingInput(bool cancelInteraction)
    {
        if (cancelInteraction)
        {
            ResetInteractionPress();
        }

        ResetNetworkButtons();
    }

    private void ResetNetworkButtons()
    {
        heldButtons = default;
        accumulatedButtons = default;
        pendingHotbarScrollSteps = 0;
    }

    private void ResetInteractionPress()
    {
        bool wasActive = pressStartTime >= 0f;
        pressStartTime = -1f;
        if (wasActive)
        {
            commandSink?.CancelContextInteraction();
        }
    }
}
