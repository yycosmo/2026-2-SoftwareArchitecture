using Fusion;
using UnityEngine;

public enum KnightMonsterState
{
    Return,
    Chase,
    Dead,
    Dormant,
    KickDoor,
    Guard,
    Awaken,
    Stirring
}

/// <summary>
/// 밤이 되기 전엔 갑옷처럼 서 있다가(Dormant) 밤이 되거나 낮에 여러 번 맞으면 기동하고,
/// 저택 안의 플레이어를 추격하며, 닫힌 문에 막히면 발로 차 부수는 기사 몬스터의 상태 머신입니다.
/// 저택 안에 플레이어가 없으면 대기 자리로 돌아가 칼을 꽂고 경계(Guard)하며,
/// 경계 중엔 밤이면 저택에 들어온 플레이어를, 낮이면 한 대라도 때린 플레이어를 추격합니다.
/// 경계에서 추격할 땐 바로 달려가지 않습니다. 칼을 꽂은 채 잠깐 멈춰 있다가(Stirring) 눈에 불이 들어오며
/// 칼을 뽑아 들고 표적 쪽으로 돌아선 뒤(Awaken) 추격합니다.
/// 낮엔 때린 플레이어만 쫓고, 밤엔 가장 가까운 플레이어 하나를 사라질 때까지 고정해 쫓습니다.
/// Dormant 중에는 피해를 막고 타격 횟수만 셉니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(MonsterMotor))]
[RequireComponent(typeof(MonsterVision))]
[RequireComponent(
    typeof(KnightPursuitTracker),
    typeof(KnightEyeLightView),
    typeof(KnightItemDropper))]
public sealed class KnightMonsterAI : MonsterAIBase, IDamageGate
{
    private const float HomeReachDistance = 0.3f;
    private const float HomeFacingTolerance = 1f;
    private const float KickFacingTolerance = 10f;
    private const float KickSpotReachDistance = 0.1f;
    private const float KickPositionTimeout = 1.5f;

    [Header("수치 데이터")]
    [Tooltip("이 몬스터의 체력/공격/시야/이동/피격/밤 대기/문 발차기 수치를 담은 정의 에셋입니다.")]
    [SerializeField] private KnightMonsterDefinition definition;

    private KnightPursuitTracker pursuitTracker;
    private HumanoidMonsterFeedbackAdapter feedbackAdapter;
    private MonsterChasePathfinder chasePathfinder;

    // 아래는 State Authority에서만 쓰는 값입니다. 호스트 승계 때는 처음부터 다시 판단해도 되는 값이라 복제하지 않습니다.
    // (귀환 위치만은 승계 뒤에도 같아야 하므로 아래 [Networked] HomePosition/HomeRotation에 둡니다.)
    private int dormantHitCount;
    private BreakableDoor kickTarget;
    private Vector3 kickSpot;
    private Vector3 kickFacing;
    private TickTimer kickPositionTimer;
    private bool kickApplied;
    private TickTimer kickWindupTimer;
    private TickTimer kickTimer;
    private TickTimer awakenTimer;

    [Networked] public KnightMonsterState CurrentState { get; private set; }
    [Networked] public NetworkObject CurrentTarget { get; private set; }
    /// <summary>발차기를 시작할 때마다 증가합니다. 애니메이터가 변화를 보고 Kick 트리거를 겁니다.</summary>
    [Networked] public int KickSequence { get; private set; }

    // [호스트 승계] 처음 스폰된 자리(돌아갈 집)입니다. 로컬 값이면 승계 뒤 그때 서 있던 자리가 집이 되므로 복제합니다.
    [Networked] private Vector3 HomePosition { get; set; }
    [Networked] private Quaternion HomeRotation { get; set; }

    public KnightMonsterDefinition Definition => definition;
    protected override MonsterDefinition MonsterDefinition => definition;
    public override MonsterPresentationState PresentationState => new(
        CurrentState is KnightMonsterState.Chase or KnightMonsterState.KickDoor,
        false,
        0);
    protected override float DefaultPatrolMoveSpeed => 0f;
    protected override float DefaultChaseMoveSpeed => 3f;
    protected override float DefaultTurnSpeed => 270f;

