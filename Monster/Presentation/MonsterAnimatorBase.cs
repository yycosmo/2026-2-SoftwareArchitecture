using UnityEngine;

/// <summary>
/// 모든 몬스터 표현 컴포넌트가 공유하는 Animator 동기화와 이동 재생 속도 계산을
/// 담당합니다. 몬스터별 파라미터와 이동 표현 차이는 보호된 확장 지점에서 처리합니다.
/// 섬광탄 기절(MonsterAIBase.IsStunned) 중에는 'Flash Stun' 레이어의 쓰러짐·비틀거림·일어남 동작을 덮어쓰고,
/// 그 레이어가 없는 몬스터(기사)는 맞은 순간의 자세로 굳습니다.
/// </summary>
public abstract class MonsterAnimatorBase : MonoBehaviour
{
    protected const float PatrolNormalizedSpeed = 0.5f;
    protected const float ChaseNormalizedSpeed = 1f;

    /// <summary>
    /// [몬스터 기절 자세] 기절 동작을 재생하는 Animator 레이어 이름입니다.
    /// MonsterFlashStunPoseSetup(Tools/Monsters 메뉴)이 해골·집사 Animator에 이 이름으로 만듭니다. 없으면 기절하는 순간의 자세로 굳습니다.
    /// </summary>
    public const string FlashStunLayerName = "Flash Stun";

    /// <summary>
    /// [몬스터 기절 자세] 기절이 시작될 때 처음부터 재생하는 쓰러짐 상태 이름입니다. 이후 반복·끝 상태로의 전이는 Animator가 맡습니다.
    /// </summary>
    public const string StunStartStateName = "StunStart";

    /// <summary>
    /// [몬스터 기절 자세] 남은 기절 시간(초)을 넘기는 float 파라미터입니다. 끝 클립 길이보다 짧아지면 Animator가 일어서기로 넘어갑니다.
    /// </summary>
    public const string StunRemainingParameterName = "StunRemaining";

    private static readonly int StunStartStateHash = Animator.StringToHash(StunStartStateName);
    private static readonly int StunRemainingHash = Animator.StringToHash(StunRemainingParameterName);

    // 기절 시작·끝에 Flash Stun 레이어 가중치를 올리고 내리는 시간(초)입니다.
    private const float StunPoseBlendSeconds = 0.25f;

    private static readonly int NormalizedSpeedHash =
        Animator.StringToHash("NormalizedSpeed");
    private static readonly int LocomotionPlaybackSpeedHash =
        Animator.StringToHash("LocomotionPlaybackSpeed");
    private static readonly int IsChasingHash = Animator.StringToHash("IsChasing");
    private static readonly int IsAttackingHash = Animator.StringToHash("IsAttacking");
    private static readonly int IsDeadHash = Animator.StringToHash("IsDead");
    private static readonly int AttackPlaybackSpeedHash =
        Animator.StringToHash("AttackPlaybackSpeed");
    private static readonly int AttackTriggerHash = Animator.StringToHash("Attack");
    private static readonly int HitTriggerHash = Animator.StringToHash("Hit");
    // Locomotion 정지 자리의 IdleTurn 블렌드(-1 왼쪽 회전, 0 Idle, 1 오른쪽 회전)를 고르는 값입니다.
    private static readonly int TurnDirectionHash = Animator.StringToHash("TurnDirection");

    // IdleTurn의 회전 클립(Kevin Iglesias HumanM@Turn01_Left/Right)이 1배속에서 도는 초당 각도입니다.
    // 제자리에서 이보다 빨리 돌면 그 비율만큼 빨리 재생해 발걸음을 맞춥니다.
    private const float TurnClipDegreesPerSecond = 90f;

    [Header("연결")]
    [Tooltip("몬스터의 애니메이션을 재생하는 자식 Animator입니다.")]
    [SerializeField] private Animator animator;

    private float speedDampTime = 0.15f;
    private float movementStartSpeed = 0.2f;
    private float movementStopSpeed = 0.05f;
    private float attackClipDuration = 2f;

    private MonsterAIBase monsterAI;
    private IMonsterPresentationStateSource presentationStateSource;
    private IMonsterDefinitionSource definitionSource;
    private MonsterAttack monsterAttack;
    private NetworkHealth monsterHealth;

    private Vector3 previousPosition;
    private Vector3 smoothedVelocity;
    private float previousYaw;
    // 화면에 보이는 몸의 초당 회전 각도입니다. 오른쪽(위에서 볼 때 시계 방향)이 양수입니다.
    private float smoothedYawSpeed;
    private float smoothedLocomotionPlaybackSpeed = 1f;
    private int lastAttackSequence;
    private int lastHitReactionSequence;
    private bool isLocomotionMoving;
    private bool wasNetworkReady;
    private int lowerBodyLayer = -1;
    private float lowerBodyWeight;

