using System.Collections.Generic;
using Fusion;
using UnityEngine;

public enum ButlerMonsterState
{
    Patrol,
    Chase,
    Hit,
    Dead,
    // [오르골 유인] 오르골 소리를 듣고 소리 난 곳으로 찾으러 가는 상태입니다.
    MusicLure,
    // [물건 줍기] 플레이어가 떨군 물건 앞으로 걸어가는 상태입니다.
    ApproachItem,
    // [물건 줍기] 숙여서 물건을 집고 일어서는 상태입니다.
    PickUpItem,
    // [물건 줍기] 배회 지점에 도착해 숙여서 든 물건을 내려놓고 일어서는 상태입니다.
    PutDownItem,
    // [오르골 유인] 소리가 끊긴 탐색 지점에서 제자리에 서서 둘러보는 상태입니다.
    LookAround,
    // [물건 줍기] 바닥보다 높이 있는 물건에 오른팔을 뻗어 집는 상태입니다.
    ReachItem
}

[DisallowMultipleComponent]
[RequireComponent(typeof(MonsterMotor))]
[RequireComponent(typeof(MonsterVision))]
public sealed class ButlerMonsterAI : MonsterAIBase
{
    private const float CollectedItemNavMeshSampleDistance = 2f;

    [Header("수치 데이터")]
    [Tooltip("이 몬스터의 체력/공격/시야/이동/피격/배회/애니메이션/순찰 감시 수치를 담은 정의 에셋입니다.")]
    [SerializeField] private ButlerMonsterDefinition definition;

    private float wanderPointReachDistance = 0.3f;
    private float wanderMinimumDistance = 1f;
    private float wanderMaximumDistance;
    private float wanderWaitMinDuration = 1f;
    private float wanderWaitMaxDuration = 3f;

    private float patrolWatchRange = 3f;
    private AnimationCurve watchReactionTimeByNormalizedDistance =
        CreateDefaultWatchReactionCurve();
    private float watchAttentionDecayDuration = 0.75f;
    private float watchPositionUpdateInterval = 0.25f;
    private float watchDurationMin = 2.5f;
    private float watchDurationMax = 3.5f;
    private float watchCooldownMin = 2.5f;
    private float watchCooldownMax = 3.5f;

    private float hitStunDuration = 0.57f;
    private float hitReactionCooldown = 0.75f;

    private bool musicLureEnabled = true;
    private float musicLureHearingRange = 15f;
    private float musicLureHearingCheckInterval = 0.25f;
    private float musicLureRefreshInterval = 1f;
    private float musicLureMoveSpeed;
    private float musicLureNavMeshSampleDistance = 2f;
    private float musicLureArrivalDistance = 1f;
    private float musicLureArrivalWaitDuration = 3f;
    private float musicLureLookAroundDuration = 5f;

    [Networked] public ButlerMonsterState CurrentState { get; private set; }
    [Networked] public NetworkObject CurrentTarget { get; private set; }
    [Networked] public NetworkObject WatchTarget { get; private set; }
    [Networked] public int HitReactionSequence { get; private set; }
    [Networked] public TickTimer HitStunTimer { get; private set; }
    [Networked] public TickTimer HitReactionCooldownTimer { get; private set; }
    // [물건 줍기] 숙이거나 손을 뻗어 집는 물건의 손바닥이 닿을 위치(물건 윗면 가운데)입니다.
    // 대상 물건은 호스트만 알므로 모든 기기가 같은 깊이로 숙이고 같은 곳으로 손을 뻗도록 복제합니다.
    [Networked] public Vector3 PickupTargetPoint { get; private set; }

    public ButlerMonsterDefinition Definition => definition;
    protected override MonsterDefinition MonsterDefinition => definition;
    public override MonsterPresentationState PresentationState => new(
        CurrentState == ButlerMonsterState.Chase,
        CurrentState == ButlerMonsterState.Hit,
        HitReactionSequence);
    protected override float DefaultPatrolMoveSpeed => 2.5f;
    protected override float DefaultChaseMoveSpeed => 6.5f;
    protected override float DefaultTurnSpeed => 360f;

    private readonly HashSet<NetworkObject> rememberedPlayers = new();

    // [호스트 승계] 복원 스폰된 집사가 첫 틱에 손에 든 물건을 다시 찾아야 하는지입니다. 같은 프레임에 아이템이 나중에 되살아날 수 있어 첫 틱까지 미룹니다.
    private bool needsHeldItemReadopt;
    private MonsterWanderMovement wanderMovement;
    private MonsterChasePathfinder chasePathfinder;
    private ButlerWatchSystem watchSystem;
    private HumanoidMonsterFeedbackAdapter feedbackAdapter;
    private ButlerChokeHold chokeHold;
    private ButlerMusicLureTracker musicLure;
    private ButlerItemCarrier itemCarrier;

    private bool IsLooting =>
        CurrentState is ButlerMonsterState.PickUpItem or ButlerMonsterState.PutDownItem;