    protected override void Awake()
    {
        EnsureKnightReferences();
        base.Awake();
        ApplyDoorKickDistance();
        chasePathfinder = new MonsterChasePathfinder(
            motor,
            monsterAttack,
            UnreachableTargetGraceDuration);
    }

    public override void Spawned()
    {
        EnsureKnightReferences();
        base.Spawned();

        if (!HasStateAuthority)
        {
            return;
        }

        dormantHitCount = 0;
        kickTarget = null;

        // [호스트 승계] 복원 스폰이면 네트워크 상태(집 위치 포함)는 스냅샷 값을 유지하고, 로컬 이동 상태만 새로 시작합니다.
        if (!Object.IsResume)
        {
            HomePosition = transform.position;
            HomeRotation = transform.rotation;
            KickSequence = 0;
            CurrentState = KnightMonsterState.Dormant;
            CurrentTarget = null;
        }

        chasePathfinder.Reset();
        motor.Stop();
    }

    protected override void OnValidate()
    {
        EnsureKnightReferences();
        base.OnValidate();
        ApplyDoorKickDistance();
    }

    // 문 앞 대기 거리를 발차기 거리로 늘려, 발끝이 문 앞면에 닿는 자리에서 멈춰 차게 합니다.
    private void ApplyDoorKickDistance()
    {
        if (definition != null)
        {
            motor.ConfigureDoorHoldDistance(definition.DoorKick.KickDistance);
        }
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority || HealthState == null)
        {
            return;
        }

        if (!HealthState.IsAlive)
        {
            EnterDeadState();
            return;
        }

        if (CurrentState == KnightMonsterState.Dormant)
        {
            UpdateDormant();
            return;
        }

        // 섬광탄에 기절해 있으면 추격·발차기·복귀 등 모든 상태 진행을 멈추고 제자리에 섭니다(MonsterAIBase.UpdateStun).
        if (UpdateStun())
        {
            return;
        }

        if (motor == null || !motor.CanMove())
        {
            return;
        }

        UpdateBlockedByPlayer();

