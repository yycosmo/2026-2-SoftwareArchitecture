using Fusion;
using UnityEngine;

/// <summary>
/// ButlerMonsterAI의 Patrol 상태에서 사용하는 순찰 감시(주변 플레이어를
/// 발견해 주의를 기울이고 일정 시간 바라보는) 로직을 담당합니다.
/// WatchTarget 값 자체는 Fusion [Networked] 프로퍼티라 일반 클래스가
/// 가질 수 없으므로, 이 클래스는 값을 들고 있지 않고 매 호출마다
/// 현재 값을 파라미터로 받아 새 값을 반환하는 방식으로 동작합니다.
/// NetworkBehaviour가 아닌 일반 C# 클래스로, ButlerMonsterAI가
/// 인스턴스를 만들어 위임하는 방식으로 씁니다.
/// </summary>
public sealed class ButlerWatchSystem
{
    private const float TargetNavMeshSampleDistance = 1f;

    private readonly MonsterVision vision;
    private readonly MonsterMotor motor;
    private readonly float patrolWatchRange;
    private readonly AnimationCurve watchReactionTimeByNormalizedDistance;
    private readonly float watchAttentionDecayDuration;
    private readonly float watchPositionUpdateInterval;
    private readonly float watchDurationMin;
    private readonly float watchDurationMax;
    private readonly float watchCooldownMin;
    private readonly float watchCooldownMax;

    private NetworkObject watchCandidate;
    private Vector3 lastWatchPosition;
    private bool hasLastWatchPosition;
    private TickTimer watchDurationTimer;
    private TickTimer watchCooldownTimer;
    private TickTimer watchPositionUpdateTimer;
    private float watchAttention;

    public ButlerWatchSystem(
        MonsterVision vision,
        MonsterMotor motor,
        float patrolWatchRange,
        AnimationCurve watchReactionTimeByNormalizedDistance,
        float watchAttentionDecayDuration,
        float watchPositionUpdateInterval,
        float watchDurationMin,
        float watchDurationMax,
        float watchCooldownMin,
        float watchCooldownMax)
    {
        this.vision = vision;
        this.motor = motor;
        this.patrolWatchRange = patrolWatchRange;
        this.watchReactionTimeByNormalizedDistance = watchReactionTimeByNormalizedDistance;
        this.watchAttentionDecayDuration = watchAttentionDecayDuration;
        this.watchPositionUpdateInterval = watchPositionUpdateInterval;
        this.watchDurationMin = watchDurationMin;
        this.watchDurationMax = watchDurationMax;
        this.watchCooldownMin = watchCooldownMin;
        this.watchCooldownMax = watchCooldownMax;
    }

    public bool HasLastWatchPosition => hasLastWatchPosition;

    public Vector3 LastWatchPosition => lastWatchPosition;

    private const float MinimumWatchReactionDuration = 0.01f;

    /// <summary>
    /// 감시 판정을 한 틱 진행하고, 새로 확정되거나 해제된 WatchTarget 값을 반환합니다.
    /// </summary>
    public NetworkObject Tick(
        NetworkRunner runner,
        Vector3 selfPosition,
        NetworkObject watchTarget)
    {
        if (watchTarget != null || watchDurationTimer.IsRunning)
        {
            return UpdateConfirmedWatchTarget(runner, watchTarget);
        }

        if (!watchCooldownTimer.ExpiredOrNotRunning(runner))
        {
            return watchTarget;
        }

        watchCooldownTimer = TickTimer.None;

        if (!IsWatchEntityValid(watchCandidate))
        {
            ClearWatchCandidate();
        }

        if (watchCandidate == null)
        {
            watchCandidate = FindNearestWatchCandidate(runner, selfPosition);
            if (watchCandidate == null)
            {
                return watchTarget;
            }
        }

        if (IsWatchStimulusVisible(watchCandidate))
        {
            lastWatchPosition = GetWatchPosition(watchCandidate);
            hasLastWatchPosition = true;

            float reactionDuration = GetWatchReactionDuration(selfPosition, watchCandidate);
            watchAttention = Mathf.Clamp01(
                watchAttention + runner.DeltaTime / reactionDuration);
            if (watchAttention >= 1f)
            {
                NetworkObject confirmedTarget = watchCandidate;
                StartWatchDuration(runner);
                ScheduleNextWatchPositionUpdate(runner);
                return confirmedTarget;
            }

            return watchTarget;
        }

        DecayWatchAttention(runner);
        if (watchAttention <= 0f)
        {
            ClearWatchCandidate();
        }

        return watchTarget;
    }

    /// <summary>
    /// 감시 상태를 초기화합니다. startCooldown이 true면 확정된 감시가 있었을 때만
    /// 다음 감시까지의 쿨다운을 시작합니다. 새 WatchTarget 값(항상 null)을 반환합니다.
    /// </summary>
    public NetworkObject ResetAttention(
        NetworkRunner runner,
        bool startCooldown,
        NetworkObject currentWatchTarget)
    {
        bool hadConfirmedWatch =
            currentWatchTarget != null || watchDurationTimer.IsRunning;
        watchDurationTimer = TickTimer.None;
        ClearWatchCandidate();
        if (startCooldown && hadConfirmedWatch)
        {
            StartWatchCooldown(runner);
        }

        return null;
    }