    // 유인 속도를 0으로 두면 순찰 속도로 걷습니다.
    private float MusicLureMoveSpeed =>
        musicLureMoveSpeed > Mathf.Epsilon ? musicLureMoveSpeed : CurrentPatrolMoveSpeed;

    protected override void Awake()
    {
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
        watchSystem = new ButlerWatchSystem(
            vision,
            motor,
            patrolWatchRange,
            watchReactionTimeByNormalizedDistance,
            watchAttentionDecayDuration,
            watchPositionUpdateInterval,
            watchDurationMin,
            watchDurationMax,
            watchCooldownMin,
            watchCooldownMax);
        musicLure = new ButlerMusicLureTracker(
            motor,
            musicLureHearingRange,
            musicLureHearingCheckInterval,
            musicLureRefreshInterval,
            musicLureNavMeshSampleDistance,
            musicLureArrivalDistance,
            musicLureArrivalWaitDuration,
            musicLureLookAroundDuration);

        feedbackAdapter = GetComponent<HumanoidMonsterFeedbackAdapter>();
        chokeHold = GetComponent<ButlerChokeHold>();
        itemCarrier = GetComponent<ButlerItemCarrier>();
    }

    public override void Spawned()
    {
        base.Spawned();

        if (!HasStateAuthority)
        {
            return;
        }

        // [호스트 승계] 복원 스폰이면 네트워크 상태(상태·타깃·타이머)는 스냅샷 값을 유지하고, 로컬 이동·감시 상태만 새로 시작합니다.
        NetworkObject resetWatchTarget = watchSystem.ResetForSpawn();
        if (!Object.IsResume)
        {
            CurrentState = ButlerMonsterState.Patrol;
            CurrentTarget = null;
            HitReactionSequence = 0;
            HitStunTimer = default;
            HitReactionCooldownTimer = default;
            WatchTarget = resetWatchTarget;
        }

        wanderMovement.Reset();
        chasePathfinder.Reset();
        wanderMovement.RefreshPatrolTriangles();
        musicLure.ResetForSpawn();
        itemCarrier.ResetForSpawn();
        needsHeldItemReadopt = Object.IsResume;

        ValuableItemEvents.Collected -= HandleValuableCollected;
        ValuableItemEvents.Collected += HandleValuableCollected;
    }

    protected override void OnDisable()
    {
        ValuableItemEvents.Collected -= HandleValuableCollected;
        base.OnDisable();
    }

    protected override void OnValidate()
    {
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
        wanderWaitMaxDuration = Mathf.Max(
            wanderWaitMinDuration,
            wanderConfig.WanderWaitMaxDuration);

        ButlerWatchConfig watchConfig = definition.Watch;
        patrolWatchRange = Mathf.Max(0f, watchConfig.PatrolWatchRange);
        watchAttentionDecayDuration = Mathf.Max(0f, watchConfig.WatchAttentionDecayDuration);
        watchPositionUpdateInterval = Mathf.Max(0f, watchConfig.WatchPositionUpdateInterval);
        watchDurationMin = Mathf.Max(0f, watchConfig.WatchDurationMin);
        watchDurationMax = Mathf.Max(watchDurationMin, watchConfig.WatchDurationMax);
        watchCooldownMin = Mathf.Max(0f, watchConfig.WatchCooldownMin);
        watchCooldownMax = Mathf.Max(watchCooldownMin, watchConfig.WatchCooldownMax);
        watchReactionTimeByNormalizedDistance =
            watchConfig.WatchReactionTimeByNormalizedDistance != null &&
            watchConfig.WatchReactionTimeByNormalizedDistance.length > 0
                ? watchConfig.WatchReactionTimeByNormalizedDistance
                : CreateDefaultWatchReactionCurve();

        MonsterHitReactionConfig hitReactionConfig = definition.HitReaction;
        hitStunDuration = Mathf.Max(0f, hitReactionConfig.HitStunDuration);
        hitReactionCooldown = Mathf.Max(
            hitStunDuration,
            hitReactionConfig.HitReactionCooldown);

        ButlerMusicLureConfig musicLureConfig = definition.MusicLure;
        musicLureEnabled = musicLureConfig.EnableMusicLure;
        musicLureHearingRange = Mathf.Max(0f, musicLureConfig.HearingRange);
        musicLureHearingCheckInterval = Mathf.Max(0f, musicLureConfig.HearingCheckInterval);
        musicLureRefreshInterval = Mathf.Max(0.05f, musicLureConfig.DestinationRefreshInterval);
        musicLureMoveSpeed = Mathf.Max(0f, musicLureConfig.MoveSpeed);
        musicLureNavMeshSampleDistance = Mathf.Max(0.1f, musicLureConfig.NavMeshSampleDistance);
        musicLureArrivalDistance = Mathf.Max(0f, musicLureConfig.ArrivalDistance);
        musicLureArrivalWaitDuration = Mathf.Max(0f, musicLureConfig.ArrivalWaitDuration);
        musicLureLookAroundDuration = Mathf.Max(0f, musicLureConfig.LookAroundDuration);
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority || HealthState == null)
        {
            return;
        }

