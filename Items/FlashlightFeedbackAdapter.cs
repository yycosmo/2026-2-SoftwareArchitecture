using Fusion;
using UnityEngine;

/// <summary>
/// 손전등의 네트워크 점등 상태를 OwnerOnly 연출 Cue로 변환합니다.
/// 연출 내용과 재생은 담당하지 않습니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(FlashlightItem), typeof(NetworkFeedbackEmitter))]
public sealed class FlashlightFeedbackAdapter : NetworkBehaviour
{
    private FlashlightItem flashlight;
    private NetworkFeedbackEmitter feedbackEmitter;
    private bool hasCachedLitState;
    private bool cachedLitState;
    private bool hasWarnedMissingOwner;

    private void Awake()
    {
        flashlight = GetComponent<FlashlightItem>();
        feedbackEmitter = GetComponent<NetworkFeedbackEmitter>();
    }

    public override void Spawned()
    {
        CacheCurrentLitState();
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        hasCachedLitState = false;
    }

    public override void FixedUpdateNetwork()
    {
        if (flashlight == null ||
            feedbackEmitter == null ||
            !flashlight.HasStateAuthority ||
            flashlight.Object == null ||
            flashlight.Runner == null)
        {
            CacheCurrentLitState();
            return;
        }

        bool isLit = flashlight.IsLit;
        if (!hasCachedLitState)
        {
            cachedLitState = isLit;
            hasCachedLitState = true;
            return;
        }

        if (cachedLitState == isLit)
        {
            return;
        }

        cachedLitState = isLit;
        if (!TryGetOwner(out PlayerRef owner))
        {
            WarnMissingOwner();
            return;
        }

        feedbackEmitter.EmitOneShot(
            isLit ? FeedbackCueId.FlashlightOn : FeedbackCueId.FlashlightOff,
            FeedbackAudience.OwnerOnly,
            owner);
    }

    /// <summary>
    /// 배터리가 다 닳은 손전등을 켜려 할 때, 불은 켜지지 않고 켜기 딸깍 소리만 소유자에게 들려줍니다.
    /// 고갈된 아이템 사용을 막는 PlayerInventory가 State Authority에서 호출합니다.
    /// </summary>
    public void PlayDeadSwitchFeedback()
    {
        if (!TryGetOwner(out PlayerRef owner))
        {
            WarnMissingOwner();
            return;
        }

        feedbackEmitter.EmitOneShot(FeedbackCueId.FlashlightOn, FeedbackAudience.OwnerOnly, owner);
    }

    private void CacheCurrentLitState()
    {
        if (flashlight == null)
        {
            hasCachedLitState = false;
            return;
        }

        cachedLitState = flashlight.IsLit;
        hasCachedLitState = true;
    }

    private bool TryGetOwner(out PlayerRef owner)
    {
        owner = PlayerRef.None;
        NetworkObject containerObject = flashlight.ContainerObject;
        if (containerObject == null ||
            containerObject.InputAuthority == PlayerRef.None)
        {
            return false;
        }

        owner = containerObject.InputAuthority;
        return true;
    }

    private void WarnMissingOwner()
    {
        if (hasWarnedMissingOwner)
        {
            return;
        }

        hasWarnedMissingOwner = true;
        Debug.LogWarning(
            $"{nameof(FlashlightFeedbackAdapter)}: 손전등 소유 플레이어를 찾지 못해 전환 연출을 발행하지 않습니다.",
            this);
    }
}
