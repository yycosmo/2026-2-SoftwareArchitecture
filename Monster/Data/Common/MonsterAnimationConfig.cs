using System;
using UnityEngine;

[Serializable]
public sealed class MonsterAnimationConfig
{
    [Tooltip("[애니메이션] MonsterAnimatorBase가 측정 이동 속도, LocomotionPlaybackSpeed, NormalizedSpeed(Idle↔Walk 블렌드)의 순간 변화를 완화할 때 쓰는 시간입니다. 0이면 보간 없이 즉시 반영합니다.")]
    [Min(0f)]
    public float SpeedDampTime = 0.15f;
    [Tooltip("[애니메이션] MonsterAnimatorBase가 정지에서 이동으로 판정할 최소 측정 속도입니다. MovementStopSpeed보다 작게 넣으면 MovementStopSpeed 값으로 올려서 사용합니다.")]
    [Min(0f)]
    public float MovementStartSpeed = 0.2f;
    [Tooltip("[애니메이션] MonsterAnimatorBase가 이동에서 정지로 판정할 최대 측정 속도입니다.")]
    [Min(0f)]
    public float MovementStopSpeed = 0.05f;
    [Tooltip("[애니메이션] MonsterAnimatorBase가 AttackPlaybackSpeed(= 이 값 / AttackDuration)를 계산할 때 쓰는 원본 공격 클립 길이입니다.")]
    [Min(0.01f)]
    public float AttackClipDuration = 2f;
}
