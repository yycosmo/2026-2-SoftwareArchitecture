using System;
using System.Collections.Generic;
using UnityEngine;

public enum PlayerHotbarSlot : byte
{
    Carry1,
    Carry2,
    Carry3,
    Backpack,
    Unarmed,
    ForcedCarry
}

public readonly struct InventoryItemSnapshot
{
    public InventoryItemSnapshot(
        Transform visualRoot,
        Sprite uiIcon,
        Func<float> durabilityRatioReader = null,
        IReadOnlyList<ControlHint> controlHints = null)
    {
        VisualRoot = visualRoot;
        UIIcon = uiIcon;
        DurabilityRatioReader = durabilityRatioReader;
        ControlHints = controlHints ?? Array.Empty<ControlHint>();
    }

    public Transform VisualRoot { get; }
    public bool IsValid => VisualRoot != null;
    public Sprite UIIcon { get; }

    /// <summary>
    /// 현재 잔여 내구도 비율(0~1)을 읽는 함수입니다. 내구도를 쓰지 않는 아이템이면 null입니다.
    /// 내구도는 스냅샷 갱신 없이 계속 변하므로 값 대신 읽는 함수를 담습니다.
    /// </summary>
    public Func<float> DurabilityRatioReader { get; }

    /// <summary>
    /// 내구도를 사용하는 아이템인지 여부입니다.
    /// </summary>
    public bool HasDurability => DurabilityRatioReader != null;

    /// <summary>
    /// 지금 시점의 잔여 내구도 비율(0~1)입니다. 내구도를 쓰지 않는 아이템이면 1입니다.
    /// </summary>
    public float DurabilityRatio => DurabilityRatioReader?.Invoke() ?? 1f;

    /// <summary>
    /// 이 아이템을 손에 들었을 때 화면 오른쪽 아래에 표시할 아이템 고유 조작 안내입니다.
    /// </summary>
    public IReadOnlyList<ControlHint> ControlHints { get; }
}

public readonly struct PlayerStatusSnapshot
{
    public PlayerStatusSnapshot(
        float hpRatio,
        float staminaRatio,
        string playerName,
        bool isDead,
        bool isBoarded,
        bool missedDeparture,
        bool isBoosted = false,
        float boostRemainingSeconds = 0f)
    {
        HpRatio = hpRatio;
        StaminaRatio = staminaRatio;
        PlayerName = playerName ?? string.Empty;
        IsDead = isDead;
        IsBoarded = isBoarded;
        MissedDeparture = missedDeparture;
        IsBoosted = isBoosted;
        BoostRemainingSeconds = boostRemainingSeconds;
    }

    public float HpRatio { get; }
    public float StaminaRatio { get; }
    public string PlayerName { get; }
    public bool IsDead { get; }
    public bool IsBoarded { get; }
    public bool MissedDeparture { get; }
    /// <summary>[음료] 이동 속도 강화 중인지입니다.</summary>
    public bool IsBoosted { get; }
    /// <summary>[음료] 스냅샷을 만든 순간 강화가 끝날 때까지 남은 시간(초)입니다.</summary>
    public float BoostRemainingSeconds { get; }
}

public readonly struct PlayerInventorySnapshot
{
    public PlayerInventorySnapshot(
        InventoryItemSnapshot[] carryItems,
        InventoryItemSnapshot forcedCarryItem,
        PlayerHotbarSlot activeHotbarSlot,
        InventoryItemSnapshot activeItem)
    {
        CarryItems = carryItems ?? Array.Empty<InventoryItemSnapshot>();
        ForcedCarryItem = forcedCarryItem;
        ActiveHotbarSlot = activeHotbarSlot;
        ActiveItem = activeItem;
    }

    public InventoryItemSnapshot[] CarryItems { get; }
    public InventoryItemSnapshot ForcedCarryItem { get; }
    public PlayerHotbarSlot ActiveHotbarSlot { get; }

    /// <summary>
    /// 지금 손에 든 아이템입니다. 앞으로 든 가방도 포함하며, 맨손이면 IsValid가 false입니다.
    /// </summary>
    public InventoryItemSnapshot ActiveItem { get; }
}

public readonly struct BackpackSnapshot
{
    public BackpackSnapshot(
        InventoryItemSnapshot[] backpackItems,
        InventoryItemSnapshot[] carryItems,
        bool hasBackpack,
        bool isOpen)
    {
        BackpackItems = backpackItems ?? Array.Empty<InventoryItemSnapshot>();
        CarryItems = carryItems ?? Array.Empty<InventoryItemSnapshot>();
        HasBackpack = hasBackpack;
        IsOpen = isOpen;
    }

    public InventoryItemSnapshot[] BackpackItems { get; }
    public InventoryItemSnapshot[] CarryItems { get; }
    public bool HasBackpack { get; }
    public bool IsOpen { get; }
}

