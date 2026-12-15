using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 무덤 영역을 채웁니다. 원래 손으로 만든 묘지처럼 묘비를 줄 없이 3~5m 간격으로 흩뿌리고,
/// 교회 근처 묘비는 교회 방향, 먼 묘비는 무리마다 한 방향을 보게 합니다.
/// 랜턴은 길가에, 덤불·바위는 작은 무리로 둡니다.
/// 스켈레톤이 나타날 후보점도 여기서 정합니다.
/// </summary>
[Serializable]
public sealed class GardenCemetery
{
    [Header("묘비")]
    public GardenScatter.Entry[] graves;
    [Tooltip("묘비 사이 간격 범위(m)입니다. 노이즈로 자리마다 이 안에서 달라집니다(원래 정원 이웃 간격 중앙값 2.6m).")]
    public Vector2 graveSpacing = new(2.1f, 2.9f);
    [Tooltip("간격이 바뀌는 노이즈의 주기(m)입니다.")]
    public float graveSpacingNoisePeriod = 14f;
    [Tooltip("무덤 영역 가장자리에서 간격을 더 벌리는 양(m)과 그 폭(m)입니다. 가장자리로 갈수록 성기게 합니다.")]
    public float graveEdgeSpacing = 1f;
    public float graveEdgeFade = 4f;
    [Tooltip("묘비 하나당 넓이(m²)입니다. 묘비 수를 무덤 영역 넓이/이 값으로 묶습니다.")]
    public float graveArea = 19f;
    [Tooltip("교회 바닥에서 이 거리(m) 안의 묘비는 교회 방향을 봅니다.")]
    public float churchFacingDistance = 10f;
    [Tooltip("교회 방향 묘비의 방향 흔들기(±도)입니다.")]
    public float churchYawJitter = 4f;
    [Tooltip("같은 방향을 보는 묘비 무리의 간격(m)입니다.")]
    public float groupSpacing = 9f;
    [Tooltip("무리 안 묘비의 방향 흔들기(±도)입니다.")]
    public float groupYawJitter = 5f;

    [Header("랜턴")]
    [Tooltip("실제 조명이 들어간 랜턴입니다. 조명 비용 때문에 개수를 적게 둡니다.")]
    public GameObject lantern;
    public Vector2Int lanternCount = new(2, 4);
    [Tooltip("랜턴끼리 떨어질 거리(m)입니다.")]
    public float lanternSpacing = 10f;
    [Tooltip("길이 무덤 영역에서 이 거리(m) 안으로 지나는 곳에만 둡니다.")]
    public float lanternGraveReach = 6f;
    [Tooltip("교회 정문 앞 이 거리(m) 안에는 두지 않습니다.")]
    public float lanternChurchExclusion = 9f;
    [Tooltip("랜턴을 길 가장자리에서 띄울 거리(m)입니다.")]
    public float lanternOffset = 0.6f;
    [Tooltip("랜턴을 세울 수 있는 가장 가파른 땅(도)입니다. 키 큰 기둥이라 비탈에서는 기울어 보입니다.")]
    [Range(0f, 90f)] public float lanternMaxSlope = 8f;

    [Header("덤불·바위")]
    public GardenScatter.Entry[] fillers;
    [Tooltip("소품 무리 사이 간격(m)입니다.")]
    public float fillerClusterSpacing = 5f;
    [Tooltip("무리 하나의 소품 1·2·3·4개 비중입니다.")]
    public int[] fillerClusterSizes = { 3, 4, 2, 1 };
    [Tooltip("무리 안 소품이 흩어지는 반지름(m)입니다.")]
    public float fillerClusterRadius = 1.5f;
    [Tooltip("무리를 가까운 나무 밑동 옆에 둘 확률과 나무를 찾는 거리(m)입니다.")]
    [Range(0f, 1f)] public float fillerTreeChance = 0.5f;
    public float fillerTreeReach = 4f;
    [Tooltip("소품 전체 개수 상한입니다.")]
    [Min(0)] public int fillerMax = 50;
    public Vector2 fillerScale = new(0.8f, 1.2f);

    [Header("스켈레톤")]
    [Tooltip("묘비 수에 대한 스켈레톤 뼈 더미 수의 비율입니다. 판마다 묘비 수 × 이 비율(반올림)만큼 스켈레톤이 나옵니다.")]
    [FormerlySerializedAs("skeletonChance")]
    [Range(0f, 1f)] public float skeletonRatio = 0.2f;
    [Tooltip("뼈 더미를 묘비 가장자리에서 띄울 거리 범위(m)입니다.")]
    public Vector2 skeletonDistance = new(0.5f, 1.5f);