    // [몬스터 기절 자세] Flash Stun 레이어 순번과 현재 가중치, 직전 프레임의 기절 여부입니다.
    private int stunPoseLayer = -1;
    private float stunPoseWeight;
    private bool wasStunned;

    protected Animator TargetAnimator => animator;
    protected virtual bool SupportsHitReaction => true;
    protected virtual bool RejectTeleportSpeedSamples => true;
    protected virtual bool SetNormalizedSpeedWhileStopped => false;
    /// <summary>
    /// false면 공격 중에도 측정 속도로 Locomotion을 돌립니다. 공격 클립이 상체 레이어에 있어 다리가 비는 몬스터용입니다.
    /// </summary>
    protected virtual bool ForceIdleWhileAttacking => true;
    protected virtual float StoppedLocomotionPlaybackSpeed => 1f;

    protected virtual void Awake()
    {
        EnsureReferences();
        ApplyDefinition();
        ConfigureAnimator();
        lowerBodyLayer = animator != null ? animator.GetLayerIndex("Lower Body") : -1;
        stunPoseLayer = animator != null ? animator.GetLayerIndex(FlashStunLayerName) : -1;
        wasNetworkReady = false;
        ResetPositionSample();
    }

    protected virtual void OnEnable()
    {
        EnsureReferences();
        ApplyDefinition();
        ConfigureAnimator();
        wasNetworkReady = false;
        ResetPositionSample();
    }

    protected virtual void OnDisable()
    {
        ResetOneShotTriggers();
        ResetMonsterSpecificParameters();
        ResetLocomotionState();
        wasNetworkReady = false;
        // 다시 켜질 때 지난 기절 자세가 남지 않게 합니다. Animator도 레이어 가중치를 기본값(0)으로 되돌립니다.
        stunPoseWeight = 0f;
        wasStunned = false;
    }

    protected virtual void OnValidate()
    {
        EnsureReferences();
        ApplyDefinition();
        ConfigureAnimator();
    }

    protected virtual void LateUpdate()
    {
        if (animator == null)
        {
            return;
        }

        animator.applyRootMotion = false;
        animator.speed = 1f;

        if (!IsNetworkReady())
        {
            ResetOneShotTriggers();
            ResetLocomotionState();
            wasNetworkReady = false;
            ResetPositionSample();
            ApplyParameters(0f, 1f, 0f, false, false, false, true);
            ApplyStunPose(false, 0f);
            return;
        }

        MonsterPresentationState presentationState =
            presentationStateSource.PresentationState;
        if (!wasNetworkReady)
        {
            wasNetworkReady = true;
            CacheEventSequences(presentationState);
            ResetOneShotTriggers();
            ResetLocomotionState();
            ResetPositionSample();
            ApplyParameters(0f, 1f, 0f, false, false, false, true);
            return;
        }

        float measuredSpeed = MeasureRenderedSpeed(out float renderedSpeed);
        float yawSpeed = MeasureRenderedYawSpeed();
        bool isDead = monsterHealth.IsDead;
        bool isAttacking = !isDead && monsterAttack.IsAttacking;
        bool isHitReacting =
            !isDead && SupportsHitReaction && presentationState.IsHitReacting;
        bool isChasing = !isDead && presentationState.IsChasing;
        // 섬광탄 기절은 호스트가 복제한 기절 타이머로 각 클라이언트가 읽습니다. 기절 중에는 제자리에 서 있으므로 걷기도 멈춥니다.
        bool isStunned = !isDead && monsterAI.IsStunned;
        // 기절 레이어가 없는 몬스터는 Animator 시간을 멈춰 맞은 순간 자세로 굳습니다. 속도가 0이어도 블렌드 값이나 레이어 가중치가
        // 바뀌면 자세가 움직이므로 기절 동안은 파라미터도 그대로 둡니다. 기절이 끝나면 위에서 speed를 1로 되돌려 멈춘 곳부터 이어 갑니다.
        if (isStunned && stunPoseLayer < 0)
        {
            animator.speed = 0f;
            return;
        }

        bool forceIdle =
            isDead || (isAttacking && ForceIdleWhileAttacking) || isHitReacting || isStunned;

        ResolveLocomotionParameters(
            renderedSpeed,
            measuredSpeed,
            yawSpeed,
            isChasing,
            forceIdle,
            out float normalizedSpeed,
            out float locomotionPlaybackSpeed,
            out float turnDirection);

        ApplyParameters(
            normalizedSpeed,
            locomotionPlaybackSpeed,
            turnDirection,
            isChasing,
            isAttacking,
            isDead,
            forceIdle);
        ApplyOneShotAnimations(presentationState);
        ApplyStunPose(isStunned, isStunned ? monsterAI.StunRemainingSeconds : 0f);
    }

