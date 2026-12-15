using Fusion;
using UnityEngine;

public enum SkeletonMonsterState
{
    Dormant,
    Patrol,
    Chase,
    Hit,
    Dead,
    Search,
    Notice
}

/// <summary>
/// 낮/황혼에는 뼈 더미(사망 상태)로 있다가 밤이 깊어지면서 하나씩 일어나 정원 곳곳을 배회하고, 플레이어를
/// 보면 그쪽으로 돌아서서 잠시 있다가(Notice) 추격하는 스켈레톤 몬스터의 상태 머신입니다. 언제 일어나는지(밤 차례,
/// 근처를 지나가는 플레이어, 쓰러진 뒤 부활 대기)는 SkeletonRiseSchedule이 정합니다. 일어날 때 가까이 있는 플레이어는
/// 깨운 플레이어든 쓰러뜨리고 곁에 남은 플레이어든 다 일어나면 제자리에서 그쪽으로 돌아선 뒤 바로 쫓습니다.
/// 추격 중에는 멈추지 않고 따라가며 상체로 휘두르므로, 걸어서 도망치는 플레이어는 등 뒤에서 맞습니다.
/// 추격 중인 플레이어를 시야에서 놓쳐도 잠시(SightMemorySeconds)는 위치를 알고 쫓고,
/// 그 뒤에는 마지막 위치로 가서 잠시 둘러본 뒤(Search) 배회로 돌아갑니다. 배회 목적지 샘플링과 추격 경로 재계산은
/// ButlerMonsterAI와 공통으로 사용하는 MonsterWanderMovement와
/// MonsterChasePathfinder에 위임합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(MonsterMotor))]
[RequireComponent(typeof(MonsterVision))]
public sealed class SkeletonMonsterAI : MonsterAIBase, IDamageGate
{
    [Header("수치 데이터")]
    [Tooltip("이 몬스터의 체력/공격/시야/이동/피격/배회/애니메이션/부활·추격 기억 수치를 담은 정의 에셋입니다.")]
    [SerializeField] private SkeletonMonsterDefinition definition;

    private float wanderPointReachDistance = 0.3f;
    private float wanderMinimumDistance = 1f;
    private float wanderMaximumDistance;
    private float wanderWaitMinDuration = 1f;
    private float wanderWaitMaxDuration = 3f;

    private float hitStunDuration = 0.5f;
    private float hitReactionCooldown = 0.75f;

    private float reviveDelayMinSeconds = 8f;
    private float reviveDelayMaxSeconds = 14f;
    private float proximityRiseDistance = 4f;
    private float proximityRiseDwellSeconds = 2f;
    private AnimationCurve proximityRiseChanceByNightProgress;
    private float boneReassembleSeconds = 1.5f;
    private float noticeMinSeconds = 0.3f;
    private float noticeMaxSeconds = 1f;
    private float chaseStoppingDistance = 1f;
    private float sightMemorySeconds = 2f;
    private float nightSightMemorySeconds = 2f;
    private float searchWaitSeconds = 3f;

    // 놓친 뒤에도 쫓는 시간은 밤이 깊을수록 낮 값에서 밤 끝 값으로 늘어납니다.
    private float CurrentSightMemorySeconds =>
        Mathf.Lerp(sightMemorySeconds, nightSightMemorySeconds, NightProgress);

    [Networked] public SkeletonMonsterState CurrentState { get; private set; }
    [Networked] public NetworkObject CurrentTarget { get; private set; }
    [Networked] public int HitReactionSequence { get; private set; }
    [Networked] public TickTimer HitStunTimer { get; private set; }
    [Networked] public TickTimer HitReactionCooldownTimer { get; private set; }
    // 활동 시간이 아닐 때 생성되어 처음부터 사망 상태로 시작했는지 알립니다. 뼈 흩어짐 연출이
    // 판 시작 직후 낙하 과정 없이 바닥에 놓인 상태로 표시하는 데 사용하며, 부활하면 해제됩니다.
    [Networked] public NetworkBool StartedAsCorpse { get; private set; }

