using System;
using UnityEngine;

[Serializable]
public sealed class ButlerChokeConfig
{
    [Tooltip("공격 시작 후 플레이어를 붙잡기까지 기다리는 시간(초)입니다. Choke Lift 클립에서 손이 목에 닿는 시점에 맞춥니다.")]
    [Min(0f)]
    public float GrabDelay = 1f;
    [Tooltip("낚아채는 순간 집사 중심에서 플레이어까지의 수평 거리(m)입니다. 손을 뻗는 동안 이 거리에 맞춰 다가가고 더 붙지 않습니다. 오른손 IK로 정면 보정한 손 위치의 실측값(크기 1.5 기준 1.36)에 맞춥니다.")]
    [Min(0f)]
    public float GrabStandDistance = 1.36f;
    [Tooltip("낚아채기 순간 성공으로 판정할 정면 반각(도)입니다. 거리는 적중 거리(HitRange)를 씁니다.")]
    [Range(0f, 180f)]
    public float GrabHalfAngle = 45f;
    [Tooltip("붙잡은 동안 집사 오른손 손가락(중지 첫 마디)에서 플레이어 발까지 내릴 높이(m)입니다. 플레이어 모델의 목 본 높이(약 1.05)에 맞추면 손가락이 턱 밑을 잡습니다.")]
    [Min(0f)]
    public float GrabNeckHeight = 1.1f;
    [Tooltip("손가락 끝에서 손이 뻗는 방향으로 플레이어 몸 중심을 띄우는 거리(m)입니다. 목 반경만큼 두면 손가락이 목 앞에 닿고, 키우면 몸이 집사 팔에서 멀어집니다.")]
    [Min(0f)]
    public float GrabHandOffset = 0.2f;
    [Tooltip("낚아채기에 실패한 뒤 제자리에 멈춰 있는 시간(초)입니다. 플레이어가 도망가거나 때릴 틈이며, 끝나면 바로 다시 낚아채기를 시도할 수 있습니다.")]
    [Min(0f)]
    public float MissRecoverDuration = 0.3f;
    [Tooltip("던질 방향을 고를 때 NavMesh 위로 막힘 없이 트여 있기를 바라는 거리(m)입니다. 잡은 자리에서 전방위로 재서 가장 멀리 트인 쪽으로 던집니다.")]
    [Min(0f)]
    public float ThrowClearanceDistance = 3f;
    [Tooltip("던져진 플레이어가 집사 앞 방향으로 날아가는 수평 속도(m/s)입니다. 착지할 때까지 유지됩니다.")]
    [Min(0f)]
    public float ThrowSpeed = 5f;
    [Tooltip("던질 때 플레이어를 위로 띄우는 속도(m/s)입니다. 중력 -9.81 기준 3.5면 약 0.7초 체공, 0.6m 높이입니다.")]
    [Min(0f)]
    public float ThrowUpSpeed = 3.5f;
    [Tooltip("던져져 눕는 동작 전체 길이(초)입니다. 플레이어 BigBodyBlow 클립 길이에 맞춥니다.")]
    [Min(0f)]
    public float ThrowDuration = 1.3f;
    [Tooltip("일어나는 동작 길이(초)입니다. 플레이어 GettingUp 클립 길이에 맞추며, 끝나면 조작이 돌아옵니다.")]
    [Min(0f)]
    public float GetUpDuration = 1.6333f;
    [Tooltip("던질 때 손에 든 아이템이 튀어 나가는 속도(m/s)입니다. 수평 방향은 무작위, 위로도 같은 크기로 튑니다.")]
    [Min(0f)]
    public float ItemScatterSpeed = 2.5f;
}
