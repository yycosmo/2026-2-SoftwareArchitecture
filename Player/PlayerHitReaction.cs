using Fusion;
using UnityEngine;

/// <summary>
/// 플레이어가 맞은 횟수를 State Authority에서 세어 복제합니다.
/// 재생은 PlayerAnimatorController가 시퀀스 변화를 보고 처리합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerStatus), typeof(NetworkHealth))]
public sealed class PlayerHitReaction : NetworkBehaviour, IDamageReaction
{
    [Networked] public int HitReactionSequence { get; private set; }

    PlayerStatus status;

    void Awake()
    {
        status = GetComponent<PlayerStatus>();
    }

    public void OnDamageApplied(in DamageResult result)
    {
        // 치명타는 래그돌이, 붙잡힌 동안은 잡힘 연출이 몸을 맡으므로 움찔하지 않습니다.
        if (!HasStateAuthority || result.WasFatal || status.IsHeld)
        {
            return;
        }

        HitReactionSequence++;
    }
}
