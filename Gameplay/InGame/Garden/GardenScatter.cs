using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 정원에 놓을 오브젝트 목록을 계산합니다. 울타리와 건물·건물 장식을 직접 놓고,
/// 무덤 영역(GardenCemetery)과 숲(GardenForest)은 서로 자리를 피하도록 정해진 순서로 불러 채웁니다.
/// 고르기·버리기는 모두 시드에서 나온 정수 판정이라 모든 컴퓨터에서 같은 목록이 나옵니다.
/// </summary>
[Serializable]
public sealed class GardenScatter
{
    [Serializable]
    public sealed class Entry
    {
        public GameObject prefab;
        [Tooltip("다른 오브젝트와 겹치지 않게 비워 둘 반지름(m)입니다.")]
        public float radius = 0.5f;
        [Tooltip("같은 묶음에서 이 프리팹이 뽑힐 비중입니다.")]
        [Min(1)] public int weight = 1;
        [Tooltip("이 프리팹을 세울 수 있는 가장 가파른 땅(도)입니다. 누운 석관·키 큰 묘비처럼 사람이 세운 큰 물품은 낮게 두고, 자연물은 90(제한 없음)으로 둡니다.")]
        [Range(0f, 90f)] public float maxSlope = 90f;
    }

    [Serializable]
    public sealed class CryptEntry
    {
        public GameObject prefab;
        [Tooltip("이 묘실과 함께 놓을 장식 묶음입니다. 기준점이 묘실 기준점과 같아야 합니다.")]
        public GameObject decor;
        [Tooltip("장식 묶음을 붙일 확률입니다.")]
        [Range(0f, 1f)] public float decorChance = 1f;
        [Tooltip("같은 묶음에서 이 묘실이 뽑힐 비중입니다.")]
        [Min(1)] public int weight = 1;
    }

    /// <summary>
    /// 놓을 오브젝트 하나입니다. Kind와 Variant는 배치 해시를 계산할 때 프리팹을 구분하는 번호입니다.
    /// </summary>
    public struct Placement
    {
        public int Kind;
        public int Variant;
        public GameObject Prefab;
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 Scale;
    }

    public const int KindFencePanel = 1;
    public const int KindFencePost = 2;
    public const int KindGateLeaf = 3;
    public const int KindChurch = 4;
    public const int KindCrypt = 5;
    public const int KindGrave = 6;
    public const int KindLantern = 8;
    public const int KindFiller = 11;
    public const int KindDeadTree = 12;
    public const int KindPineTree = 13;
    public const int KindChurchDecor = 14;
    public const int KindCryptDecor = 15;

    [Header("울타리")]
    [Tooltip("울타리 판입니다. 로컬 X로 펼쳐진 한 칸 길이의 판이어야 합니다.")]
    public GameObject fencePanel;
    [Tooltip("울타리 마디마다 세우는 기둥입니다.")]
    public GameObject fencePost;
    [Tooltip("정문 오른쪽 문짝(바깥을 볼 때 오른쪽 경첩)입니다.")]
    public GameObject gateLeafRight;
    [Tooltip("정문 왼쪽 문짝입니다.")]
    public GameObject gateLeafLeft;
    [Tooltip("울타리 판 프리팹 한 칸의 길이(m)입니다. 실제 마디 간격에 맞춰 늘이거나 줄입니다.")]
    public float fencePanelLength = 3f;
    [Tooltip("울타리 판을 땅에 묻는 깊이(m)입니다.")]
    public float fenceSink = 0.1f;

    [Header("건물")]
    public GameObject church;
    [Tooltip("교회와 함께 놓는 실내 장식 묶음입니다(원래 정원의 벤치·관·쇠사슬·모닥불·촛대).")]
    public GameObject churchDecor;
    [Tooltip("첫 지하묘실입니다. 판마다 하나는 반드시 이 묘실과 장식으로 놓습니다.")]
    public CryptEntry lootCrypt = new();
    [Tooltip("나머지 지하묘실 후보입니다.")]
    public CryptEntry[] crypts;
    [Tooltip("지하묘실 문 앞에 비워 둘 사각형(m)입니다. 로컬 X 폭과 문에서 앞으로의 깊이입니다.")]
    public Vector2 cryptDoorClearance = new(2.4f, 3f);

