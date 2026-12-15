using System;
using UnityEngine;

/// <summary>
/// 집사가 플레이어가 떨군 물건을 보고 숙여서 줍고, 다음 배회 지점에서 숙여서 내려놓는 동작의 설정입니다.
/// 숙이는 동작은 HumanM@Loot01 Begin(숙이기) → Stop(일어서기) 클립을 이어 재생합니다. 집사는 팔이 길어 사람만큼 숙이면 손이 바닥을 뚫으므로,
/// ButlerAnimator의 LootDepth 파라미터 비율로 서 있는 자세와 섞어 덜 숙입니다. 주울 때는 물건 윗면 높이에 맞춰 LootPoses에서 깊이를 고르고,
/// 남은 차이는 ButlerItemPickupIK가 오른손바닥을 물건 윗면에 맞춥니다. 내려놓을 때는 손이 바닥에 오는 깊이로 숙입니다.
/// 서서 손이 닿는 높이의 물건은 숙이지 않고, 플레이어 집기 클립과 같은 Pick Fruit Mirror의 첫 손 뻗기(0~66프레임,
/// 대기 자세에서 손을 펴며 뻗어 쥐기까지)인 ButlerItemReach를 ButlerAnimator의 Item Reach 레이어에서 오른팔로 미러해 재생하고,
/// 클립의 ItemReachIK 커브만큼 오른손바닥을 물건 윗면으로 IK 보정합니다(ButlerItemPickupIK). 물건 높이에서 팔이 닿도록 어깨 위치와 팔 길이로 서는 거리를 정합니다.
/// </summary>
[Serializable]
public sealed class ButlerItemCarryConfig
{
    [Tooltip("순찰 중 시야 안에 플레이어가 떨군 물건이 있는지 확인하는 주기(초)입니다. 찾는 거리는 시야 거리(VisionRange)를 씁니다.")]
    [Min(0f)]
    public float SearchInterval = 0.25f;
    [Tooltip("물건 위치에서 이 거리 안의 NavMesh를 찾아 걸어갈 목적지로 씁니다.")]
    [Min(0.1f)]
    public float NavMeshSampleDistance = 1.5f;
    [Tooltip("소리로 찾아간 오르골까지 길이 끊겼을 때, 걸어갈 수 있는 곳 중 가장 가까운 지점이 오르골에서 이 거리(m) 안이면 보이지 않아도 거기 서서 줍습니다. 더 멀면 찾지 못한 것으로 보고 둘러봅니다. 3D 거리라 다른 층은 빠집니다.")]
    [Min(0f)]
    public float UnreachablePickupDistance = 2f;
    [Tooltip("숙여서 주울 때 깊이(LootDepth)별로 손이 가장 낮게 내려간 순간의 오른손바닥 위치입니다. 깊이가 커지는 순서로 둡니다. 물건 윗면 높이가 두 표본 사이면 섞어서, 그 깊이로 숙이고 그 손 위치에 물건이 오도록 멈춰 서서 몸을 틉니다. 첫 표본보다 높은 물건은 첫 깊이로 숙여 IK로 손을 올립니다. 집사 모델(크기 1.5)에 Loot01 Begin 끝(0.8초)을 샘플링한 값입니다.")]
    public ButlerLootPose[] LootPoses =
    {
        new() { Depth = 0.3f, PalmHeight = 0.58f, PalmOffset = new Vector2(0.81f, 0.4f) },
        new() { Depth = 0.45f, PalmHeight = 0.4f, PalmOffset = new Vector2(0.78f, 0.62f) },
        new() { Depth = 0.6f, PalmHeight = 0.17f, PalmOffset = new Vector2(0.65f, 0.81f) },
        new() { Depth = 0.77f, PalmHeight = -0.09f, PalmOffset = new Vector2(0.38f, 0.99f) },
    };
    [Tooltip("숙이기 시작부터 오른손이 물건에 닿아 집거나 놓기까지의 시간(초)입니다. 손이 가장 낮게 머무는 Loot01 Begin 끝에 맞춥니다.")]
    [Min(0f)]
    public float LootContactTime = 0.8f;
    [Tooltip("숙였다가 다시 일어서기까지 전체 시간(초)입니다. Loot01 Begin과 Stop 클립 길이의 합에 맞추며, 끝나면 배회로 돌아갑니다.")]
    [Min(0f)]
    public float LootDuration = 1.7f;
    [Tooltip("물건 아랫면이 집사 발밑보다 이 높이(m) 이상이면 숙이지 않고 오른팔을 뻗어 집습니다. 서서 팔을 뻗어 손바닥이 닿는 가장 낮은 높이(어깨 앞 약 0.35m까지 다가선 자세)에 맞추며, 더 낮으면 숙여서 줍습니다.")]
    [Min(0f)]
    public float ReachMinItemHeight = 0.8f;
    [Tooltip("서 있는 집사 발밑 중심에서 오른어깨(위팔 시작)까지의 위치(m)입니다. x는 오른쪽, y는 위, z는 앞입니다. 손을 뻗을 때 이 어깨에서 팔 길이만큼 물건에 닿도록 서는 거리와 몸 방향을 정합니다. 집사 모델(크기 1.5)의 대기 자세에서 잰 값입니다.")]
    public Vector3 ReachShoulderOffset = new(0.42f, 1.68f, 0.11f);
    [Tooltip("오른어깨에서 손바닥(물건 소켓)까지 팔을 살짝 굽혀 뻗었을 때의 길이(m)입니다. 집사 모델의 위팔·아래팔·손바닥 길이 합(약 1.0m)보다 조금 짧게 둡니다.")]
    [Min(0.1f)]
    public float ReachArmLength = 0.95f;
    [Tooltip("손 뻗기 시작부터 팔이 다 뻗어 손가락을 오므려 물건을 쥐기까지의 시간(초)입니다. ButlerItemReach의 60프레임(1.0초)에 맞춥니다.")]
    [Min(0f)]
    public float ReachContactTime = 1f;
    [Tooltip("손 뻗기 시작부터 배회로 돌아가기까지의 시간(초)입니다. ButlerItemReach 끝(1.1초)을 조금 지나 맞추며, 이때부터 팔이 Item Reach 레이어의 복귀 전이 시간 동안 원래 자세로 돌아옵니다.")]
    [Min(0f)]
    public float ReachDuration = 1.2f;