    public SkeletonMonsterDefinition Definition => definition;
    protected override MonsterDefinition MonsterDefinition => definition;
    // 마지막 위치를 찾아갈 때도 추격 속도로 달리므로 추격과 같은 이동 연출을 씁니다.
    public override MonsterPresentationState PresentationState => new(
        CurrentState == SkeletonMonsterState.Chase ||
        CurrentState == SkeletonMonsterState.Search,
        CurrentState == SkeletonMonsterState.Hit,
        HitReactionSequence);
    protected override float DefaultPatrolMoveSpeed => 2f;
    protected override float DefaultChaseMoveSpeed => 5.5f;
    protected override float DefaultTurnSpeed => 360f;

    /// <summary>
    /// 부활 직후 뼈를 조립하는 동안처럼 Dormant 상태로 비활성화된 동안에는 공격 판정
    /// 자체가 도달하지 않도록 취약 여부를 false로 알립니다.
    /// </summary>
    public bool IsVulnerable => CurrentState != SkeletonMonsterState.Dormant;

    private SkeletonRiseSchedule riseSchedule;
    // 부활 직후 뼈 조립 연출이 끝날 때까지 행동을 미루는 대기 타이머입니다.
    // AI는 State Authority에서만 돌기 때문에 아래 값들은 복제하지 않습니다.
    private TickTimer reviveHoldTimer;
    // 일어나기 시작할 때 가까이 있던 플레이어입니다. 다 일어나면 이 플레이어 쪽으로 제자리에서 돌아선 뒤 쫓습니다.
    private NetworkObject riseTarget;
    // 플레이어를 알아챈 뒤 추격을 시작하기까지 기다리는 시간입니다.
    private TickTimer noticeTimer;
    // 추격 중인 플레이어를 마지막으로 본 뒤 위치를 계속 아는 시간입니다. 보일 때마다 다시 시작합니다.
    private TickTimer sightMemoryTimer;
    private Vector3 searchDestination;
    private bool isSearchWaiting;
    private IReviveable reviveableHealth;
    private NetworkHealth networkHealth;
    // 생성 후 첫 틱에 시간대를 확인해 사망 상태로 시작할지 정했는지 기억합니다.
    // NetworkLifeState.Spawned가 사망 여부를 초기화하므로 Spawned가 아닌 첫 틱에서 처리합니다.
    private bool hasAppliedSpawnPhase;
    private MonsterWanderMovement wanderMovement;
    private MonsterChasePathfinder chasePathfinder;
    private HumanoidMonsterFeedbackAdapter feedbackAdapter;

    protected override void Awake()
    {
        EnsureSkeletonReferences();
        base.Awake();
        ApplyDefinition();
        wanderMovement = new MonsterWanderMovement(
            this,
            motor,
            wanderPointReachDistance,
            wanderMinimumDistance,
            wanderMaximumDistance,
            wanderWaitMinDuration,
            wanderWaitMaxDuration);
        chasePathfinder = new MonsterChasePathfinder(
            motor,
            monsterAttack,
            UnreachableTargetGraceDuration);
        riseSchedule = new SkeletonRiseSchedule(
            reviveDelayMinSeconds,
            reviveDelayMaxSeconds,
            proximityRiseDistance,
            proximityRiseDwellSeconds,
            proximityRiseChanceByNightProgress);

        feedbackAdapter = GetComponent<HumanoidMonsterFeedbackAdapter>();
    }

    /// <summary>
    /// 배회 목적지를 이 영역 안에서만 고르게 합니다. 정원 생성기가 스폰 직전(onBeforeSpawned)에 울타리 안 판정을 넘깁니다.
    /// </summary>
    public void SetPatrolArea(System.Func<Vector3, bool> contains)
    {
        wanderMovement.SetPatrolArea(contains);
    }