        switch (CurrentState)
        {
            case KnightMonsterState.Guard:
                TryBeginChaseFromRest();
                break;
            case KnightMonsterState.Stirring:
                UpdateStirring();
                break;
            case KnightMonsterState.Awaken:
                UpdateAwaken();
                break;
            case KnightMonsterState.Return:
                UpdateReturn();
                break;
            case KnightMonsterState.Chase:
                UpdateChase();
                break;
            case KnightMonsterState.KickDoor:
                UpdateKickDoor();
                break;
        }
    }

    // 대기 자리에서 기동하므로 바로 경계로 넘어갑니다. 맞아서 깨었으면 CanReceiveDamage가 남긴 공격자를 경계에서 쫓습니다.
    private void UpdateDormant()
    {
        if (IsNightTime() ||
            dormantHitCount >= definition.DormantWakeHitCount)
        {
            ChangeState(KnightMonsterState.Guard);
        }
    }

    private bool IsNightTime()
    {
        return InGameClock != null &&
               InGameClock.Snapshot.Phase == InGameTimePhase.Night;
    }

    // 경계·복귀 중엔 낮이면 맞아야(HandleMonsterDamaged가 공격자를 표적으로 지정) 쫓고, 밤이면 저택 안 플레이어를 바로 쫓습니다.
    private bool TryBeginChaseFromRest()
    {
        if (CurrentTarget == null && IsNightTime())
        {
            CurrentTarget = pursuitTracker.FindNearestTarget(Runner, motor);
        }

        if (CurrentTarget == null)
        {
            return false;
        }

        if (CurrentState == KnightMonsterState.Guard)
        {
            BeginStirring();
        }
        else
        {
            BeginChase(CurrentTarget);
        }

        return true;
    }

    private void BeginStirring()
    {
        motor.Stop();
        awakenTimer = TickTimer.CreateFromSeconds(Runner, definition.AwakenDelaySeconds);
        ChangeState(KnightMonsterState.Stirring);
    }

    // 칼을 꽂은 채 눈도 꺼진 채로 잠깐 멈춰 있다가, 눈에 불이 들어오며 칼을 뽑습니다(Awaken).
    // 그사이 표적이 사라지면 밤엔 다른 플레이어를 고르고, 없으면 그대로 경계로 돌아갑니다.
    private void UpdateStirring()
    {
        if (!KnightPursuitTracker.IsChaseable(CurrentTarget))
        {
            CurrentTarget = IsNightTime()
                ? pursuitTracker.FindNearestTarget(Runner, motor)
                : null;
            if (CurrentTarget == null)
            {
                ChangeState(KnightMonsterState.Guard);
                return;
            }
        }

        if (awakenTimer.Expired(Runner))
        {
            BeginAwaken();
        }
    }

    // 눈 번쩍임(KnightEyeLightView)·칼 뽑는 소리·칼 뽑는 자세(KnightMonsterAnimator)가 모두 이 순간에 시작됩니다.
    private void BeginAwaken()
    {
        motor.Stop();
        awakenTimer = TickTimer.CreateFromSeconds(Runner, definition.AwakenSeconds);
        ChangeState(KnightMonsterState.Awaken);
        feedbackAdapter.PlayAwakenFeedback();
    }

    // 칼을 뽑아 들며 제자리에서 표적 쪽으로 돌아선 뒤 추격합니다. 그사이 표적이 사라지면 다시 고르거나 돌아갑니다.
    private void UpdateAwaken()
    {
        if (!KnightPursuitTracker.IsChaseable(CurrentTarget))
        {
            ReacquireTargetOrReturn();
            return;
        }

        motor.RotateTowards(CurrentTarget.transform.position, Runner.DeltaTime);
        if (awakenTimer.Expired(Runner))
        {
            BeginChase(CurrentTarget);
        }
    }

    private void UpdateReturn()
    {
        if (TryBeginChaseFromRest())
        {
            return;
        }

        Vector3 homeOffset = HomePosition - transform.position;
        homeOffset.y = 0f;
        if (homeOffset.sqrMagnitude <= HomeReachDistance * HomeReachDistance)
        {
            motor.Stop();
            motor.RotateTowards(
                transform.position + HomeRotation * Vector3.forward,
                Runner.DeltaTime);
            if (Quaternion.Angle(transform.rotation, HomeRotation) <= HomeFacingTolerance)
            {
                ChangeState(KnightMonsterState.Guard);
            }

            return;
        }

        if (!motor.HasDestination && !motor.TrySetDestination(HomePosition))
        {
            return;
        }

        SimulatePathMovement(CurrentChaseMoveSpeed, HomePosition);
        TryBeginKickBlockingDoor();
    }

    private void UpdateChase()
    {
        // 표적은 사라질 때까지(사망·저택 이탈) 고정합니다. 저택 안에서 잠깐 닿지 않는 동안은 아래 경로 유예로 버팁니다.
        if (!KnightPursuitTracker.IsChaseable(CurrentTarget))
        {
            ReacquireTargetOrReturn();
            return;
        }

        // 베기는 Upper Body 레이어에서 돌므로 멈추지 않고 대상을 따라가며 휘두릅니다.
        if (monsterAttack.IsAttacking)
        {
            monsterAttack.TryResolveAttack(
                CanHitTarget(monsterAttack.AttackTarget));
        }
        else if (CanAttackTarget(CurrentTarget))
        {
            monsterAttack.TryStartAttack(CurrentTarget);
        }

        if (!chasePathfinder.TryRefreshDestination(Runner, CurrentTarget))
        {
            ReacquireTargetOrReturn();
            return;
        }

        SimulatePathMovement(
            CurrentChaseMoveSpeed,
            CurrentTarget.transform.position,
            chasePathfinder.GetStoppingDistance(definition.ChaseStoppingDistance));
        if (!monsterAttack.IsAttacking)
        {
            TryBeginKickBlockingDoor();
        }
    }

    // 문 차단 정보는 직전 이동 시뮬레이션에서만 유효하므로 이동 직후에 확인합니다.
    // 열 수 없는 문만 막으므로, 복귀 경로의 문을 플레이어가 닫아도 차 부수고 돌아갑니다.
    private void TryBeginKickBlockingDoor()
    {
        if (motor.IsBlockedByDoorway &&
            motor.BlockingDoorway is OpenableDoorController doorway &&
            doorway.DoorLeaf.TryGetComponent(out BreakableDoor door))
        {
            BeginKickDoor(doorway, door);
        }
    }

    private void UpdateKickDoor()
    {
        if (kickTarget == null)
        {
            AcquireAnotherTargetOrReturn();
            return;
        }

        // 첫 발차기는 발차기 자리에 서서 문과 수직으로 돌아선 뒤에 시작합니다.
        if (!kickTimer.IsRunning)
        {
            if (kickTarget.IsPassable)
            {
                AcquireAnotherTargetOrReturn();
                return;
            }

            if (MoveToKickSpot())
            {
                return;
            }

            motor.RotateTowards(transform.position + kickFacing, Runner.DeltaTime);
            if (Vector3.Angle(transform.forward, kickFacing) <= KickFacingTolerance)
            {
                StartKick();
            }

            return;
        }

        motor.RotateTowards(transform.position + kickFacing, Runner.DeltaTime);

        if (!kickApplied && kickWindupTimer.Expired(Runner))
        {
            kickApplied = true;
            kickTarget.TryApplyKick(
                definition.DoorKick.Damage,
                transform.position);
        }

        if (!kickTimer.Expired(Runner))
        {
            return;
        }

        // 문이 열렸거나 부서졌거나 쫓을 대상이 없으면 발차기를 끝내고, 아니면 다시 찹니다.
        if (kickTarget.IsPassable || !IsLivingPlayer(CurrentTarget))
        {
            AcquireAnotherTargetOrReturn();
            return;
        }

        StartKick();
    }

    // 문 중앙 정면에서 발끝이 문 앞면에 닿는 거리(KickDistance)를 발차기 자리로 잡고, 문과 수직으로 찹니다.
    // 문짝 피벗은 경첩 모서리라 문짝이 아니라 문틀 기준점(문 중앙)과 법선을 씁니다.
    private void BeginKickDoor(OpenableDoorController doorway, BreakableDoor door)
    {
        Vector3 normal = doorway.Normal;
        normal.y = 0f;
        normal.Normalize();
        float side = Vector3.Dot(transform.position - doorway.Center, normal) >= 0f ? 1f : -1f;
        kickFacing = -side * normal;
        if (!motor.TryGetNavigablePosition(
                doorway.Center + side * definition.DoorKick.KickDistance * normal,
                TargetNavMeshSampleDistance,
                out kickSpot))
        {
            kickSpot = transform.position;
        }

        kickTarget = door;
        kickTimer = TickTimer.None;
        kickPositionTimer = TickTimer.CreateFromSeconds(Runner, KickPositionTimeout);
        motor.Stop();
        ChangeState(KnightMonsterState.KickDoor);
    }

    // 발차기 자리로 걸어가는 중이면 true입니다. 닿았거나 길이 없거나 제한 시간이 지나면(다른 플레이어가 자리를 막는 등) 그 자리에서 찹니다.
    private bool MoveToKickSpot()
    {
        Vector3 offset = kickSpot - transform.position;
        offset.y = 0f;
        if (offset.sqrMagnitude <= KickSpotReachDistance * KickSpotReachDistance ||
            kickPositionTimer.Expired(Runner) ||
            (!motor.HasDestination && !motor.TrySetDestination(kickSpot)))
        {
            kickSpot = transform.position;
            if (motor.HasDestination)
            {
                motor.Stop();
            }

            return false;
        }

        SimulatePathMovement(CurrentChaseMoveSpeed, kickSpot);
        return true;
    }

    private void StartKick()
    {
        KickSequence++;
        kickApplied = false;
        kickWindupTimer = TickTimer.CreateFromSeconds(
            Runner,
            definition.DoorKick.WindupSeconds);
        kickTimer = TickTimer.CreateFromSeconds(
            Runner,
            definition.DoorKick.DurationSeconds);
    }

    public bool CanReceiveDamage(
        in DamageRequest request,
        out DamageRejectReason rejectReason)
    {
        if (CurrentState != KnightMonsterState.Dormant)
        {
            rejectReason = DamageRejectReason.None;
            return true;
        }

        // 대기 중엔 갑옷이 피해를 튕겨내고 맞은 횟수만 셉니다. 타격음은 그대로 냅니다.
        // 기동시키는 타격의 공격자는 기동 직후 쫓도록 표적으로 남깁니다.
        dormantHitCount++;
        if (dormantHitCount >= definition.DormantWakeHitCount)
        {
            ChangeTarget(request.Instigator);
        }

        feedbackAdapter.PlayDamagedFeedback();
        rejectReason = DamageRejectReason.Blocked;
        return false;
    }

    protected override void HandleMonsterDamaged(DamageResult result)
    {
        feedbackAdapter.PlayDamagedFeedback();

        // 밤엔 고정한 표적을 유지하므로 맞아도 공격자로 바꾸지 않습니다.
        NetworkObject attacker = result.Request.Instigator;
        if (!HasStateAuthority ||
            IsNightTime() ||
            HealthState == null ||
            !HealthState.IsAlive ||
            !IsLivingPlayer(attacker) ||
            !IsNavigablePosition(attacker.transform.position))
        {
            return;
        }

        ChangeTarget(attacker);
    }

    /// <summary>
    /// 복귀·추격 중 길을 막고 비키지 않는 플레이어를 표적으로 바꿔 쫓습니다. 맞았을 때와 달리 밤에도 바꿉니다.
    /// 길이 막혀 고정한 표적에 닿을 수 없기 때문입니다.
    /// </summary>
    protected override void HandleBlockedByPlayer(NetworkObject blocker)
    {
        if (blocker == CurrentTarget ||
            !KnightPursuitTracker.IsChaseable(blocker) ||
            (blocker.TryGetComponent(out PlayerStatus status) && status.IsHeld) ||
            monsterAttack.IsAttacking)
        {
            return;
        }

        BeginChase(blocker);
    }

    protected override void HandleMonsterDied()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        // 쓰러지는 동작은 DeadBodyController가 시체 물리를 켜면서 앞으로 넘어뜨립니다.
        motor?.SetSimulationEnabled(false);
        EnterDeadState();
        ExecuteDeathActions();
    }

    private void EnterDeadState()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        CurrentTarget = null;
        kickTarget = null;
        chasePathfinder.Reset();
        monsterAttack?.CancelAttack(true);
        ChangeState(KnightMonsterState.Dead);
    }

    /// <summary>
    /// [몬스터 기절] 갑옷처럼 서 있는 대기(Dormant) 중이거나 죽은 기사는 섬광탄에 기절하지 않습니다.
    /// </summary>
    protected override bool CanBeStunned =>
        CurrentState != KnightMonsterState.Dormant &&
        CurrentState != KnightMonsterState.Dead;

    /// <summary>
    /// [몬스터 기절] 기절하는 동안 문 발차기와 추격 경로를 비웁니다. 추격 중이던 표적은 기절이 끝난 뒤 다시 쫓도록 남겨 둡니다.
    /// </summary>
    protected override void OnStunStarted()
    {
        kickTarget = null;
        kickTimer = TickTimer.None;
        chasePathfinder.Reset();
    }

    /// <summary>
    /// [몬스터 기절] 기절이 끝나면 움직이던 상태(추격·발차기·복귀)는 표적이 아직 쫓을 수 있으면 다시 쫓고, 아니면 표적을 다시 고르거나 대기 자리로 돌아갑니다.
    /// 제자리에 서 있던 경계·칼 뽑기 상태는 멈췄던 곳부터 그대로 이어 갑니다.
    /// </summary>
    protected override void OnStunEnded()
    {
        if (CurrentState is KnightMonsterState.Guard or
            KnightMonsterState.Stirring or
            KnightMonsterState.Awaken)
        {
            return;
        }

        if (KnightPursuitTracker.IsChaseable(CurrentTarget))
        {
            BeginChase(CurrentTarget);
            return;
        }

        ReacquireTargetOrReturn();
    }

    private void ChangeTarget(NetworkObject playerObject)
    {
        if (playerObject == CurrentTarget)
        {
            return;
        }

        CurrentTarget = playerObject;
    }

    // 표적을 잃으면 밤엔 가장 가까운 플레이어로 다시 고정하고, 낮엔 대기 자리로 돌아갑니다.
    private void ReacquireTargetOrReturn()
    {
        CurrentTarget = IsNightTime()
            ? pursuitTracker.FindNearestTarget(Runner, motor)
            : null;
        AcquireAnotherTargetOrReturn();
    }

    private void AcquireAnotherTargetOrReturn()
    {
        monsterAttack?.CancelAttack(false);
        if (CurrentTarget != null)
        {
            BeginChase(CurrentTarget);
        }
        else
        {
            BeginReturn();
        }
    }

    private bool CanAttackTarget(NetworkObject target)
    {
        return monsterAttack != null &&
               IsValidAttackTarget(target) &&
               monsterAttack.IsTargetInRange(target) &&
               vision != null &&
               vision.CanSeePlayer(target);
    }

    // 선딜이 끝나는 순간 몸 정면 부채꼴(적중 거리·반각) 안에 있고 벽에 가리지 않으면 맞습니다.
    // 앞으로 나온 눈의 시야각은 가까이서 좁아지므로 적중에는 쓰지 않습니다.
    private bool CanHitTarget(NetworkObject target)
    {
        if (monsterAttack == null ||
            !IsValidAttackTarget(target) ||
            !monsterAttack.IsTargetInHitRange(target))
        {
            return false;
        }

        Vector3 offset = target.transform.position - transform.position;
        offset.y = 0f;
        return Vector3.Angle(transform.forward, offset) <= definition.SlashHitHalfAngle &&
               vision != null &&
               vision.HasLineOfSightToPlayer(target, vision.VisionRange);
    }

    private bool IsValidAttackTarget(NetworkObject target)
    {
        if (!IsLivingPlayer(target))
        {
            return false;
        }

        bool isRetainedChaseTarget =
            UnreachableTargetGraceDuration > Mathf.Epsilon &&
            CurrentState == KnightMonsterState.Chase &&
            target == CurrentTarget;
        return isRetainedChaseTarget ||
               IsNavigablePosition(target.transform.position);
    }

    private void BeginChase(NetworkObject target)
    {
        if (!TryGetReachableTargetDestination(
                target,
                out Vector3 initialDestination))
        {
            BeginReturn();
            return;
        }

        motor.Stop();
        if (!motor.TrySetDestination(initialDestination))
        {
            BeginReturn();
            return;
        }

        kickTarget = null;
        ChangeTarget(target);
        chasePathfinder.BeginChase(Runner, target, initialDestination);
        ChangeState(KnightMonsterState.Chase);
        motor.RotateTowards(initialDestination, Runner.DeltaTime);
    }

    private void BeginReturn()
    {
        CurrentTarget = null;
        kickTarget = null;
        chasePathfinder.Reset();
        motor?.Stop();
        ChangeState(KnightMonsterState.Return);
    }

    private void ChangeState(KnightMonsterState nextState)
    {
        if (CurrentState == nextState)
        {
            return;
        }

        KnightMonsterState previousState = CurrentState;
        CurrentState = nextState;
        if (enableDebugLogs)
        {
            Debug.Log(
                $"{name}: 상태 변경 {previousState} -> {nextState}",
                this);
        }
        if(nextState == KnightMonsterState.Dead)
        {
            feedbackAdapter.PlayDiedFeedback();
        }
    }

    private void EnsureKnightReferences()
    {
        if (pursuitTracker == null)
        {
            pursuitTracker = GetComponent<KnightPursuitTracker>();
        }

        if (feedbackAdapter == null)
        {
            feedbackAdapter = GetComponent<HumanoidMonsterFeedbackAdapter>();
        }
    }
}
