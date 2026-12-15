using UnityEngine;

/// <summary>
/// 캐릭터 눈꺼풀을 상황에 따라 감기고 뜨게 합니다. 모든 연출이 같은 규칙을 따릅니다.
/// - 곡선: 모든 값이 같은 임계 감쇠 곡선(SmoothDamp)으로 목표값을 따라갑니다.
/// - 속도: 반사 동작(깜빡임·피격·섬광·찡그림)은 fastSmoothTime, 상태 변화(사망)는 slowSmoothTime입니다.
/// - 모양: 뜸, 찡그림(손전등, 위 squintUpperClosedness + 아래 squintLowerClosedness), 반쯤(사망, deadClosedness),
///   완전히(깜빡임·피격·섬광)입니다.
/// - 섬광: 하얀 화면이 떠 있는 동안(유지 + 걷힘) 꽉 감고, 다 걷히면 뜹니다.
/// - 겹침: 연출별 값 중 가장 많이 감긴 값을 씁니다. 찡그린 채 깜빡이면 찡그림 → 완전히 → 찡그림으로 이어집니다.
/// 에셋 눈꺼풀은 눈 뒤쪽 절반을 덮는 반구 메쉬이고, 로컬 X축으로 돌리면 앞으로 넘어와 눈을 덮습니다(음수는 위에서, 양수는 아래에서).
/// 하나만 돌리면 뒤쪽 흰자가 드러나므로 원래 눈꺼풀은 그대로 두고, 위에 겹친 조금 큰 복사본(위 1.03배, 아래 1.015배)만 돌립니다.
/// 클라이언트마다 따로 도는 로컬 연출입니다. 섬광과 손전등은 각 클라이언트가 이 플레이어의 렌더 시선으로 화면 연출과 같은 규칙
/// (FlashbangItemDefinition.TryGetGlare, LightDazzleFlare.IsDazzling)을 적용해 판정하고, 피격은 복제된 피격 횟수를 읽습니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerLook), typeof(PlayerHitReaction))]
public sealed class PlayerEyelids : MonoBehaviour
{
    // 깜빡임은 이만큼 감기면 바로 다시 뜨기 시작합니다. SmoothDamp는 목표에 끝없이 다가가므로 1 대신 씁니다.
    private const float BlinkTurnAroundClosedness = 0.95f;

    [Header("눈꺼풀")]
    [Tooltip("생존 리그 머리 본 아래, 원래 눈꺼풀 위에 겹친 윗눈꺼풀 복사본 eyelid.L.upper, eyelid.R.upper입니다.")]
    [SerializeField] private Transform[] upperEyelids;

    [Tooltip("생존 리그 머리 본 아래, 원래 눈꺼풀 위에 겹친 아랫눈꺼풀 복사본 eyelid.L.lower, eyelid.R.lower입니다. 손전등에 찡그릴 때만 올라옵니다.")]
    [SerializeField] private Transform[] lowerEyelids;

    [Tooltip("죽었을 때 보이는 래그돌의 윗눈꺼풀 복사본 eyelid.L.upper, eyelid.R.upper입니다.")]
    [SerializeField] private Transform[] ragdollEyelids;

    [Tooltip("완전히 감았을 때 윗눈꺼풀의 로컬 X축 회전(도)입니다. 음수면 위에서 내려옵니다. 아랫눈꺼풀은 같은 크기로 반대 방향으로 돕니다.")]
    [SerializeField] private float closedAngle = -180f;

    [Header("정도")]
    [Tooltip("죽었을 때(래그돌) 감는 정도입니다. 0이면 뜬 상태, 1이면 완전히 감은 상태입니다.")]
    [SerializeField, Range(0f, 1f)] private float deadClosedness = 0.5f;

