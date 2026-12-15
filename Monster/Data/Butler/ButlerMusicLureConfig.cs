using System;
using UnityEngine;

/// <summary>
/// [오르골 유인] 집사가 작동 중인 오르골 소리를 듣고 따라가는 동작의 설정입니다.
/// </summary>
[Serializable]
public sealed class ButlerMusicLureConfig
{
    [Tooltip("작동 중인 오르골 소리를 듣고 소리 위치로 이동할지 결정합니다.")]
    public bool EnableMusicLure = true;
    [Tooltip("오르골 소리를 들을 수 있는 최대 거리(m)입니다. 집사와 소리 위치 사이의 직선거리로 판단하며 벽·층은 고려하지 않습니다.")]
    [Min(0f)]
    public float HearingRange = 15f;
    [Tooltip("순찰 중 들리는 오르골이 있는지 확인하는 주기(초)입니다.")]
    [Min(0f)]
    public float HearingCheckInterval = 0.25f;
    [Tooltip("소리를 따라가는 동안 추적 위치를 현재 소리 위치로 다시 맞추는 주기(초)입니다.")]
    [Min(0.05f)]
    public float DestinationRefreshInterval = 1f;
    [Tooltip("소리를 따라갈 때의 이동 속도입니다. 0이면 순찰 속도를 씁니다. 걷기 애니메이션으로 재생됩니다.")]
    [Min(0f)]
    public float MoveSpeed = 0f;
    [Tooltip("소리 위치에서 이 거리 안의 NavMesh를 찾아 목적지로 씁니다. 탁자·선반 위 오르골도 찾도록 높이 차이보다 크게 둡니다.")]
    [Min(0.1f)]
    public float NavMeshSampleDistance = 2f;
    [Tooltip("추적 위치에 이 거리 안으로 들어오면 도착한 것으로 봅니다.")]
    [Min(0f)]
    public float ArrivalDistance = 1f;
    [Tooltip("아직 소리가 나는 곳(오르골을 든 채 서 있는 플레이어, 손이 닿지 않는 곳의 오르골)에 도착한 뒤 소리 쪽을 바라보며 기다리는 시간(초)입니다. 끝나면 배회로 돌아갑니다.")]
    [Min(0f)]
    public float ArrivalWaitDuration = 3f;
    [Tooltip("소리가 끊긴 탐색 지점에 도착한 뒤 제자리에서 둘러보는 시간(초)입니다. Looking Around 클립 길이에 맞춥니다. 끝나면 배회로 돌아갑니다.")]
    [Min(0f)]
    public float LookAroundDuration = 5f;
}
