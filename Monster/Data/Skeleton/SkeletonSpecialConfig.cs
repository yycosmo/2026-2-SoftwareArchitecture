using System;
using UnityEngine;
using UnityEngine.Serialization;

[Serializable]
public sealed class SkeletonSpecialConfig
{
    [Header("부활")]
    [Tooltip("[부활] SkeletonRiseSchedule이 사망 후 부활까지 기다리는 최소 시간(초)입니다. 쓰러질 때마다 최소~최대 사이에서 무작위로 정해, 한자리에서 여럿이 쓰러져도 따로 일어납니다. 이 시간이 지나도 밤에 이 스켈레톤이 일어날 차례가 아니면 차례가 될 때까지 부활하지 않습니다.")]
    [FormerlySerializedAs("ReviveDelaySeconds")]
    [Min(0f)]
    public float ReviveDelayMinSeconds = 8f;

    [Tooltip("[부활] SkeletonRiseSchedule이 사망 후 부활까지 기다리는 최대 시간(초)입니다.")]
    [Min(0f)]
    public float ReviveDelayMaxSeconds = 14f;

    [Tooltip("[근접 기상] 밤에 누워 있는 뼈 더미에서 이 거리(m) 안에 살아 있는 플레이어가 ProximityRiseDwellSeconds 동안 머물면, 자기 차례 전이라도 일어날지 한 번 굴립니다. 일어나면 그 플레이어를 돌아보고 쫓습니다. 부활 대기 중에는 굴리지 않습니다. 쓰러졌다 다시 일어날 때도 이 거리 안의 플레이어는 바로 쫓습니다.")]
    [Min(0f)]
    public float ProximityRiseDistance = 4f;

    [Tooltip("[근접 기상] 일어날지 굴리기 전에 플레이어가 ProximityRiseDistance 안에 머물러야 하는 시간(초)입니다. 한 번 굴린 뒤에는 근처 플레이어가 모두 나갔다가 다시 와서 이만큼 머물러야 다시 굴립니다.")]
    [Min(0f)]
    public float ProximityRiseDwellSeconds = 2f;

    [Tooltip("[근접 기상] 굴릴 때 일어날 확률입니다. 가로축은 밤 진행도(0: 밤 시작, 1: 위험도 최대), 세로축은 확률(0~1)입니다.")]
    public AnimationCurve ProximityRiseChanceByNightProgress = AnimationCurve.Linear(0f, 0.1f, 1f, 0.5f);

    [Header("뼈 흩어짐")]
    [Tooltip("[뼈 흩어짐] SkeletonBoneScatterView가 뼈를 떨어뜨릴 수 있는 수평 반경입니다. 스켈레톤 발밑 기준이며 단위는 미터(m)입니다.")]
    [Min(0.1f)]
    public float BoneScatterRadius = 1.2f;

    [Tooltip("[뼈 흩어짐] SkeletonBoneScatterView가 부활 후 흩어진 뼈를 원래 자리로 모으는 시간입니다. 같은 시간 동안 SkeletonMonsterAI는 Dormant로 대기해 이동과 공격을 시작하지 않습니다.")]
    [Min(0f)]
    public float BoneReassembleSeconds = 1.5f;

    [Header("알아챔")]
    [Tooltip("[알아챔] SkeletonMonsterAI가 배회·수색 중 플레이어를 처음 보면 제자리에서 그쪽으로 돌아서서 기다리는 최소 시간(초)입니다. 알아챌 때마다 최소~최대 사이에서 무작위로 정해, 여럿이 동시에 봐도 따로 출발합니다.")]
    [Min(0f)]
    public float NoticeMinSeconds = 0.3f;

    [Tooltip("[알아챔] 돌아서서 기다리는 최대 시간(초)입니다. 끝나면 추격을 시작합니다.")]
    [Min(0f)]
    public float NoticeMaxSeconds = 1f;

    [Header("추격 기억·수색")]
    [Tooltip("[추격] SkeletonMonsterAI가 쫓는 플레이어까지 남은 경로가 이 거리(m) 안이면 더 다가가지 않고 휘두릅니다. 몸이 플레이어 캡슐에 닿아 밀어내지 않도록 몸 맞닿는 거리보다 길고 공격 거리보다 짧게 둡니다.")]
    [Min(0f)]
    public float ChaseStoppingDistance = 1f;


    [Tooltip("[추격 기억] SkeletonMonsterAI가 추격 중인 플레이어를 시야에서 놓친 뒤에도 위치를 알고 계속 쫓는 시간(초)입니다. 이 시간 안에 다시 보면 추격이 이어지고, 지나면 그때 위치를 마지막 위치로 잡아 수색합니다.")]
    [Min(0f)]
    public float SightMemorySeconds = 2f;

    [Tooltip("[추격 기억] 밤 진행도가 끝(위험도 최대)에 이르렀을 때 놓친 뒤에도 계속 쫓는 시간(초)입니다. 밤 동안 SightMemorySeconds에서 이 값까지 늘어납니다.")]
    [Min(0f)]
    public float NightSightMemorySeconds = 2f;

    [Tooltip("[수색] SkeletonMonsterAI가 마지막 위치에 도착한 뒤 그 자리에 서서 둘러보는 시간(초)입니다. 끝나면 배회로 돌아갑니다.")]
    [Min(0f)]
    public float SearchWaitSeconds = 3f;
}