        if (needsHeldItemReadopt)
        {
            needsHeldItemReadopt = false;
            itemCarrier.ReadoptHeldItemAfterHostMigration();
        }

        if (!HealthState.IsAlive)
        {
            EnterDeadState();
            return;
        }

        // 섬광탄에 기절해 있으면 Hit·추격·음악 상자 유인 등 모든 상태 진행을 멈추고 제자리에 섭니다(MonsterAIBase.UpdateStun).
        if (UpdateStun())
        {
            return;
        }

        if (CurrentState == ButlerMonsterState.Hit)
        {
            UpdateHitReaction();
            return;
        }

        if (motor == null || !motor.CanMove())
        {
            return;
        }

        // [물건 줍기] 숙여 있는 동안은 주위를 보지 못합니다. 가치품 줍는 모습 목격·피격에는 이벤트로 그대로 반응합니다.
        if (!IsLooting)
        {
            RememberVisibleValuableHolders();
        }

        UpdateBlockedByPlayer();

        switch (CurrentState)
        {
            case ButlerMonsterState.Patrol:
                UpdatePatrol();
                break;
            case ButlerMonsterState.Chase:
                UpdateChase();
                break;
            case ButlerMonsterState.MusicLure:
                UpdateMusicLure();
                break;
            case ButlerMonsterState.ApproachItem:
                UpdateApproachItem();
                break;
            case ButlerMonsterState.PickUpItem:
            case ButlerMonsterState.ReachItem:
                UpdatePickUpItem();
                break;
            case ButlerMonsterState.PutDownItem:
                UpdatePutDownItem();
                break;
            case ButlerMonsterState.LookAround:
                UpdateLookAround();
                break;
        }
    }

    private void UpdatePatrol()
    {
        WatchTarget = watchSystem.Tick(Runner, transform.position, WatchTarget);

        if (TryFindNearestVisibleRememberedPlayer(out NetworkObject visibleTarget))
        {
            BeginChase(visibleTarget);
            return;
        }

        if (TryBeginMusicLure())
        {
            return;
        }

        if (!itemCarrier.IsHoldingItem && TryBeginApproachItem())
        {
            return;
        }

        if (UpdateWatchFacing())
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
            // [물건 줍기] 물건을 들고 왔으면 배회 지점에서 숙여서 내려놓고, 대기는 내려놓은 뒤에 합니다.
            if (itemCarrier.IsHoldingItem)
            {
                itemCarrier.BeginLoot(Runner);
                ChangeState(ButlerMonsterState.PutDownItem);
                return;
            }

            wanderMovement.StartRandomWait(Runner);
        }
    }

    /// <summary>
    /// [물건 줍기] 시야 안에 플레이어가 떨군 물건이 있으면 그 앞으로 걸어가기 시작합니다.
    /// </summary>
    private bool TryBeginApproachItem()
    {
        return itemCarrier.TryFindDroppedItem(Runner, out Vector3 destination) &&
               BeginApproachItem(destination);
    }

    /// <summary>
    /// [물건 줍기] 소리 난 곳에 와서 찾은 바닥의 오르골처럼 정해진 물건을 주우러 걸어가기 시작합니다.
    /// 길이 끊겼으면 갈 수 있는 곳이 물건에서 손 닿을 만큼 가까울 때만 줍습니다.
    /// 손에 든 물건은 ChangeState 규칙대로 그 자리에 떨굽니다.
    /// </summary>
    private bool TryBeginApproachItem(InventoryItem item)
    {
        return itemCarrier.TrySetTarget(item, out Vector3 destination) &&
               BeginApproachItem(destination);
    }

    private bool BeginApproachItem(Vector3 destination)
    {
        motor.Stop();
        wanderMovement.Reset();
        if (!motor.TrySetDestination(destination))
        {
            return false;
        }

        WatchTarget = watchSystem.ResetAttention(Runner, true, WatchTarget);
        musicLure.ClearTarget();
        ChangeState(ButlerMonsterState.ApproachItem);
        return true;
    }

    /// <summary>
    /// [물건 줍기] 물건 앞까지 걸어갑니다. 기억한 가치품 소지자가 보이면 추격하고,
    /// 그 사이 누가 집어 갔거나 길을 잃으면 순찰로 돌아갑니다. 손이 닿는 거리에서 멈춰, 바닥의 물건은 숙여서,
    /// 바닥보다 높이 있는 물건은 오른팔을 뻗어 줍기 시작합니다.
    /// </summary>
    private void UpdateApproachItem()
    {
        if (TryFindNearestVisibleRememberedPlayer(out NetworkObject visibleTarget))
        {
            BeginChase(visibleTarget);
            return;
        }

        if (!itemCarrier.IsTargetPickable)
        {
            BeginPatrol();
            return;
        }

        // 손 닿는 거리 안에 들었거나, 물건이 NavMesh 밖(탁자 위 등)이거나 길이 끊긴 오르골이라 더 다가갈 수 없는 경로 끝에 왔으면 도착입니다.
        // 경로 끝은 배회 지점과 같은 허용 거리로 봐야 끝까지 다가가, 손 뻗기 IK가 닿는 거리에 섭니다.
        float standDistance = itemCarrier.PickupStandDistance;
        Vector3 itemPosition = itemCarrier.TargetPosition;
        Vector3 offset = itemPosition - transform.position;
        offset.y = 0f;
        if (offset.sqrMagnitude <= standDistance * standDistance ||
            motor.HasReachedDestination(wanderPointReachDistance))
        {
            motor.Stop();
            PickupTargetPoint = itemCarrier.TargetGrabPoint;
            if (itemCarrier.IsTargetElevated)
            {
                itemCarrier.BeginReach(Runner);
                ChangeState(ButlerMonsterState.ReachItem);
            }
            else
            {
                itemCarrier.BeginLoot(Runner);
                ChangeState(ButlerMonsterState.PickUpItem);
            }

            return;
        }

        if (!motor.HasDestination &&
            (!itemCarrier.TryGetTargetDestination(out Vector3 destination) ||
             !motor.TrySetDestination(destination)))
        {
            BeginPatrol();
            return;
        }

        // 정지 거리를 따로 주지 않습니다. 몸을 손 닿는 거리에 딱 맞춰 멈추면 위 도착 판정이 같은 경계를 비교해
        // 부동소수점 오차만큼 영원히 거짓이 될 수 있으므로, 걷다가 손 닿는 거리 안에 든 다음 틱에 위에서 멈춥니다.
        SimulatePathMovement(CurrentPatrolMoveSpeed, itemPosition);
    }

    /// <summary>
    /// [물건 줍기] 손이 물건 쪽에 오게 몸을 틀어 숙이거나 팔을 뻗고, 손이 물건에 닿는 순간 손에 든 뒤 동작이 끝나면 든 채로 배회합니다.
    /// </summary>
    private void UpdatePickUpItem()
    {
        motor.Stop();
        motor.RotateTowards(itemCarrier.GetPickupFacingPoint(), Runner.DeltaTime);
        if (itemCarrier.TryConsumeLootContact(Runner))
        {
            itemCarrier.TryGrabTarget();
        }

        if (itemCarrier.IsLootFinished(Runner))
        {
            BeginPatrol();
        }
    }

    /// <summary>
    /// [물건 줍기] 숙여서 손이 바닥에 닿는 순간 물건을 놓고, 일어서면 배회 지점에서처럼 잠시 대기합니다.
    /// </summary>
    private void UpdatePutDownItem()
    {
        motor.Stop();
        if (itemCarrier.TryConsumeLootContact(Runner))
        {
            itemCarrier.ReleaseHeldItem();
        }

        if (itemCarrier.IsLootFinished(Runner))
        {
            BeginPatrol();
            wanderMovement.StartRandomWait(Runner);
        }
    }

    /// <summary>
    /// [물건 줍기] 든 물건을 그 자리에 떨구고, 줍거나 내려놓던 중이면 순찰로 돌아갑니다.
    /// </summary>
    private void AbandonItemTask()
    {
        itemCarrier.ReleaseHeldItem();
        if (CurrentState is ButlerMonsterState.ApproachItem
            or ButlerMonsterState.PickUpItem
            or ButlerMonsterState.ReachItem
            or ButlerMonsterState.PutDownItem)
        {
            BeginPatrol();
        }
    }

    private void UpdateChase()
    {
        if (!CanKeepCurrentChaseTarget())
        {
            monsterAttack?.CancelAttack(false);
            AcquireAnotherTargetOrPatrol();
            return;
        }

        // 던진 뒤에는 던지기 동작만 끝내고 추격을 접습니다. 그 플레이어는 가치품을 다시 들어야 기억합니다.
        if (chokeHold.IsThrowingTarget)
        {
            if (TickActiveAttack(CanAttackTarget))
            {
                return;
            }

            rememberedPlayers.Remove(chokeHold.HeldTarget);
            // [오르골 유인] 던진 플레이어가 가진 오르골은 이번 작동 동안 다시 끌려가지 않습니다.
            musicLure.IgnoreCurrentPlays(chokeHold.HeldTarget);
            BeginPatrol();
            return;
        }

        // 낚아채기에 실패하면 잠시 제자리에 멈춥니다.
        if (chokeHold.IsRecoveringMiss)
        {
            motor.Stop();
            return;
        }

        // 들고 있는 동안은 던질 방향으로 몸을 돌립니다.
        if (chokeHold.IsHolding && chokeHold.HasThrowAim)
        {
            motor.RotateTowards(chokeHold.ThrowAimPosition, Runner.DeltaTime);
        }

        if (chokeHold.IsReaching)
        {
            TickReach();
            return;
        }

        if (TickActiveAttack(CanAttackTarget))
        {
            return;
        }

        if (TryFindNearestVisibleRememberedPlayer(out NetworkObject visibleTarget) &&
            visibleTarget != CurrentTarget &&
            IsCloserThanCurrentTarget(visibleTarget))
        {
            BeginChase(visibleTarget);
            return;
        }

        if (chasePathfinder.IsWithinUnreachableGrace &&
            !chasePathfinder.TryRefreshDestination(Runner, CurrentTarget, true))
        {
            AcquireAnotherTargetOrPatrol();
            return;
        }

        // 기사처럼 멈추지 않고 공격을 시작해 같은 틱에 손 뻗기 이동으로 이어 갑니다.
        if (CanAttackTarget(CurrentTarget) &&
            monsterAttack.TryStartAttack(CurrentTarget))
        {
            TickReach();
            return;
        }

        if (!chasePathfinder.TryRefreshDestination(Runner, CurrentTarget))
        {
            AcquireAnotherTargetOrPatrol();
            return;
        }

        SimulatePathMovement(
            CurrentChaseMoveSpeed,
            CurrentTarget.transform.position);
    }

    /// <summary>
    /// 손을 뻗는 동안 멈추지 않고 대상을 바라보며 지금 추격 속도로 다가가고, 손 닿는 거리에 이르면 멈춥니다.
    /// </summary>
    private void TickReach()
    {
        monsterAttack.TryResolveAttack(
            CanAttackTarget(monsterAttack.AttackTarget));
        // 정지 거리는 경로 끝(목적지)까지 재므로, 목적지를 매 틱 대상 위치로 갱신해야 움직이는 대상 앞에서 멈춥니다.
        // 0.25초 주기로만 갱신하면 대상의 예전 자리 앞에서 멈춰 걸어서 물러나는 대상도 손 닿는 거리 밖에 남습니다.
        if (!chasePathfinder.TryRefreshDestination(Runner, CurrentTarget, true))
        {
            motor.Stop();
            return;
        }

        SimulatePathMovement(
            CurrentChaseMoveSpeed,
            CurrentTarget.transform.position,
            chokeHold.GrabStandDistance);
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
    /// [몬스터 기절] 죽은 집사는 섬광탄에 기절하지 않습니다.
    /// </summary>
    protected override bool CanBeStunned => CurrentState != ButlerMonsterState.Dead;

    /// <summary>
    /// [몬스터 기절] 기절하는 동안 Hit 반응, 배회·추격 경로, 음악 상자 유인 목적지를 비웁니다.
    /// 목 조르던 플레이어는 MonsterAIBase.TryApplyStun이 공격을 취소하면 ButlerChokeHold가 스스로 놓아 줍니다.
    /// 쫓던 표적은 기절이 끝난 뒤 다시 쫓도록 남겨 둡니다.
    /// </summary>
    protected override void OnStunStarted()
    {
        AbandonItemTask();
        HitStunTimer = default;
        wanderMovement.Reset();
        chasePathfinder.Reset();
        musicLure.ClearTarget();
    }

    /// <summary>
    /// [몬스터 기절] 기절이 끝나면 Hit 반응이 끝났을 때와 같은 규칙으로 추격이나 배회로 돌아갑니다.
    /// </summary>
    protected override void OnStunEnded()
    {
        ResumeAfterInterruption();
    }

    private bool UpdateWatchFacing()
    {
        if (!IsLivingPlayer(WatchTarget) ||
            !watchSystem.HasLastWatchPosition)
        {
            return false;
        }

        motor.Stop();
        motor.RotateTowards(watchSystem.LastWatchPosition, Runner.DeltaTime);
        return true;
    }

    /// <summary>
    /// [오르골 유인] 들리는 범위 안에 작동 중인 오르골이 있으면 소리 난 곳으로 찾으러 가기 시작합니다.
    /// 바닥에 있든 손에 있든 소리는 위치만 알려 주므로, 줍기는 소리 난 곳에 도착해 찾은 뒤에 합니다.
    /// </summary>
    private bool TryBeginMusicLure()
    {
        if (!musicLureEnabled ||
            !musicLure.TryFindAudibleMusicBox(
                Runner,
                transform.position,
                out MusicBoxItem musicBox,
                out Vector3 destination))
        {
            return false;
        }

        motor.Stop();
        wanderMovement.Reset();
        if (!motor.TrySetDestination(destination))
        {
            return false;
        }

        WatchTarget = watchSystem.ResetAttention(Runner, true, WatchTarget);
        musicLure.Begin(Runner, musicBox, destination);
        ChangeState(ButlerMonsterState.MusicLure);
        if (enableDebugLogs)
        {
            Debug.Log($"{name}: 오르골 소리를 듣고 따라갑니다. ({musicBox.name})", this);
        }

        return true;
    }

    /// <summary>
    /// [오르골 유인] 소리 난 곳으로 오르골을 찾으러 갑니다. 들리는 동안은 소리 위치가 움직이면 주기적으로 추적 위치를 바꾸고,
    /// 소리가 멈추거나 범위를 벗어나면 마지막으로 들은 위치까지 갑니다.
    /// 도착해서 그 오르골이 바닥에 있고 손이 닿으면 찾은 것이라 주우러 가고, 플레이어가 든 채 아직 울리면 소리 쪽을 보며 기다립니다.
    /// 그 밖에는 찾지 못한 것이라 제자리에서 둘러봅니다.
    /// 추격은 오르골 전용 규칙 없이 기존 수집품 규칙만 따릅니다. 손에 든 오르골도 수집품이라
    /// 그 모습이 보이면 기억한 소지자가 되어 아래에서 추격합니다.
    /// </summary>
    private void UpdateMusicLure()
    {
        // 기억한 가치품 소지자(손에 든 오르골 포함)가 보이면 기존 규칙대로 바로 추격합니다.
        if (TryFindNearestVisibleRememberedPlayer(out NetworkObject visibleTarget))
        {
            BeginChase(visibleTarget);
            return;
        }

        MusicBoxItem musicBox = musicLure.Target;
        musicLure.TickDestination(Runner, transform.position);

        // 문 대기 등으로 경로를 잃었으면 추적 위치로 다시 경로를 잡고, 그래도 안 되면 순찰로 돌아갑니다.
        if (!musicLure.HasArrived &&
            !motor.HasDestination &&
            !motor.TrySetDestination(musicLure.Destination))
        {
            BeginPatrol();
            return;
        }

        if (!musicLure.HasArrived &&
            motor.HasReachedDestination(musicLure.ArrivalDistance))
        {
            musicLure.MarkArrived(Runner);
        }

        if (musicLure.HasArrived)
        {
            motor.Stop();
            bool isOnFloor = musicBox != null && musicBox.Location == ItemLocation.World;
            // 소리 난 곳에 와서 바닥의 오르골에 손이 닿으면 찾은 것입니다.
            if (isOnFloor && TryBeginApproachItem(musicBox))
            {
                return;
            }

            // 플레이어가 든 채 아직 울리면 소리 쪽을 바라보며 기다린 뒤 배회로 돌아갑니다.
            if (musicLure.IsFollowingSound && musicBox != null && musicBox.TryGetHolder(out _))
            {
                motor.RotateTowards(musicBox.SoundPosition, Runner.DeltaTime);
                if (musicLure.IsArrivalWaitFinished(Runner))
                {
                    BeginPatrol();
                }

                return;
            }

            // 찾지 못했으면 제자리에서 둘러봅니다. 바닥에서 울리는데 손이 닿지 않는 오르골은
            // 이번 재생 동안 다시 찾으러 오지 않게 해, 도착과 다시 듣기를 되풀이하지 않습니다.
            if (isOnFloor)
            {
                musicLure.IgnoreCurrentPlay(musicBox);
            }

            BeginLookAround();
            return;
        }

        SimulatePathMovement(MusicLureMoveSpeed, musicLure.Destination);
    }

    private void BeginLookAround()
    {
        motor.Stop();
        musicLure.BeginLookAround(Runner);
        ChangeState(ButlerMonsterState.LookAround);
    }

    /// <summary>
    /// [오르골 유인] 오르골을 찾지 못한 곳에서 서서 둘러봅니다. 그 사이 기억한 가치품 소지자가 보이거나,
    /// 오르골 소리가 들리거나, 플레이어가 떨군 물건이 보이면 그쪽으로 갑니다. 다 둘러보면 배회로 돌아갑니다.
    /// </summary>
    private void UpdateLookAround()
    {
        motor.Stop();
        if (TryFindNearestVisibleRememberedPlayer(out NetworkObject visibleTarget))
        {
            BeginChase(visibleTarget);
            return;
        }

        if (TryBeginMusicLure() ||
            (!itemCarrier.IsHoldingItem && TryBeginApproachItem()))
        {
            return;
        }

        if (musicLure.IsLookAroundFinished(Runner))
        {
            BeginPatrol();
        }
    }

    private void HandleValuableCollected(
        IValuableItem item,
        NetworkObject collector,
        Vector3 collectedPosition)
    {
        if (!HasStateAuthority ||
            HealthState == null ||
            !HealthState.IsAlive ||
            !IsLivingPlayer(collector) ||
            vision == null ||
            !IsNavigablePosition(
                collectedPosition,
                CollectedItemNavMeshSampleDistance) ||
            !IsNavigablePosition(collector.transform.position) ||
            !vision.CanSeePoint(collectedPosition))
        {
            return;
        }

        RememberPlayer(collector);

        bool targetLocked =
            CurrentState == ButlerMonsterState.Hit ||
            monsterAttack != null && monsterAttack.IsAttacking;
        if (!targetLocked &&
            (CurrentState != ButlerMonsterState.Chase ||
             !CanKeepCurrentChaseTarget() ||
             (vision.CanSeePlayer(collector) && IsCloserThanCurrentTarget(collector))))
        {
            BeginChase(collector);
        }

        if (enableDebugLogs)
        {
            string itemName = item?.ItemObject != null
                ? item.ItemObject.name
                : "Unknown Valuable";
            Debug.Log(
                $"{name}: {collector.name}의 골동품 습득을 목격했습니다. ({itemName})",
                this);
        }
    }

    protected override void HandleMonsterDamaged(DamageResult result)
    {
        NetworkObject attacker = result.Request.Instigator;
        if (!HasStateAuthority ||
            HealthState == null ||
            !HealthState.IsAlive ||
            !IsLivingPlayer(attacker))
        {
            return;
        }

        // [물건 줍기] 플레이어에게 맞으면 피격 반응 쿨다운과 상관없이 든 물건을 바로 떨굽니다.
        AbandonItemTask();
        if (!IsNavigablePosition(attacker.transform.position))
        {
            return;
        }

        RememberPlayer(attacker);
        // 플레이어를 손에 들고 있는 동안은 맞아도 놓지 않습니다. 체력 피해는 그대로 받습니다.
        if (chokeHold != null && chokeHold.IsHolding)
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
    /// 길을 막고 비키지 않는 플레이어를 때린 플레이어처럼 적으로 기억하고 쫓아 잡습니다. 잡아 던지면 기존대로 기억에서 지웁니다.
    /// </summary>
    protected override void HandleBlockedByPlayer(NetworkObject blocker)
    {
        if (blocker == CurrentTarget ||
            IsHeldPlayer(blocker) ||
            (monsterAttack != null && monsterAttack.IsAttacking))
        {
            return;
        }

        RememberPlayer(blocker);
        BeginChase(blocker);
    }

    private void BeginHitReaction(NetworkObject attacker)
    {
        CurrentTarget = attacker;
        WatchTarget = watchSystem.ResetAttention(Runner, true, WatchTarget);
        wanderMovement.Reset();
        chasePathfinder.Reset();
        musicLure.ClearTarget();
        monsterAttack.CancelAttack(false);
        motor?.Stop();

        HitReactionSequence++;
        HitStunTimer = TickTimer.CreateFromSeconds(Runner, hitStunDuration);
        HitReactionCooldownTimer = TickTimer.CreateFromSeconds(
            Runner,
            hitReactionCooldown);
        ChangeState(ButlerMonsterState.Hit);

        feedbackAdapter.PlayDamagedFeedback();
    }

    protected override void HandleMonsterDied()
    {
        if (HasStateAuthority)
        {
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
        WatchTarget = watchSystem.ResetAttention(Runner, false, WatchTarget);
        chasePathfinder.Reset();
        musicLure.ClearTarget();
        monsterAttack?.CancelAttack(true);
        motor?.Stop();
        ChangeState(ButlerMonsterState.Dead);
    }

    private void AcquireAnotherTargetOrPatrol()
    {
        monsterAttack?.CancelAttack(false);
        if (TryFindNearestVisibleRememberedPlayer(out NetworkObject visibleTarget))
        {
            BeginChase(visibleTarget);
        }
        else
        {
            BeginPatrol();
        }
    }

    private bool TryFindNearestVisibleRememberedPlayer(out NetworkObject nearestPlayer)
    {
        nearestPlayer = null;
        if (vision == null || motor == null)
        {
            return false;
        }

        float nearestSqrDistance = float.PositiveInfinity;
        foreach (NetworkObject rememberedPlayer in rememberedPlayers)
        {
            if (!vision.CanSeePlayer(rememberedPlayer) ||
                !TryGetReachableTargetDestination(rememberedPlayer, out _))
            {
                continue;
            }

            float sqrDistance =
                (rememberedPlayer.transform.position - transform.position).sqrMagnitude;
            if (sqrDistance >= nearestSqrDistance)
            {
                continue;
            }

            nearestSqrDistance = sqrDistance;
            nearestPlayer = rememberedPlayer;
        }

        return nearestPlayer != null;
    }

    private void RememberVisibleValuableHolders()
    {
        if (Runner == null || vision == null || motor == null)
        {
            return;
        }

        rememberedPlayers.RemoveWhere(player => !IsLivingPlayer(player));

        // [밤 공격] 밤에는 가치품을 들지 않아도 보이는 플레이어를 모두 적으로 기억해, 기존 추격·목 조르기 흐름으로 공격합니다.
        bool isNight = IsNightTime();
        foreach (PlayerRef playerRef in Runner.ActivePlayers)
        {
            NetworkObject playerObject = Runner.GetPlayerObject(playerRef);
            bool isHostile = isNight
                ? IsLivingPlayer(playerObject) && !IsHeldPlayer(playerObject)
                : IsHoldingActiveValuable(playerObject);
            if (!isHostile ||
                !vision.CanSeePlayer(playerObject) ||
                !TryGetReachableTargetDestination(playerObject, out _))
            {
                continue;
            }

            RememberPlayer(playerObject);
        }
    }

    /// <summary>
    /// [밤 공격] 인게임 시계가 밤 단계인지입니다. 밤이 되면 판이 끝날 때까지 밤으로 남습니다.
    /// </summary>
    private bool IsNightTime()
    {
        return InGameClock != null &&
               InGameClock.Snapshot.Phase == InGameTimePhase.Night;
    }

    // [밤 공격] 몬스터에게 붙잡혔거나 던져져 눕고 일어나는 중인 플레이어입니다. 밤에도 이 동안은 새로 적으로 기억하지 않아,
    // 던진 플레이어 위에 서서 일어나기를 기다리지 않고 일어난 뒤 다시 보이면 쫓습니다.
    private static bool IsHeldPlayer(NetworkObject playerObject)
    {
        return playerObject != null &&
               playerObject.TryGetComponent(out PlayerStatus status) &&
               status.IsHeld;
    }

    private static bool IsHoldingActiveValuable(NetworkObject playerObject)
    {
        if (playerObject == null ||
            !playerObject.TryGetComponent(out IPlayerInventoryView inventory) ||
            !inventory.TryGetActiveCarryItem(out NetworkObject activeItem) ||
            !activeItem.TryGetComponent(out IValuableItem valuable))
        {
            return false;
        }

        return valuable.Location == ItemLocation.Carry &&
               valuable.ContainerObject == playerObject;
    }

    private bool CanAttackTarget(NetworkObject target)
    {
        // 손에 들고 있는 플레이어는 사거리·시야와 무관하게 피해 대상입니다.
        if (chokeHold != null && chokeHold.IsHoldingTarget(target))
        {
            return true;
        }

        // 던져져 눕고 일어나는 플레이어에게는 새 공격을 시작하지 않습니다.
        if (target != null &&
            target.TryGetComponent(out PlayerStatus targetStatus) &&
            targetStatus.IsHeld)
        {
            return false;
        }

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
            CurrentState == ButlerMonsterState.Chase &&
            target == CurrentTarget;
        return isRetainedChaseTarget ||
               IsNavigablePosition(target.transform.position);
    }

    private bool CanKeepCurrentChaseTarget()
    {
        return IsLivingPlayer(CurrentTarget) &&
               (UnreachableTargetGraceDuration > Mathf.Epsilon ||
                IsNavigablePosition(CurrentTarget.transform.position));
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
        if (!TryGetReachableTargetDestination(
                target,
                out Vector3 initialDestination))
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
        WatchTarget = watchSystem.ResetAttention(Runner, true, WatchTarget);
        wanderMovement.Reset();
        musicLure.ClearTarget();
        chasePathfinder.BeginChase(Runner, target, initialDestination);
        ChangeState(ButlerMonsterState.Chase);
        motor.RotateTowards(initialDestination, Runner.DeltaTime);
    }

    private void BeginPatrol()
    {
        CurrentTarget = null;
        HitStunTimer = default;
        WatchTarget = watchSystem.ResetAttention(Runner, true, WatchTarget);
        wanderMovement.Reset();
        chasePathfinder.Reset();
        musicLure.ClearTarget();
        motor?.Stop();
        ChangeState(ButlerMonsterState.Patrol);
    }

    private void ChangeState(ButlerMonsterState nextState)
    {
        if (CurrentState == nextState)
        {
            return;
        }

        // [물건 줍기] 물건은 순찰·내려놓기 중에만 듭니다. 추격·피격·사망·오르골 유인으로 바뀌면 그 자리에 떨굽니다.
        if (nextState is not (ButlerMonsterState.Patrol or ButlerMonsterState.PutDownItem))
        {
            itemCarrier.ReleaseHeldItem();
        }

        ButlerMonsterState previousState = CurrentState;
        CurrentState = nextState;
        if (enableDebugLogs)
        {
            Debug.Log($"{name}: 상태 변경 {previousState} -> {nextState}", this);
        }
        if(nextState == ButlerMonsterState.Dead)
        {
            feedbackAdapter.PlayDiedFeedback();
        }
    }

    private void RememberPlayer(NetworkObject playerObject)
    {
        if (playerObject == null || !rememberedPlayers.Add(playerObject))
        {
            return;
        }

        if (enableDebugLogs)
        {
            Debug.Log($"{name}: {playerObject.name}을 적대 대상으로 기억합니다.", this);
        }
    }

    private static AnimationCurve CreateDefaultWatchReactionCurve()
    {
        return new AnimationCurve(
            new Keyframe(0f, 0.15f),
            new Keyframe(0.25f, 0.15f),
            new Keyframe(0.5f, 0.5f),
            new Keyframe(1f, 1.5f));
    }
}
