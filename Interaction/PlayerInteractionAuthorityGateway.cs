using Fusion;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 플레이어 입력 권한의 상호작용 요청을 State Authority 검증 파이프라인에 전달합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject), typeof(PlayerStatus))]
public sealed class PlayerInteractionAuthorityGateway : NetworkBehaviour,
    IInteractionAuthorityRequester
{
    private const float MinimumRequestInterval = 0.05f;

    [Header("상호작용 검증 범위")]
    [FormerlySerializedAs("contextAreaData")]
    [SerializeField] private PlayerActionAreaData areaData;

    [Tooltip("눈과 대상 사이를 막으면 요청을 거절할 물리 레이어입니다.")]
    [SerializeField] private LayerMask obstructionMask;

    private PlayerStatus status;
    private PlayerLook look;

    [Networked] private TickTimer ContextRequestCooldown { get; set; }
    [Networked] private TickTimer ItemRequestCooldown { get; set; }

    public bool HasRequiredReferences => areaData != null;

    private void Awake()
    {
        status = GetComponent<PlayerStatus>();
        look = GetComponent<PlayerLook>();
        if (!HasRequiredReferences)
        {
            Debug.LogError(
                $"{nameof(PlayerInteractionAuthorityGateway)}: 검증 범위 데이터가 연결되지 않았습니다.",
                this);
            enabled = false;
        }
    }

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            ContextRequestCooldown = TickTimer.None;
            ItemRequestCooldown = TickTimer.None;
        }
    }

    public void RequestInteraction(
        NetworkObject targetObject,
        InteractionSlot slot,
        InteractionGesture gesture,
        byte optionId)
    {
        if (!isActiveAndEnabled ||
            !HasRequiredReferences ||
            !HasInputAuthority ||
            targetObject == null ||
            !targetObject.IsValid)
        {
            return;
        }

        if (HasStateAuthority)
        {
            TryExecuteAuthorized(
                targetObject,
                slot,
                gesture,
                optionId);
            return;
        }

        RPC_RequestInteraction(
            targetObject,
            slot,
            gesture,
            optionId);
    }

    private InteractionResult TryExecuteAuthorized(
        NetworkObject targetObject,
        InteractionSlot slot,
        InteractionGesture gesture,
        byte optionId)
    {
        if (!HasStateAuthority ||
            Runner == null ||
            Object == null ||
            !Object.IsValid ||
            status == null ||
            !HasRequiredReferences ||
            targetObject == null ||
            !targetObject.IsValid ||
            !TryResolveHandler(
                targetObject,
                slot,
                out IAuthorizedInteractionHandler handler))
        {
            return InteractionResult.InvalidActor;
        }

        if (!TryConsumeRequestWindow(slot))
        {
            return InteractionResult.RateLimited;
        }

        InteractionAuthorityContext context = new(
            Runner,
            Object,
            status,
            look,
            areaData,
            obstructionMask);
        InteractionRequest request = new(
            targetObject,
            slot,
            gesture,
            optionId);
        return InteractionValidationPipeline.TryExecute(
            context,
            request,
            handler);
    }

    private bool TryConsumeRequestWindow(InteractionSlot slot)
    {
        TickTimer cooldown = slot == InteractionSlot.Item
            ? ItemRequestCooldown
            : ContextRequestCooldown;
        if (!cooldown.ExpiredOrNotRunning(Runner))
        {
            return false;
        }

        TickTimer nextCooldown = TickTimer.CreateFromSeconds(
            Runner,
            MinimumRequestInterval);
        if (slot == InteractionSlot.Item)
        {
            ItemRequestCooldown = nextCooldown;
        }
        else
        {
            ContextRequestCooldown = nextCooldown;
        }

        return true;
    }

    private bool TryResolveHandler(
        NetworkObject targetObject,
        InteractionSlot slot,
        out IAuthorizedInteractionHandler handler)
    {
        handler = null;
        if (slot == InteractionSlot.Item)
        {
            if (Object.TryGetComponent(
                    out IPlayerItemInteractionAuthorityHandler itemHandler))
            {
                handler = itemHandler;
                return true;
            }

            return false;
        }

        return targetObject.TryGetComponent(out handler);
    }

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    private void RPC_RequestInteraction(
        NetworkObject targetObject,
        InteractionSlot slot,
        InteractionGesture gesture,
        byte optionId)
    {
        TryExecuteAuthorized(
            targetObject,
            slot,
            gesture,
            optionId);
    }
}
