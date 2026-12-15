using System;
using UnityEngine;

[Serializable]
public sealed class MonsterVisionConfig
{
    [Tooltip("[시야] MonsterVision이 시야 Raycast의 도착 지점을 플레이어 루트 위치에서 위로 올릴 높이입니다.")]
    [Min(0f)]
    public float PlayerVisionHeight = 0.8f;
    [Tooltip("[시야] MonsterVision이 플레이어를 탐지할 수 있는 최대 거리입니다.")]
    [Min(0f)]
    public float VisionRange = 10f;
    [Tooltip("[시야] 밤 진행도가 끝(위험도 최대)에 이르렀을 때의 시야 거리입니다. 밤 동안 시야 거리(VisionRange)에서 이 값까지 늘어납니다.")]
    [Min(0f)]
    public float NightVisionRange = 10f;
    [Tooltip("[시야] MonsterVision의 시야각 판정에 쓰는 몬스터 정면 기준 전체 각도입니다.")]
    [Range(0f, 360f)]
    public float VisionAngle = 100f;
    [Tooltip("[시야] 시야각 밖(등 뒤·옆)이어도 이 거리(m) 안의 플레이어는 벽에 가리지 않으면 알아챕니다. 0이면 시야각 안에서만 봅니다.")]
    [Min(0f)]
    public float ProximityRange = 3f;
}
