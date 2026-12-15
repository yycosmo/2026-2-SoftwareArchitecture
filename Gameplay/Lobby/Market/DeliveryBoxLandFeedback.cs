using Fusion;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터 배송] 트럭이 던진 배송 상자가 바닥이나 다른 상자에 세게 부딪힌 순간 착지 소리를 모든 클라이언트에 알립니다.
/// 물리는 State Authority만 계산하므로 판정도 호스트에서만 하고, 연출은 상자의 NetworkFeedbackEmitter로 전달합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody))]
public sealed class DeliveryBoxLandFeedback : MonoBehaviour
{
    [Tooltip("[로비 컴퓨터 배송] 착지 Cue를 모든 클라이언트에 보낼 상자의 연출 전송기입니다.")]
    [SerializeField] private NetworkFeedbackEmitter feedbackEmitter;

    [Tooltip("[로비 컴퓨터 배송] 이 속도(m/s) 이상으로 부딪혀야 착지 소리를 냅니다. 바닥에서 미끄러지거나 살짝 닿는 정도는 무시합니다.")]
    [SerializeField, Min(0f)] private float minimumImpactSpeed = 1f;

    [Tooltip("[로비 컴퓨터 배송] 착지 소리를 다시 낼 수 있기까지의 최소 간격(초)입니다. 한 번 떨어질 때 여러 면이 연달아 닿아도 소리가 겹치지 않게 합니다.")]
    [SerializeField, Min(0f)] private float minimumImpactInterval = 0.2f;

    private float lastImpactTime = float.NegativeInfinity;

    private void OnCollisionEnter(Collision collision)
    {
        if (feedbackEmitter.Object == null ||
            !feedbackEmitter.Object.IsValid ||
            !feedbackEmitter.HasStateAuthority ||
            collision.relativeVelocity.sqrMagnitude <
                minimumImpactSpeed * minimumImpactSpeed ||
            Time.time - lastImpactTime < minimumImpactInterval)
        {
            return;
        }

        lastImpactTime = Time.time;
        feedbackEmitter.EmitOneShot(FeedbackCueId.ItemLand, FeedbackAudience.AllClients, PlayerRef.None);
    }
}
