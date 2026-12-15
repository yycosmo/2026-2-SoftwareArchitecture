using Fusion;
using UnityEngine;

/// <summary>
/// 기사 몬스터의 저택 안 표적 선택을 담당합니다.
/// 상태 전이와 실제 이동은 KnightMonsterAI가 처리합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class KnightPursuitTracker : MonoBehaviour
{
    private const float TargetNavMeshSampleDistance = 1f;

    /// <summary>
    /// 저택 안에서 걸어가는 경로가 가장 짧은 도달 가능한 플레이어를 돌려줍니다. 없으면 null입니다.
    /// </summary>
    public NetworkObject FindNearestTarget(
        NetworkRunner runner,
        MonsterMotor motor)
    {
        NetworkObject nearestTarget = null;
        float nearestPathDistance = float.PositiveInfinity;
        foreach (PlayerRef playerRef in runner.ActivePlayers)
        {
            NetworkObject playerObject = runner.GetPlayerObject(playerRef);
            if (!IsChaseable(playerObject) ||
                !motor.TryGetReachableDestination(
                    playerObject.transform.position,
                    TargetNavMeshSampleDistance,
                    out _,
                    out float pathDistance) ||
                pathDistance >= nearestPathDistance)
            {
                continue;
            }

            nearestTarget = playerObject;
            nearestPathDistance = pathDistance;
        }

        return nearestTarget;
    }

    /// <summary>
    /// 타깃 가능하고(사망·탑승 아님) 저택 안에 있는 플레이어인지 확인합니다.
    /// 잠깐 도달할 수 없는 경우는 추격 경로 유예(MonsterChasePathfinder)가 판단합니다.
    /// </summary>
    public static bool IsChaseable(NetworkObject playerObject)
    {
        return PlayerTargetUtility.IsTargetable(playerObject) &&
               playerObject.TryGetComponent(out PlayerAreaState areaState) &&
               areaState.CurrentArea.IsMansionInterior();
    }
}