    /// <summary>
    /// 발밑에서 잰 물건 윗면 높이에 맞는 숙이기 깊이와, 그때 손바닥이 오는 수평 위치(x 오른쪽, y 앞)를 LootPoses 사이에서 섞어 구합니다.
    /// </summary>
    public void EvaluateLootPose(float palmHeight, out float depth, out Vector2 palmOffset)
    {
        // 표본은 깊이가 커질수록 손이 낮아집니다. 맨 위 표본보다 높으면 첫 표본, 맨 아래보다 낮으면 마지막 표본을 씁니다.
        int last = LootPoses.Length - 1;
        for (int i = 0; i < last; i++)
        {
            ButlerLootPose upper = LootPoses[i];
            ButlerLootPose lower = LootPoses[i + 1];
            if (palmHeight >= lower.PalmHeight)
            {
                float t = Mathf.InverseLerp(upper.PalmHeight, lower.PalmHeight, palmHeight);
                depth = Mathf.Lerp(upper.Depth, lower.Depth, t);
                palmOffset = Vector2.Lerp(upper.PalmOffset, lower.PalmOffset, t);
                return;
            }
        }

        depth = LootPoses[last].Depth;
        palmOffset = LootPoses[last].PalmOffset;
    }
}

/// <summary>
/// 숙이기 깊이 하나에서 손이 가장 낮게 내려간 순간의 오른손바닥 높이와 수평 위치입니다.
/// </summary>
[Serializable]
public struct ButlerLootPose
{
    [Tooltip("ButlerAnimator LootDepth 값입니다.")]
    public float Depth;
    [Tooltip("집사 발밑에서 잰 오른손바닥(물건 소켓) 높이(m)입니다.")]
    public float PalmHeight;
    [Tooltip("집사 발밑 중심에서 오른손바닥까지의 수평 위치(m)입니다. x는 오른쪽, y는 앞쪽입니다.")]
    public Vector2 PalmOffset;
}
