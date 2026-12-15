using Fusion;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class NetworkLifeState : NetworkBehaviour
{
    [Networked] public NetworkBool IsDead { get; private set; }

    public bool IsAlive =>
        Object != null &&
        Object.IsValid &&
        !IsDead;

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            IsDead = false;
        }
    }

    /// <summary>
    /// State Authority에서 생존 상태를 사망 상태로 한 번만 전환합니다.
    /// </summary>
    public bool TryDie()
    {
        if (!HasStateAuthority || IsDead)
        {
            return false;
        }

        IsDead = true;
        return true;
    }

    /// <summary>
    /// State Authority에서 사망 상태를 생존 상태로 한 번만 되돌립니다.
    /// </summary>
    public bool TryRevive()
    {
        if (!HasStateAuthority || !IsDead)
        {
            return false;
        }

        IsDead = false;
        return true;
    }
}
