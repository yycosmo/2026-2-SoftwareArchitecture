using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 투명 벽 안에 나무를 심습니다. 울타리 안(정원)과 울타리 밖(숲)은 규칙이 다릅니다.
/// 두 곳 모두 나무끼리 정한 최소 거리를 두고 무작위로 흩어 뽑습니다(포아송 디스크).
/// 정원은 죽은 나무만 길·건물·묘비 둘레를 빼고 고르게 심습니다.
/// 숲은 빈틈없이 채우되, 울타리에 가까울수록 죽은 나무일 확률이 높고 멀어질수록 소나무로 넘어갑니다.
/// 두 곳 모두 가지가 교회·지하묘실 안으로 들어가는 크기·방향이면 심지 않습니다.
/// </summary>
[Serializable]
public sealed class GardenForest
{
    /// <summary>
    /// min(m) 안에는 나무를 두지 않고, 그 바깥 falloff(m)에 걸쳐 나무가 설 확률이 0에서 1로 오릅니다.
    /// </summary>
    [Serializable]
    public struct Clearance
    {
        public float min;
        public float falloff;

        public Clearance(float min, float falloff)
        {
            this.min = min;
            this.falloff = falloff;
        }

        public float Keep(float distance)
        {
            return distance < min ? 0f : GardenTerrainPainter.SmoothStep((distance - min) / falloff);
        }
    }

    [Tooltip("죽은 나무(잎 없는 나무)입니다. 울타리 안은 이 나무만 쓰고, 울타리 밖은 울타리 가까이에 씁니다.")]
    public GameObject deadTree;
    [Tooltip("죽은 나무 크기 배율 범위입니다.")]
    public Vector2 deadTreeScale = new(0.82f, 1.52f);
    [Tooltip("소나무입니다. 울타리에서 먼 숲에 여러 종류를 고르게 섞습니다.")]
    public GameObject[] pineTrees;
    [Tooltip("소나무 크기 배율 범위입니다(에셋 데모 0.82~1.2).")]
    public Vector2 pineTreeScale = new(0.82f, 1.2f);

    [Header("울타리 안 (정원)")]
    [Tooltip("정원 나무끼리 최소 거리(m)입니다. 실제 이웃 거리는 이보다 약 1.2배 멉니다.")]
    public float gardenTreeSpacing = 4f;

    [Header("울타리 밖 (숲)")]
    [Tooltip("숲에서 죽은 나무끼리 최소 거리(m)입니다.")]
    public float forestTreeSpacing = 4f;
    [Tooltip("숲에서 소나무끼리 최소 거리(m)입니다.")]
    public float pineTreeSpacing = 3f;
    [Tooltip("울타리에서 바깥으로 이 거리(m)에 걸쳐 죽은 나무일 확률이 1에서 0으로 줄고, 그만큼 소나무가 됩니다.")]
    public float deadTreeBand = 10f;

    [Header("비울 거리(m)")]
    public Clearance aroundPath = new(1f, 3f);
    [Tooltip("저택 실제 평면(위에서 본 모양) 둘레입니다.")]
    public Clearance aroundMansion = new(3f, 0.5f);
    [Tooltip("교회 실제 평면·지하묘실 바닥 둘레입니다.")]
    public Clearance aroundBuilding = new(1f, 0.5f);
    public Clearance aroundArrival = new(2f, 3f);
    [Tooltip("울타리 안팎 둘레입니다.")]
    public Clearance aroundFence = new(1.3f, 0.5f);

    private const int StageInner = 31;
    private const int StageOuter = 34;
    // 밑동 반경(m)입니다. 가장 굵은 죽은 나무의 밑동 캡슐 콜라이더 반지름과 같고, 다른 물체와 겹치지 않게 하고 경사에서 밑동 내리막 쪽을 묻는 데 씁니다.
    private const float TrunkRadius = 0.5f;

    /// <summary>
    /// 울타리 안에 정원 나무를 심고, 심은 밑동 위치를 돌려줍니다(덤불·바위 무리가 씁니다).
    /// </summary>
    public List<Vector2> PlaceInner(GardenMap map, int seed, List<GardenScatter.Placement> placements)
    {
        int stage = GardenHash.Mix(seed, StageInner);
        System.Random random = new(stage);
        GardenBox crown = GardenBox.FromRenderers(deadTree);
        List<Vector2> points = GardenSampler.Poisson(
            map.Layout.Fence.Bounds,
            stage,
            gardenTreeSpacing,
            gardenTreeSpacing,
            _ => gardenTreeSpacing,
            point => -map.Sample(map.FenceDistance, point) >= aroundFence.min &&
                     map.Sample(map.PathDistance, point) >= aroundPath.min &&
                     map.IsFree(point, TrunkRadius));
        List<Vector2> trunks = new();
        for (int i = 0; i < points.Count; i++)
        {
            Vector2 point = points[i];
            if (GardenHash.Unit(stage, i, 0) < Clear(map, point) &&
                AddTree(map, placements, GardenScatter.KindDeadTree, 0, deadTree, crown, deadTreeScale, point, random))
            {
                trunks.Add(point);
            }
        }

        return trunks;
    }

