using System;
using UnityEngine;

[Serializable]
public sealed class KnightDoorKickConfig
{
    [Tooltip("발차기 시작부터 문에 피해가 들어가기까지의 시간(초)입니다. 발차기 클립의 타격 시점에 맞춥니다.")]
    [Min(0f)]
    public float WindupSeconds = 1.067f;

    [Tooltip("연속 발차기에서 다음 발차기를 시작하는 간격(초)입니다. 클립이 처음 자세로 돌아온 시점에 맞춰, 서 있는 자세를 거치지 않고 바로 이어 찹니다.")]
    [Min(0.1f)]
    public float DurationSeconds = 2.66f;

    [Tooltip("문을 찰 때 문 평면에서 떨어져 설 거리(m)입니다. 발차기 클립의 발끝이 문 앞면에 닿는 거리에 맞춥니다.")]
    [Min(0f)]
    public float KickDistance = 2f;

    [Tooltip("발차기 한 번이 문 체력에서 깎는 양입니다.")]
    [Min(1)]
    public int Damage = 5;
}