    /// <summary>
    /// [몬스터 기절 자세] 기절이 시작되면 쓰러짐(StunStart) 상태를 처음부터 재생하고, Flash Stun 레이어 가중치를
    /// StunPoseBlendSeconds에 걸쳐 1로 올립니다. 쓰러진 뒤에는 비틀거림을 반복하다가, 매 프레임 넘기는 남은 기절 시간이
    /// 일어남 클립 길이보다 짧아지면 Animator가 일어서기로 넘어가 기절이 끝나는 순간 일어선 자세가 됩니다.
    /// 기절이 끝나면 같은 시간에 걸쳐 가중치를 0으로 내려 원래 동작으로 돌아갑니다. 레이어가 없는 Animator면 아무것도 하지 않습니다.
    /// 모델이 껐다 켜지면 Animator가 레이어 가중치를 기본값으로 되돌리므로 매 프레임 다시 적용합니다.
    /// </summary>
    private void ApplyStunPose(bool isStunned, float stunRemaining)
    {
        if (stunPoseLayer < 0 || animator == null)
        {
            return;
        }

        animator.SetFloat(StunRemainingHash, stunRemaining);
        if (isStunned && !wasStunned)
        {
            animator.Play(StunStartStateHash, stunPoseLayer, 0f);
        }

        wasStunned = isStunned;
        stunPoseWeight = Mathf.MoveTowards(
            stunPoseWeight,
            isStunned ? 1f : 0f,
            Time.deltaTime / StunPoseBlendSeconds);
        animator.SetLayerWeight(stunPoseLayer, stunPoseWeight);
    }

    private bool IsNetworkReady()
    {
        return monsterAI != null && monsterAI.Object != null &&
               monsterAI.Object.IsValid &&
               presentationStateSource != null &&
               monsterAttack != null && monsterAttack.Object != null &&
               monsterAttack.Object.IsValid &&
               monsterHealth != null && monsterHealth.Object != null &&
               monsterHealth.Object.IsValid;
    }

    private void ResolveLocomotionParameters(
        float renderedSpeed,
        float measuredSpeed,
        float yawSpeed,
        bool isChasing,
        bool forceIdle,
        out float normalizedSpeed,
        out float playbackSpeed,
        out float turnDirection)
    {
        normalizedSpeed = 0f;
        playbackSpeed = 1f;
        turnDirection = 0f;

        if (forceIdle)
        {
            ResetLocomotionState();
            smoothedVelocity = Vector3.zero;
            return;
        }

        bool startedMoving = false;
        if (renderedSpeed > Mathf.Max(movementStartSpeed, Mathf.Epsilon) &&
            !isLocomotionMoving)
        {
            isLocomotionMoving = true;
            startedMoving = true;
        }

        if (isLocomotionMoving && renderedSpeed <= movementStopSpeed)
        {
            isLocomotionMoving = false;
            smoothedVelocity = Vector3.zero;
        }

        if (!isLocomotionMoving)
        {
            normalizedSpeed = SetNormalizedSpeedWhileStopped
                ? ResolveNormalizedSpeed(isChasing)
                : 0f;
            // 제자리에서 돌면 IdleTurn의 회전 클립으로 발을 디디고, 도는 속도가 클립보다 빠른 만큼 빨리 재생합니다.
            turnDirection = Mathf.Clamp(yawSpeed / TurnClipDegreesPerSecond, -1f, 1f);
            playbackSpeed = Mathf.Max(
                StoppedLocomotionPlaybackSpeed,
                Mathf.Abs(yawSpeed) / TurnClipDegreesPerSecond);
            return;
        }

        normalizedSpeed = ResolveNormalizedSpeed(isChasing);
        float playbackMoveSpeed = startedMoving
            ? renderedSpeed
            : measuredSpeed;
        float targetPlaybackSpeed = GetLocomotionPlaybackSpeed(
            playbackMoveSpeed,
            isChasing);
        smoothedLocomotionPlaybackSpeed =
            startedMoving || speedDampTime <= Mathf.Epsilon
                ? targetPlaybackSpeed
                : Mathf.Lerp(
                    smoothedLocomotionPlaybackSpeed,
                    targetPlaybackSpeed,
                    Mathf.Min(1f, Time.deltaTime / speedDampTime));
        smoothedLocomotionPlaybackSpeed = AdjustLocomotionPlaybackSpeed(
            smoothedLocomotionPlaybackSpeed);
        playbackSpeed = smoothedLocomotionPlaybackSpeed;
    }