    public override void Spawned()
    {
        EnsureSkeletonReferences();
        base.Spawned();

        if (!HasStateAuthority)
        {
            return;
        }

        // [호스트 승계] 복원 스폰이면 네트워크 상태는 스냅샷 값을 유지하고, 스폰 시점 판정(시체로 시작할지)도 이미 끝난 것으로 봅니다.
        if (!Object.IsResume)
        {
            CurrentState = SkeletonMonsterState.Dormant;
            CurrentTarget = null;
            HitReactionSequence = 0;
            HitStunTimer = default;
            HitReactionCooldownTimer = default;
            StartedAsCorpse = false;
        }

        hasAppliedSpawnPhase = Object.IsResume;
        reviveHoldTimer = TickTimer.None;
        riseTarget = null;
        noticeTimer = TickTimer.None;
        sightMemoryTimer = TickTimer.None;
        isSearchWaiting = false;
        riseSchedule.Reset();
        wanderMovement.Reset();
        chasePathfinder.Reset();
        wanderMovement.RefreshPatrolTriangles();

    }

    protected override void OnValidate()
    {
        EnsureSkeletonReferences();
        base.OnValidate();
        ApplyDefinition();
    }

    private void ApplyDefinition()
    {
        if (definition == null)
        {
            return;
        }

        MonsterWanderConfig wanderConfig = definition.Wander;
        wanderPointReachDistance = Mathf.Max(0f, wanderConfig.WanderPointReachDistance);
        wanderMinimumDistance = Mathf.Max(0f, wanderConfig.WanderMinimumDistance);
        wanderMaximumDistance = Mathf.Max(0f, wanderConfig.WanderMaximumDistance);
        if (wanderMaximumDistance > 0f)
        {
            wanderMaximumDistance = Mathf.Max(
                wanderMinimumDistance,
                wanderMaximumDistance);
        }
        wanderWaitMinDuration = Mathf.Max(0f, wanderConfig.WanderWaitMinDuration);
        wanderWaitMaxDuration = Mathf.Max(wanderWaitMinDuration, wanderConfig.WanderWaitMaxDuration);

        MonsterHitReactionConfig hitReactionConfig = definition.HitReaction;
        hitStunDuration = Mathf.Max(0f, hitReactionConfig.HitStunDuration);
        hitReactionCooldown = Mathf.Max(hitStunDuration, hitReactionConfig.HitReactionCooldown);

        SkeletonSpecialConfig specialConfig = definition.Special;
        reviveDelayMinSeconds = Mathf.Max(0f, specialConfig.ReviveDelayMinSeconds);
        reviveDelayMaxSeconds = Mathf.Max(reviveDelayMinSeconds, specialConfig.ReviveDelayMaxSeconds);
        proximityRiseDistance = Mathf.Max(0f, specialConfig.ProximityRiseDistance);
        proximityRiseDwellSeconds = Mathf.Max(0f, specialConfig.ProximityRiseDwellSeconds);
        proximityRiseChanceByNightProgress = specialConfig.ProximityRiseChanceByNightProgress;
        boneReassembleSeconds = Mathf.Max(0f, specialConfig.BoneReassembleSeconds);
        noticeMinSeconds = Mathf.Max(0f, specialConfig.NoticeMinSeconds);
        noticeMaxSeconds = Mathf.Max(noticeMinSeconds, specialConfig.NoticeMaxSeconds);
        sightMemorySeconds = Mathf.Max(0f, specialConfig.SightMemorySeconds);
        nightSightMemorySeconds = Mathf.Max(0f, specialConfig.NightSightMemorySeconds);
        searchWaitSeconds = Mathf.Max(0f, specialConfig.SearchWaitSeconds);
        chaseStoppingDistance = Mathf.Max(0f, specialConfig.ChaseStoppingDistance);
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority || HealthState == null)
        {
            return;
        }

        if (!hasAppliedSpawnPhase)
        {
            hasAppliedSpawnPhase = true;
            if (!IsActiveTime())
            {
                StartAsCorpse();
            }
        }

        if (!HealthState.IsAlive)
        {
            if (CurrentState != SkeletonMonsterState.Dead)
            {
                EnterDeadState();
            }
            else
            {
                UpdateDeadState();
            }

            return;
        }

        // 부활 신호를 받은 각 클라이언트가 뼈를 모으는 연출을 재생하는 동안에는
        // Dormant 상태(피해 차단)로 머물며 이동과 공격을 시작하지 않습니다.
        if (!reviveHoldTimer.ExpiredOrNotRunning(Runner))
        {
            return;
        }

