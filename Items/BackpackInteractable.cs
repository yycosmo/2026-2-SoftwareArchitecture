using Fusion;
using UnityEngine;

/// <summary>
/// 다른 플레이어가 멘 가방을 E로 다루게 합니다.
/// 손에 아이템을 들었으면 짧게 눌러 가방에 넣고, 길게 눌러 가방 창을 엽니다.
/// 손에 아이템이 없으면 짧게 눌러 가방 창을 엽니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BackpackItem), typeof(BackpackStorage))]
public sealed class BackpackInteractable :
    EnvironmentInteractableBehaviour,
    IAuthorizedInteractionHandler
{
    private const byte StoreOption = 1;
    private const byte OpenOption = 2;

    private const string StoreVerb = "Store";
    private const string OpenVerb = "Open";
    private const string FullVerb = "Backpack Full";
    private const string CannotStoreVerb = "Can't Store";

    private BackpackItem backpackItem;
    private BackpackStorage storage;

    /// <summary>
    /// 가방 창을 열어 둘 수 있는 거리를 잴 기준 위치인 멘 플레이어 위치입니다. IsAccessibleTo가 true일 때만 씁니다.
    /// </summary>
    public Vector3 AccessPosition =>
        backpackItem.ContainerObject.transform.position;

    protected override bool HasRequiredActions => true;
    protected override string MissingActionsWarning => string.Empty;

    protected override void Awake()
    {
        base.Awake();
        backpackItem = GetComponent<BackpackItem>();
        storage = GetComponent<BackpackStorage>();
    }

    /// <summary>
    /// 이 플레이어가 지금 이 가방에 넣거나 가방을 열 수 있는지 반환합니다.
    /// 다른 플레이어가 메고 있고 그 플레이어의 소지품이 화면에 보이는 가방만 해당합니다.
    /// </summary>
    public bool IsAccessibleTo(NetworkObject actorObject)
    {
        if (actorObject == null || !backpackItem.IsNetworkReady)
        {
            return false;
        }

        NetworkObject wearerObject = backpackItem.ContainerObject;
        return backpackItem.Location == ItemLocation.Equipped &&
               wearerObject != null &&
               wearerObject != actorObject &&
               wearerObject.TryGetComponent(out IPlayerInventoryView wearer) &&
               wearer.IsItemPresentationVisible;
    }

    protected override bool CanInteract(IEnvironmentInteractor interactor)
    {
        return TryGetActions(interactor.PlayerObject, out _);
    }

    protected override EnvironmentInteractionInfo GetInteractionInfo(
        IEnvironmentInteractor interactor)
    {
        TryGetActions(interactor.PlayerObject, out Actions actions);
        if (actions.PressOption == 0 && !actions.CanHoldOpen)
        {
            return CreateInteractionInfo(
                EnvironmentInteractionMode.Press,
                actions.PressVerb,
                isActionable: false);
        }

        return CreateInteractionInfo(
            actions.CanHoldOpen
                ? EnvironmentInteractionMode.Press | EnvironmentInteractionMode.Hold
                : EnvironmentInteractionMode.Press,
            actions.PressVerb,
            holdVerb: actions.CanHoldOpen ? OpenVerb : null,
            isPressActionable: actions.PressOption != 0);
    }

    protected override void ExecuteInteraction(
        IEnvironmentInteractor interactor,
        EnvironmentInteractionMode mode)
    {
        if (!TryGetActions(interactor.PlayerObject, out Actions actions))
        {
            return;
        }

        TryRequestAuthorizedInteraction(
            interactor,
            backpackItem.Object,
            InteractionSlot.Context,
            mode,
            mode == EnvironmentInteractionMode.Hold
                ? OpenOption
                : actions.PressOption);
    }

    public InteractionResult ValidateInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request,
        out InteractionAuthorityRequirements requirements)
    {
        requirements = default;
        if (request.TargetObject != backpackItem.Object ||
            request.Slot != InteractionSlot.Context)
        {
            return InteractionResult.InvalidTarget;
        }

        if (!TryGetActions(context.ActorObject, out Actions actions) ||
            !(request.Gesture == InteractionGesture.Hold
                ? actions.CanHoldOpen && request.OptionId == OpenOption
                : actions.PressOption != 0 && request.OptionId == actions.PressOption))
        {
            return InteractionResult.Unavailable;
        }

        requirements =
            InteractionAuthorityRequirements.Gaze(InteractionCollider);
        return InteractionResult.Success;
    }

    public InteractionResult ExecuteInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request)
    {
        NetworkObject actorObject = context.ActorObject;
        // ValidateInteraction이 넣기 또는 열기 요청만 통과시킵니다.
        bool succeeded = request.OptionId == StoreOption
            ? actorObject.TryGetComponent(out PlayerInventory depositor) &&
              BackpackTransferTransaction.Deposit(depositor, storage) ==
              BackpackTransferResult.Succeeded
            : actorObject.TryGetComponent(out PlayerBackpack opener) &&
              opener.TryOpenBackpack(backpackItem.Object);

        return succeeded
            ? InteractionResult.Success
            : InteractionResult.DomainRejected;
    }

    /// <summary>
    /// 플레이어의 손 상태에 따라 이 가방에 할 수 있는 동작을 정합니다.
    /// 안내 문구와 서버 검증이 같은 판정을 쓰도록 한곳에 둡니다.
    /// </summary>
    /// <returns>가방이 이 플레이어의 상호작용 대상이 아니면 false입니다.</returns>
    private bool TryGetActions(NetworkObject playerObject, out Actions actions)
    {
        actions = default;
        if (!IsAccessibleTo(playerObject) ||
            !playerObject.TryGetComponent(out PlayerInventory inventory) ||
            !inventory.IsItemPresentationVisible)
        {
            return false;
        }

        if (inventory.TryGetActiveCarryItem(out NetworkObject heldObject))
        {
            // 양손 아이템을 든 동안에는 손이 비지 않아 넣기도 열기도 할 수 없습니다.
            if (inventory.ActiveCarrySlotIndex < 0 ||
                !BackpackStorage.CanHold(heldObject))
            {
                actions = new Actions(0, CannotStoreVerb, false);
                return true;
            }

            bool hasRoom = storage.TryGetFirstEmptySlot(out _);
            actions = new Actions(
                hasRoom ? StoreOption : (byte)0,
                hasRoom ? StoreVerb : FullVerb,
                true);
            return true;
        }

        actions = new Actions(OpenOption, OpenVerb, false);
        return true;
    }

    private readonly struct Actions
    {
        public Actions(byte pressOption, string pressVerb, bool canHoldOpen)
        {
            PressOption = pressOption;
            PressVerb = pressVerb;
            CanHoldOpen = canHoldOpen;
        }

        /// <summary>짧게 눌렀을 때 보낼 요청입니다. 지금 할 수 없는 동작이면 0입니다.</summary>
        public byte PressOption { get; }

        /// <summary>짧게 누르기 줄에 띄울 문구입니다. 할 수 없는 동작이면 그 이유입니다.</summary>
        public string PressVerb { get; }

        /// <summary>길게 눌러 가방 창을 열 수 있는지 여부입니다.</summary>
        public bool CanHoldOpen { get; }
    }
}