/// <summary>
/// 상호작용 안내 한 줄입니다. 어느 입력(Slot)을 어떻게(Gesture) 하면 무슨 동작(Verb)이 실행되는지 담습니다.
/// </summary>
public readonly struct InteractionPromptAction
{
    public InteractionPromptAction(
        InteractionSlot slot,
        InteractionGesture gesture,
        string verb,
        bool isActionable)
    {
        Slot = slot;
        Gesture = gesture;
        Verb = verb ?? string.Empty;
        IsActionable = isActionable;
    }

    public InteractionSlot Slot { get; }
    public InteractionGesture Gesture { get; }

    /// <summary>
    /// 실행되는 동작 안내이거나, 실행할 수 없는 이유입니다.
    /// </summary>
    public string Verb { get; }

    /// <summary>
    /// 지금 입력으로 실행할 수 있는 안내인지 여부입니다. false면 키 없이 실행할 수 없는 이유만 알립니다.
    /// </summary>
    public bool IsActionable { get; }
}

public readonly struct InteractionPromptSnapshot
{
    private readonly InteractionPromptAction[] actions;

    public InteractionPromptSnapshot(InteractionPromptAction[] actions)
    {
        this.actions = actions;
    }

    /// <summary>
    /// 표시할 동작 안내를 중요한 순서로 담습니다. 첫 동작은 조준선 위, 나머지는 조준선 아래에 차례로 표시됩니다.
    /// </summary>
    public IReadOnlyList<InteractionPromptAction> Actions =>
        actions ?? Array.Empty<InteractionPromptAction>();

    public bool IsVisible => Actions.Count > 0;

    /// <summary>
    /// 지금 입력으로 실행할 수 있는 동작이 하나라도 있는지 여부입니다.
    /// </summary>
    public bool IsActionable
    {
        get
        {
            foreach (InteractionPromptAction action in Actions)
            {
                if (action.IsActionable)
                {
                    return true;
                }
            }

            return false;
        }
    }
}

public interface IPlayerStatusReadModel
{
    PlayerStatusSnapshot StatusSnapshot { get; }

    event Action<PlayerStatusSnapshot> StatusSnapshotChanged;
}

public interface IInteractionPromptReadModel
{
    InteractionPromptSnapshot InteractionPromptSnapshot { get; }
    event Action<InteractionPromptSnapshot> InteractionPromptChanged;

    /// <summary>
    /// 상호작용을 실행하지 못한 이유처럼 잠깐 띄울 알림입니다.
    /// </summary>
    event Action<string> InteractionNoticeRaised;
}

public interface IInteractionBindingDisplay
{
    string GetBindingDisplay(InteractionSlot slot);

    /// <summary>
    /// Context 입력을 길게 누른 정도(0~1)입니다. 1이 되면 홀드 동작이 실행되고, 누르지 않으면 0입니다.
    /// 짧게 누르기와 길게 누르기를 모두 실행할 수 있는 대상에서는 탭 판정창이 지난 뒤부터 차오릅니다.
    /// </summary>
    float ContextHoldProgress { get; }
}

public interface IInventoryReadModel
{
    PlayerInventorySnapshot InventorySnapshot { get; }

    event Action<PlayerInventorySnapshot> InventorySnapshotChanged;
}

public interface IBackpackReadModel
{
    BackpackSnapshot BackpackSnapshot { get; }
    event Action<BackpackSnapshot> BackpackSnapshotChanged;
}

/// <summary>
/// Context 입력을 시작했을 때 잡은 대상의 종류입니다.
/// </summary>
public enum ContextInteractionCapture
{
    /// <summary>잡은 대상이 없거나 누르는 즉시 끝났습니다. 탭/홀드 판정을 기다리지 않습니다.</summary>
    None,

    /// <summary>길게 누르기만 실행할 수 있는 대상입니다. 탭 판정창 없이 바로 홀드 진행도를 보여 줍니다.</summary>
    Hold,

    /// <summary>짧게 누르기와 길게 누르기를 모두 실행할 수 있는 대상입니다. 탭 판정창이 지난 뒤부터 홀드 진행도를 보여 줍니다.</summary>
    TapOrHold
}

public interface IPlayerCommands
{
    /// <summary>
    /// Context 입력을 시작합니다. 탭/홀드 판정을 기다려야 하는 대상을 잡았으면 그 종류를 반환합니다.
    /// </summary>
    ContextInteractionCapture BeginContextInteraction();
    void TapContextInteraction();
    void HoldContextInteraction();
    void CancelContextInteraction();
}

public interface IBackpackCommands
{
    void RequestBackpackSwap(int backpackSlotIndex, int carrySlotIndex);
    void RequestBackpackSlotSwap(int firstSlotIndex, int secondSlotIndex);
    void RequestCarrySlotSwap(int firstSlotIndex, int secondSlotIndex);

    /// <summary>
    /// 가방 칸의 아이템을 가방 밖 바닥에 떨어뜨립니다.
    /// </summary>
    /// <param name="viewDirection">화면 카메라 기준으로 떨어뜨릴 방향입니다. 커서가 가리킨 쪽입니다.</param>
    void RequestDropFromBackpack(int backpackSlotIndex, Vector3 viewDirection);

