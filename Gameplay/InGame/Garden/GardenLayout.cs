using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 정원 배치에 쓰는 평면 자세입니다. Position은 월드 XZ, Yaw는 Y축 회전(도)이며 로컬 +Z가 정면입니다.
/// </summary>
public readonly struct GardenPose
{
    public readonly Vector2 Position;
    public readonly float Yaw;
    public readonly Vector2 Forward;
    public readonly Vector2 Right;

    public GardenPose(Vector2 position, float yaw)
    {
        Position = position;
        Yaw = yaw;
        float radians = yaw * Mathf.Deg2Rad;
        float sin = Mathf.Sin(radians);
        float cos = Mathf.Cos(radians);
        Forward = new Vector2(sin, cos);
        Right = new Vector2(cos, -sin);
    }

    public Quaternion Rotation => Quaternion.Euler(0f, Yaw, 0f);

    public Vector2 ToWorld(Vector2 local)
    {
        return Position + Right * local.x + Forward * local.y;
    }

    public Vector2 ToLocal(Vector2 world)
    {
        Vector2 offset = world - Position;
        return new Vector2(Vector2.Dot(offset, Right), Vector2.Dot(offset, Forward));
    }

    /// <summary>
    /// 로컬 사각형(x는 로컬 X, y는 로컬 Z) 바깥까지의 거리입니다. 사각형 안이면 0입니다.
    /// </summary>
    public float DistanceToRect(Rect localRect, Vector2 world)
    {
        Vector2 local = ToLocal(world);
        float dx = Mathf.Max(localRect.xMin - local.x, 0f, local.x - localRect.xMax);
        float dz = Mathf.Max(localRect.yMin - local.y, 0f, local.y - localRect.yMax);
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    public static float YawTowards(Vector2 from, Vector2 to)
    {
        Vector2 offset = to - from;
        return Mathf.Atan2(offset.x, offset.y) * Mathf.Rad2Deg;
    }
}

/// <summary>
/// 지형에 흙으로 칠할 길 하나입니다.
/// </summary>
public sealed class GardenPath
{
    public GardenPath(List<Vector2> points, float width, bool isRoad = false)
    {
        Points = points;
        Width = width;
        IsRoad = isRoad;
    }

    public List<Vector2> Points { get; }
    public float Width { get; }
    /// <summary>정문 밖으로 트럭이 들어온 찻길인지입니다. 찻길은 경사 상한 안으로 땅을 깎거나 메웁니다.</summary>
    public bool IsRoad { get; }
}

/// <summary>
/// 모든 컴퓨터에서 같은 값을 내는 정수 해시입니다. 고르기·버리기 같은 판정은 이 값이나 시드로 만든 System.Random으로 합니다.
/// </summary>
public static class GardenHash
{
    public static int Mix(int a, int b)
    {
        unchecked
        {
            int hash = a * 486187739 + b * 16777619;
            hash ^= hash >> 13;
            hash *= 1274126177;
            return hash ^ (hash >> 16);
        }
    }

    public static int Mix(int a, int b, int c)
    {
        return Mix(Mix(a, b), c);
    }

    public static int Mix(int a, int b, int c, int d)
    {
        return Mix(Mix(Mix(a, b), c), d);
    }

    /// <summary>
    /// 0 이상 1 미만의 값입니다. 24비트 정수를 2의 거듭제곱으로 나누므로 어느 컴퓨터에서나 같습니다.
    /// </summary>
    public static float Unit(int a, int b, int c)
    {
        return (Mix(a, b, c) & 0xFFFFFF) / 16777216f;
    }

    public static float Unit(int a, int b, int c, int d)
    {
        return (Mix(a, b, c, d) & 0xFFFFFF) / 16777216f;
    }
}

/// <summary>
/// 정원의 평면 배치를 시드로 계산합니다. 오브젝트를 만들지 않고 결과 데이터만 돌려주므로 같은 시드면 모든 컴퓨터에서 같은 결과가 나옵니다.
/// 울타리 → 정문 → 정문 거리 지도 → 저택 → 무덤 영역 → 교회·지하묘실 → 길 → 차가 온 길 순서로 정하고, 하나라도 못 놓으면 다음 시드로 다시 계산합니다.
/// 저택은 정문 기준 한쪽 편, 무덤 영역은 저택에서 떨어진 곳, 교회는 무덤 영역 안에서 각각 정문에서 걸어간 거리가 가장 먼 자리를 고릅니다.
/// </summary>
public static class GardenLayout
{
    [Serializable]
    public sealed class Settings
    {
        [Header("울타리")]
        [Tooltip("울타리 안 넓이(m²)입니다. 모서리를 자르거나 파낸 뒤에도 이 넓이에 맞춥니다.")]
        public float fenceArea = 8000f;
        [Tooltip("넓이를 판마다 흔들 비율입니다.")]
        [Range(0f, 0.5f)] public float fenceAreaJitter = 0.1f;
        [Tooltip("바탕 직사각형의 긴 변/짧은 변 비율 범위입니다.")]
        public Vector2 fenceAspectRange = new(1.15f, 1.6f);
        [Tooltip("바탕 직사각형 그대로·모서리 하나 비스듬히 자름·모서리 하나 파냄(L자)·모서리 둘 비스듬히 자름이 뽑힐 비중입니다.")]
        public int[] fenceShapeWeights = { 2, 3, 3, 2 };
        [Tooltip("비스듬히 잘라낼 길이 범위(짧은 변 대비)입니다.")]
        public Vector2 fenceChamferRange = new(0.15f, 0.3f);
        [Tooltip("L자로 파낼 크기 범위(각 변 대비)입니다. 0.4를 넘으면 가운데에서 둘레가 다 보이지 않을 수 있습니다.")]
        public Vector2 fenceNotchRange = new(0.25f, 0.4f);
        [Tooltip("꼭짓점마다 흔들 최대 거리(m)입니다. 모서리가 직각에서 몇 도씩 벗어나게 합니다.")]
        public float fenceVertexJitter = 1f;
        [Tooltip("울타리 한 변의 최소 길이(m)입니다.")]
        public float fenceMinEdge = 12f;
        [Tooltip("조건에 맞는 울타리를 찾을 때까지 다시 뽑는 횟수입니다.")]
        [Min(1)] public int fenceTries = 20;
        [Tooltip("울타리 중심을 벽 중심에서 흔들 수 있는 거리(m)입니다.")]
        public float fenceCenterJitter = 8f;
        [Tooltip("울타리와 투명 벽 사이에 남겨 둘 숲 띠의 최소 폭(m)입니다.")]
        public float forestBand = 12f;
        [Tooltip("울타리 판 한 칸의 길이(m)입니다. 변마다 이 길이에 가장 가까운 같은 간격으로 나눠 꼭짓점에 기둥이 서게 합니다.")]
        public float panelLength = 3f;

        [Header("정문")]
        [Tooltip("정문에서 바깥쪽으로 벽까지 남아야 하는 거리(m)입니다. 트럭과 내릴 자리가 여기에 들어갑니다.")]
        public float gateClearance = 21f;

        [Header("정문에서 먼 정도")]
        [Tooltip("저택 가운데가 있어야 하는 최소 깊이입니다. 깊이는 울타리 안에서 정문부터 걸어간 거리를 가장 먼 곳 대비 0~1로 잰 값입니다. " +
                 "저택·무덤 영역·교회는 후보 가운데 가장 깊은 자리를 고르고, 그 자리가 이 값보다 얕으면 다음 시드로 다시 계산합니다.")]
        [Range(0f, 1f)] public float mansionMinDepth = 0.45f;
        [Tooltip("무덤 영역 가운데가 있어야 하는 최소 깊이입니다. 묘비는 이보다 앞쪽까지 퍼질 수 있습니다.")]
        [Range(0f, 1f)] public float graveMinDepth = 0.35f;
        [Tooltip("교회 가운데가 있어야 하는 최소 깊이입니다.")]
        [Range(0f, 1f)] public float churchMinDepth = 0.45f;

        [Header("저택")]
        [Tooltip("저택 외관의 바닥 크기(m)입니다. 기준점은 바닥 가운데입니다.")]
        public Vector2 mansionSize = new(34.4f, 29f);
        [Tooltip("저택 외관 둘레에 더할 여유(m)입니다.")]
        public float mansionMargin = 3f;
        [Tooltip("여유를 더한 저택 외관이 울타리 안쪽으로 떨어져야 하는 거리(m)입니다.")]
        public float mansionFenceDistance = 6f;
        [Tooltip("저택 정면이 정문 쪽 담장을 바로 보는 방향에서 벗어날 수 있는 각도(도)입니다.")]
        public float mansionFacingRange = 10f;
        [Tooltip("저택 기준점에서 정면으로 현관 계단 끝(길이 닿는 곳)까지의 거리(m)입니다.")]
        public float mansionPorchDistance = 14.8f;
        [Tooltip("현관 앞에서 길이 곧게 들어오는 거리(m)입니다.")]
        public float mansionApproachDistance = 3f;

        [Header("무덤 영역")]
        [Tooltip("무덤 영역 지름 범위(m)입니다. 공간이 안 나면 작은 쪽으로 줄여 다시 찾습니다.")]
        public Vector2 graveDiameter = new(35f, 50f);
        [Tooltip("무덤 영역 둘레 물결 세기의 상한(반지름 비율)입니다.")]
        public float graveWaveAmplitude = 0.1f;
        [Tooltip("무덤 영역이 울타리 안쪽으로 떨어져야 하는 거리(m)입니다.")]
        public float graveFenceDistance = 3f;
        [Tooltip("무덤 영역이 저택 외관에서 떨어져야 하는 거리(m)입니다.")]
        public float graveMansionDistance = 8f;

        [Header("교회·지하묘실")]
        [Tooltip("교회의 로컬 바닥 사각형(m)입니다. x는 로컬 X, y는 로컬 Z이며 기준점은 정문입니다.")]
        public Rect churchRect = new(-5.6f, -17.85f, 11.2f, 19.1f);
        [Tooltip("교회가 무덤 영역 안쪽으로 들어와야 하는 여유(m)입니다.")]
        public float churchMargin = 2f;
        [Tooltip("교회 정면이 정문 쪽 담장을 바로 보는 방향에서 벗어날 수 있는 각도(도)입니다.")]
        public float churchFacingRange = 10f;
        [Tooltip("교회 정문 앞에서 길이 곧게 들어오는 거리(m)입니다.")]
        public float churchApproachDistance = 8f;
        [Tooltip("지하묘실 개수 범위입니다.")]
        public Vector2Int cryptCount = new(2, 4);
        [Tooltip("지하묘실의 로컬 바닥 사각형(m)입니다. 두 종류 중 큰 쪽에 맞춥니다.")]
        public Rect cryptRect = new(-1.55f, -1.7f, 3.1f, 3.5f);
        [Tooltip("지하묘실을 무덤 영역 둘레에서 안쪽으로 들일 거리(m)입니다.")]
        public float cryptInset = 3f;
        [Tooltip("지하묘실 정면이 무덤 영역 가운데 방향에서 벗어날 수 있는 각도(도)입니다.")]
        public float cryptFacingRange = 30f;

        [Header("길")]
        [Tooltip("정문과 저택을 잇는 큰 길의 폭(m)입니다.")]
        public float mainPathWidth = 3f;
        [Tooltip("교회·지하묘실로 갈라지는 곁길의 폭(m)입니다.")]
        public float branchPathWidth = 2.2f;
        [Tooltip("길이 구불거리는 노이즈의 주기(칸, 1칸=1m)입니다.")]
        [Min(2)] public int pathNoisePeriod = 8;
        [Tooltip("노이즈가 한 칸 비용에 더하는 최대값입니다. 기본 이동 비용은 가로세로 10, 대각 14입니다.")]
        [Min(0)] public int pathNoiseCost = 12;
        [Tooltip("무덤 영역 안을 지나는 비용 배율입니다. 큰 길이 무덤 사이를 가로지르지 않게 합니다.")]
        [Min(1)] public int graveCostMultiplier = 3;
        [Tooltip("정원 길을 찾을 때 기준 경사(도)입니다. 이 경사에서 한 걸음 비용이 평지의 2배이고 더 가파르면 경사의 제곱으로 늘어, 가파른 둔덕은 돌아갑니다.")]
        public float pathMaxSlope = 8f;
        [Tooltip("길이 울타리 안쪽으로 떨어져야 하는 거리(m)입니다.")]
        public float pathFenceDistance = 2f;
        [Tooltip("길 가장자리가 건물에서 떨어져야 하는 거리(m)입니다. 흙 가장자리 흔들림까지 덮습니다.")]
        public float pathBuildingClearance = 1f;

        [Header("차가 온 길")]
        [Tooltip("정문 밖에서 지형 끝까지 이어지는 흙길의 폭(m)입니다.")]
        public float roadWidth = 4f;
        [Tooltip("정문에서 바깥으로 곧게 내는 거리(m)입니다. 트럭이 이 위에 정문을 보고 섭니다.")]
        public float roadStraight = 20f;
        [Tooltip("곧은 구간 뒤 길이 향할 방향을 정문 바깥 방향에서 흔드는 최대 각도(도)입니다.")]
        public float roadTurnRange = 40f;
        [Tooltip("길이 굽이치는 노이즈의 주기(칸, 1칸=1m)입니다. 정원 길보다 길게 두어 크게 굽이칩니다.")]
        [Min(2)] public int roadNoisePeriod = 16;
        [Tooltip("길이 울타리 바깥으로 떨어져야 하는 거리(m)입니다.")]
        public float roadFenceGap = 3f;
        [Tooltip("찻길이 넘지 않을 경사(도)입니다. 길을 찾을 때 이 경사를 정원 길과 같은 방식의 기준 경사로 쓰고, 그래도 더 가파른 곳은 땅을 깎거나 메워 이 경사 안에서 오르내리게 합니다.")]
        public float roadMaxSlope = 6f;

        [Header("재시도")]
        [Tooltip("배치가 안 맞을 때 시드를 섞어 다시 계산하는 횟수의 상한입니다. 시도 한 번의 성공률이 약 30%라 40번이면 모두 실패할 확률이 백만 분의 1 수준입니다.")]
        [Min(1)] public int maxAttempts = 40;
        [Tooltip("한 번의 계산에서 건물 하나의 자리를 찾는 시도 횟수입니다.")]
        [Min(1)] public int placementTries = 160;
    }

    public sealed class Result
    {
        public int Seed;
        public int Attempts;
        public bool Success;
        public string FailReason;
        public GardenShape Fence;
        /// <summary>울타리 기둥 자리입니다. 변마다 같은 간격으로 나눠 꼭짓점에도 기둥이 섭니다.</summary>
        public readonly List<Vector2> FencePosts = new();
        /// <summary>FencePosts와 같은 순서로, 그 기둥이 다각형 꼭짓점인지입니다.</summary>
        public readonly List<bool> FenceCorners = new();
        /// <summary>정문이 들어간 판 번호입니다. 기둥 GateIndex와 GateIndex+1 사이입니다.</summary>
        public int GateIndex = -1;
        /// <summary>정문 자세입니다. 정면(Forward)이 울타리 바깥 방향입니다.</summary>
        public GardenPose Gate;
        /// <summary>울타리 안에서 정문부터 걸어간 거리를 가장 먼 곳 대비 0~1로 담은 지도입니다.</summary>
        public GardenDepth GateDepth;
        public GardenPose Mansion;
        /// <summary>현관 계단 끝입니다. 큰 길이 여기서 끝납니다.</summary>
        public Vector2 MansionPorch;
        /// <summary>현관 앞에서 길이 곧게 들어오기 시작하는 곳입니다.</summary>
        public Vector2 MansionApproach;
        public GardenShape Grave;
        public GardenPose Church;
        /// <summary>교회 정문 바로 앞입니다. 곁길이 여기서 끝납니다.</summary>
        public Vector2 ChurchDoor;
        /// <summary>교회 정문 앞에서 곁길이 곧게 들어오기 시작하는 곳입니다.</summary>
        public Vector2 ChurchApproach;
        public readonly List<GardenPose> Crypts = new();
        public readonly List<GardenPath> Paths = new();
    }

    private const int GraveOutlineCount = 128;
    private const int FenceShapeChamfer = 1;
    private const int FenceShapeNotch = 2;
    private const int FenceShapeTwoChamfers = 3;
    // 정문은 가장 긴 변 대비 이 비율 이상인 변(대지의 긴 면)에 둡니다.
    private const float GateEdgeRatio = 0.6f;
    // 곁길이 끝나는 문 바로 앞 점이 건물 바닥 끝에서 떨어진 거리(m)입니다.
    private const float DoorStep = 0.3f;
    // 길 찾기 격자 한 칸(m)입니다.
    private const float PathCell = 1f;
    private static readonly int[] GraveFrequencies = { 2, 3 };

    /// <summary>
    /// 배치를 계산합니다. 못 맞추면 seed와 시도 횟수를 섞은 시드로 다시 계산하고, 끝내 못 맞추면 Success가 false인 마지막 결과를 돌려줍니다.
    /// System.Random은 이웃한 시드끼리 첫 난수들이 줄지어 비슷하게 나와 seed + 시도로 재시도하면 같은 실패를 되풀이하므로, 시도마다 해시로 섞습니다.
    /// wallRect는 투명 벽 안쪽 사각형, terrainRect는 지형 전체 사각형(월드 XZ)입니다. 차가 온 길은 지형 끝까지 냅니다.
    /// ground는 건물까지 놓은 결과를 받아 다지기 전 땅 높이를 돌려주며, 길은 이 땅의 경사를 보고 찾습니다.
    /// </summary>
    public static Result Build(Settings settings, Rect wallRect, Rect terrainRect, int seed, Func<Result, Func<Vector2, float>> ground)
    {
        Result result = null;
        for (int attempt = 0; attempt < settings.maxAttempts; attempt++)
        {
            result = BuildOnce(settings, wallRect, terrainRect, GardenHash.Mix(seed, attempt), ground);
            result.Attempts = attempt + 1;
            if (result.Success)
            {
                break;
            }
        }

        return result;
    }

    public static Rect MansionRect(Settings settings, float margin)
    {
        Vector2 size = settings.mansionSize + Vector2.one * (margin * 2f);
        return new Rect(-size.x * 0.5f, -size.y * 0.5f, size.x, size.y);
    }

    /// <summary>
    /// 지하묘실 곁길이 길 찾기를 시작하는 묘실 정면 앞 점입니다. 길 찾기가 묘실 둘레를 막는 폭(곁길 반폭 + 건물 여유) 바로 바깥 첫 칸입니다.
    /// </summary>
    public static Vector2 CryptApproach(Settings settings, GardenPose crypt)
    {
        float blocked = settings.branchPathWidth * 0.5f + settings.pathBuildingClearance;
        return crypt.ToWorld(new Vector2(0f, settings.cryptRect.yMax + blocked + PathCell));
    }

    /// <summary>
    /// 지하묘실 문 바로 앞 점입니다. 곁길이 여기서 끝납니다.
    /// </summary>
    public static Vector2 CryptDoor(Settings settings, GardenPose crypt)
    {
        return crypt.ToWorld(new Vector2(0f, settings.cryptRect.yMax + DoorStep));
    }

    public static Rect Expand(Rect rect, float amount)
    {
        return Rect.MinMaxRect(rect.xMin - amount, rect.yMin - amount, rect.xMax + amount, rect.yMax + amount);
    }

    private static Result BuildOnce(Settings settings, Rect wallRect, Rect terrainRect, int seed, Func<Result, Func<Vector2, float>> ground)
    {
        Result result = new() { Seed = seed };
        System.Random random = new(seed);

        if (!TryPlaceFence(settings, wallRect, random, result))
        {
            return Fail(result, "울타리가 조건에 맞지 않음");
        }

        if (!TryPlaceGate(settings, wallRect, random, result))
        {
            return Fail(result, "트럭을 둘 정문 자리가 없음");
        }

        result.GateDepth = GardenPaths.BuildGateDepth(settings, result);
        if (result.GateDepth == null)
        {
            return Fail(result, "정문 안쪽에서 걸어갈 수 없음");
        }

        if (!TryPlaceMansion(settings, random, result))
        {
            return Fail(result, "저택 자리가 없음");
        }

        if (!TryPlaceGrave(settings, random, result))
        {
            return Fail(result, "무덤 영역 자리가 없음");
        }

        if (!TryPlaceChurch(settings, random, result))
        {
            return Fail(result, "교회 자리가 없음");
        }

        if (!TryPlaceCrypts(settings, random, result))
        {
            return Fail(result, "지하묘실 자리가 없음");
        }

        // 길은 땅 경사를 보고 찾으므로, 건물까지 놓은 이 배치로 다지기 전 땅 높이를 먼저 만듭니다.
        Func<Vector2, float> groundAt = ground(result);
        if (!GardenPaths.TryBuild(settings, result, groundAt))
        {
            return Fail(result, "길을 이을 수 없음");
        }

        float roadTurn = Range(random, -settings.roadTurnRange, settings.roadTurnRange);
        if (!GardenPaths.TryBuildRoad(settings, result, terrainRect, roadTurn, groundAt))
        {
            return Fail(result, "차가 온 길을 지형 끝까지 낼 수 없음");
        }

        result.Success = true;
        return result;
    }

    private static Result Fail(Result result, string reason)
    {
        result.FailReason = reason;
        return result;
    }

    private static float Range(System.Random random, float min, float max)
    {
        return min + (float)random.NextDouble() * (max - min);
    }

    // 사람이 세운 담장처럼 직사각형에서 시작해 모서리를 비스듬히 자르거나 L자로 파내고, 넓이를 목표에 맞춘 뒤 돌려 놓습니다.
    // 꼭짓점을 조금씩 흔들어 모서리가 직각에서 몇 도씩 벗어나게 합니다.
    private static bool TryPlaceFence(Settings settings, Rect wallRect, System.Random random, Result result)
    {
        Rect inner = Expand(wallRect, -settings.forestBand);
        for (int attempt = 0; attempt < settings.fenceTries; attempt++)
        {
            float area = settings.fenceArea * (1f + Range(random, -settings.fenceAreaJitter, settings.fenceAreaJitter));
            float aspect = Range(random, settings.fenceAspectRange.x, settings.fenceAspectRange.y);
            float length = Mathf.Sqrt(area * aspect);
            float width = area / length;
            // 로컬 +X가 긴 변 방향이고, 가운데에서 볼 때 반시계 순서입니다.
            List<Vector2> local = new()
            {
                new Vector2(-length * 0.5f, -width * 0.5f),
                new Vector2(length * 0.5f, -width * 0.5f),
                new Vector2(length * 0.5f, width * 0.5f),
                new Vector2(-length * 0.5f, width * 0.5f)
            };
            int corner = random.Next(4);
            switch (GardenSampler.PickWeighted(settings.fenceShapeWeights, random.Next()))
            {
                case FenceShapeChamfer:
                    CutCorner(local, corner, width * Range(random, settings.fenceChamferRange.x, settings.fenceChamferRange.y));
                    break;
                case FenceShapeNotch:
                    NotchCorner(
                        local,
                        corner,
                        length * Range(random, settings.fenceNotchRange.x, settings.fenceNotchRange.y),
                        width * Range(random, settings.fenceNotchRange.x, settings.fenceNotchRange.y));
                    break;
                case FenceShapeTwoChamfers:
                    int other = (corner + 1 + random.Next(3)) % 4;
                    // 뒤 번호 모서리부터 잘라야 앞 번호가 밀리지 않습니다.
                    CutCorner(local, Mathf.Max(corner, other), width * Range(random, settings.fenceChamferRange.x, settings.fenceChamferRange.y));
                    CutCorner(local, Mathf.Min(corner, other), width * Range(random, settings.fenceChamferRange.x, settings.fenceChamferRange.y));
                    break;
            }

            float scale = Mathf.Sqrt(area / GardenShape.Area(local));
            float rotation = Range(random, 0f, Mathf.PI * 2f);
            float cos = Mathf.Cos(rotation);
            float sin = Mathf.Sin(rotation);
            Vector2 center = wallRect.center + new Vector2(
                Range(random, -settings.fenceCenterJitter, settings.fenceCenterJitter),
                Range(random, -settings.fenceCenterJitter, settings.fenceCenterJitter));
            List<Vector2> vertices = new(local.Count);
            foreach (Vector2 point in local)
            {
                Vector2 shifted = point * scale + new Vector2(
                    Range(random, -settings.fenceVertexJitter, settings.fenceVertexJitter),
                    Range(random, -settings.fenceVertexJitter, settings.fenceVertexJitter));
                vertices.Add(center + new Vector2(shifted.x * cos - shifted.y * sin, shifted.x * sin + shifted.y * cos));
            }

            if (!IsFenceShapeValid(settings, vertices, inner))
            {
                continue;
            }

            result.Fence = GardenShape.Polygon(center, vertices, rotation, length * scale * 0.5f, width * scale * 0.5f);
            CreatePosts(settings, vertices, result);
            return true;
        }

        return false;
    }

    // 모서리 꼭짓점을 양옆 변을 따라 cut(m)씩 들어간 두 점으로 바꿉니다.
    private static void CutCorner(List<Vector2> points, int index, float cut)
    {
        int count = points.Count;
        Vector2 corner = points[index];
        Vector2 previous = points[(index + count - 1) % count];
        Vector2 next = points[(index + 1) % count];
        points[index] = corner + (previous - corner).normalized * cut;
        points.Insert(index + 1, corner + (next - corner).normalized * cut);
    }

    // 직사각형 모서리에서 긴 변 방향 along(m), 짧은 변 방향 across(m) 크기의 직사각형을 파내 L자로 만듭니다.
    private static void NotchCorner(List<Vector2> points, int index, float along, float across)
    {
        int count = points.Count;
        Vector2 corner = points[index];
        Vector2 toPrevious = (points[(index + count - 1) % count] - corner).normalized;
        Vector2 toNext = (points[(index + 1) % count] - corner).normalized;
        float previousCut = Mathf.Abs(toPrevious.x) > 0.5f ? along : across;
        float nextCut = Mathf.Abs(toNext.x) > 0.5f ? along : across;
        points[index] = corner + toPrevious * previousCut;
        points.Insert(index + 1, corner + toPrevious * previousCut + toNext * nextCut);
        points.Insert(index + 2, corner + toNext * nextCut);
    }

    private static bool IsFenceShapeValid(Settings settings, List<Vector2> vertices, Rect inner)
    {
        int count = vertices.Count;
        for (int i = 0; i < count; i++)
        {
            if (!inner.Contains(vertices[i]) || Vector2.Distance(vertices[i], vertices[(i + 1) % count]) < settings.fenceMinEdge)
            {
                return false;
            }
        }

        return true;
    }

    private static void CreatePosts(Settings settings, List<Vector2> vertices, Result result)
    {
        result.FencePosts.Clear();
        result.FenceCorners.Clear();
        for (int i = 0; i < vertices.Count; i++)
        {
            Vector2 start = vertices[i];
            Vector2 end = vertices[(i + 1) % vertices.Count];
            int panels = Mathf.Max(1, Mathf.RoundToInt(Vector2.Distance(start, end) / settings.panelLength));
            for (int k = 0; k < panels; k++)
            {
                result.FencePosts.Add(Vector2.Lerp(start, end, (float)k / panels));
                result.FenceCorners.Add(k == 0);
            }
        }
    }

    // 꼭짓점에 붙은 판에는 정문을 두지 않습니다. 대지의 긴 면(가장 긴 변 대비 GateEdgeRatio 이상인 변)을 먼저 보고, 없으면 모든 변을 봅니다.
    // 변마다 가운데 판을 우선 후보로 삼고, 그것이 모두 안 되면 꼭짓점에 붙지 않은 다른 판을 봅니다.
    private static bool TryPlaceGate(Settings settings, Rect wallRect, System.Random random, Result result)
    {
        List<Vector2> posts = result.FencePosts;
        List<bool> corners = result.FenceCorners;
        int count = posts.Count;
        List<(int start, int end, float length)> edges = new();
        float longest = 0f;
        int edgeStart = 0;
        for (int i = 1; i <= count; i++)
        {
            if (i < count && !corners[i])
            {
                continue;
            }

            float length = Vector2.Distance(posts[edgeStart], posts[i % count]);
            edges.Add((edgeStart, i, length));
            longest = Mathf.Max(longest, length);
            edgeStart = i;
        }

        List<int> candidates = GateCandidates(settings, wallRect, result, edges, longest * GateEdgeRatio);
        if (candidates.Count == 0)
        {
            candidates = GateCandidates(settings, wallRect, result, edges, 0f);
        }

        if (candidates.Count == 0)
        {
            return false;
        }

        int gate = candidates[random.Next(candidates.Count)];
        Vector2 a = posts[gate];
        Vector2 b = posts[(gate + 1) % count];
        Vector2 tangent = (b - a).normalized;
        Vector2 outward = new(tangent.y, -tangent.x);
        result.GateIndex = gate;
        result.Gate = new GardenPose((a + b) * 0.5f, Mathf.Atan2(outward.x, outward.y) * Mathf.Rad2Deg);
        return true;
    }

    private static List<int> GateCandidates(
        Settings settings,
        Rect wallRect,
        Result result,
        List<(int start, int end, float length)> edges,
        float minLength)
    {
        List<int> middles = new();
        List<int> others = new();
        foreach ((int start, int end, float length) in edges)
        {
            int panels = end - start;
            if (panels < 3 || length < minLength)
            {
                continue;
            }

            int middle = start + panels / 2;
            if (IsGateClear(settings, wallRect, result, middle))
            {
                middles.Add(middle);
            }

            for (int panel = start + 1; panel < end - 1; panel++)
            {
                if (panel != middle && IsGateClear(settings, wallRect, result, panel))
                {
                    others.Add(panel);
                }
            }
        }

        return middles.Count > 0 ? middles : others;
    }

    private static bool IsGateClear(Settings settings, Rect wallRect, Result result, int panel)
    {
        List<Vector2> posts = result.FencePosts;
        Vector2 a = posts[panel];
        Vector2 b = posts[(panel + 1) % posts.Count];
        Vector2 middle = (a + b) * 0.5f;
        Vector2 tangent = (b - a).normalized;
        Vector2 outward = new(tangent.y, -tangent.x);
        if (DistanceToRectExit(middle, outward, wallRect) < settings.gateClearance)
        {
            return false;
        }

        for (float distance = 2f; distance <= settings.gateClearance - 2f; distance += 2f)
        {
            if (result.Fence.Contains(middle + outward * distance))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 사각형 안의 origin에서 direction으로 나아가 사각형 둘레에 닿는 거리입니다.
    /// </summary>
    public static float DistanceToRectExit(Vector2 origin, Vector2 direction, Rect rect)
    {
        float tx = direction.x > 0.0001f ? (rect.xMax - origin.x) / direction.x :
            direction.x < -0.0001f ? (rect.xMin - origin.x) / direction.x : float.MaxValue;
        float tz = direction.y > 0.0001f ? (rect.yMax - origin.y) / direction.y :
            direction.y < -0.0001f ? (rect.yMin - origin.y) / direction.y : float.MaxValue;
        return Mathf.Min(tx, tz);
    }

    private static Vector2 RandomPointIn(GardenShape shape, System.Random random)
    {
        Rect bounds = shape.Bounds;
        for (int i = 0; i < 64; i++)
        {
            Vector2 point = new(Range(random, bounds.xMin, bounds.xMax), Range(random, bounds.yMin, bounds.yMax));
            if (shape.Contains(point))
            {
                return point;
            }
        }

        return shape.Center;
    }

    /// <summary>
    /// 자세를 둔 로컬 사각형의 둘레를 2m 간격으로 짚어, 모든 점이 둘레 안쪽으로 inside(m) 이상 들어와 있는지 봅니다.
    /// </summary>
    private static bool IsRectInside(GardenShape shape, GardenPose pose, Rect rect, float inside)
    {
        foreach (Vector2 local in RectEdgePoints(rect, 2f))
        {
            if (!shape.IsInsideBy(pose.ToWorld(local), inside))
            {
                return false;
            }
        }

        return true;
    }

    public static IEnumerable<Vector2> RectEdgePoints(Rect rect, float spacing)
    {
        int countX = Mathf.Max(1, Mathf.CeilToInt(rect.width / spacing));
        int countZ = Mathf.Max(1, Mathf.CeilToInt(rect.height / spacing));
        for (int i = 0; i < countX; i++)
        {
            float x = Mathf.Lerp(rect.xMin, rect.xMax, (float)i / countX);
            yield return new Vector2(x, rect.yMin);
            yield return new Vector2(rect.xMax - (x - rect.xMin), rect.yMax);
        }

        for (int i = 0; i < countZ; i++)
        {
            float z = Mathf.Lerp(rect.yMin, rect.yMax, (float)i / countZ);
            yield return new Vector2(rect.xMax, z);
            yield return new Vector2(rect.xMin, rect.yMax - (z - rect.yMin));
        }
    }

    // 정문 기준 무작위로 고른 한쪽 편에서 들어가는 후보 가운데 가장 깊은 자리를 고릅니다. 정면은 정문 쪽 담장을 보게 해 담장과 나란히 섭니다.
    private static bool TryPlaceMansion(Settings settings, System.Random random, Result result)
    {
        Rect rect = MansionRect(settings, settings.mansionMargin);
        float side = random.Next(2) == 0 ? -1f : 1f;
        float bestDepth = -1f;
        for (int i = 0; i < settings.placementTries; i++)
        {
            Vector2 center = RandomPointIn(result.Fence, random);
            float yaw = result.Gate.Yaw + Range(random, -settings.mansionFacingRange, settings.mansionFacingRange);
            float depth = result.GateDepth.Sample(center);
            if (depth <= bestDepth || Vector2.Dot(center - result.Gate.Position, result.Gate.Right) * side <= 0f)
            {
                continue;
            }

            GardenPose pose = new(center, yaw);
            Vector2 porch = pose.ToWorld(new Vector2(0f, settings.mansionPorchDistance));
            Vector2 approach = porch + pose.Forward * settings.mansionApproachDistance;
            if (!result.Fence.IsInsideBy(approach, settings.pathFenceDistance + 1f) ||
                !IsRectInside(result.Fence, pose, rect, settings.mansionFenceDistance))
            {
                continue;
            }

            bestDepth = depth;
            result.Mansion = pose;
            result.MansionPorch = porch;
            result.MansionApproach = approach;
        }

        return bestDepth >= settings.mansionMinDepth;
    }

    // 저택에서 떨어진 후보 가운데 가장 깊은 자리를 고릅니다. 저택이 한쪽 깊은 곳을 차지하므로 대개 반대편 깊은 곳에 섭니다.
    // 자리가 없으면 지름을 줄여 다시 찾습니다.
    private static bool TryPlaceGrave(Settings settings, System.Random random, Result result)
    {
        Rect mansionRect = MansionRect(settings, 0f);
        float diameter = Range(random, settings.graveDiameter.x, settings.graveDiameter.y);
        for (int shrink = 0; shrink < 3; shrink++)
        {
            float bestDepth = -1f;
            for (int i = 0; i < settings.placementTries; i++)
            {
                Vector2 center = RandomPointIn(result.Fence, random);
                float depth = result.GateDepth.Sample(center);
                if (depth <= bestDepth)
                {
                    continue;
                }

                float radius = diameter * 0.5f;
                float stretch = Range(random, 0.85f, 1.15f);
                float[] amplitudes = new float[GraveFrequencies.Length];
                float[] phases = new float[GraveFrequencies.Length];
                for (int k = 0; k < amplitudes.Length; k++)
                {
                    amplitudes[k] = Range(random, 0f, settings.graveWaveAmplitude * 0.5f);
                    phases[k] = Range(random, 0f, Mathf.PI * 2f);
                }

                GardenShape grave = GardenShape.Wavy(
                    center,
                    radius * stretch,
                    radius / stretch,
                    Range(random, 0f, Mathf.PI * 2f),
                    GraveFrequencies,
                    amplitudes,
                    phases,
                    GraveOutlineCount);
                if (IsGraveClear(settings, result, grave, mansionRect))
                {
                    bestDepth = depth;
                    result.Grave = grave;
                }
            }

            if (bestDepth >= settings.graveMinDepth)
            {
                return true;
            }

            diameter = Mathf.Lerp(diameter, settings.graveDiameter.x, 0.5f + shrink * 0.25f);
        }

        return false;
    }

    private static bool IsGraveClear(Settings settings, Result result, GardenShape grave, Rect mansionRect)
    {
        IReadOnlyList<Vector2> outline = grave.Outline;
        for (int i = 0; i < outline.Count; i += 2)
        {
            Vector2 point = outline[i];
            if (result.Mansion.DistanceToRect(mansionRect, point) < settings.graveMansionDistance ||
                !result.Fence.IsInsideBy(point, settings.graveFenceDistance))
            {
                return false;
            }
        }

        return !grave.Contains(result.MansionApproach);
    }

    // 무덤 영역 안 후보 가운데 가장 깊은 자리를 고릅니다. 정면은 정문 쪽 담장을 봅니다.
    private static bool TryPlaceChurch(Settings settings, System.Random random, Result result)
    {
        Rect rect = Expand(settings.churchRect, settings.churchMargin);
        Rect mansionRect = MansionRect(settings, settings.mansionMargin);
        Vector2 localCenter = settings.churchRect.center;
        float bestDepth = -1f;
        for (int i = 0; i < settings.placementTries; i++)
        {
            Vector2 center = RandomPointIn(result.Grave, random);
            float yaw = result.Gate.Yaw + Range(random, -settings.churchFacingRange, settings.churchFacingRange);
            float depth = result.GateDepth.Sample(center);
            if (depth <= bestDepth)
            {
                continue;
            }

            GardenPose facing = new(center, yaw);
            GardenPose pose = new(center - (facing.Right * localCenter.x + facing.Forward * localCenter.y), yaw);
            Vector2 door = pose.ToWorld(new Vector2(0f, settings.churchRect.yMax + DoorStep));
            Vector2 approach = door + pose.Forward * settings.churchApproachDistance;
            if (!IsRectInside(result.Grave, pose, rect, 0f) ||
                !result.Fence.IsInsideBy(approach, settings.pathFenceDistance + 1f) ||
                result.Mansion.DistanceToRect(mansionRect, approach) <= 0f)
            {
                continue;
            }

            bestDepth = depth;
            result.Church = pose;
            result.ChurchDoor = door;
            result.ChurchApproach = approach;
        }

        return bestDepth >= settings.churchMinDepth;
    }

    private static bool TryPlaceCrypts(Settings settings, System.Random random, Result result)
    {
        int count = random.Next(settings.cryptCount.x, settings.cryptCount.y + 1);
        float minimumGap = Mathf.PI * 2f / (1.5f * count);
        Rect churchRect = Expand(settings.churchRect, settings.churchMargin);
        Rect rect = Expand(settings.cryptRect, 0.5f);
        List<float> angles = new();
        for (int i = 0; i < settings.placementTries && result.Crypts.Count < count; i++)
        {
            float theta = Range(random, 0f, Mathf.PI * 2f);
            bool isTooClose = false;
            foreach (float angle in angles)
            {
                if (Mathf.Abs(Mathf.DeltaAngle(theta * Mathf.Rad2Deg, angle * Mathf.Rad2Deg)) * Mathf.Deg2Rad < minimumGap)
                {
                    isTooClose = true;
                    break;
                }
            }

            if (isTooClose)
            {
                continue;
            }

            float radius = result.Grave.Radius(theta) - settings.cryptInset - settings.cryptRect.height * 0.5f;
            Vector2 position = result.Grave.Center + new Vector2(Mathf.Cos(theta), Mathf.Sin(theta)) * radius;
            float yaw = GardenPose.YawTowards(position, result.Grave.Center) +
                        Range(random, -settings.cryptFacingRange, settings.cryptFacingRange);
            GardenPose pose = new(position, yaw);
            Vector2 approach = CryptApproach(settings, pose);
            if (!IsRectInside(result.Grave, pose, rect, 0f) ||
                !result.Grave.Contains(approach) ||
                IsRectNear(pose, rect, result.Church, churchRect, 1.5f) ||
                result.Church.DistanceToRect(churchRect, approach) <= 0f ||
                BlocksChurchApproach(settings, result, pose))
            {
                continue;
            }

            angles.Add(theta);
            result.Crypts.Add(pose);
        }

        return result.Crypts.Count >= settings.cryptCount.x;
    }

    // 교회 정문에서 곧은 진입 구간 끝까지 1m마다 짚어, 지하묘실이 곁길 폭과 여유 안에 들어오는지 봅니다.
    private static bool BlocksChurchApproach(Settings settings, Result result, GardenPose crypt)
    {
        float corridor = settings.branchPathWidth * 0.5f + settings.pathBuildingClearance + 0.5f;
        int steps = Mathf.CeilToInt(settings.churchApproachDistance);
        for (int s = 0; s <= steps; s++)
        {
            Vector2 point = Vector2.Lerp(result.ChurchDoor, result.ChurchApproach, (float)s / steps);
            if (crypt.DistanceToRect(settings.cryptRect, point) < corridor)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsRectNear(GardenPose pose, Rect rect, GardenPose other, Rect otherRect, float distance)
    {
        foreach (Vector2 local in RectEdgePoints(rect, 1f))
        {
            if (other.DistanceToRect(otherRect, pose.ToWorld(local)) < distance)
            {
                return true;
            }
        }

        return pose.DistanceToRect(rect, other.Position) < distance;
    }
}