    protected virtual float ResolveNormalizedSpeed(bool isChasing)
    {
        return isChasing ? ChaseNormalizedSpeed : PatrolNormalizedSpeed;
    }

    protected virtual float AdjustLocomotionPlaybackSpeed(float playbackSpeed)
    {
        return playbackSpeed;
    }

    protected virtual void ApplyMonsterSpecificParameters(bool forceIdle)
    {
    }

    protected virtual void ResetMonsterSpecificParameters()
    {
    }

    protected virtual void EnsureMonsterSpecificReferences()
    {
    }

    private void ApplyOneShotAnimations(MonsterPresentationState state)
    {
        bool attackStarted = monsterAttack.AttackSequence != lastAttackSequence;
        bool hitReactionStarted =
            SupportsHitReaction &&
            state.HitReactionSequence != lastHitReactionSequence;

        lastAttackSequence = monsterAttack.AttackSequence;
        lastHitReactionSequence = state.HitReactionSequence;

        if (hitReactionStarted && !monsterHealth.IsDead)
        {
            animator.ResetTrigger(AttackTriggerHash);
            animator.SetTrigger(HitTriggerHash);
            return;
        }

        if (attackStarted && !monsterHealth.IsDead)
        {
            if (SupportsHitReaction)
            {
                animator.ResetTrigger(HitTriggerHash);
            }

            animator.SetTrigger(AttackTriggerHash);
        }
    }

    private void CacheEventSequences(MonsterPresentationState state)
    {
        lastAttackSequence = monsterAttack.AttackSequence;
        lastHitReactionSequence = state.HitReactionSequence;
    }

    private void ResetOneShotTriggers()
    {
        if (animator == null)
        {
            return;
        }

        animator.ResetTrigger(AttackTriggerHash);
        if (SupportsHitReaction)
        {
            animator.ResetTrigger(HitTriggerHash);
        }
    }

    private float MeasureRenderedSpeed(out float renderedSpeed)
    {
        Vector3 currentPosition = transform.position;
        Vector3 positionDelta = currentPosition - previousPosition;
        positionDelta.y = 0f;
        previousPosition = currentPosition;

        if (Time.deltaTime <= Mathf.Epsilon)
        {
            renderedSpeed = 0f;
            return 0f;
        }

        float chaseMoveSpeed = monsterAI.ChaseMoveSpeed;
        if (chaseMoveSpeed <= Mathf.Epsilon)
        {
            smoothedVelocity = Vector3.zero;
            renderedSpeed = 0f;
            return 0f;
        }

        renderedSpeed = positionDelta.magnitude / Time.deltaTime;
        if (RejectTeleportSpeedSamples && renderedSpeed > chaseMoveSpeed * 2f)
        {
            smoothedVelocity = Vector3.zero;
            renderedSpeed = 0f;
            return 0f;
        }

        Vector3 measuredVelocity = positionDelta / Time.deltaTime;
        if (!isLocomotionMoving &&
            renderedSpeed > Mathf.Max(movementStartSpeed, Mathf.Epsilon))
        {
            smoothedVelocity = measuredVelocity;
            return renderedSpeed;
        }

        float smoothingWeight = speedDampTime <= Mathf.Epsilon
            ? 1f
            : Mathf.Min(1f, Time.deltaTime / speedDampTime);
        smoothedVelocity = Vector3.Lerp(
            smoothedVelocity,
            measuredVelocity,
            smoothingWeight);
        return smoothedVelocity.magnitude;
    }

    /// <summary>
    /// 화면에 보이는 몸의 초당 회전 각도를 잽니다. 회전은 호스트가 정해 복제하므로, 각 클라이언트가 보이는 대로 재면
    /// 제자리 회전 동작을 맞추는 데 네트워크 상태가 따로 필요 없습니다.
    /// </summary>
    private float MeasureRenderedYawSpeed()
    {
        float yaw = transform.eulerAngles.y;
        float deltaYaw = Mathf.DeltaAngle(previousYaw, yaw);
        previousYaw = yaw;
        if (Time.deltaTime <= Mathf.Epsilon)
        {
            return smoothedYawSpeed;
        }

        float yawSpeed = deltaYaw / Time.deltaTime;
        smoothedYawSpeed = speedDampTime <= Mathf.Epsilon
            ? yawSpeed
            : Mathf.Lerp(
                smoothedYawSpeed,
                yawSpeed,
                Mathf.Min(1f, Time.deltaTime / speedDampTime));
        return smoothedYawSpeed;
    }