    /// <summary>
    /// Spawned() 초기화 전용 — 쿨다운까지 포함해 완전히 초기 상태로 되돌립니다.
    /// </summary>
    public NetworkObject ResetForSpawn()
    {
        watchDurationTimer = TickTimer.None;
        watchCooldownTimer = TickTimer.None;
        ClearWatchCandidate();
        return null;
    }

    private NetworkObject UpdateConfirmedWatchTarget(
        NetworkRunner runner,
        NetworkObject watchTarget)
    {
        if (!IsWatchEntityValid(watchTarget) ||
            watchDurationTimer.ExpiredOrNotRunning(runner))
        {
            return ResetAttention(runner, true, watchTarget);
        }

        if (IsWatchStimulusVisible(watchTarget) &&
            ShouldUpdateWatchPosition(runner))
        {
            lastWatchPosition = GetWatchPosition(watchTarget);
            hasLastWatchPosition = true;
            ScheduleNextWatchPositionUpdate(runner);
        }

        watchAttention = 1f;
        return watchTarget;
    }

    private NetworkObject FindNearestWatchCandidate(
        NetworkRunner runner,
        Vector3 selfPosition)
    {
        if (runner == null || vision == null)
        {
            return null;
        }

        NetworkObject nearestTarget = null;
        float nearestSqrDistance = float.PositiveInfinity;

        foreach (PlayerRef playerRef in runner.ActivePlayers)
        {
            NetworkObject playerObject = runner.GetPlayerObject(playerRef);
            if (!IsWatchStimulusVisible(playerObject))
            {
                continue;
            }

            float sqrDistance =
                (playerObject.transform.position - selfPosition).sqrMagnitude;
            if (sqrDistance >= nearestSqrDistance)
            {
                continue;
            }

            nearestSqrDistance = sqrDistance;
            nearestTarget = playerObject;
        }

        return nearestTarget;
    }

    private bool IsWatchEntityValid(NetworkObject target)
    {
        return PlayerTargetUtility.IsTargetable(target) &&
               motor != null &&
               motor.TryGetNavigablePosition(
                   target.transform.position,
                   TargetNavMeshSampleDistance,
                   out _);
    }

    private bool IsWatchStimulusVisible(NetworkObject target)
    {
        return IsWatchEntityValid(target) &&
               vision != null &&
               vision.HasLineOfSightToPlayer(target, patrolWatchRange);
    }

    private Vector3 GetWatchPosition(NetworkObject target)
    {
        return vision != null
            ? vision.GetPlayerVisionPosition(target)
            : target.transform.position;
    }

    private float GetWatchReactionDuration(Vector3 selfPosition, NetworkObject target)
    {
        Vector3 flatOffset = target.transform.position - selfPosition;
        flatOffset.y = 0f;
        float normalizedDistance = patrolWatchRange > Mathf.Epsilon
            ? Mathf.Clamp01(flatOffset.magnitude / patrolWatchRange)
            : 0f;
        float duration = watchReactionTimeByNormalizedDistance != null
            ? watchReactionTimeByNormalizedDistance.Evaluate(normalizedDistance)
            : MinimumWatchReactionDuration;
        return Mathf.Max(MinimumWatchReactionDuration, duration);
    }

    private void DecayWatchAttention(NetworkRunner runner)
    {
        if (watchAttentionDecayDuration <= 0f)
        {
            watchAttention = 0f;
            return;
        }

        watchAttention = Mathf.MoveTowards(
            watchAttention,
            0f,
            runner.DeltaTime / watchAttentionDecayDuration);
    }

    private bool ShouldUpdateWatchPosition(NetworkRunner runner)
    {
        return watchPositionUpdateInterval <= 0f ||
               !watchPositionUpdateTimer.IsRunning ||
               watchPositionUpdateTimer.Expired(runner);
    }

    private void ScheduleNextWatchPositionUpdate(NetworkRunner runner)
    {
        watchPositionUpdateTimer = watchPositionUpdateInterval > 0f
            ? TickTimer.CreateFromSeconds(runner, watchPositionUpdateInterval)
            : TickTimer.None;
    }

    private void StartWatchDuration(NetworkRunner runner)
    {
        float duration = UnityEngine.Random.Range(watchDurationMin, watchDurationMax);
        watchDurationTimer = duration > 0f
            ? TickTimer.CreateFromSeconds(runner, duration)
            : TickTimer.None;
    }

    private void StartWatchCooldown(NetworkRunner runner)
    {
        float duration = UnityEngine.Random.Range(watchCooldownMin, watchCooldownMax);
        watchCooldownTimer = duration > 0f
            ? TickTimer.CreateFromSeconds(runner, duration)
            : TickTimer.None;
    }

    private void ClearWatchCandidate()
    {
        watchCandidate = null;
        watchAttention = 0f;
        lastWatchPosition = default;
        watchPositionUpdateTimer = TickTimer.None;
        hasLastWatchPosition = false;
    }
}