    [Tooltip("손전등에 찡그릴 때 윗눈꺼풀이 내려오는 정도입니다. 위아래 틈은 (1 - 위 - 아래) × 180도입니다(0.46·0.46 → 약 14도, 눈동자 가운데).")]
    [SerializeField, Range(0f, 1f)] private float squintUpperClosedness = 0.46f;

    [Tooltip("손전등에 찡그릴 때 아랫눈꺼풀이 올라오는 정도입니다. 0이면 그대로, 1이면 아래에서 완전히 덮습니다.")]
    [SerializeField, Range(0f, 1f)] private float squintLowerClosedness = 0.46f;

    [Header("속도")]
    [Tooltip("반사 동작(깜빡임·피격·섬광·찡그림)의 SmoothDamp smoothTime(초)입니다. 이 값의 약 2.5배 시간에 거의 다 움직입니다(0.04 → 약 0.1초).")]
    [SerializeField, Min(0.001f)] private float fastSmoothTime = 0.04f;

    [Tooltip("상태 변화(사망)의 SmoothDamp smoothTime(초)입니다. 이 값의 약 2.5배 시간에 거의 다 움직입니다(0.25 → 약 0.6초).")]
    [SerializeField, Min(0.001f)] private float slowSmoothTime = 0.25f;

    [Header("상황")]
    [Tooltip("깜빡임 사이 간격(초)의 최소, 최대입니다. 그 사이에서 무작위로 고릅니다.")]
    [SerializeField] private Vector2 blinkInterval = new(2f, 6f);

    private PlayerLook look;
    private PlayerStatus status;
    private PlayerHitReaction hitReaction;
    private Quaternion[] upperOpenRotations;
    private Quaternion[] lowerOpenRotations;
    private Quaternion[] ragdollOpenRotations;

    // 연출별 값입니다. 윗눈꺼풀은 이 중 가장 많이 감긴 값을 쓰고, 아랫눈꺼풀은 찡그림 값만 씁니다.
    private SmoothedLid blink;
    private SmoothedLid squint;
    // 섬광으로 꽉 감는 값입니다.
    private SmoothedLid glare;
    private SmoothedLid ragdoll;

    private float nextBlinkTime;
    private bool isBlinkClosing;

    // 섬광으로 생긴 하얀 화면이 다 걷히는 시각입니다. 이때까지 눈을 꽉 감습니다.
    private float glareEndTime = float.NegativeInfinity;

    private int lastHitReactionSequence;
    private bool hasHitReactionSequence;

    /// <summary>
    /// 눈꺼풀 감김 값 하나를 임계 감쇠 곡선(SmoothDamp)으로 목표값까지 부드럽게 움직입니다. 모든 연출이 이 곡선을 함께 씁니다.
    /// </summary>
    private struct SmoothedLid
    {
        public float Value;
        private float velocity;

        public void MoveTo(float target, float smoothTime)
        {
            Value = Mathf.SmoothDamp(Value, target, ref velocity, smoothTime);
        }

        public void Set(float value)
        {
            Value = value;
            velocity = 0f;
        }
    }

    private void Awake()
    {
        look = GetComponent<PlayerLook>();
        status = GetComponent<PlayerStatus>();
        hitReaction = GetComponent<PlayerHitReaction>();
        upperOpenRotations = GetLocalRotations(upperEyelids);
        lowerOpenRotations = GetLocalRotations(lowerEyelids);
        ragdollOpenRotations = GetLocalRotations(ragdollEyelids);
        ScheduleNextBlink();
    }

    private void OnEnable()
    {
        FlashbangItem.DetonationPresented += OnFlashbangDetonated;
    }

    private void OnDisable()
    {
        FlashbangItem.DetonationPresented -= OnFlashbangDetonated;
    }

    private void OnFlashbangDetonated(Vector3 source, FlashbangItemDefinition settings)
    {
        if (settings.TryGetGlare(
                look.RenderViewOrigin,
                look.RenderViewRotation * Vector3.forward,
                source,
                out FlashDistanceStep step))
        {
            glareEndTime = Time.time + step.HoldSeconds + step.FadeSeconds;
        }
    }

