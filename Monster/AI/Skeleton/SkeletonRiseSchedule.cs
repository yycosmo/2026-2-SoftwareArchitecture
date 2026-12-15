using Fusion;
using UnityEngine;

/// <summary>
/// 스켈레톤이 언제 일어나는지 정합니다. 밤 진행도가 스켈레톤마다 무작위로 정한 차례에 이르면 일어나고,
/// 차례 전이라도 밤에 살아 있는 플레이어가 뼈 더미 가까이에 잠시 머물면 일어날지 한 번 굴립니다.
/// 쓰러진 뒤에는 쓰러질 때마다 무작위로 정한 부활 대기가 끝나야 다시 일어날 수 있습니다.
/// NetworkBehaviour가 아닌 일반 C# 클래스로, SkeletonMonsterAI가 인스턴스를 만들어 State Authority(호스트)에서만 씁니다.
/// </summary>
public sealed class SkeletonRiseSchedule
{
    private readonly float reviveDelayMinSeconds;
    private readonly float reviveDelayMaxSeconds;
    private readonly float proximityRiseDistance;
    private readonly float proximityRiseDwellSeconds;
    private readonly AnimationCurve proximityRiseChanceByNightProgress;

    // 밤 진행도(InGameClockState.NightProgress)가 이 값에 이르면 일어납니다.
    private float riseNightProgress;
    private TickTimer reviveDelayTimer;
    // 근처에 플레이어가 머문 시간을 잽니다. 근처 플레이어가 모두 떠나면 멈추고, 그때 굴린 기록도 지웁니다.
    private TickTimer proximityDwellTimer;
    private bool hasRolledProximity;

    public SkeletonRiseSchedule(
        float reviveDelayMinSeconds,
        float reviveDelayMaxSeconds,
        float proximityRiseDistance,
        float proximityRiseDwellSeconds,
        AnimationCurve proximityRiseChanceByNightProgress)
    {
        this.reviveDelayMinSeconds = reviveDelayMinSeconds;
        this.reviveDelayMaxSeconds = reviveDelayMaxSeconds;
        this.proximityRiseDistance = proximityRiseDistance;
        this.proximityRiseDwellSeconds = proximityRiseDwellSeconds;
        this.proximityRiseChanceByNightProgress = proximityRiseChanceByNightProgress;
    }

    /// <summary>
    /// 생성될 때 일어날 차례를 새로 정합니다. 조명 소등(LightFixtureOutageController)과 같은 분포라 밤이 깊을수록 더 자주 일어납니다.
    /// </summary>
    public void Reset()
    {
        riseNightProgress = Mathf.Sqrt(Random.value);
        reviveDelayTimer = TickTimer.None;
        proximityDwellTimer = TickTimer.None;
        hasRolledProximity = false;
    }

    /// <summary>
    /// 사망 상태에 들어갈 때 부활 대기를 시작합니다. 한자리에서 여럿이 쓰러져도 따로 일어나도록 대기 시간을 매번 무작위로 정합니다.
    /// </summary>
    public void BeginReviveDelay(NetworkRunner runner)
    {
        reviveDelayTimer = TickTimer.CreateFromSeconds(
            runner,
            Random.Range(reviveDelayMinSeconds, reviveDelayMaxSeconds));
    }

    public bool IsReviveDelayOver(NetworkRunner runner)
    {
        return reviveDelayTimer.Expired(runner);
    }

    public bool IsRiseTime(InGameClockState clock)
    {
        if (clock == null)
        {
            return false;
        }

        ClockSnapshot snapshot = clock.Snapshot;
        return snapshot.Phase == InGameTimePhase.Night &&
               snapshot.NightProgress >= riseNightProgress;
    }

    /// <summary>
    /// 밤에 살아 있는 플레이어가 가까이에 proximityRiseDwellSeconds 동안 머물면, 그때 밤 진행도의 확률로 한 번 굴려
    /// 성공하면 이 스켈레톤의 차례를 지금으로 당깁니다. 실패하면 근처 플레이어가 모두 떠났다가 다시 올 때까지 굴리지 않습니다.
    /// 차례를 당겨 두므로 일어난 뒤에도 IsRiseTime이 계속 참입니다.
    /// </summary>
    public bool TryWakeByNearbyPlayer(
        NetworkRunner runner,
        InGameClockState clock,
        Vector3 position)
    {
        if (clock == null ||
            clock.Snapshot.Phase != InGameTimePhase.Night ||
            !TryFindNearbyPlayer(runner, position, out _))
        {
            proximityDwellTimer = TickTimer.None;
            hasRolledProximity = false;
            return false;
        }

        if (hasRolledProximity)
        {
            return false;
        }

        if (!proximityDwellTimer.IsRunning)
        {
            proximityDwellTimer = TickTimer.CreateFromSeconds(runner, proximityRiseDwellSeconds);
            return false;
        }

        if (!proximityDwellTimer.Expired(runner))
        {
            return false;
        }

        hasRolledProximity = true;
        float chance = proximityRiseChanceByNightProgress.Evaluate(clock.Snapshot.NightProgress);
        if (Random.value >= chance)
        {
            return false;
        }

        riseNightProgress = 0f;
        return true;
    }

    /// <summary>
    /// 뼈 더미에서 ProximityRiseDistance 안에 있는 가장 가까운 살아 있는 플레이어를 찾습니다.
    /// </summary>
    public bool TryFindNearbyPlayer(
        NetworkRunner runner,
        Vector3 position,
        out NetworkObject player)
    {
        player = null;
        float nearestSqrDistance = proximityRiseDistance * proximityRiseDistance;
        foreach (PlayerRef playerRef in runner.ActivePlayers)
        {
            NetworkObject playerObject = runner.GetPlayerObject(playerRef);
            if (!PlayerTargetUtility.IsTargetable(playerObject))
            {
                continue;
            }

            float sqrDistance = (playerObject.transform.position - position).sqrMagnitude;
            if (sqrDistance > nearestSqrDistance)
            {
                continue;
            }

            nearestSqrDistance = sqrDistance;
            player = playerObject;
        }

        return player != null;
    }
}
