using System;
using UnityEngine;

[Serializable]
public sealed class MonsterHitReactionConfig
{
    [Tooltip("[피격 반응] 몬스터 AI가 Hit 상태에 머물며 이동과 공격을 멈출 시간입니다.")]
    [Min(0f)]
    public float HitStunDuration = 0.57f;
    [Tooltip("[피격 반응] 몬스터 AI가 다음 Hit 상태 진입을 허용할 때까지의 시간입니다. HitStunDuration보다 작게 넣으면 HitStunDuration 값으로 올려서 사용합니다.")]
    [Min(0f)]
    public float HitReactionCooldown = 0.75f;
}
