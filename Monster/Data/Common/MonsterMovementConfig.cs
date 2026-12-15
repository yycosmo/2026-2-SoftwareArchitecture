using System;
using UnityEngine;

[Serializable]
public sealed class MonsterMovementConfig
{
    [Tooltip("[이동] AI가 배회할 때 MonsterMotor에 넘기는 이동 속도입니다. MonsterAnimatorBase가 LocomotionPlaybackSpeed를 계산할 때 기준 속도로도 씁니다.")]
    [Min(0f)]
    public float PatrolMoveSpeed = 2.5f;
    [Tooltip("[이동] AI가 추격할 때 MonsterMotor에 넘기는 이동 속도입니다. MonsterAnimatorBase의 LocomotionPlaybackSpeed 기준 속도로도 쓰입니다.")]
    [Min(0f)]
    public float ChaseMoveSpeed = 6.5f;
    [Tooltip("[이동] 밤 진행도가 끝(위험도 최대)에 이르렀을 때의 배회 속도입니다. 밤 동안 배회 속도(PatrolMoveSpeed)에서 이 값까지 올라갑니다.")]
    [Min(0f)]
    public float NightPatrolMoveSpeed = 2.5f;
    [Tooltip("[이동] 밤 진행도가 끝(위험도 최대)에 이르렀을 때의 추격 속도입니다. 밤 동안 추격 속도(ChaseMoveSpeed)에서 이 값까지 올라갑니다.")]
    [Min(0f)]
    public float NightChaseMoveSpeed = 6.5f;
    [Tooltip("[이동] MonsterAIBase가 이동 속도를 올리는 가속도(m/s²)입니다. 직전 틱에 움직이지 않았으면 0부터 올려 서 있다가 출발할 때 미끄러지지 않게 하고, 배회·추격처럼 목표 속도가 바뀔 때도 이 값으로 바꿉니다. 0이면 바로 목표 속도로 움직입니다.")]
    [Min(0f)]
    public float Acceleration = 20f;
    [Tooltip("[이동] MonsterAIBase가 이동하면서 몸을 이동 방향으로 돌릴 때 쓰는 초당 회전 각도입니다. 몸이 이동 방향을 덜 보고 있으면 그만큼 감속하므로, 낮을수록 모퉁이에서 느려지고 크게 돕니다.")]
    [Min(0f)]
    public float TurnSpeed = 360f;
    [Tooltip("[이동] 제자리에서 돌 때(알아채고 돌아서기, 공격 거리 안에서 돌기, 바라보기) MonsterMotor가 쓰는 초당 회전 각도입니다. MonsterAnimatorBase는 회전 클립(90°/s)을 이 비율만큼 빨리 재생합니다.")]
    [Min(0f)]
    public float InPlaceTurnSpeed = 270f;
    [Tooltip("[이동] MonsterChasePathfinder가 대상 주변에서 도달 가능한 NavMesh 지점을 찾지 못했을 때 기존 추적을 유지할 시간입니다. 0이면 즉시 추적을 종료합니다.")]
    [Min(0f)]
    public float UnreachableTargetGraceDuration;
    [Tooltip("[이동] 걷다가 플레이어에게 막힌 뒤 그 플레이어가 몸 앞에서 이 시간(초) 동안 비키지 않으면 공격 대상으로 삼습니다. 멈춰서 쳐다보는 동안도 포함합니다.")]
    [Min(0f)]
    public float BlockedByPlayerAttackDelay = 4f;
    [Tooltip("[문] None: 문을 인식하지 않습니다(정원 전용). PassOpenDoors: 열린 문만 통과하고 닫힌 문 앞에서는 멈춰 경로를 다시 찾습니다. OpenDoors: 닫힌 문 앞에서 멈춰 열기를 요청한 뒤 통과합니다.")]
    public MonsterDoorPolicy DoorPolicy = MonsterDoorPolicy.None;
}