    private const float SkeletonRadius = 0.4f;
    private const int SkeletonAttempts = 4;

    private const int StageGrave = 21;
    private const int StageGraveGroup = 22;
    private const int StageLantern = 25;
    private const int StageFiller = 26;
    private const int StageSkeleton = 27;

    /// <summary>
    /// 묘비를 흩뿌리고 놓은 묘비 목록을 돌려줍니다(스켈레톤 후보점이 씁니다).
    /// </summary>
    public List<GardenScatter.Placement> PlaceGraves(GardenMap map, GardenLayout.Settings layout, int seed, List<GardenScatter.Placement> placements)
    {
        List<GardenScatter.Placement> placed = new();
        if (graves.Length == 0)
        {
            return placed;
        }

        GardenLayout.Result result = map.Layout;
        GardenShape grave = result.Grave;
        int stage = GardenHash.Mix(seed, StageGrave);
        Vector2 noiseOffset = new((GardenHash.Mix(stage, 1) & 0xFFF) + 0.5f, (GardenHash.Mix(stage, 2) & 0xFFF) + 0.5f);
        float smallestEntry = float.MaxValue;
        foreach (GardenScatter.Entry entry in graves)
        {
            smallestEntry = Mathf.Min(smallestEntry, entry.radius);
        }

        List<Vector2> points = GardenSampler.Poisson(
            grave.Bounds,
            stage,
            graveSpacing.x,
            graveSpacing.y + graveEdgeSpacing,
            point =>
            {
                float noise = Mathf.PerlinNoise(point.x / graveSpacingNoisePeriod + noiseOffset.x, point.y / graveSpacingNoisePeriod + noiseOffset.y);
                float depth = grave.Contains(point) ? grave.Distance(point) : 0f;
                return Mathf.Lerp(graveSpacing.x, graveSpacing.y, noise) +
                       graveEdgeSpacing * (1f - GardenTerrainPainter.SmoothStep(depth / graveEdgeFade));
            },
            point => grave.IsInsideBy(point, 0.6f) &&
                     map.Sample(map.PathDistance, point) >= 1f &&
                     map.DistanceToFootprint(point, GardenFootprintKind.Church) >= 1.5f &&
                     map.DistanceToFootprint(point, GardenFootprintKind.Crypt) >= 1.5f &&
                     map.IsFree(point, smallestEntry));

        // 원래 묘지 밀도(넓이당 묘비 수)를 넘으면 해시 순서로 고르게 솎아 냅니다.
        int limit = Mathf.Max(1, Mathf.RoundToInt(grave.Area() / graveArea));
        List<int> order = GardenSampler.ShuffledIndices(points.Count, stage);
        bool[] isKept = new bool[points.Count];
        for (int i = 0; i < Mathf.Min(limit, order.Count); i++)
        {
            isKept[order[i]] = true;
        }

        List<(Vector2 position, float yaw)> groups = CreateGraveGroups(grave, seed);
        int[] weights = Weights(graves);
        for (int i = 0; i < points.Count; i++)
        {
            if (!isKept[i])
            {
                continue;
            }

            // 그 자리 경사에 세울 수 있는 종류 가운데에서 비중대로 고릅니다. 누운 석관·키 큰 묘비는 비탈에 서지 않습니다.
            Vector2 point = points[i];
            float slope = map.Slope(point);
            int[] allowed = new int[graves.Length];
            for (int k = 0; k < graves.Length; k++)
            {
                allowed[k] = slope <= graves[k].maxSlope ? weights[k] : 0;
            }

            int variant = GardenSampler.PickWeighted(allowed, GardenHash.Mix(stage, i, 3));
            if (variant < 0)
            {
                continue;
            }

            GardenScatter.Entry entry = graves[variant];
            if (!map.IsFree(point, entry.radius))
            {
                continue;
            }

            float yaw = GraveYaw(map, groups, point, GardenHash.Unit(stage, i, 4) * 2f - 1f);
            int before = placements.Count;
            GardenScatter.Add(placements, GardenScatter.KindGrave, variant, entry.prefab, map.GroundPointOnSlope(point, entry.radius, -0.05f), yaw, Vector3.one);
            if (placements.Count > before)
            {
                placed.Add(placements[before]);
                map.Occupy(point, entry.radius);
            }
        }

        return placed;
    }

