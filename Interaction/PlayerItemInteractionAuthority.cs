using Fusion;
using UnityEngine;

/// <summary>
/// 아이템 슬롯 요청의 도메인 정책을 State Authority의 인벤토리 작업으로 연결합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject), typeof(PlayerInventory))]
public sealed class PlayerItemInteractionAuthority : MonoBehaviour,
    IPlayerItemInteractionAuthorityHandler
{
    public const byte PickupOptionId = 1;

    private PlayerInventory inventory;
    private NetworkObject playerObject;

    private void Awake()
    {
        inventory = GetComponent<PlayerInventory>();
        playerObject = GetComponent<NetworkObject>();
    }

    public InteractionResult ValidateInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request,
        out InteractionAuthorityRequirements requirements)
    {
        requirements = InteractionAuthorityRequirements.NoSpatialValidation;
        if (context.ActorObject != playerObject ||
            request.Slot != InteractionSlot.Item ||
            request.Gesture != InteractionGesture.Press ||
            inventory == null)
        {
            return InteractionResult.InvalidTarget;
        }

        // 드롭은 핫바 전환과 같은 틱 순서를 지키도록 입력으로 처리하므로(PlayerInventory) 여기서는 줍기만 받습니다.
        if (request.OptionId != PickupOptionId)
        {
            return InteractionResult.Unavailable;
        }

        if (!inventory.CanExecuteItemInteraction(
                request.TargetObject,
                request.OptionId))
        {
            return InteractionResult.DomainRejected;
        }

        // 작은 아이템은 정의(ItemDefinition.pickupGazeAssistRadius)만큼 시선 보정을 넓혀,
        // 클라이언트(PlayerInteractionCoordinator)가 고른 대상을 서버도 같은 기준으로 인정하게 합니다.
        requirements = InteractionAuthorityRequirements.Gaze(
            null,
            ItemDefinition.GetPickupGazeAssistRadius(request.TargetObject));
        return InteractionResult.Success;
    }

    public InteractionResult ExecuteInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request)
    {
        return inventory != null &&
               inventory.TryExecuteItemInteraction(
                   request.TargetObject,
                   request.OptionId)
            ? InteractionResult.Success
            : InteractionResult.DomainRejected;
    }
}