    /// <summary>
    /// 손 칸의 아이템을 바닥에 떨어뜨립니다.
    /// </summary>
    /// <param name="viewDirection">화면 카메라 기준으로 떨어뜨릴 방향입니다. 커서가 가리킨 쪽입니다.</param>
    void RequestDropFromCarry(int carrySlotIndex, Vector3 viewDirection);

    /// <summary>
    /// 4번을 따로 누르지 않아도 자신이 멘 가방을 앞에 들고 바로 엽니다. 창을 닫으면 원래 들고 있던 칸으로 돌아갑니다.
    /// </summary>
    void RequestOpenBackpack();
    void RequestCloseBackpack();
}

public interface ISessionCommands
{
    void ExitToMainMenu();
}

public interface ILocalInputEvents
{
    event Action PauseRequested;
    /// <summary>
    /// [로비 컴퓨터] Pause 메뉴를 열지 않는 컴퓨터 모드에서 Pause 키를 눌렀을 때 발생합니다.
    /// </summary>
    event Action MenuBackRequested;
    event Action PreviousSpectatorRequested;
    event Action NextSpectatorRequested;
}

public interface IInputModeService
{
    LocalInputMode CurrentMode { get; }
    bool AllowsGameplayInput { get; }
    bool AllowsBackpackInput { get; }
    bool AllowsSpectatorInput { get; }
    bool AllowsPauseInput { get; }

    event Action<LocalInputMode> ModeChanged;

    int PushMode(LocalInputMode mode);
    void PopMode(int token);
    int EnterTerminalMode(LocalInputMode mode);
}

public interface ILocalCameraPort
{
    Transform ViewTarget { get; }
    Camera RenderCamera { get; }
    /// <summary>
    /// 이 카메라가 로컬 플레이어 화면을 그리는 카메라(베이스 또는 그 스택의 오버레이)인지 반환합니다.
    /// </summary>
    bool IsViewCamera(Camera camera);
    /// <summary>
    /// 사망 후 데스캠으로 내 래그돌을 비추는 시간(초)입니다. 0이면 데스캠 없이 바로 관전합니다.
    /// </summary>
    float DeathCameraDuration { get; }

    /// <summary>
    /// [로비 컴퓨터] 1인칭 시점 대신 지정한 시점(모니터 앞)으로 줌인해 있거나 줌인·줌아웃 중인지 여부입니다.
    /// </summary>
    bool IsFocused { get; }

    event Action<Transform> ViewTargetChanged;

    void SetTarget(Transform target);
    void SetSpectatorTarget(Transform target);
    /// <summary>
    /// 차량에 탄 플레이어를 3인칭 궤도 시점으로 비춥니다. vehicle 아래 콜라이더를 차체로 보고,
    /// 카메라가 차체 안으로 들어가지 않게 합니다. vehicle이 null이면 SetSpectatorTarget과 같습니다.
    /// </summary>
    void SetVehicleTarget(Transform target, Transform vehicle);
    /// <summary>
    /// 사망한 플레이어의 래그돌을 중심으로 3인칭 궤도 시점으로 비춥니다.
    /// </summary>
    void SetDeathCameraTarget(Transform target);
    void ClearTarget();

    /// <summary>
    /// [로비 컴퓨터] 로컬 플레이어를 1인칭으로 비추는 중일 때 카메라를 viewPoint 위치·방향으로 부드럽게 옮깁니다.
    /// 1인칭 로컬 시점이 아니면 옮기지 않고 false를 반환합니다.
    /// </summary>
    bool BeginFocus(Transform viewPoint, float blendSeconds);

    /// <summary>
    /// [로비 컴퓨터] BeginFocus로 옮긴 카메라를 1인칭 시점으로 부드럽게 되돌립니다.
    /// </summary>
    void EndFocus(float blendSeconds);
}

public readonly struct SpectatorTargetSnapshot
{
    public SpectatorTargetSnapshot(
        int playerId,
        bool isLocalPlayer,
        bool isAlive,
        Transform cameraTarget)
    {
        PlayerId = playerId;
        IsLocalPlayer = isLocalPlayer;
        IsAlive = isAlive;
        CameraTarget = cameraTarget;
    }

    public int PlayerId { get; }
    public bool IsLocalPlayer { get; }
    public bool IsAlive { get; }
    public Transform CameraTarget { get; }
}

public interface ISpectatorTargetReadModel
{
    IReadOnlyList<SpectatorTargetSnapshot> Targets { get; }
    event Action TargetsChanged;
}

public interface INetworkInputSource
{
    NetworkInputData ConsumeNetworkInput();
}

/// <summary>
/// 로컬 플레이어가 누적한 시선 각도를 제공합니다.
/// </summary>
public interface ILocalLookSource
{
    /// <summary>
    /// 서버 보정이 적용되기 전의 누적 수평 시선 각도(도)입니다.
    /// </summary>
    float RawYaw { get; }

    /// <summary>
    /// 상하 시선 각도(도)입니다. 아래를 볼수록 값이 커집니다.
    /// </summary>
    float Pitch { get; }

    void ResetLook(float rawYaw, float pitch);
}
