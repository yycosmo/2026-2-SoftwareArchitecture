using UnityEngine;

/// <summary>
/// [로비 컴퓨터 발송] 판매 상자가 발송 구역 앞에 멈춘 트럭에 수거될 때, 이 기기에서 상자가 떨리다가 트렁크로 빨려 들어가는 연출입니다.
/// 렌더러만 있는 모델 자식(visual)만 움직이므로 상자 루트의 물리·콜라이더와 네트워크 위치는 그대로입니다.
/// 실제 회수(디스폰)는 State Authority의 LobbyPlateSaleService가 판매 확정 시간에 하고, SalePlateSaleFeedback이 시작을 알립니다.
/// 연출 도중 누가 상자를 줍거나, 회수 예정 시각이 지나고도 회수되지 않으면(판매 취소) 원래 모습으로 되돌립니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class SalePackagePickupView : MonoBehaviour
{
    // 회수 예정 시각(마지막 상자까지 들어간 뒤)이 지나도 상자가 회수되지 않으면 판매가 취소된 것으로 보고 되돌리기까지 기다리는 시간(초)입니다.
    private const float RestoreGraceSeconds = 2f;

    [Tooltip("[로비 컴퓨터 발송] 떨리고 빨려 들어가는 상자 모델입니다. 콜라이더가 없는 렌더러 전용 자식이어야 합니다.")]
    [SerializeField] private Transform visual;

    [Header("떨림")]
    [Tooltip("[로비 컴퓨터 발송] 떨릴 때 모델이 제자리에서 벗어나는 최대 거리(m)입니다.")]
    [Min(0f)]
    [SerializeField] private float shakeDistance = 0.03f;

    [Tooltip("[로비 컴퓨터 발송] 떨릴 때 모델이 기우는 최대 각도(도)입니다.")]
    [Min(0f)]
    [SerializeField] private float shakeAngle = 6f;

    [Tooltip("[로비 컴퓨터 발송] 떨림의 빠르기입니다. 클수록 잘게 떨립니다.")]
    [Min(0f)]
    [SerializeField] private float shakeFrequency = 25f;

    [Tooltip("[로비 컴퓨터 발송] 떨기 시작해 최대 세기에 이르기까지의 시간(초)입니다.")]
    [Min(0.01f)]
    [SerializeField] private float shakeRampSeconds = 0.6f;

    [Header("빨려 들어감")]
    [Tooltip("[로비 컴퓨터 발송] 상자가 트렁크 뒤쪽으로 돌아 들어가도록 곡선을 당기는 거리(m)입니다. 트럭 진행 방향의 반대쪽으로 잽니다.")]
    [Min(0f)]
    [SerializeField] private float entryBackDistance = 1.5f;

    [Tooltip("[로비 컴퓨터 발송] 빨려 들어가는 곡선이 트렁크보다 위로 솟는 높이(m)입니다.")]
    [Min(0f)]
    [SerializeField] private float arcHeight = 1f;

    [Tooltip("[로비 컴퓨터 발송] 트렁크에 닿기 직전의 모델 크기 비율입니다. 닿으면 회수될 때까지 보이지 않습니다.")]
    [Range(0f, 1f)]
    [SerializeField] private float endScale = 0.2f;

    private InventoryItem item;
    private Vector3 restLocalPosition;
    private Quaternion restLocalRotation;
    private Vector3 restLocalScale;
    private Phase phase;
    private float phaseStartTime;
    private float suckDuration;
    private float noiseSeed;
    private Vector3 suckStart;
    private Vector3 suckControl;
    private Vector3 suckEnd;

    // State Authority가 상자를 회수할 것으로 보는 시각(Time.time)입니다. 이때까지는 트렁크에 들어간 상자를 되돌리지 않습니다.
    private float expectedCollectTime;

    private enum Phase
    {
        Idle,
        Shaking,
        Sucking,
        Gone
    }

    private void Awake()
    {
        item = GetComponent<InventoryItem>();
        restLocalPosition = visual.localPosition;
        restLocalRotation = visual.localRotation;
        restLocalScale = visual.localScale;
    }

    /// <summary>
    /// 상자를 떨기 시작합니다. BeginSuck이 불릴 때까지 점점 세게 떨립니다.
    /// </summary>
    public void BeginShake()
    {
        Restore();
        phase = Phase.Shaking;
        phaseStartTime = Time.time;
        noiseSeed = Random.value * 100f;
    }

    /// <summary>
    /// 지금 모델 위치에서 트렁크 뒤쪽 위를 거쳐 트렁크로 duration초 동안 점점 빨라지며 줄어들어 빨려 들어갑니다.
    /// expectedCollectTime(Time.time 기준)은 State Authority가 상자를 회수할 것으로 보는 시각입니다.
    /// 상자가 하나씩 팔려 먼저 들어간 상자가 마지막 상자를 기다리는 동안에는 숨긴 채로 두고, 그 시각이 지나고도 회수되지 않을 때만 되돌립니다.
    /// </summary>
    public void BeginSuck(Vector3 trunkPosition, Vector3 truckForward, float duration, float expectedCollectTime)
    {
        suckStart = visual.position;
        suckControl = trunkPosition - truckForward * entryBackDistance + Vector3.up * arcHeight;
        suckEnd = trunkPosition;
        suckDuration = Mathf.Max(0.01f, duration);
        this.expectedCollectTime = expectedCollectTime;
        phase = Phase.Sucking;
        phaseStartTime = Time.time;
    }

    private void LateUpdate()
    {
        if (phase == Phase.Idle)
        {
            return;
        }

        // 디스폰된 상자는 곧 파괴되므로 네트워크 상태를 읽지 않습니다.
        if (item == null || item.Object == null || !item.Object.IsValid)
        {
            return;
        }

        // 연출 도중 누가 주우면 판매에서 빠지므로 원래 모습으로 되돌립니다.
        if (!item.IsWorldItemReadyAndFree)
        {
            Restore();
            return;
        }

        float elapsed = Time.time - phaseStartTime;
        switch (phase)
        {
            case Phase.Shaking:
                ApplyShake(elapsed);
                break;
            case Phase.Sucking:
                ApplySuck(elapsed);
                break;
            case Phase.Gone:
                // 들어간 뒤 바로가 아니라, 회수 예정 시각과 들어간 시각 중 늦은 쪽에서 유예 시간이 지나야 판매 취소로 봅니다.
                if (Time.time >= Mathf.Max(phaseStartTime, expectedCollectTime) + RestoreGraceSeconds)
                {
                    Restore();
                }

                break;
        }
    }

    private void OnDisable()
    {
        Restore();
    }

    private void ApplyShake(float elapsed)
    {
        float strength = Mathf.Clamp01(elapsed / shakeRampSeconds);
        float time = elapsed * shakeFrequency;
        Vector3 offset = new(
            Mathf.PerlinNoise(noiseSeed, time) - 0.5f,
            Mathf.PerlinNoise(noiseSeed + 10f, time) - 0.5f,
            Mathf.PerlinNoise(noiseSeed + 20f, time) - 0.5f);
        visual.localPosition = restLocalPosition + visual.parent.InverseTransformVector(offset * (2f * shakeDistance * strength));
        visual.localRotation = restLocalRotation * Quaternion.Euler(
            (Mathf.PerlinNoise(noiseSeed + 30f, time) - 0.5f) * 2f * shakeAngle * strength,
            0f,
            (Mathf.PerlinNoise(noiseSeed + 40f, time) - 0.5f) * 2f * shakeAngle * strength);
    }

    private void ApplySuck(float elapsed)
    {
        float progress = Mathf.Clamp01(elapsed / suckDuration);

        // 처음엔 천천히 끌려가다 트렁크에 가까워질수록 빨라집니다.
        float eased = progress * progress;
        float inverse = 1f - eased;
        visual.position = inverse * inverse * suckStart +
                          2f * inverse * eased * suckControl +
                          eased * eased * suckEnd;
        visual.localScale = restLocalScale * Mathf.Lerp(1f, endScale, eased);
        if (progress >= 1f)
        {
            // 회수될 때까지 트렁크 안에 남은 모델이 보이지 않게 크기를 0으로 둡니다.
            visual.localScale = Vector3.zero;
            phase = Phase.Gone;
            phaseStartTime = Time.time;
        }
    }

    private void Restore()
    {
        phase = Phase.Idle;
        visual.localPosition = restLocalPosition;
        visual.localRotation = restLocalRotation;
        visual.localScale = restLocalScale;
    }
}