    private const int StageFence = 11;
    private const int StageCrypt = 19;
    // 바닥이 이 높이(m) 안에 걸친 콜라이더를 건물·장식의 바닥 평면으로 봅니다. 지붕·처마 아래에는 풀이 자랍니다.
    private const float FloorHeight = 0.5f;
    // 교회·묘실·장식의 실제 모양에서 이만큼(m) 안쪽만 점유해, 묘비·소품·나무가 건물 바로 옆 빈자리까지 들어올 수 있게 합니다.
    private const float BuildingMargin = 0.5f;

    /// <summary>
    /// 놓을 오브젝트 목록을 계산합니다. 순서가 곧 자리 우선순위입니다:
    /// 울타리 → 건물·장식 → 묘비 → 랜턴 → 울타리 안 나무 → 덤불·바위 → 울타리 밖 나무 → 묘비 근처 스켈레톤 후보점.
    /// </summary>
    public List<Placement> Compute(
        GardenMap map,
        GardenLayout.Settings layout,
        Rect wallRect,
        int seed,
        GardenCemetery cemetery,
        GardenForest forest,
        List<Vector3> skeletonCandidates)
    {
        List<Placement> placements = new();
        PlaceFence(map, seed, placements);
        PlaceBuildings(map, layout, seed, placements);
        List<Placement> graves = cemetery.PlaceGraves(map, layout, seed, placements);
        cemetery.PlaceLanterns(map, layout, seed, placements);
        List<Vector2> trunks = forest.PlaceInner(map, seed, placements);
        cemetery.PlaceFillers(map, trunks, seed, placements);
        forest.PlaceOuter(map, wallRect, seed, placements);
        cemetery.PlaceSkeletonCandidates(map, graves, seed, skeletonCandidates);
        return placements;
    }

    public static void Add(
        List<Placement> placements,
        int kind,
        int variant,
        GameObject prefab,
        Vector3 position,
        float yaw,
        Vector3 scale)
    {
        Add(placements, kind, variant, prefab, position, Quaternion.Euler(0f, yaw, 0f), scale);
    }

    public static void Add(
        List<Placement> placements,
        int kind,
        int variant,
        GameObject prefab,
        Vector3 position,
        Quaternion rotation,
        Vector3 scale)
    {
        if (prefab == null)
        {
            return;
        }

        placements.Add(new Placement
        {
            Kind = kind,
            Variant = variant,
            Prefab = prefab,
            Position = position,
            Rotation = rotation,
            Scale = scale
        });
    }