    // 9m 간격으로 무리 씨앗을 뽑고 씨앗마다 방향 하나를 정합니다. 각 묘비는 가장 가까운 씨앗의 방향을 따릅니다.
    private List<(Vector2 position, float yaw)> CreateGraveGroups(GardenShape grave, int seed)
    {
        int stage = GardenHash.Mix(seed, StageGraveGroup);
        List<Vector2> seeds = GardenSampler.Poisson(
            GardenLayout.Expand(grave.Bounds, groupSpacing * 0.5f),
            stage,
            groupSpacing,
            groupSpacing,
            _ => groupSpacing,
            _ => true);
        List<(Vector2, float)> groups = new(seeds.Count);
        for (int i = 0; i < seeds.Count; i++)
        {
            groups.Add((seeds[i], GardenHash.Unit(stage, i, 0) * 360f));
        }

        return groups;
    }

    private float GraveYaw(GardenMap map, List<(Vector2 position, float yaw)> groups, Vector2 point, float jitter)
    {
        if (map.DistanceToFootprint(point, GardenFootprintKind.Church) < churchFacingDistance)
        {
            return map.Layout.Church.Yaw + jitter * churchYawJitter;
        }

        float best = float.MaxValue;
        float yaw = map.Layout.Church.Yaw;
        foreach ((Vector2 position, float groupYaw) in groups)
        {
            float distance = (position - point).sqrMagnitude;
            if (distance < best)
            {
                best = distance;
                yaw = groupYaw;
            }
        }

        return yaw + jitter * groupYawJitter;
    }

    public void PlaceLanterns(GardenMap map, GardenLayout.Settings layout, int seed, List<GardenScatter.Placement> placements)
    {
        GardenLayout.Result result = map.Layout;
        List<(Vector2 position, Vector2 normal, float halfWidth)> pathPoints = CollectPathPoints(result);
        int stage = GardenHash.Mix(seed, StageLantern);
        int span = Mathf.Max(0, lanternCount.y - lanternCount.x) + 1;
        int target = lanternCount.x + (int)((uint)GardenHash.Mix(stage, -1) % (uint)span);
        List<Vector2> placed = new();
        float side = 1f;
        foreach (int index in GardenSampler.ShuffledIndices(pathPoints.Count, stage))
        {
            if (placed.Count >= target)
            {
                break;
            }

            (Vector2 position, Vector2 normal, float halfWidth) = pathPoints[index];
            Vector2 point = position + normal * side * (halfWidth + lanternOffset);
            if (result.Grave.SignedDistance(point) > lanternGraveReach ||
                Vector2.Distance(point, result.ChurchDoor) < lanternChurchExclusion ||
                map.IsNearBuilding(point, 1f) ||
                !map.IsFree(point, 0.4f) ||
                map.Slope(point) > lanternMaxSlope ||
                IsWithin(placed, point, lanternSpacing))
            {
                continue;
            }

            placed.Add(point);
            side = -side;
            map.Occupy(point, 0.4f);
            GardenScatter.Add(placements, GardenScatter.KindLantern, 0, lantern, map.GroundPoint(point), GardenPose.YawTowards(point, position), Vector3.one);
        }
    }

    /// <summary>
    /// 덤불·바위를 작은 무리로 둡니다. 무리의 절반은 가까운 나무 밑동 옆에 둡니다.
    /// </summary>
    public void PlaceFillers(GardenMap map, List<Vector2> trunks, int seed, List<GardenScatter.Placement> placements)
    {
        if (fillers.Length == 0 || fillerMax <= 0)
        {
            return;
        }

        GardenShape grave = map.Layout.Grave;
        int stage = GardenHash.Mix(seed, StageFiller);
        System.Random random = new(stage);
        List<Vector2> centers = GardenSampler.Poisson(
            GardenLayout.Expand(grave.Bounds, 1.5f),
            stage,
            fillerClusterSpacing,
            fillerClusterSpacing,
            _ => fillerClusterSpacing,
            point => grave.SignedDistance(point) <= 1.5f && IsFillerSpot(map, point));
        int[] weights = Weights(fillers);
        int placedCount = 0;
        foreach (int index in GardenSampler.ShuffledIndices(centers.Count, stage))
        {
            if (placedCount >= fillerMax)
            {
                break;
            }

            Vector2 center = centers[index];
            if (random.NextDouble() < fillerTreeChance &&
                TryFindTrunk(trunks, center, fillerTreeReach, out Vector2 trunk))
            {
                Vector2 away = center - trunk;
                center = trunk + (away.sqrMagnitude > 0.0001f ? away.normalized : Vector2.right) * 0.9f;
            }

            int size = GardenSampler.PickWeighted(fillerClusterSizes, random.Next()) + 1;
            for (int k = 0; k < size && placedCount < fillerMax; k++)
            {
                int variant = GardenSampler.PickWeighted(weights, random.Next());
                GardenScatter.Entry entry = fillers[variant];
                Vector2 point = GardenSampler.DiskPoint(random, center, fillerClusterRadius);
                if (!IsFillerSpot(map, point) || !map.IsFree(point, entry.radius))
                {
                    continue;
                }

                map.Occupy(point, entry.radius);
                float scale = Mathf.Lerp(fillerScale.x, fillerScale.y, (float)random.NextDouble());
                GardenScatter.Add(
                    placements,
                    GardenScatter.KindFiller,
                    variant,
                    entry.prefab,
                    map.GroundPointOnSlope(point, entry.radius * scale),
                    (float)random.NextDouble() * 360f,
                    Vector3.one * scale);
                placedCount++;
            }
        }
    }

