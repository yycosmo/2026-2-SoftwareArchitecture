using System.Collections.Generic;
using System.Diagnostics;
using Fusion;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// 시드 하나로 정원을 만듭니다. 모든 컴퓨터에서 같은 시드로 불려 같은 결과를 냅니다.
/// 평면 배치 → 바닥 격자·높이 → 오브젝트 목록 → 지형 데이터 복사본 칠하기 → 오브젝트 생성·기존 오브젝트 이동 순서입니다.
/// 저택 외관은 높이를 바꾸지 않고 수평 위치와 방향만 옮기며, 땅을 그 바닥 높이에 맞춥니다.
/// 도착 묶음(트럭+스폰 지점)은 그 자리 땅 평균으로 다진 바닥 높이까지 함께 옮깁니다.
/// 생성 중에는 물리·NavMesh를 조회하지 않습니다. 클라이언트에서는 이때 씬 네트워크 오브젝트가 꺼져 있어 결과가 달라지기 때문입니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class GardenBuilder : MonoBehaviour
{
    private const string GeneratedRootName = "GardenGenerated";

    [Header("지형")]
    [Tooltip("정원 지형입니다. 판마다 바탕 지형 데이터를 복사해 고친 뒤 이 지형과 콜라이더에 연결합니다.")]
    [SerializeField] private Terrain terrain;
    [SerializeField] private TerrainCollider terrainCollider;
    [Tooltip("평평한 바탕 지형 데이터입니다. 이 에셋 자체는 고치지 않습니다.")]
    [SerializeField] private TerrainData baseTerrainData;
    [Tooltip("투명 벽 안쪽 사각형의 반폭(m)입니다. 중심은 지형 중심이며, 씬의 투명 벽도 이 크기에 맞춰 둡니다.")]
    [SerializeField] private float wallHalfSize = 75f;

    [Header("옮길 오브젝트")]
    [Tooltip("저택 외관입니다. 기준점은 바닥 가운데, 정면은 로컬 +Z여야 합니다. 현관 출입 지점도 이 아래에 있습니다.")]
    [SerializeField] private Transform mansionExterior;
    [Tooltip("트럭과 스폰 지점을 묶은 부모입니다. 기준점은 정문 가운데, 로컬 +Z가 울타리 바깥 방향이어야 합니다.")]
    [SerializeField] private Transform arrivalKit;

    [Header("평탄화")]
    [Tooltip("정문 기준 로컬 사각형(m)으로, 차 길 첫 구간과 갓길에 댄 트럭·내릴 자리를 다집니다. x는 로컬 X, y는 바깥 방향입니다.")]
    [SerializeField] private Rect arrivalRect = new(-7f, -3f, 12f, 19f);

    [SerializeField] private GardenLayout.Settings layout = new();
    [SerializeField] private GardenTerrainPainter painter = new();
    [SerializeField] private GardenScatter scatter = new();
    [SerializeField] private GardenCemetery cemetery = new();
    [SerializeField] private GardenForest forest = new();

    private readonly List<Vector3> skeletonCandidates = new();
    private readonly List<(Transform target, Vector3 position, Quaternion rotation)> savedPoses = new();
    private Transform generatedRoot;
    private TerrainData terrainCopy;
    private GardenShape fence;

    public bool IsBuilt { get; private set; }
    public Bounds NavMeshBounds { get; private set; }
    public IReadOnlyList<Vector3> SkeletonCandidates => skeletonCandidates;

    /// <summary>
    /// 점이 이번 판 울타리 안인지 봅니다. 스켈레톤이 배회 목적지를 울타리 안에서만 고르는 데 씁니다.
    /// </summary>
    public bool IsInsideFence(Vector3 position)
    {
        return fence != null && fence.Contains(new Vector2(position.x, position.z));
    }

    /// <summary>
    /// 정원을 만들고 배치 해시를 돌려줍니다. 같은 시드면 어느 컴퓨터에서나 같은 해시가 나옵니다. 배치를 못 맞추면 0입니다.
    /// </summary>
    public int Build(int seed)
    {
        Clear();
        Stopwatch stopwatch = Stopwatch.StartNew();
        Vector3 terrainPosition = terrain.transform.position;
        Vector3 terrainSize = baseTerrainData.size;
        Rect terrainRect = new(terrainPosition.x, terrainPosition.z, terrainSize.x, terrainSize.z);
        Rect wallRect = new(terrainRect.center - Vector2.one * wallHalfSize, Vector2.one * (wallHalfSize * 2f));

        GardenLayout.Result result = GardenLayout.Build(layout, wallRect, terrainRect, seed, placed => GroundOf(placed, terrainRect, wallRect, seed));
        if (!result.Success)
        {
            Debug.LogError($"{nameof(GardenBuilder)}: 시드 {seed}로 {result.Attempts}번 계산했지만 배치를 맞추지 못했습니다({result.FailReason}). 정원을 기본 상태로 둡니다.", this);
            return 0;
        }

        long layoutMilliseconds = stopwatch.ElapsedMilliseconds;
        stopwatch.Restart();

        List<GardenPad> pads = CreatePads(result);
        GardenMap map = new(terrainRect, result, pads, CreateFootprints(result));
        painter.ComputeHeights(map, wallRect, pads[0], seed, Mathf.Tan(layout.roadMaxSlope * Mathf.Deg2Rad));
        List<GardenScatter.Placement> placements = scatter.Compute(map, layout, wallRect, seed, cemetery, forest, skeletonCandidates);
        long scatterMilliseconds = stopwatch.ElapsedMilliseconds;
        stopwatch.Restart();

        terrainCopy = Instantiate(baseTerrainData);
        terrainCopy.name = baseTerrainData.name + " (생성)";
        int terrainTrees = painter.Apply(terrainCopy, terrainPosition, map, wallRect, seed);
        terrain.terrainData = terrainCopy;
        terrainCollider.terrainData = terrainCopy;
        long terrainMilliseconds = stopwatch.ElapsedMilliseconds;
        stopwatch.Restart();

        SavePoses();
        MoveAnchors(map, result);
        int spawned = SpawnPlacements(placements);
        Physics.SyncTransforms();
        NavMeshBounds = CalculateNavMeshBounds(map, wallRect);
        fence = result.Fence;
        IsBuilt = true;
        if (!Application.isPlaying)
        {
            generatedRoot.gameObject.hideFlags = HideFlags.DontSave;
            terrainCopy.hideFlags = HideFlags.DontSave;
        }

        int checksum = Checksum(result, placements);
        List<Vector2> graves = Points(placements, GardenScatter.KindGrave, null);
        List<Vector2> innerTrees = Points(placements, GardenScatter.KindDeadTree, result.Fence);
        Debug.Log(
            $"{nameof(GardenBuilder)}: 시드 {seed}, 시도 {result.Attempts}회, 울타리 꼭짓점 {CountCorners(result)}개 {result.Fence.Bounds.width:0}×{result.Fence.Bounds.height:0}m 판 {result.FencePosts.Count}칸, " +
            $"지하묘실 {result.Crypts.Count}개, 묘비 {graves.Count}개(이웃 간격 중앙값 {GardenSampler.NearestNeighbourMedian(graves):0.0}m), " +
            $"랜턴 {Count(placements, GardenScatter.KindLantern)}개, 소품 {Count(placements, GardenScatter.KindFiller)}개, " +
            $"울타리 안 나무 {innerTrees.Count}그루(넓이당 {result.Fence.Area() / Mathf.Max(1, innerTrees.Count):0}m², 이웃 간격 중앙값 {GardenSampler.NearestNeighbourMedian(innerTrees):0.0}m), " +
            $"울타리 밖 죽은 나무 {Count(placements, GardenScatter.KindDeadTree) - innerTrees.Count}그루·소나무 {Count(placements, GardenScatter.KindPineTree)}그루, 오브젝트 {spawned}개, 지형 나무 {terrainTrees}그루, " +
            $"배치 {layoutMilliseconds}ms, 바닥·목록 {scatterMilliseconds}ms, 지형 {terrainMilliseconds}ms, 생성 {stopwatch.ElapsedMilliseconds}ms, 해시 {checksum}",
            this);
        return checksum;
    }

    /// <summary>
    /// 만든 오브젝트와 지형 복사본을 지우고, 옮긴 오브젝트와 지형 데이터를 원래대로 되돌립니다. 에디터 미리보기에서 씁니다.
    /// </summary>
    public void Clear()
    {
        Transform root = generatedRoot != null ? generatedRoot : transform.Find(GeneratedRootName);
        if (root != null)
        {
            DestroyNow(root.gameObject);
        }

        generatedRoot = null;
        if (terrainCopy != null)
        {
            terrain.terrainData = baseTerrainData;
            terrainCollider.terrainData = baseTerrainData;
            DestroyNow(terrainCopy);
            terrainCopy = null;
        }

        foreach ((Transform target, Vector3 position, Quaternion rotation) in savedPoses)
        {
            if (target != null)
            {
                target.SetPositionAndRotation(position, rotation);
            }
        }

        savedPoses.Clear();
        skeletonCandidates.Clear();
        fence = null;
        IsBuilt = false;
    }

    private void OnDestroy()
    {
        if (terrainCopy != null)
        {
            DestroyNow(terrainCopy);
        }
    }

    private static void DestroyNow(UnityEngine.Object target)
    {
        if (Application.isPlaying)
        {
            Destroy(target);
        }
        else
        {
            DestroyImmediate(target);
        }
    }

    // 길을 찾기 전, 건물까지 놓은 배치로 다지기 전 땅 높이를 계산해 길 찾기에 넘깁니다.
    // 최종 높이는 길까지 놓은 뒤 같은 계산으로 다시 만들므로 같은 땅이 나옵니다.
    private System.Func<Vector2, float> GroundOf(GardenLayout.Result placed, Rect terrainRect, Rect wallRect, int seed)
    {
        List<GardenPad> pads = CreatePads(placed);
        GardenMap map = new(terrainRect, placed, pads, CreateFootprints(placed));
        float[] ground = painter.ComputeGround(map, wallRect, pads[0], seed);
        return point => map.Sample(ground, point);
    }

    // 첫 자리는 저택(높이를 옮기지 않아 땅을 그 바닥에 맞춤), 둘째는 트럭 도착 자리입니다.
    // 나머지와 도착 자리는 그 자리 땅 평균 높이로 다지고, 트럭 묶음은 MoveAnchors에서 그 높이로 옮깁니다.
    private List<GardenPad> CreatePads(GardenLayout.Result result)
    {
        List<GardenPad> pads = new()
        {
            new GardenPad(result.Mansion, GardenLayout.MansionRect(layout, 1.5f), mansionExterior.position.y),
            new GardenPad(result.Gate, arrivalRect, float.NaN),
            new GardenPad(result.Church, GardenLayout.Expand(layout.churchRect, 1f), float.NaN)
        };
        foreach (GardenPose crypt in result.Crypts)
        {
            pads.Add(new GardenPad(crypt, GardenLayout.Expand(layout.cryptRect, 1f), float.NaN));
        }

        return pads;
    }

    // 저택·교회는 위에서 본 실제 평면(콜라이더 전체)을 함께 넘겨, 나무·소품이 사각형이 아니라 건물 모양을 따라 피하게 합니다.
    private List<GardenFootprint> CreateFootprints(GardenLayout.Result result)
    {
        List<GardenFootprint> footprints = new()
        {
            new GardenFootprint(
                GardenFootprintKind.Mansion,
                result.Mansion,
                GardenLayout.MansionRect(layout, 0f),
                GardenBox.FromColliders(mansionExterior.gameObject, float.PositiveInfinity)),
            new GardenFootprint(
                GardenFootprintKind.Church,
                result.Church,
                layout.churchRect,
                GardenBox.FromColliders(scatter.church, float.PositiveInfinity)),
            new GardenFootprint(GardenFootprintKind.Arrival, result.Gate, arrivalRect)
        };
        foreach (GardenPose crypt in result.Crypts)
        {
            footprints.Add(new GardenFootprint(GardenFootprintKind.Crypt, crypt, layout.cryptRect));
        }

        return footprints;
    }

    private void SavePoses()
    {
        savedPoses.Clear();
        foreach (Transform target in new[] { mansionExterior, arrivalKit })
        {
            if (target != null)
            {
                savedPoses.Add((target, target.position, target.rotation));
            }
        }
    }

    private void MoveAnchors(GardenMap map, GardenLayout.Result result)
    {
        Place(mansionExterior, result.Mansion, mansionExterior.position.y);
        // 스폰 지점·탑승·짐칸은 쓰는 순간의 위치를 읽으므로 트럭 묶음째 도착 자리 바닥 높이로 옮깁니다.
        Place(arrivalKit, result.Gate, map.Pads[1].Height);
    }

    private static void Place(Transform target, GardenPose pose, float height)
    {
        if (target != null)
        {
            target.SetPositionAndRotation(new Vector3(pose.Position.x, height, pose.Position.y), pose.Rotation);
        }
    }

    private int SpawnPlacements(List<GardenScatter.Placement> placements)
    {
        generatedRoot = new GameObject(GeneratedRootName).transform;
        generatedRoot.SetParent(transform, false);
        Dictionary<GameObject, bool> isAllowed = new();
        int spawned = 0;
        foreach (GardenScatter.Placement placement in placements)
        {
            if (!isAllowed.TryGetValue(placement.Prefab, out bool allowed))
            {
                // 흩뿌린 오브젝트는 컴퓨터마다 따로 만들므로 네트워크 오브젝트가 들어 있으면 안 됩니다.
                allowed = placement.Prefab.GetComponentInChildren<NetworkObject>(true) == null;
                if (!allowed)
                {
                    Debug.LogError($"{nameof(GardenBuilder)}: {placement.Prefab.name}에 NetworkObject가 있어 만들지 않습니다.", placement.Prefab);
                }

                isAllowed[placement.Prefab] = allowed;
            }

            if (!allowed)
            {
                continue;
            }

            GameObject instance = Instantiate(placement.Prefab, placement.Position, placement.Rotation, generatedRoot);
            if (placement.Scale != Vector3.one)
            {
                instance.transform.localScale = Vector3.Scale(instance.transform.localScale, placement.Scale);
            }

            spawned++;
        }

        return spawned;
    }

    // 플레이어가 걸을 수 있는 곳(투명 벽 안 전체: 울타리 안, 바깥 숲, 트럭 자리)을 모두 굽는 범위입니다.
    private static Bounds CalculateNavMeshBounds(GardenMap map, Rect area)
    {
        float minHeight = float.MaxValue;
        float maxHeight = float.MinValue;
        for (float z = area.yMin; z <= area.yMax; z += 2f)
        {
            for (float x = area.xMin; x <= area.xMax; x += 2f)
            {
                float height = map.SampleHeight(new Vector2(x, z));
                minHeight = Mathf.Min(minHeight, height);
                maxHeight = Mathf.Max(maxHeight, height);
            }
        }

        float bottom = minHeight - 5f;
        float top = maxHeight + 25f;
        return new Bounds(
            new Vector3(area.center.x, (bottom + top) * 0.5f, area.center.y),
            new Vector3(area.width, top - bottom, area.height));
    }

    private static int Checksum(GardenLayout.Result result, List<GardenScatter.Placement> placements)
    {
        int hash = GardenHash.Mix(result.Seed, result.GateIndex, result.FencePosts.Count);
        hash = GardenHash.Mix(hash, Quantize(result.Mansion.Position.x), Quantize(result.Mansion.Position.y));
        foreach (GardenScatter.Placement placement in placements)
        {
            hash = GardenHash.Mix(
                hash,
                placement.Kind * 64 + placement.Variant,
                Quantize(placement.Position.x),
                Quantize(placement.Position.z));
        }

        return hash == 0 ? 1 : hash;
    }

    private static int Quantize(float value)
    {
        return Mathf.RoundToInt(value * 2f);
    }

    // within이 있으면 그 둘레 안에 놓인 것만 셉니다.
    private static List<Vector2> Points(List<GardenScatter.Placement> placements, int kind, GardenShape within)
    {
        List<Vector2> points = new();
        foreach (GardenScatter.Placement placement in placements)
        {
            Vector2 point = new(placement.Position.x, placement.Position.z);
            if (placement.Kind == kind && (within == null || within.Contains(point)))
            {
                points.Add(point);
            }
        }

        return points;
    }

    private static int CountCorners(GardenLayout.Result result)
    {
        int corners = 0;
        foreach (bool isCorner in result.FenceCorners)
        {
            if (isCorner)
            {
                corners++;
            }
        }

        return corners;
    }

    private static int Count(List<GardenScatter.Placement> placements, int kind)
    {
        int count = 0;
        foreach (GardenScatter.Placement placement in placements)
        {
            if (placement.Kind == kind)
            {
                count++;
            }
        }

        return count;
    }
}
