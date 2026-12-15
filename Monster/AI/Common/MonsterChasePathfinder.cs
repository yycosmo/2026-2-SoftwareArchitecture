using Fusion;
using UnityEngine;

/// <summary>
/// 몬스터의 Chase 상태에서 사용하는 추격 목적지 재계산을 담당합니다.
/// 대상까지의 경로를 주기적으로 갱신하고, 경로를 찾지 못했을 때
/// 유예 시간 동안 기존 추격을 유지할지 판단합니다. NetworkBehaviour가
/// 아닌 일반 C# 클래스로, 각 몬스터 AI가 인스턴스를 만들어
/// 위임하는 방식으로 씁니다.
/// </summary>
public sealed class MonsterChasePathfinder
{
    private const float ChasePathRefreshInterval = 0.25f;
    private const float TargetNavMeshSampleDistance = 1f;

    private readonly MonsterMotor motor;
    private readonly MonsterAttack monsterAttack;
    private readonly float unreachableTargetGraceDuration;

    private Vector3 destination;
    // 목적지를 잡을 때 대상이 NavMesh 밖으로 벗어나 있던 수평 거리입니다. 대상이 NavMesh 위면 0에 가깝습니다.
    private float targetOffMeshDistance;
    private bool hasDestination;
    private TickTimer refreshTimer;
    private TickTimer unreachableGraceTimer;

    public MonsterChasePathfinder(
        MonsterMotor motor,
        MonsterAttack monsterAttack,
        float unreachableTargetGraceDuration)
    {
        this.motor = motor;
        this.monsterAttack = monsterAttack;
        this.unreachableTargetGraceDuration = unreachableTargetGraceDuration;
    }

    public Vector3 Destination => destination;

    public bool HasDestination => hasDestination;

    public bool IsWithinUnreachableGrace => unreachableGraceTimer.IsRunning;

    /// <summary>
    /// 대상에서 잰 정지 거리를 경로 끝(목적지)에서 잰 정지 거리로 바꿉니다.
    /// 대상이 NavMesh 밖이면 목적지는 대상에서 떨어진 NavMesh 가장자리라, 벗어난 거리만큼 줄여야 몸이 대상에서 그 거리에 섭니다.
    /// 줄일 수 없을 만큼 벗어났으면 가장자리까지 갑니다. 목적지는 사거리 안에서 찾으므로 가장자리에서는 수평 사거리 안입니다.
    /// </summary>
    public float GetStoppingDistance(float stoppingDistanceFromTarget)
    {
        return Mathf.Max(0f, stoppingDistanceFromTarget - targetOffMeshDistance);
    }

    /// <summary>
    /// 목적지를 초기 확보한 뒤 추격을 시작할 때 호출합니다.
    /// </summary>
    public void BeginChase(
        NetworkRunner runner,
        NetworkObject target,
        Vector3 initialDestination)
    {
        destination = initialDestination;
        targetOffMeshDistance = GetHorizontalDistance(target.transform.position, initialDestination);
        hasDestination = true;
        unreachableGraceTimer = TickTimer.None;
        refreshTimer = TickTimer.CreateFromSeconds(runner, ChasePathRefreshInterval);
    }

    public bool TryRefreshDestination(
        NetworkRunner runner,
        NetworkObject target,
        bool forceRefresh = false)
    {
        if (unreachableGraceTimer.Expired(runner))
        {
            Reset();
            return false;
        }

        if (!forceRefresh &&
            !refreshTimer.ExpiredOrNotRunning(runner))
        {
            return hasDestination || unreachableGraceTimer.IsRunning;
        }

        if (!TryGetReachableTargetDestination(
                target,
                GetTargetSampleDistance(),
                out Vector3 refreshedDestination))
        {
            return KeepUnreachableTargetDuringGracePeriod(runner);
        }

        if (!motor.TrySetDestination(refreshedDestination))
        {
            return KeepUnreachableTargetDuringGracePeriod(runner);
        }

        destination = refreshedDestination;
        targetOffMeshDistance = GetHorizontalDistance(target.transform.position, refreshedDestination);
        hasDestination = true;
        unreachableGraceTimer = TickTimer.None;
        refreshTimer = TickTimer.CreateFromSeconds(runner, ChasePathRefreshInterval);
        return true;
    }

    public void Reset()
    {
        hasDestination = false;
        destination = default;
        targetOffMeshDistance = 0f;
        refreshTimer = TickTimer.None;
        unreachableGraceTimer = TickTimer.None;
    }

    private float GetTargetSampleDistance()
    {
        return unreachableTargetGraceDuration > Mathf.Epsilon &&
               monsterAttack != null
            ? monsterAttack.AttackRange
            : TargetNavMeshSampleDistance;
    }

    private bool KeepUnreachableTargetDuringGracePeriod(NetworkRunner runner)
    {
        if (unreachableTargetGraceDuration <= Mathf.Epsilon)
        {
            Reset();
            return false;
        }

        if (!unreachableGraceTimer.IsRunning)
        {
            unreachableGraceTimer = TickTimer.CreateFromSeconds(
                runner,
                unreachableTargetGraceDuration);
        }

        refreshTimer = TickTimer.CreateFromSeconds(runner, ChasePathRefreshInterval);
        if (!unreachableGraceTimer.Expired(runner))
        {
            return true;
        }

        Reset();
        return false;
    }

    private bool TryGetReachableTargetDestination(
        NetworkObject target,
        float sampleDistance,
        out Vector3 reachableDestination)
    {
        reachableDestination = default;
        return PlayerTargetUtility.IsTargetable(target) &&
               motor != null &&
               motor.TryGetReachableDestination(
                   target.transform.position,
                   sampleDistance,
                   out reachableDestination);
    }

    private static float GetHorizontalDistance(Vector3 from, Vector3 to)
    {
        Vector3 offset = to - from;
        offset.y = 0f;
        return offset.magnitude;
    }
}
