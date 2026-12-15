using Fusion;
using UnityEngine;

/// <summary>
/// 일반 문의 짧은 Context 입력을 문 상태 머신의 열기/닫기 요청으로 연결합니다.
/// 잠긴 문은 열쇠를 손에 들고 상호작용하면 열쇠를 소모해 엽니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(OpenableDoorController))]
public sealed class OpenableDoorInteractable :
    EnvironmentInteractableBehaviour,
    IAuthorizedInteractionHandler
{
    private const byte OpenOption = 1;
    private const byte CloseOption = 2;
    private const byte UnlockOption = 3;

    private OpenableDoorController doorController;
    private DoorLock doorLock;
    private bool didResolveLock;

    private OpenableDoorController Controller
    {
        get
        {
            doorController ??= GetComponent<OpenableDoorController>();
            return doorController;
        }
    }

    // DoorLock이 없는 문은 잠금 없이 기존대로 동작합니다.
    private DoorLock Lock
    {
        get
        {
            if (!didResolveLock)
            {
                TryGetComponent(out doorLock);
                didResolveLock = true;
            }

            return doorLock;
        }
    }

    private bool IsLocked =>
        Lock != null && Lock.IsSpawned && Lock.IsLocked;

    protected override bool HasRequiredActions =>
        Controller != null && Controller.HasRequiredReferences;

    protected override string MissingActionsWarning =>
        "문짝 또는 문짝 Collider 연결이 없어 상호작용을 비활성화합니다.";

    protected override bool CanInteract(IEnvironmentInteractor interactor)
    {
        return !Controller.IsSpawned ||
               Controller.State != OpenableDoorState.Broken;
    }

    protected override EnvironmentInteractionInfo GetInteractionInfo(
        IEnvironmentInteractor interactor)
    {
        if (IsLocked)
        {
            return IsHoldingKey(interactor.PlayerObject)
                ? CreateInteractionInfo(EnvironmentInteractionMode.Press, "Unlock")
                : CreateInteractionInfo(
                    EnvironmentInteractionMode.Press,
                    "Locked",
                    isActionable: false);
        }

        return CreateInteractionInfo(
            EnvironmentInteractionMode.Press,
            Controller.IsOpenOrOpening ? "Close" : "Open");
    }

    protected override void ExecuteInteraction(
        IEnvironmentInteractor interactor,
        EnvironmentInteractionMode mode)
    {
        if (Controller == null || Controller.Object == null)
        {
            return;
        }

        byte optionId;
        if (IsLocked && IsHoldingKey(interactor.PlayerObject))
        {
            optionId = UnlockOption;
        }
        else
        {
            optionId = Controller.IsOpenOrOpening ? CloseOption : OpenOption;
        }

        TryRequestAuthorizedInteraction(
            interactor,
            Controller.Object,
            InteractionSlot.Context,
            mode,
            optionId);
    }

    public InteractionResult ValidateInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request,
        out InteractionAuthorityRequirements requirements)
    {
        requirements = default;
        if (Controller == null ||
            Controller.Object == null ||
            request.TargetObject != Controller.Object ||
            request.Slot != InteractionSlot.Context ||
            request.Gesture != InteractionGesture.Press ||
            (request.OptionId != OpenOption &&
             request.OptionId != CloseOption &&
             request.OptionId != UnlockOption))
        {
            return InteractionResult.InvalidTarget;
        }

        if (Controller.State == OpenableDoorState.Broken)
        {
            return InteractionResult.Unavailable;
        }

        if (request.OptionId == UnlockOption)
        {
            if (!IsLocked || !IsHoldingKey(context.ActorObject))
            {
                return InteractionResult.Unavailable;
            }
        }
        else if (IsLocked ||
                 (request.OptionId == OpenOption) == Controller.IsOpenOrOpening)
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
        if (Controller == null ||
            !Controller.HasStateAuthority)
        {
            return InteractionResult.DomainRejected;
        }

        Transform actorTransform = context.ActorTransform;
        Vector3 requesterPosition = actorTransform != null
            ? actorTransform.position
            : transform.position;

        switch (request.OptionId)
        {
            case OpenOption:
                return Controller.TryRequestOpen(requesterPosition)
                    ? InteractionResult.Success
                    : InteractionResult.DomainRejected;

            case UnlockOption:
                return TryUnlockWithKey(context.ActorObject, requesterPosition);

            default:
                // 문턱에 누가 있어 닫기가 거절되면 Blocked를 돌려줍니다.
                // 현재 Gateway RPC는 결과를 클라이언트에 전달하지 않으므로 효과음/UI 피드백은 후속 작업입니다.
                return Controller.TryRequestClose()
                    ? InteractionResult.Success
                    : InteractionResult.Blocked;
        }
    }

    /// <summary>
    /// 손에 든 열쇠를 인벤토리에서 분리해 디스폰하고 잠금을 풀어 문을 엽니다.
    /// 분리에 실패하면 열쇠를 소모하지 않고 거절합니다.
    /// </summary>
    private InteractionResult TryUnlockWithKey(
        NetworkObject actorObject,
        Vector3 requesterPosition)
    {
        if (actorObject == null ||
            !actorObject.TryGetComponent(out PlayerInventory inventory) ||
            !inventory.TryGetActiveCarryItem(out NetworkObject keyObject) ||
            !keyObject.TryGetComponent<KeyItem>(out _) ||
            !inventory.TryDetachActiveCarryItemForDespawn(keyObject))
        {
            return InteractionResult.DomainRejected;
        }

        Lock.Unlock();
        Controller.TryRequestOpen(requesterPosition);
        Controller.Runner.Despawn(keyObject);
        return InteractionResult.Success;
    }

    private static bool IsHoldingKey(NetworkObject playerObject)
    {
        return playerObject != null &&
               playerObject.TryGetComponent(out IPlayerInventoryView inventory) &&
               inventory.TryGetActiveCarryItem(out NetworkObject itemObject) &&
               itemObject != null &&
               itemObject.TryGetComponent<KeyItem>(out _);
    }
}
