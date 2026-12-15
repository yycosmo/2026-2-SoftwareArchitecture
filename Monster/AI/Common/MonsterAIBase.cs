using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// 모든 몬스터 AI가 공유하는 컴포넌트 연결, 이동 설정과 NavMesh 기반
/// 이동 보조 기능을 제공합니다. 구체적인 상태와 표적 선택 규칙은 각
/// 몬스터 AI가 직접 소유합니다.
/// 섬광탄 기절(IMonsterStunnable)도 여기서 공통으로 처리합니다. 기절 시간은 StunTimer가 들고,
/// 각 AI는 FixedUpdateNetwork 앞부분에서 UpdateStun을 불러 기절 중이면 그 틱의 상태 갱신을 건너뜁니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(MonsterMotor))]
[RequireComponent(typeof(MonsterVision))]
[RequireComponent(typeof(NetworkHealth))]
public abstract class MonsterAIBase : NetworkBehaviour,
    IMonsterDefinitionSource,
    IMonsterPresentationStateSource,
    IHealthConfigSource,
    IMonsterStunnable
{
    protected const float TargetNavMeshSampleDistance = 1f;

    [Header("공통 기능")]
    [Tooltip("NavMesh 이동과 도착 판정을 담당하는 컴포넌트입니다.")]
    [SerializeField] protected MonsterMotor motor;
    [Tooltip("플레이어와 관심 지점의 시야 판정을 담당하는 컴포넌트입니다.")]
    [SerializeField] protected MonsterVision vision;
    [Tooltip("공격 선딜레이와 피해 적용을 담당하는 컴포넌트입니다.")]
    [SerializeField] protected MonsterAttack monsterAttack;

    [Header("디버그")]
    [Tooltip("상태 변경과 몬스터별 디버그 정보를 Console에 출력합니다.")]
    [SerializeField] protected bool enableDebugLogs;

    private IHealthState monsterHealth;
    private IDamageEventSource monsterHealthEvents;
    private ILifeEventSource monsterLifeEvents;
    private readonly List<IMonsterDeathAction> deathActions = new();

    private InGameClockState inGameClock;
    private float patrolMoveSpeed;
    private float chaseMoveSpeed;
    private float nightPatrolMoveSpeed;
    private float nightChaseMoveSpeed;
    private float acceleration;
    private float turnSpeed;
    private float inPlaceTurnSpeed;
    // 가속 중인 현재 이동 속도와 마지막으로 실제로 움직인 틱입니다. 이동은 State Authority에서만 하므로 복제하지 않습니다.
    private float currentMoveSpeed;
    private int lastMovedTick;
    // 길을 막은 플레이어 판정입니다. 이동처럼 State Authority에서만 쓰므로 복제하지 않습니다.
    // 걸으려던 틱과 그때 걸음을 줄인 플레이어, 막힘을 확인한 마지막 틱, 막고 있는 플레이어와 공격까지 남은 시간입니다.
    private float blockedByPlayerAttackDelay = 4f;
    private int lastMoveAttemptTick;
    private NetworkObject lastMoveAttemptBlocker;
    private int lastBlockedCheckTick;
    private NetworkObject blockingPlayer;
    private TickTimer blockedByPlayerTimer;
    private float unreachableTargetGraceDuration;
    private MonsterDoorPolicy doorPolicy = MonsterDoorPolicy.None;

    protected abstract MonsterDefinition MonsterDefinition { get; }
    protected abstract float DefaultPatrolMoveSpeed { get; }
    protected abstract float DefaultChaseMoveSpeed { get; }
    protected abstract float DefaultTurnSpeed { get; }

    MonsterDefinition IMonsterDefinitionSource.Definition => MonsterDefinition;
    int IHealthConfigSource.MaxHealth =>
        MonsterDefinition?.Health?.MaxHealth ?? 1;

    /// <summary>
    /// 밤 진행도(0~1)입니다. 낮·황혼엔 0이고 위험도가 최대가 되면 1입니다. 시계가 없으면 0입니다.
    /// </summary>
    public float NightProgress => inGameClock != null ? inGameClock.NightProgress : 0f;

    /// <summary>
    /// 낮 배회·추격 속도입니다. MonsterAnimatorBase가 재생 속도 기준으로 써서, 밤에 빨라진 만큼 이동 동작도 빨리 재생됩니다.
    /// </summary>
    public float PatrolMoveSpeed => patrolMoveSpeed;
    public float ChaseMoveSpeed => chaseMoveSpeed;
    public abstract MonsterPresentationState PresentationState { get; }

    protected InGameClockState InGameClock => inGameClock;

    /// <summary>
    /// 밤 진행도에 따라 낮 값에서 밤 끝 값으로 올라가는 지금의 배회·추격 속도입니다. AI가 이동할 때 씁니다.
    /// </summary>
    protected float CurrentPatrolMoveSpeed =>
        Mathf.Lerp(patrolMoveSpeed, nightPatrolMoveSpeed, NightProgress);
    protected float CurrentChaseMoveSpeed =>
        Mathf.Lerp(chaseMoveSpeed, nightChaseMoveSpeed, NightProgress);

    protected float UnreachableTargetGraceDuration =>
        unreachableTargetGraceDuration;
    protected IHealthState HealthState => monsterHealth;

    /// <summary>
    /// [몬스터 기절] 섬광탄 등으로 기절한 시간을 재는 타이머입니다. 호스트만 쓰고, 클라이언트는 IsStunned로 읽기만 합니다.
    /// </summary>
    [Networked] public TickTimer StunTimer { get; private set; }

    /// <summary>
    /// [몬스터 기절] 지금 기절해 있는지 알려줍니다.
    /// </summary>
    public bool IsStunned =>
        Object != null &&
        Object.IsValid &&
        StunTimer.IsRunning &&
        !StunTimer.Expired(Runner);

    /// <summary>
    /// [몬스터 기절] 남은 기절 시간(초)입니다. 기절 중이 아니면 0입니다. 표현 쪽이 일어서는 동작을 기절 끝에 맞출 때 씁니다.
    /// </summary>
    public float StunRemainingSeconds =>
        IsStunned ? StunTimer.RemainingTime(Runner) ?? 0f : 0f;

    /// <summary>
    /// [몬스터 기절] 이 몬스터가 지금 기절할 수 있는 상태인지 정합니다. 잠든(Dormant) 상태처럼 기절이 맞지 않는 상태면 false로 덮어씁니다.
    /// 살아 있는지는 TryApplyStun이 먼저 확인합니다.
    /// </summary>
    protected virtual bool CanBeStunned => true;

    /// <summary>
    /// [몬스터 기절] 기절이 시작될 때 호스트에서 한 번 불립니다. 이동·공격 취소는 TryApplyStun이 이미 했으므로
    /// 각 AI는 자기 경로 탐색·Hit 타이머처럼 상태별 진행만 정리합니다.
    /// </summary>
    protected virtual void OnStunStarted()
    {
    }

    /// <summary>
    /// [몬스터 기절] 기절 시간이 끝난 틱에 호스트에서 한 번 불립니다. 각 AI가 추격이나 순찰처럼 다음 상태로 넘어갑니다.
    /// </summary>
    protected virtual void OnStunEnded()
    {
    }

    /// <summary>
    /// [몬스터 기절] 몬스터를 seconds초 동안 멈추게 합니다(IMonsterStunnable). 호스트에서만 적용합니다.
    /// 진행 중인 공격을 취소하므로, 집사가 목을 조르던 플레이어도 ButlerChokeHold가 풀어 줍니다.
    /// </summary>
    public bool TryApplyStun(float seconds)
    {
        if (!HasStateAuthority ||
            Runner == null ||
            seconds <= 0f ||
            monsterHealth == null ||
            !monsterHealth.IsAlive ||
            !CanBeStunned)
        {
            return false;
        }

        // 이미 기절 중이면 더 길게 남은 쪽을 유지해 섬광탄 여러 개가 기절 시간을 줄이지 않게 합니다.
        float remaining = StunTimer.IsRunning ? StunTimer.RemainingTime(Runner) ?? 0f : 0f;
        if (seconds > remaining)
        {
            StunTimer = TickTimer.CreateFromSeconds(Runner, seconds);
        }

        motor?.Stop();
        monsterAttack?.CancelAttack(false);
        OnStunStarted();
        DebugLog($"기절 시작: {seconds:0.##}초");
        return true;
    }

    /// <summary>
    /// [몬스터 기절] 각 AI의 FixedUpdateNetwork에서 사망 검사 뒤에 부릅니다. true면 이번 틱의 상태 갱신을 건너뜁니다.
    /// 기절 중에는 제자리에 세우고, 기절이 끝난 틱에는 타이머를 비운 뒤 OnStunEnded로 다음 상태를 정합니다.
    /// </summary>
    protected bool UpdateStun()
    {
        if (!StunTimer.IsRunning)
        {
            return false;
        }

        if (!StunTimer.Expired(Runner))
        {
            motor?.Stop();
            return true;
        }

        StunTimer = default;
        DebugLog("기절 끝");
        OnStunEnded();
        // OnStunEnded가 고른 상태는 다음 틱부터 진행합니다.
        return true;
    }

    // enableDebugLogs가 켜진 몬스터만 기절 시작·끝을 Console에 남깁니다.
    private void DebugLog(string message)
    {
        if (enableDebugLogs)
        {
            Debug.Log($"[{GetType().Name}] {message}", this);
        }
    }

    protected virtual void Awake()
    {
        EnsureCommonReferences();
        ApplyCommonDefinition();
        ApplyMovementSettings();
        CacheDeathActions();
    }

    public override void Spawned()
    {
        // 시야·공격 동작 속도는 클라이언트도 밤 진행도로 계산하므로 모든 참가자가 시계를 찾습니다.
        inGameClock = FindFirstObjectByType<InGameClockState>();
        EnsureCommonReferences();
        ApplyMovementSettings();
        CacheDeathActions();
        motor?.SetSimulationEnabled(HasStateAuthority);

        if (HasStateAuthority)
        {
            SubscribeHealthEvents();
        }
    }

    protected virtual void OnDisable()
    {
        UnsubscribeHealthEvents();
    }

    protected virtual void OnValidate()
    {
        EnsureCommonReferences();
        ApplyCommonDefinition();
        ApplyMovementSettings();
    }

    protected abstract void HandleMonsterDamaged(DamageResult result);

    protected abstract void HandleMonsterDied();

    /// <summary>
    /// 걷다가 막힌 뒤 그 플레이어가 BlockedByPlayerAttackDelay 동안 몸 앞에서 비키지 않았을 때 호스트에서 한 번 불립니다.
    /// 각 AI가 그 플레이어를 공격 대상으로 삼습니다.
    /// </summary>
    protected abstract void HandleBlockedByPlayer(NetworkObject blocker);

    /// <summary>
    /// 길을 막은 플레이어 판정을 한 틱 진행합니다. 각 AI가 매 틱 상태 처리 직전에 부릅니다.
    /// 걸으려다 플레이어에게 막히면 시작하고, 그 플레이어가 막아 세운 거리에서 비켜서거나 몬스터가 다른 길로 떠나면 풀립니다.
    /// 멈춰서 쳐다보거나 기다리는 동안에도 시간은 흐르고, 기절·피격처럼 이 판정을 건너뛴 틱이 있으면 처음부터 다시 잽니다.
    /// </summary>
    protected void UpdateBlockedByPlayer()
    {
        int tick = Runner.Tick;
        bool isContinuous = lastBlockedCheckTick == tick - 1;
        lastBlockedCheckTick = tick;
        if (!isContinuous)
        {
            blockingPlayer = null;
        }

        if (blockingPlayer == null)
        {
            if (lastMoveAttemptTick == tick - 1 &&
                IsLivingPlayer(lastMoveAttemptBlocker))
            {
                blockingPlayer = lastMoveAttemptBlocker;
                blockedByPlayerTimer = TickTimer.CreateFromSeconds(Runner, blockedByPlayerAttackDelay);
            }

            return;
        }

        if (!IsLivingPlayer(blockingPlayer) ||
            !motor.IsPlayerWithinBlockingClearance(blockingPlayer))
        {
            blockingPlayer = null;
            return;
        }

        if (!blockedByPlayerTimer.Expired(Runner))
        {
            return;
        }

        NetworkObject blocker = blockingPlayer;
        blockingPlayer = null;
        HandleBlockedByPlayer(blocker);
    }

    protected static bool IsLivingPlayer(NetworkObject playerObject)
    {
        return PlayerTargetUtility.IsTargetable(playerObject);
    }

    protected bool IsValidNavigationTarget(NetworkObject target)
    {
        return IsLivingPlayer(target) &&
               IsNavigablePosition(target.transform.position);
    }

    protected bool IsNavigablePosition(
        Vector3 position,
        float sampleDistance = TargetNavMeshSampleDistance)
    {
        return motor != null &&
               motor.TryGetNavigablePosition(position, sampleDistance, out _);
    }

    protected bool TryGetReachableTargetDestination(
        NetworkObject target,
        out Vector3 destination)
    {
        return TryGetReachableTargetDestination(
            target,
            TargetNavMeshSampleDistance,
            out destination);
    }

    protected bool TryGetReachableTargetDestination(
        NetworkObject target,
        float sampleDistance,
        out Vector3 destination)
    {
        destination = default;
        return IsLivingPlayer(target) &&
               motor != null &&
               motor.TryGetReachableDestination(
                   target.transform.position,
                   sampleDistance,
                   out destination);
    }

    protected void SimulatePathMovement(
        float moveSpeed,
        Vector3 fallbackTargetPosition,
        float stoppingDistance = 0f)
    {
        bool requiresInPlaceTurn = HasLivingPlayerWithinTurnRange();
        float angularSpeed = requiresInPlaceTurn
            ? inPlaceTurnSpeed
            : turnSpeed;
        bool isAligned = motor.RotateTowardsMovement(
            fallbackTargetPosition,
            Runner.DeltaTime,
            angularSpeed,
            out float remainingAngle);
        if (requiresInPlaceTurn && !isAligned)
        {
            return;
        }

        // 몸이 가려는 방향을 덜 보고 있으면 그만큼 감속합니다. 90° 이상 어긋나면 멈춰서 돌고, 다 돌면 다시 가속합니다.
        // 그래서 몸이 경로보다 늦게 돌아도 옆으로 미끄러지지 않고, 빠를수록 모퉁이에서 크게 돕니다.
        float targetMoveSpeed = moveSpeed * Mathf.Clamp01(Mathf.Cos(remainingAngle * Mathf.Deg2Rad));

        // 직전 틱에 움직이지 않았으면(서 있었거나 막혔으면) 0부터 가속합니다. 대상을 바꿀 때처럼 경로만 다시 잡는
        // motor.Stop()으로는 속도를 지우지 않아, 달리던 중에는 속도가 끊기지 않습니다.
        int tick = Runner.Tick;
        if (lastMovedTick != tick - 1)
        {
            currentMoveSpeed = 0f;
        }

        currentMoveSpeed = acceleration > 0f
            ? Mathf.MoveTowards(currentMoveSpeed, targetMoveSpeed, acceleration * Runner.DeltaTime)
            : targetMoveSpeed;
        if (motor.SimulateMovement(currentMoveSpeed, Runner.DeltaTime, stoppingDistance))
        {
            lastMovedTick = tick;
        }

        lastMoveAttemptTick = tick;
        lastMoveAttemptBlocker = motor.BlockingPlayer;
    }

    protected void ExecuteDeathActions()
    {
        if (!HasStateAuthority || Runner == null)
        {
            return;
        }

        foreach (IMonsterDeathAction deathAction in deathActions)
        {
            deathAction.ExecuteDeathAction(Runner);
        }
    }

    /// <summary>
    /// 현재 진행 중인 공통 공격 하위 상태를 갱신하고 이동 소유권을 가져옵니다.
    /// </summary>
    protected bool TickActiveAttack(Predicate<NetworkObject> canHitTarget)
    {
        if (monsterAttack == null || !monsterAttack.IsAttacking)
        {
            return false;
        }

        motor?.Stop();
        bool canHit = canHitTarget != null &&
                      canHitTarget(monsterAttack.AttackTarget);
        monsterAttack.TryResolveAttack(canHit);
        return true;
    }

    /// <summary>
    /// 공격 가능한 대상 앞에서 이동을 멈추고 공통 공격 하위 상태 진입을 요청합니다.
    /// </summary>
    protected bool TryEnterAttackState(
        NetworkObject target,
        Predicate<NetworkObject> canAttackTarget)
    {
        if (monsterAttack == null ||
            canAttackTarget == null ||
            !canAttackTarget(target))
        {
            return false;
        }

        motor?.Stop();
        monsterAttack.TryStartAttack(target);
        return true;
    }

    private void ApplyCommonDefinition()
    {
        MonsterMovementConfig movementConfig = MonsterDefinition?.Movement;
        if (movementConfig == null)
        {
            patrolMoveSpeed = Mathf.Max(0f, DefaultPatrolMoveSpeed);
            chaseMoveSpeed = Mathf.Max(
                patrolMoveSpeed,
                DefaultChaseMoveSpeed);
            nightPatrolMoveSpeed = patrolMoveSpeed;
            nightChaseMoveSpeed = chaseMoveSpeed;
            acceleration = 0f;
            turnSpeed = Mathf.Max(0f, DefaultTurnSpeed);
            inPlaceTurnSpeed = turnSpeed;
            unreachableTargetGraceDuration = 0f;
            blockedByPlayerAttackDelay = 4f;
            doorPolicy = MonsterDoorPolicy.None;
            return;
        }

        patrolMoveSpeed = Mathf.Max(0f, movementConfig.PatrolMoveSpeed);
        chaseMoveSpeed = Mathf.Max(
            patrolMoveSpeed,
            movementConfig.ChaseMoveSpeed);
        nightPatrolMoveSpeed = Mathf.Max(0f, movementConfig.NightPatrolMoveSpeed);
        nightChaseMoveSpeed = Mathf.Max(
            nightPatrolMoveSpeed,
            movementConfig.NightChaseMoveSpeed);
        acceleration = Mathf.Max(0f, movementConfig.Acceleration);
        turnSpeed = Mathf.Max(0f, movementConfig.TurnSpeed);
        inPlaceTurnSpeed = Mathf.Max(0f, movementConfig.InPlaceTurnSpeed);
        unreachableTargetGraceDuration = Mathf.Max(
            0f,
            movementConfig.UnreachableTargetGraceDuration);
        blockedByPlayerAttackDelay = Mathf.Max(
            0f,
            movementConfig.BlockedByPlayerAttackDelay);
        doorPolicy = movementConfig.DoorPolicy;
    }

    private bool HasLivingPlayerWithinTurnRange()
    {
        if (Runner == null || monsterAttack == null)
        {
            return false;
        }

        foreach (PlayerRef playerRef in Runner.ActivePlayers)
        {
            NetworkObject playerObject = Runner.GetPlayerObject(playerRef);
            if (IsLivingPlayer(playerObject) &&
                monsterAttack.IsTargetInRange(playerObject))
            {
                return true;
            }
        }

        return false;
    }

    private void EnsureCommonReferences()
    {
        if (motor == null)
        {
            motor = GetComponent<MonsterMotor>();
        }

        if (vision == null)
        {
            vision = GetComponent<MonsterVision>();
        }

        if (monsterAttack == null)
        {
            monsterAttack = GetComponent<MonsterAttack>();
        }

        if (monsterHealth == null)
        {
            monsterHealth = GetComponent<IHealthState>();
            monsterHealthEvents = GetComponent<IDamageEventSource>();
            monsterLifeEvents = GetComponent<ILifeEventSource>();
        }
    }

    private void ApplyMovementSettings()
    {
        motor?.ConfigureMovement(inPlaceTurnSpeed);
        motor?.ConfigureDoorPolicy(doorPolicy);
    }

    private void SubscribeHealthEvents()
    {
        if (monsterHealthEvents != null)
        {
            monsterHealthEvents.Damaged -= HandleMonsterDamaged;
            monsterHealthEvents.Damaged += HandleMonsterDamaged;
        }

        if (monsterLifeEvents != null)
        {
            monsterLifeEvents.Died -= HandleMonsterDied;
            monsterLifeEvents.Died += HandleMonsterDied;
            monsterLifeEvents.Died -= ClearStunOnDeath;
            monsterLifeEvents.Died += ClearStunOnDeath;
        }
    }

    // 기절한 채 죽으면 타이머를 비워, 부활한 해골이 남은 기절 시간이나 기절 종료 처리를 이어받지 않게 합니다.
    private void ClearStunOnDeath()
    {
        StunTimer = default;
    }

    private void UnsubscribeHealthEvents()
    {
        if (monsterHealthEvents != null)
        {
            monsterHealthEvents.Damaged -= HandleMonsterDamaged;
        }

        if (monsterLifeEvents != null)
        {
            monsterLifeEvents.Died -= HandleMonsterDied;
            monsterLifeEvents.Died -= ClearStunOnDeath;
        }
    }

    private void CacheDeathActions()
    {
        deathActions.Clear();
        MonoBehaviour[] behaviours = GetComponents<MonoBehaviour>();
        foreach (MonoBehaviour behaviour in behaviours)
        {
            if (behaviour is IMonsterDeathAction deathAction)
            {
                deathActions.Add(deathAction);
            }
        }
    }
}
