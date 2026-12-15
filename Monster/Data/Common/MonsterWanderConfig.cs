using System;
using UnityEngine;

[Serializable]
public sealed class MonsterWanderConfig
{
    [Tooltip("[배회] MonsterWanderMovement가 무작위 목적지에 도착했다고 판정할 거리입니다.")]
    [Min(0f)]
    public float WanderPointReachDistance = 0.3f;
    [Tooltip("[배회] MonsterWanderMovement가 새 목적지를 고를 때 현재 위치에서 확보할 최소 거리입니다.")]
    [Min(0f)]
    public float WanderMinimumDistance = 1f;
    [Tooltip("[배회] MonsterWanderMovement가 새 목적지까지 허용할 최대 경로 거리입니다. 0이면 제한하지 않습니다.")]
    [Min(0f)]
    public float WanderMaximumDistance;
    [Tooltip("[배회] MonsterWanderMovement가 목적지 도착 후 다음 이동을 시작하기까지 대기할 최소 시간입니다.")]
    [Min(0f)]
    public float WanderWaitMinDuration = 1f;
    [Tooltip("[배회] MonsterWanderMovement가 목적지 도착 후 다음 이동을 시작하기까지 대기할 최대 시간입니다.")]
    [Min(0f)]
    public float WanderWaitMaxDuration = 3f;
    [Tooltip("[추격 포기] 몬스터 AI가 추격을 중단하는 거리입니다. 대상과의 거리가 이 값을 넘으면 더 따라가지 않고 배회로 돌아갑니다. 배회 항목에 들어 있지만 추격 상태에서 쓰이는 수치입니다.")]
    [Min(0f)]
    public float ChaseGiveUpRange = 15f;
}
