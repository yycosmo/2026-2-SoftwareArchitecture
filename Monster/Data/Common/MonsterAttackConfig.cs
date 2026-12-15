using System;
using UnityEngine;

[Serializable]
public sealed class MonsterAttackConfig
{
    [Tooltip("[공격] MonsterAttack이 공격을 시작하고 피해를 적용할 수 있는 거리입니다. 몬스터 크기가 1일 때 기준이며, MonsterChasePathfinder의 접근 거리와 MonsterAIBase의 조준 회전 판정에도 함께 쓰입니다.")]
    [Min(0f)]
    public float AttackRange = 1.6f;
    [Tooltip("[공격] 선딜이 끝나는 순간 피해를 줄 수 있는 거리입니다. 몬스터 크기가 1일 때 기준이며, 공격 사거리(AttackRange)보다 짧으면 공격 사거리를 씁니다. 길게 두면 휘두르기 시작한 공격이 대상이 조금 물러나도 맞습니다.")]
    [Min(0f)]
    public float HitRange;
    [Tooltip("[공격] MonsterAttack이 피해 판정 시점에 플레이어에게 적용할 피해량입니다.")]
    [Min(0)]
    public int AttackDamage = 25;
    [Tooltip("[공격] 공격 방식입니다. 맞은 플레이어는 타격(Strike)이면 피해량에 따라 피격음을 내고, 잡기(Grab)면 피격음을 내지 않습니다.")]
    public AttackKind AttackKind = AttackKind.Strike;
    [Tooltip("[공격] MonsterAttack의 선딜 길이입니다. 공격 시작 후 실제 피해 판정까지 기다릴 시간입니다.")]
    [Min(0f)]
    public float AttackWindup = 0.4f;
    [Tooltip("[공격] MonsterAttack의 공격 동작 전체 길이입니다. MonsterAnimatorBase가 AttackPlaybackSpeed(= AttackClipDuration / 이 값)를 계산할 때 기준으로도 씁니다.")]
    [Min(0f)]
    public float AttackDuration = 1.5f;
    [Tooltip("[공격] MonsterAttack이 공격 동작을 끝낸 뒤 다음 공격을 허용할 때까지의 대기 시간입니다.")]
    [Min(0f)]
    public float AttackCooldown = 0.2f;
    [Tooltip("[공격] MonsterAttack이 선딜(AttackWindup)과 동작 길이(AttackDuration)에 곱하는 배율입니다. 공격 후 쿨타임에는 적용하지 않습니다.")]
    [Min(0.01f)]
    public float AttackSpeedMultiplier = 1f;
    [Tooltip("[공격] 밤 진행도가 끝(위험도 최대)에 이르렀을 때의 공격 속도 배율입니다. 밤 동안 공격 속도 배율(AttackSpeedMultiplier)에서 이 값까지 올라갑니다.")]
    [Min(0.01f)]
    public float NightAttackSpeedMultiplier = 1f;
}