    private static bool IsFillerSpot(GardenMap map, Vector2 point)
    {
        return map.Sample(map.PathDistance, point) >= 0.8f && !map.IsNearBuilding(point, 0.8f);
    }

    private static bool TryFindTrunk(List<Vector2> trunks, Vector2 center, float reach, out Vector2 trunk)
    {
        trunk = default;
        float best = reach * reach;
        bool isFound = false;
        foreach (Vector2 candidate in trunks)
        {
            float distance = (candidate - center).sqrMagnitude;
            if (distance < best)
            {
                best = distance;
                trunk = candidate;
                isFound = true;
            }
        }

        return isFound;
    }

    /// <summary>
    /// 묘비 수 × 비율만큼 스켈레톤 뼈 더미 후보점을 둡니다. 묘비를 해시 순서로 돌며 그 둘레 무작위 자리를 고르고,
    /// 소품·길·건물과 겹치면 다른 자리를 몇 번 더 고릅니다. 끝내 자리가 없는 묘비는 건너뛰고 다음 묘비로 채웁니다.
    /// 고른 자리는 점유해 뼈 더미끼리 겹치지 않게 합니다. 빌드 맨 마지막이라 다른 배치에는 영향이 없습니다.
    /// </summary>
    public void PlaceSkeletonCandidates(GardenMap map, List<GardenScatter.Placement> graveList, int seed, List<Vector3> candidates)
    {
        candidates.Clear();
        int stage = GardenHash.Mix(seed, StageSkeleton);
        int target = Mathf.RoundToInt(graveList.Count * skeletonRatio);
        foreach (int i in GardenSampler.ShuffledIndices(graveList.Count, stage))
        {
            if (candidates.Count >= target)
            {
                break;
            }

            GardenScatter.Placement grave = graveList[i];
            Vector2 center = new(grave.Position.x, grave.Position.z);
            float radius = graves[grave.Variant].radius;
            for (int attempt = 0; attempt < SkeletonAttempts; attempt++)
            {
                float angle = GardenHash.Unit(stage, i, attempt * 2 + 1) * Mathf.PI * 2f;
                float distance = radius + Mathf.Lerp(skeletonDistance.x, skeletonDistance.y, GardenHash.Unit(stage, i, attempt * 2 + 2));
                Vector2 point = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
                if (!map.IsFree(point, SkeletonRadius) ||
                    map.Sample(map.PathDistance, point) < 0.3f ||
                    map.IsNearBuilding(point, 1f))
                {
                    continue;
                }

                candidates.Add(map.GroundPoint(point));
                map.Occupy(point, SkeletonRadius);
                break;
            }
        }
    }

    private static List<(Vector2, Vector2, float)> CollectPathPoints(GardenLayout.Result result)
    {
        List<(Vector2, Vector2, float)> points = new();
        foreach (GardenPath path in result.Paths)
        {
            float carried = 0f;
            for (int i = 0; i < path.Points.Count - 1; i++)
            {
                Vector2 a = path.Points[i];
                Vector2 b = path.Points[i + 1];
                float length = Vector2.Distance(a, b);
                if (length <= 0.0001f)
                {
                    continue;
                }

                Vector2 tangent = (b - a) / length;
                for (float d = carried; d < length; d += 1f)
                {
                    points.Add((a + tangent * d, new Vector2(tangent.y, -tangent.x), path.Width * 0.5f));
                }

                carried = Mathf.Repeat(carried - length, 1f);
            }
        }

        return points;
    }

    private static int[] Weights(GardenScatter.Entry[] entries)
    {
        int[] weights = new int[entries.Length];
        for (int i = 0; i < entries.Length; i++)
        {
            weights[i] = entries[i].weight;
        }

        return weights;
    }

    private static bool IsWithin(List<Vector2> points, Vector2 point, float distance)
    {
        foreach (Vector2 other in points)
        {
            if (Vector2.Distance(other, point) < distance)
            {
                return true;
            }
        }

        return false;
    }
}