        // 섬광탄에 기절해 있으면 Hit·추격 등 모든 상태 진행을 멈추고 제자리에 섭니다(MonsterAIBase.UpdateStun).
        if (UpdateStun())
        {
            return;
        }

        if (CurrentState == SkeletonMonsterState.Hit)
        {
            UpdateHitReaction();
            return;
        }

        if (motor == null || !motor.CanMove())
        {
            return;
        }

        if (!IsActiveTime())
        {
            EnterDormantState();
            return;
        }

        if (CurrentState == SkeletonMonsterState.Dormant)
        {
            // 일어날 때 가까이 있던 플레이어가 있으면 배회 대신 기다림 없이 그쪽으로 돌아선 뒤 쫓습니다.
            // 돌면서 출발하면 옆으로 미끄러지듯 움직이므로 Notice로 제자리에서 먼저 돕니다.
            if (IsLivingPlayer(riseTarget))
            {
                BeginNotice(riseTarget, 0f);
            }
            else
            {
                BeginPatrol();
            }

            riseTarget = null;
        }

        UpdateBlockedByPlayer();

        switch (CurrentState)
        {
            case SkeletonMonsterState.Patrol:
                UpdatePatrol();
                break;
            case SkeletonMonsterState.Notice:
                UpdateNotice();
                break;
            case SkeletonMonsterState.Chase:
                UpdateChase();
                break;
            case SkeletonMonsterState.Search:
                UpdateSearch();
                break;
        }
    }

    private void UpdatePatrol()
    {
        if (TryReactToPlayerFromIdle())
        {
            return;
        }

        if (wanderMovement.IsWaiting(Runner))
        {
            motor.Stop();
            return;
        }

        if (!wanderMovement.TryEnsureDestination(Runner, transform.position))
        {
            motor.Stop();
            return;
        }

        SimulatePathMovement(CurrentPatrolMoveSpeed, wanderMovement.Destination);

        if (motor.HasReachedDestination(wanderMovement.ReachDistance))
        {
            motor.Stop();
            wanderMovement.StartRandomWait(Runner);
        }
    }

    private void UpdateChase()
    {
        if (!IsLivingPlayer(CurrentTarget))
        {
            AcquireAnotherTargetOrPatrol();
            return;
        }

        if (vision.CanSeePlayer(CurrentTarget))
        {
            sightMemoryTimer = TickTimer.CreateFromSeconds(Runner, CurrentSightMemorySeconds);
        }

        if (!CanKeepCurrentChaseTarget())
        {
            LoseCurrentTarget();
            return;
        }

        // 휘두르는 중에는 더 가까운 플레이어가 보여도 목표를 바꾸지 않습니다.
        if (!monsterAttack.IsAttacking &&
            TryFindNearestVisiblePlayer(out NetworkObject visibleTarget) &&
            visibleTarget != CurrentTarget &&
            IsCloserThanCurrentTarget(visibleTarget))
        {
            BeginChase(visibleTarget);
            return;
        }

        if (chasePathfinder.IsWithinUnreachableGrace &&
            !chasePathfinder.TryRefreshDestination(Runner, CurrentTarget, true))
        {
            LoseCurrentTarget();
            return;
        }

        // 휘두르기는 상체 레이어에서 돌므로 기사처럼 멈추지 않고 대상을 따라가며 휘두릅니다.
        if (monsterAttack.IsAttacking)
        {
            monsterAttack.TryResolveAttack(CanAttackTarget(monsterAttack.AttackTarget));
        }
        else if (CanAttackTarget(CurrentTarget))
        {
            monsterAttack.TryStartAttack(CurrentTarget);
        }

        if (!chasePathfinder.TryRefreshDestination(Runner, CurrentTarget))
        {
            LoseCurrentTarget();
            return;
        }

        // 기사처럼 정지 거리에서 멈춰, 몸이 플레이어 캡슐 안으로 밀고 들어가지 않습니다(정지 거리는 공격 거리 안).
        SimulatePathMovement(
            CurrentChaseMoveSpeed,
            CurrentTarget.transform.position,
            chasePathfinder.GetStoppingDistance(chaseStoppingDistance));
    }

    /// <summary>
    /// 마지막으로 위치를 안 곳까지 추격 속도로 가서, 도착하면 그 자리에 서서 둘러본 뒤 배회로 돌아갑니다.
    /// 가는 동안이나 둘러보는 동안 플레이어가 보이면 바로 추격합니다.
    /// </summary>
    private void UpdateSearch()
    {
        if (TryReactToPlayerFromIdle())
        {
            return;
        }

        if (isSearchWaiting)
        {
            motor.Stop();
            if (!wanderMovement.IsWaiting(Runner))
            {
                BeginPatrol();
            }

            return;
        }

        if (!motor.HasDestination &&
            !motor.TrySetDestination(searchDestination))
        {
            BeginPatrol();
            return;
        }

        SimulatePathMovement(CurrentChaseMoveSpeed, searchDestination);

        if (motor.HasReachedDestination(wanderMovement.ReachDistance))
        {
            motor.Stop();
            wanderMovement.StartWait(Runner, searchWaitSeconds);
            isSearchWaiting = true;
        }
    }

    /// <summary>
    /// 배회·수색 중에 플레이어가 보이면 그쪽으로 돌아서서 알아챈 뒤 쫓습니다(Notice).
    /// </summary>
    private bool TryReactToPlayerFromIdle()
    {
        if (!TryFindNearestVisiblePlayer(out NetworkObject visibleTarget))
        {
            return false;
        }

        BeginNotice(visibleTarget, Random.Range(noticeMinSeconds, noticeMaxSeconds));
        return true;
    }

    /// <summary>
    /// 제자리에서 알아챈 플레이어 쪽으로 돌아서고, 다 돌아선 뒤 대기 시간도 끝나면 쫓습니다.
    /// 그사이 플레이어가 죽거나 노릴 수 없게 되면 배회로 돌아가 다시 둘러봅니다.
    /// </summary>
    private void UpdateNotice()
    {
        if (!IsLivingPlayer(CurrentTarget))
        {
            BeginPatrol();
            return;
        }

        bool isFacingTarget = motor.RotateTowards(CurrentTarget.transform.position, Runner.DeltaTime);
        if (isFacingTarget && noticeTimer.Expired(Runner))
        {
            BeginChase(CurrentTarget);
        }
    }

    private void UpdateHitReaction()
    {
        motor?.Stop();
        if (!HitStunTimer.ExpiredOrNotRunning(Runner))
        {
            return;
        }

        HitStunTimer = default;
        ResumeAfterInterruption();
    }

    // Hit 반응이나 섬광탄 기절이 끝난 뒤, 쫓던 표적이 아직 유효하면 다시 쫓고 아니면 다른 표적을 찾거나 배회합니다.
    private void ResumeAfterInterruption()
    {
        if (IsValidNavigationTarget(CurrentTarget))
        {
            BeginChase(CurrentTarget);
            return;
        }

        AcquireAnotherTargetOrPatrol();
    }

    /// <summary>
    /// [몬스터 기절] 잠들어 있거나(Dormant, 피해도 막는 상태) 죽었거나 뼈를 다시 모으는 중이면 섬광탄에 기절하지 않습니다.
    /// </summary>
    protected override bool CanBeStunned =>
        CurrentState != SkeletonMonsterState.Dormant &&
        CurrentState != SkeletonMonsterState.Dead &&
        reviveHoldTimer.ExpiredOrNotRunning(Runner);

    /// <summary>
    /// [몬스터 기절] 기절하는 동안 Hit 반응과 배회·추격 경로를 비웁니다. 쫓던 표적은 기절이 끝난 뒤 다시 쫓도록 남겨 둡니다.
    /// </summary>
    protected override void OnStunStarted()
    {
        HitStunTimer = default;
        wanderMovement.Reset();
        chasePathfinder.Reset();
    }

    /// <summary>
    /// [몬스터 기절] 기절이 끝나면 Hit 반응이 끝났을 때와 같은 규칙으로 추격이나 배회로 돌아갑니다.
    /// </summary>
    protected override void OnStunEnded()
    {
        ResumeAfterInterruption();
    }

    private void EnterDormantState()
    {
        CurrentTarget = null;
        HitStunTimer = default;
        wanderMovement.Reset();
        chasePathfinder.Reset();
        monsterAttack?.CancelAttack(false);
        motor?.Stop();
        ChangeState(SkeletonMonsterState.Dormant);
    }

    protected override void HandleMonsterDamaged(DamageResult result)
    {
        NetworkObject attacker = result.Request.Instigator;
        if (!HasStateAuthority ||
            HealthState == null ||
            !HealthState.IsAlive ||
            !IsLivingPlayer(attacker) ||
            !IsNavigablePosition(attacker.transform.position))
        {
            return;
        }

        if (!HitReactionCooldownTimer.ExpiredOrNotRunning(Runner))
        {
            return;
        }

        BeginHitReaction(attacker);
    }

    /// <summary>
    /// 길을 막고 비키지 않는 플레이어를 쫓던 표적 대신 쫓습니다. 피격 경직 없이 바로 추격합니다.
    /// </summary>
    protected override void HandleBlockedByPlayer(NetworkObject blocker)
    {
        if (blocker == CurrentTarget ||
            (blocker.TryGetComponent(out PlayerStatus status) && status.IsHeld) ||
            (monsterAttack != null && monsterAttack.IsAttacking))
        {
            return;
        }

        BeginChase(blocker);
    }

    private void BeginHitReaction(NetworkObject attacker)
    {
        CurrentTarget = attacker;
        wanderMovement.Reset();
        chasePathfinder.Reset();
        monsterAttack?.CancelAttack(false);
        motor?.Stop();

        HitReactionSequence++;
        HitStunTimer = TickTimer.CreateFromSeconds(Runner, hitStunDuration);
        HitReactionCooldownTimer = TickTimer.CreateFromSeconds(Runner, hitReactionCooldown);
        ChangeState(SkeletonMonsterState.Hit);

        feedbackAdapter.PlayDamagedFeedback();
    }

    /// <summary>
    /// 배회·추격·부활을 할 수 있는 시간인지 확인합니다. 밤에 자기 차례(SkeletonRiseSchedule)가 된 뒤에만 활동합니다.
    /// </summary>
    private bool IsActiveTime()
    {
        return riseSchedule.IsRiseTime(InGameClock);
    }

    /// <summary>
    /// 활동 시간이 아닐 때 생성된 스켈레톤을 뼈 더미 상태로 시작시킵니다. 죽이는 것이 아니라
    /// 처음부터 사망 상태로 두는 것이므로 Died 이벤트(사망 효과음)는 발생하지 않습니다.
    /// 부활은 밤에 자기 차례가 될 때까지 미뤄집니다.
    /// </summary>
    private void StartAsCorpse()
    {
        if (networkHealth == null || !networkHealth.TryStartDead())
        {
            return;
        }

        // IsDead와 같은 틱에 복제되어 뼈 연출이 낙하 없이 바닥 배치로 시작합니다.
        StartedAsCorpse = true;
        EnterDeadState();
        if (enableDebugLogs)
        {
            Debug.Log($"{name}: 활동 시간이 아니므로 사망 상태로 시작합니다.", this);
        }
    }

    protected override void HandleMonsterDied()
    {
        if (HasStateAuthority)
        {
            // 실제로 죽었을 때만 사망 효과음을 냅니다. 시체로 시작할 때는 이 경로를 거치지 않습니다.
            feedbackAdapter.PlayDiedFeedback();
            EnterDeadState();
        }
    }

    private void EnterDeadState()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        CurrentTarget = null;
        HitStunTimer = default;
        HitReactionCooldownTimer = default;
        wanderMovement.Reset();
        chasePathfinder.Reset();
        monsterAttack?.CancelAttack(true);
        motor?.Stop();
        riseSchedule.BeginReviveDelay(Runner);
        reviveHoldTimer = TickTimer.None;
        if (enableDebugLogs)
        {
            Debug.Log($"{name}: 스켈레톤이 죽었습니다.", this);
        }

        ChangeState(SkeletonMonsterState.Dead);
    }

    private void UpdateDeadState()
    {
        // 부활 대기 시간이 지나도 밤에 자기 차례가 될 때까지 뼈 더미로 남습니다. 차례 전이라도 밤에
        // 플레이어가 가까이 머물면 일어날지 굴려, 성공하면 차례를 지금으로 당겨 일어납니다.
        if (!riseSchedule.IsReviveDelayOver(Runner))
        {
            return;
        }

        if (!IsActiveTime())
        {
            riseSchedule.TryWakeByNearbyPlayer(Runner, InGameClock, transform.position);
        }

        if (IsActiveTime())
        {
            TryReviveNow();
        }
    }

    private void TryReviveNow()
    {
        if (reviveableHealth == null || !reviveableHealth.TryRevive())
        {
            return;
        }

        StartedAsCorpse = false;
        // 뼈 조립 연출이 끝날 때까지 움직이지 않습니다.
        reviveHoldTimer = TickTimer.CreateFromSeconds(Runner, boneReassembleSeconds);
        // 깨운 플레이어든 쓰러뜨리고 곁에 남은 플레이어든, 가까이 있는 플레이어는 다 일어나면 돌아선 뒤 바로 쫓습니다.
        riseSchedule.TryFindNearbyPlayer(Runner, transform.position, out riseTarget);
        if (enableDebugLogs)
        {
            Debug.Log($"{name}: 스켈레톤이 부활했습니다.", this);
        }

        ChangeState(SkeletonMonsterState.Dormant);
    }

    private void AcquireAnotherTargetOrPatrol()
    {
        monsterAttack?.CancelAttack(false);
        if (TryFindNearestVisiblePlayer(out NetworkObject visibleTarget))
        {
            BeginChase(visibleTarget);
        }
        else
        {
            BeginPatrol();
        }
    }

    /// <summary>
    /// 살아 있는 목표를 기억 시간이 지나도록 못 봤거나 길이 끊겨 놓쳤을 때 호출합니다.
    /// 그 순간 목표 위치를 마지막 위치로 잡아 수색합니다.
    /// </summary>
    private void LoseCurrentTarget()
    {
        BeginSearch(CurrentTarget.transform.position);
    }

    private bool TryFindNearestVisiblePlayer(out NetworkObject nearestPlayer)
    {
        nearestPlayer = null;
        if (Runner == null || vision == null || motor == null)
        {
            return false;
        }

        float nearestSqrDistance = float.PositiveInfinity;
        foreach (PlayerRef playerRef in Runner.ActivePlayers)
        {
            NetworkObject playerObject = Runner.GetPlayerObject(playerRef);
            if (!vision.CanSeePlayer(playerObject) ||
                !TryGetReachableTargetDestination(playerObject, out _))
            {
                continue;
            }

            float sqrDistance =
                (playerObject.transform.position - transform.position).sqrMagnitude;
            if (sqrDistance >= nearestSqrDistance)
            {
                continue;
            }

            nearestSqrDistance = sqrDistance;
            nearestPlayer = playerObject;
        }

        return nearestPlayer != null;
    }

    private bool CanAttackTarget(NetworkObject target)
    {
        return monsterAttack != null &&
               IsValidAttackTarget(target) &&
               monsterAttack.IsTargetInRange(target) &&
               vision != null &&
               vision.CanSeePlayer(target);
    }

    private bool IsValidAttackTarget(NetworkObject target)
    {
        if (!IsLivingPlayer(target))
        {
            return false;
        }

        bool isRetainedChaseTarget =
            UnreachableTargetGraceDuration > Mathf.Epsilon &&
            CurrentState == SkeletonMonsterState.Chase &&
            target == CurrentTarget;
        return isRetainedChaseTarget || IsNavigablePosition(target.transform.position);
    }

    private bool CanKeepCurrentChaseTarget()
    {
        // 목표는 보이거나 추격 기억 시간 안일 때만 쫓습니다.
        return (UnreachableTargetGraceDuration > Mathf.Epsilon ||
                IsNavigablePosition(CurrentTarget.transform.position)) &&
               !sightMemoryTimer.ExpiredOrNotRunning(Runner);
    }

    private bool IsCloserThanCurrentTarget(NetworkObject candidate)
    {
        if (candidate == null)
        {
            return false;
        }

        if (!IsLivingPlayer(CurrentTarget) ||
            (UnreachableTargetGraceDuration <= Mathf.Epsilon &&
             !IsValidNavigationTarget(CurrentTarget)))
        {
            return true;
        }

        float candidateDistance =
            (candidate.transform.position - transform.position).sqrMagnitude;
        float currentDistance =
            (CurrentTarget.transform.position - transform.position).sqrMagnitude;
        return candidateDistance < currentDistance;
    }

    private void BeginChase(NetworkObject target)
    {
        if (!TryGetReachableTargetDestination(target, out Vector3 initialDestination))
        {
            BeginPatrol();
            return;
        }

        motor.Stop();
        if (!motor.TrySetDestination(initialDestination))
        {
            BeginPatrol();
            return;
        }

        CurrentTarget = target;
        HitStunTimer = default;
        sightMemoryTimer = TickTimer.CreateFromSeconds(Runner, CurrentSightMemorySeconds);
        wanderMovement.Reset();
        chasePathfinder.BeginChase(Runner, target, initialDestination);
        ChangeState(SkeletonMonsterState.Chase);
        motor.RotateTowards(initialDestination, Runner.DeltaTime);
    }

    /// <summary>
    /// 플레이어를 알아채고 제자리에서 그쪽으로 돌아섭니다. 배회 중 발견할 때는 기다리는 시간을 매번 무작위로 정해,
    /// 여럿이 같은 플레이어를 동시에 봐도 한 덩어리로 출발하지 않습니다. 다시 일어날 때는 기다리지 않고 돌아서기만 합니다.
    /// </summary>
    private void BeginNotice(NetworkObject target, float waitSeconds)
    {
        motor.Stop();
        CurrentTarget = target;
        HitStunTimer = default;
        noticeTimer = TickTimer.CreateFromSeconds(Runner, waitSeconds);
        wanderMovement.Reset();
        chasePathfinder.Reset();
        ChangeState(SkeletonMonsterState.Notice);
    }

    private void BeginSearch(Vector3 lastKnownPosition)
    {
        monsterAttack?.CancelAttack(false);
        motor.Stop();
        if (!motor.TryGetReachableDestination(
                lastKnownPosition,
                TargetNavMeshSampleDistance,
                out Vector3 destination) ||
            !motor.TrySetDestination(destination))
        {
            BeginPatrol();
            return;
        }

        CurrentTarget = null;
        HitStunTimer = default;
        searchDestination = destination;
        isSearchWaiting = false;
        wanderMovement.Reset();
        chasePathfinder.Reset();
        ChangeState(SkeletonMonsterState.Search);
    }

    private void BeginPatrol()
    {
        CurrentTarget = null;
        HitStunTimer = default;
        wanderMovement.Reset();
        chasePathfinder.Reset();
        motor?.Stop();
        ChangeState(SkeletonMonsterState.Patrol);
    }

    private void ChangeState(SkeletonMonsterState nextState)
    {
        if (CurrentState == nextState)
        {
            return;
        }

        SkeletonMonsterState previousState = CurrentState;
        CurrentState = nextState;
        if (enableDebugLogs)
        {
            Debug.Log($"{name}: 상태 변경 {previousState} -> {nextState}", this);
        }
    }

    private void EnsureSkeletonReferences()
    {
        if (reviveableHealth == null)
        {
            reviveableHealth = GetComponent<IReviveable>();
        }

        if (networkHealth == null)
        {
            networkHealth = GetComponent<NetworkHealth>();
        }
    }

    public bool CanReceiveDamage(
        in DamageRequest request,
        out DamageRejectReason rejectReason)
    {
        bool canReceiveDamage = IsVulnerable;
        rejectReason = canReceiveDamage
            ? DamageRejectReason.None
            : DamageRejectReason.Blocked;
        return canReceiveDamage;
    }
}
