using Fusion;
using UnityEngine;

public interface IPlayerTarget
{
    bool IsAlive { get; }
}

public interface IMonsterCollisionSource
{
    NetworkObject MonsterObject { get; }
    Collider CollisionCollider { get; }
    bool IsAlive { get; }
}

public static class PlayerTargetUtility
{
    public static bool IsLiving(NetworkObject playerObject)
    {
        return playerObject != null &&
               playerObject.IsValid &&
               playerObject.TryGetComponent(out IPlayerTarget target) &&
               target.IsAlive;
    }

    /// <summary>
    /// 몬스터가 감지·추격·공격할 수 있는 플레이어인지 판정합니다. 살아 있어도 탑승 중이면 대상이 아닙니다.
    /// </summary>
    public static bool IsTargetable(NetworkObject playerObject)
    {
        return IsLiving(playerObject) &&
               !(playerObject.TryGetComponent(out PlayerStatus status) && status.IsBoarded);
    }
}