    private void ApplyParameters(
        float normalizedSpeed,
        float locomotionPlaybackSpeed,
        float turnDirection,
        bool isChasing,
        bool isAttacking,
        bool isDead,
        bool forceIdle)
    {
        // Idle↔Walk처럼 자세가 크게 다른 클립 사이를 부드럽게 블렌드하도록 완화합니다.
        animator.SetFloat(NormalizedSpeedHash, normalizedSpeed, speedDampTime, Time.deltaTime);
        animator.SetFloat(TurnDirectionHash, turnDirection, speedDampTime, Time.deltaTime);
        animator.SetFloat(
            LocomotionPlaybackSpeedHash,
            locomotionPlaybackSpeed);
        animator.SetFloat(
            AttackPlaybackSpeedHash,
            GetAttackPlaybackSpeed());
        animator.SetBool(IsChasingHash, isChasing);
        animator.SetBool(IsAttackingHash, isAttacking);
        animator.SetBool(IsDeadHash, isDead);
        ApplyLowerBodyWeight();
        ApplyMonsterSpecificParameters(forceIdle);
    }

    /// <summary>
    /// Upper Body와 동기화된 Lower Body 레이어 가중치입니다. 멈춰 서서 휘두를 땐 공격 클립의 다리(디딤·무게 이동)를 쓰고,
    /// 움직이는 동안은 Locomotion 다리를 둡니다. 모델이 껐다 켜지면 가중치가 기본값으로 돌아가므로 매 프레임 적용합니다.
    /// </summary>
    private void ApplyLowerBodyWeight()
    {
        if (lowerBodyLayer < 0)
        {
            return;
        }

        float targetWeight = isLocomotionMoving ? 0f : 1f;
        lowerBodyWeight = speedDampTime <= Mathf.Epsilon
            ? targetWeight
            : Mathf.Lerp(
                lowerBodyWeight,
                targetWeight,
                Mathf.Min(1f, Time.deltaTime / speedDampTime));
        animator.SetLayerWeight(lowerBodyLayer, lowerBodyWeight);
    }

    private float GetAttackPlaybackSpeed()
    {
        if (monsterAttack == null || monsterAttack.AttackDuration <= Mathf.Epsilon)
        {
            return 1f;
        }

        return attackClipDuration / monsterAttack.AttackDuration;
    }

    private float GetLocomotionPlaybackSpeed(
        float moveSpeed,
        bool isChasing)
    {
        float configuredMoveSpeed = isChasing
            ? monsterAI.ChaseMoveSpeed
            : monsterAI.PatrolMoveSpeed;
        if (configuredMoveSpeed <= Mathf.Epsilon)
        {
            return 1f;
        }

        return Mathf.Max(0f, moveSpeed / configuredMoveSpeed);
    }

    private void ResetPositionSample()
    {
        previousPosition = transform.position;
        smoothedVelocity = Vector3.zero;
        previousYaw = transform.eulerAngles.y;
        smoothedYawSpeed = 0f;
    }

    private void ResetLocomotionState()
    {
        isLocomotionMoving = false;
        smoothedLocomotionPlaybackSpeed = 1f;
    }

    private void EnsureReferences()
    {
        if (animator == null)
        {
            animator = GetComponentInChildren<Animator>(true);
        }

        if (monsterAI == null)
        {
            monsterAI = GetComponent<MonsterAIBase>();
        }

        presentationStateSource ??=
            GetComponent<IMonsterPresentationStateSource>();
        definitionSource ??= GetComponent<IMonsterDefinitionSource>();

        if (monsterAttack == null)
        {
            monsterAttack = GetComponent<MonsterAttack>();
        }

        if (monsterHealth == null)
        {
            monsterHealth = GetComponent<NetworkHealth>();
        }

        EnsureMonsterSpecificReferences();
    }

    private void ApplyDefinition()
    {
        MonsterAnimationConfig config = definitionSource?.Definition?.Animation;
        if (config == null)
        {
            return;
        }

        speedDampTime = Mathf.Max(0f, config.SpeedDampTime);
        movementStopSpeed = Mathf.Max(0f, config.MovementStopSpeed);
        movementStartSpeed = Mathf.Max(
            movementStopSpeed,
            config.MovementStartSpeed);
        attackClipDuration = Mathf.Max(0.01f, config.AttackClipDuration);
    }

    private void ConfigureAnimator()
    {
        if (animator == null)
        {
            return;
        }

        animator.applyRootMotion = false;
        animator.speed = 1f;
    }
}