    // 꼭짓점에 기둥이 서도록 변마다 나눈 마디를 따라 판과 기둥을 세우고, 정문 칸에는 열린 문 두 짝을 둡니다.
    private void PlaceFence(GardenMap map, int seed, List<Placement> placements)
    {
        GardenLayout.Result result = map.Layout;
        List<Vector2> posts = result.FencePosts;
        int count = posts.Count;
        int gate = result.GateIndex;
        int stage = GardenHash.Mix(seed, StageFence);
        for (int i = 0; i < count; i++)
        {
            Vector2 a = posts[i];
            Vector2 b = posts[(i + 1) % count];
            if (i == gate)
            {
                GardenPose pose = result.Gate;
                float half = Vector2.Distance(a, b) * 0.5f;
                Add(placements, KindGateLeaf, 0, gateLeafRight, map.GroundPoint(pose.Position + pose.Right * half), pose.Yaw, Vector3.one);
                Add(placements, KindGateLeaf, 1, gateLeafLeft, map.GroundPoint(pose.Position - pose.Right * half), pose.Yaw + 180f, Vector3.one);
                continue;
            }

            // 판을 두 기둥 땅높이를 잇는 기울기로 세웁니다(경사 따라 세우는 울타리). 판의 긴 축은 로컬 X입니다.
            Vector2 direction = b - a;
            float run = direction.magnitude;
            float heightA = map.SampleHeight(a);
            float heightB = map.SampleHeight(b);
            float yaw = Mathf.Atan2(-direction.y, direction.x) * Mathf.Rad2Deg;
            float tilt = Mathf.Atan2(heightB - heightA, run) * Mathf.Rad2Deg;
            Vector2 middle = (a + b) * 0.5f;
            float length = Mathf.Sqrt(run * run + (heightB - heightA) * (heightB - heightA));
            Add(
                placements,
                KindFencePanel,
                0,
                fencePanel,
                new Vector3(middle.x, (heightA + heightB) * 0.5f - fenceSink, middle.y),
                Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(0f, 0f, tilt),
                new Vector3(length / fencePanelLength, 1f, 1f));
        }

        for (int i = 0; i < count; i++)
        {
            // 정문 양 끝은 문짝 경첩 기둥이 대신합니다.
            if (i == gate || i == (gate + 1) % count)
            {
                continue;
            }

            float yaw = 90f * ((uint)GardenHash.Mix(stage, i) % 4u);
            Add(placements, KindFencePost, 0, fencePost, map.GroundPoint(posts[i], -0.05f), yaw, Vector3.one);
        }
    }

    // 교회와 실내 장식, 지하묘실과 장식을 놓고 그 자리를 점유합니다. 첫 묘실은 늘 lootCrypt입니다.
    // 풀은 놓은 프리팹의 바닥 콜라이더 아래만 지워, 건물·관·모닥불 바로 옆까지 풀이 자라게 합니다.
    private void PlaceBuildings(GardenMap map, GardenLayout.Settings layout, int seed, List<Placement> placements)
    {
        GardenLayout.Result result = map.Layout;
        Vector3 churchPosition = map.GroundPoint(result.Church.Position);
        Add(placements, KindChurch, 0, church, churchPosition, result.Church.Yaw, Vector3.one);
        Add(placements, KindChurchDecor, 0, churchDecor, churchPosition, result.Church.Yaw, Vector3.one);
        map.OccupyBoxes(result.Church, GardenBox.FromColliders(church, float.PositiveInfinity), BuildingMargin);
        map.ClearGrassUnder(result.Church, GardenBox.FromColliders(church, FloorHeight));

        int stage = GardenHash.Mix(seed, StageCrypt);
        int[] weights = new int[crypts.Length];
        for (int i = 0; i < crypts.Length; i++)
        {
            weights[i] = crypts[i].weight;
        }

        Rect doorRect = new(-cryptDoorClearance.x * 0.5f, layout.cryptRect.yMax, cryptDoorClearance.x, cryptDoorClearance.y);
        for (int i = 0; i < result.Crypts.Count; i++)
        {
            GardenPose crypt = result.Crypts[i];
            int variant = i == 0 ? -1 : GardenSampler.PickWeighted(weights, GardenHash.Mix(stage, i));
            CryptEntry entry = i == 0 || variant < 0 ? lootCrypt : crypts[variant];
            Vector3 position = map.GroundPoint(crypt.Position);
            Add(placements, KindCrypt, variant + 1, entry.prefab, position, crypt.Yaw, Vector3.one);
            map.ClearGrassUnder(crypt, GardenBox.FromColliders(entry.prefab, FloorHeight));
            map.OccupyRect(crypt, GardenLayout.Expand(layout.cryptRect, BuildingMargin));
            map.OccupyRect(crypt, doorRect);
            if (entry.decor != null && GardenHash.Unit(stage, i, 1) < entry.decorChance)
            {
                Add(placements, KindCryptDecor, variant + 1, entry.decor, position, crypt.Yaw, Vector3.one);
                List<GardenBox> decorFloor = GardenBox.FromColliders(entry.decor, FloorHeight);
                map.ClearGrassUnder(crypt, decorFloor);
                map.OccupyBoxes(crypt, decorFloor, BuildingMargin);
            }
        }
    }
}
