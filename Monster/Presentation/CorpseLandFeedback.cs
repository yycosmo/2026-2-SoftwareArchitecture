using UnityEngine;

/// <summary>
/// 죽은 몬스터의 몸이 떨어지다 바닥에 부딪혀 멈춘 순간을 판정해 착지 연출을 알립니다.
/// 래그돌은 어느 뼈가 먼저 닿을지 모르므로 충돌 대신 몸통의 낙하 속도가 갑자기 꺾이는 순간을 봅니다.
/// 물리는 State Authority만 계산하므로 판정도 호스트에서만 하고, 연출은 Cue로 모든 클라이언트에 전달됩니다.
/// 쓰러지는 몸통 Rigidbody(기사는 루트, 집사는 래그돌 골반)에 붙입니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody))]
public sealed class CorpseLandFeedback : MonoBehaviour
{
    [Tooltip("사망 여부를 읽을 몬스터의 생명 상태입니다.")]
    [SerializeField] private NetworkLifeState lifeState;

    [Tooltip("착지 연출 Cue를 보낼 몬스터의 연출 어댑터입니다.")]
    [SerializeField] private HumanoidMonsterFeedbackAdapter feedbackAdapter;

    [Tooltip("몸통이 이 속도(m/s) 이상으로 떨어지다 멈춰야 바닥에 부딪힌 것으로 봅니다. 서 있던 자리에서 살짝 기우는 정도는 무시합니다.")]
    [SerializeField, Min(0f)] private float minimumImpactSpeed = 1.5f;

    private Rigidbody body;
    private bool hasLanded;
    private float peakFallSpeed;

    private void Awake()
    {
        body = GetComponent<Rigidbody>();
    }

    private void Update()
    {
        if (lifeState == null ||
            lifeState.Object == null ||
            !lifeState.Object.IsValid ||
            !lifeState.HasStateAuthority)
        {
            return;
        }

        if (!lifeState.IsDead)
        {
            // 부활하면 다음 사망에서 다시 판정합니다.
            hasLanded = false;
            peakFallSpeed = 0f;
            return;
        }

        if (hasLanded || body.isKinematic)
        {
            return;
        }

        float fallSpeed = -body.linearVelocity.y;
        peakFallSpeed = Mathf.Max(peakFallSpeed, fallSpeed);
        if (peakFallSpeed < minimumImpactSpeed || fallSpeed > peakFallSpeed * 0.3f)
        {
            return;
        }

        hasLanded = true;
        feedbackAdapter.PlayBodyLandFeedback();
    }
}