    private void LateUpdate()
    {
        if (status.IsNetworkSpawned)
        {
            FlinchOnHit();
        }

        if (Time.time >= nextBlinkTime)
        {
            StartBlink();
        }

        blink.MoveTo(isBlinkClosing ? 1f : 0f, fastSmoothTime);
        if (blink.Value >= BlinkTurnAroundClosedness)
        {
            isBlinkClosing = false;
        }

        // 찡그림 값은 0~1이고, 위아래 눈꺼풀이 각자의 찡그림 정도에 이 값을 곱해 함께 움직입니다.
        squint.MoveTo(IsDazzled() ? 1f : 0f, fastSmoothTime);
        glare.MoveTo(Time.time < glareEndTime ? 1f : 0f, fastSmoothTime);

        float upper = Mathf.Max(Mathf.Max(blink.Value, glare.Value), squintUpperClosedness * squint.Value);
        ApplyRotation(upperEyelids, upperOpenRotations, closedAngle * upper);
        ApplyRotation(lowerEyelids, lowerOpenRotations, -closedAngle * squintLowerClosedness * squint.Value);

        // 살아 있는 동안 래그돌 값은 생존 리그를 따라 두었다가, 죽어 래그돌이 켜지면 그 값에서 천천히 deadClosedness까지 감깁니다.
        // 사망 전환 때 RagdollController가 생존 리그 자세를 래그돌 전체에 복사해 눈꺼풀도 덮어쓰므로 매 프레임 다시 씁니다.
        if (ragdollEyelids[0].gameObject.activeInHierarchy)
        {
            ragdoll.MoveTo(deadClosedness, slowSmoothTime);
        }
        else
        {
            ragdoll.Set(upper);
        }

        ApplyRotation(ragdollEyelids, ragdollOpenRotations, closedAngle * ragdoll.Value);
    }

    // 맞으면(복제되는 피격 횟수가 바뀌면) 바로 한 번 깜빡여 움찔합니다.
    // 처음 읽은 값은 스폰·늦은 입장 때 움찔하지 않도록 기준으로만 씁니다.
    private void FlinchOnHit()
    {
        int sequence = hitReaction.HitReactionSequence;
        if (hasHitReactionSequence && sequence != lastHitReactionSequence)
        {
            StartBlink();
        }

        lastHitReactionSequence = sequence;
        hasHitReactionSequence = true;
    }

    // 켜진 눈부심 광원 중 하나라도 이 플레이어의 눈을 비추면 찡그립니다.
    private bool IsDazzled()
    {
        Vector3 eyePosition = look.RenderViewOrigin;
        Vector3 eyeForward = look.RenderViewRotation * Vector3.forward;
        var lights = LightDazzleFlare.Active;
        for (int i = 0; i < lights.Count; i++)
        {
            if (lights[i].IsDazzling(eyePosition, eyeForward))
            {
                return true;
            }
        }

        return false;
    }

    private void StartBlink()
    {
        isBlinkClosing = true;
        ScheduleNextBlink();
    }

    private void ScheduleNextBlink()
    {
        nextBlinkTime = Time.time + Random.Range(blinkInterval.x, blinkInterval.y);
    }

    private static void ApplyRotation(Transform[] lids, Quaternion[] openRotations, float angle)
    {
        Quaternion closeRotation = Quaternion.AngleAxis(angle, Vector3.right);
        for (int i = 0; i < lids.Length; i++)
        {
            lids[i].localRotation = openRotations[i] * closeRotation;
        }
    }

    private static Quaternion[] GetLocalRotations(Transform[] transforms)
    {
        Quaternion[] rotations = new Quaternion[transforms.Length];
        for (int i = 0; i < transforms.Length; i++)
        {
            rotations[i] = transforms[i].localRotation;
        }

        return rotations;
    }
}