    /// <summary>
    /// 울타리 밖부터 투명 벽까지 숲을 빈틈없이 채웁니다. 차가 온 길·트럭 자리·울타리 둘레만 비웁니다.
    /// 울타리에서 멀어질수록 죽은 나무일 확률이 줄어 소나무로 넘어가고, 나무끼리 거리도 그 비율대로 죽은 나무 간격에서 소나무 간격으로 바뀝니다.
    /// </summary>
    public void PlaceOuter(GardenMap map, Rect wallRect, int seed, List<GardenScatter.Placement> placements)
    {
        int stage = GardenHash.Mix(seed, StageOuter);
        System.Random random = new(stage);
        GardenBox deadCrown = GardenBox.FromRenderers(deadTree);
        GardenBox[] pineCrowns = Array.ConvertAll(pineTrees, GardenBox.FromRenderers);

        float PineShare(Vector2 point)
        {
            return GardenTerrainPainter.SmoothStep(map.Sample(map.FenceDistance, point) / deadTreeBand);
        }

        List<Vector2> points = GardenSampler.Poisson(
            GardenLayout.Expand(wallRect, -1f),
            stage,
            Mathf.Min(forestTreeSpacing, pineTreeSpacing),
            Mathf.Max(forestTreeSpacing, pineTreeSpacing),
            point => Mathf.Lerp(forestTreeSpacing, pineTreeSpacing, PineShare(point)),
            point => map.Sample(map.FenceDistance, point) >= aroundFence.min &&
                     map.Sample(map.PathDistance, point) >= aroundPath.min &&
                     map.IsFree(point, TrunkRadius));
        for (int i = 0; i < points.Count; i++)
        {
            Vector2 point = points[i];
            if (GardenHash.Unit(stage, i, 0) >= Clear(map, point))
            {
                continue;
            }

            if (pineTrees.Length == 0 || GardenHash.Unit(stage, i, 1) >= PineShare(point))
            {
                AddTree(map, placements, GardenScatter.KindDeadTree, 0, deadTree, deadCrown, deadTreeScale, point, random);
            }
            else
            {
                int variant = (int)((uint)GardenHash.Mix(stage, i, 2) % (uint)pineTrees.Length);
                AddTree(map, placements, GardenScatter.KindPineTree, variant, pineTrees[variant], pineCrowns[variant], pineTreeScale, point, random);
            }
        }
    }

    // 길·저택·교회·지하묘실·도착 자리·울타리에서 멀어질수록 0에서 1로 오르는 배율입니다.
    private float Clear(GardenMap map, Vector2 point)
    {
        float building = Mathf.Min(
            map.DistanceToFootprint(point, GardenFootprintKind.Church),
            map.DistanceToFootprint(point, GardenFootprintKind.Crypt));
        return aroundPath.Keep(map.Sample(map.PathDistance, point)) *
               aroundMansion.Keep(map.DistanceToFootprint(point, GardenFootprintKind.Mansion)) *
               aroundBuilding.Keep(building) *
               aroundArrival.Keep(map.DistanceToFootprint(point, GardenFootprintKind.Arrival)) *
               aroundFence.Keep(Mathf.Abs(map.Sample(map.FenceDistance, point)));
    }

    // 크기와 방향을 뽑고, 그 크기·방향의 가지 상자(crown)가 교회·지하묘실 바닥과 겹치면 심지 않습니다. 심었으면 true입니다.
    private static bool AddTree(
        GardenMap map,
        List<GardenScatter.Placement> placements,
        int kind,
        int variant,
        GameObject prefab,
        GardenBox crown,
        Vector2 scaleRange,
        Vector2 point,
        System.Random random)
    {
        float scale = Mathf.Lerp(scaleRange.x, scaleRange.y, (float)random.NextDouble());
        float yaw = (float)random.NextDouble() * 360f;
        GardenPose pose = new(point, yaw);
        foreach (GardenFootprint footprint in map.Footprints)
        {
            if (footprint.Kind is GardenFootprintKind.Church or GardenFootprintKind.Crypt && footprint.Overlaps(pose, crown, scale))
            {
                return false;
            }
        }

        map.Occupy(point, TrunkRadius);
        GardenScatter.Add(placements, kind, variant, prefab, map.GroundPointOnSlope(point, TrunkRadius * scale, -0.1f), yaw, Vector3.one * scale);
        return true;
    }
}
