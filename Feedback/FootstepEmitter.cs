using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 이동 클립에 심은 발 접지 애니메이션 이벤트를 받아 발밑 표면에 맞는 발소리 Cue를 재생합니다.
/// Animator는 모든 클라이언트에서 동작하고 위치와 이동 상태는 이미 복제되므로
/// 각 클라이언트가 로컬에서만 재생하고 네트워크 상태를 쓰지 않습니다.
/// 플레이어와 몬스터가 같이 쓰며, 이벤트는 Animator 옆의 FootstepAnimEventReceiver가 전달합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkFeedbackEmitter))]
public sealed class FootstepEmitter : MonoBehaviour
{
    // 걷기와 달리기 전환 중 지배 클립이 바뀌면서 한 걸음이 두 번 울리는 것을 막는 최소 간격입니다.
    const float MinIntervalSeconds = 0.1f;

    [Header("표면 판별")]
    [Tooltip("발밑에서 표면 정보를 찾지 못했거나 그 표면의 Cue가 연결되지 않았을 때 재생할 Cue입니다.")]
    [SerializeField] FeedbackCueId defaultSurfaceCue = FeedbackCueId.FootstepDefault;

    [Tooltip("표면 판별 Raycast를 시작하는 발 기준 높이입니다. 단위는 미터(m)입니다.")]
    [SerializeField, Min(0f)] float surfaceProbeHeight = 0.3f;

    [Tooltip("발밑으로 표면을 탐색하는 거리입니다. 단위는 미터(m)입니다.")]
    [SerializeField, Min(0.01f)] float surfaceProbeDistance = 1f;

    [Tooltip("지면으로 인정할 레이어입니다. 자신의 레이어는 자동으로 제외됩니다.")]
    [SerializeField] LayerMask surfaceLayers = ~0;

    NetworkFeedbackEmitter feedbackEmitter;
    FeedbackPlayer feedbackPlayer;
    int surfaceProbeMask;
    float lastPlayTime = float.NegativeInfinity;

    readonly List<AnimatorClipInfo> clipInfoBuffer = new();

    void Awake()
    {
        feedbackEmitter = GetComponent<NetworkFeedbackEmitter>();
        feedbackPlayer = GetComponent<FeedbackPlayer>();

        // 자신과 다른 캐릭터의 콜라이더를 표면으로 오인하지 않도록 제외합니다.
        surfaceProbeMask = surfaceLayers & ~(1 << gameObject.layer);
    }

    /// <summary>
    /// 애니메이션 이벤트 수신기가 호출합니다.
    /// 블렌드 트리와 상태 전환 중에는 가중치가 있는 모든 클립이 이벤트를 쏘므로
    /// 같은 레이어에서 가중치가 가장 큰 클립의 이벤트만 재생합니다.
    /// </summary>
    public void OnFootstepEvent(Animator animator, AnimationEvent animationEvent)
    {
        if (feedbackEmitter == null || animator == null)
        {
            return;
        }

        if (!IsDominantClip(animator, animationEvent))
        {
            return;
        }

        if (Time.time - lastPlayTime < MinIntervalSeconds)
        {
            return;
        }

        if (feedbackEmitter.PlayLocalOneShot(ResolveSurfaceCue()))
        {
            lastPlayTime = Time.time;
        }
    }

    /// <summary>
    /// 이벤트를 쏜 클립이 속한 레이어를 찾아, 그 레이어의 현재·다음 상태 클립 중
    /// 가중치가 가장 큰 클립인지 판정합니다.
    /// 고정 기준(예: 0.5 초과)은 두 방향 사이로 비스듬히 걸을 때 두 클립이
    /// 반반으로 머물러 무음이 되므로 쓰지 않습니다.
    /// </summary>
    bool IsDominantClip(Animator animator, AnimationEvent animationEvent)
    {
        AnimatorClipInfo eventClipInfo = animationEvent.animatorClipInfo;
        if (eventClipInfo.clip == null || eventClipInfo.weight <= 0f)
        {
            return false;
        }

        for (int layer = 0; layer < animator.layerCount; layer++)
        {
            bool containsEventClip = false;
            float maxWeight = 0f;

            animator.GetCurrentAnimatorClipInfo(layer, clipInfoBuffer);
            AccumulateLayerWeights(eventClipInfo.clip, ref containsEventClip, ref maxWeight);
            animator.GetNextAnimatorClipInfo(layer, clipInfoBuffer);
            AccumulateLayerWeights(eventClipInfo.clip, ref containsEventClip, ref maxWeight);

            if (containsEventClip)
            {
                return eventClipInfo.weight >= maxWeight;
            }
        }

        // 클립을 어느 레이어에서도 찾지 못하면 전환이 막 끝난 경우이므로 재생합니다.
        return true;
    }

    void AccumulateLayerWeights(
        AnimationClip eventClip,
        ref bool containsEventClip,
        ref float maxWeight)
    {
        foreach (AnimatorClipInfo clipInfo in clipInfoBuffer)
        {
            if (clipInfo.clip == eventClip)
            {
                containsEventClip = true;
            }

            if (clipInfo.weight > maxWeight)
            {
                maxWeight = clipInfo.weight;
            }
        }
    }

    /// <summary>
    /// 발밑을 확인해 표면에 맞는 발소리 Cue를 고릅니다.
    /// 표면 정보가 없거나 이 오브젝트에 그 Cue가 연결되지 않았으면 기본 Cue를 사용합니다.
    /// 착지음처럼 발소리와 같은 표면 구분이 필요한 연출(PlayerJumpFeedback)도 이 판정을 함께 씁니다.
    /// </summary>
    public FeedbackCueId ResolveSurfaceCue()
    {
        Vector3 origin = transform.position + Vector3.up * surfaceProbeHeight;
        bool hasHit = Physics.Raycast(
            origin,
            Vector3.down,
            out RaycastHit hit,
            surfaceProbeHeight + surfaceProbeDistance,
            surfaceProbeMask,
            QueryTriggerInteraction.Ignore);
        if (!hasHit)
        {
            return defaultSurfaceCue;
        }

        FootstepSurface surface =
            hit.collider.GetComponentInParent<FootstepSurface>();
        if (surface == null ||
            feedbackPlayer == null ||
            !feedbackPlayer.HasCue(surface.CueId))
        {
            return defaultSurfaceCue;
        }

        return surface.CueId;
    }
}
