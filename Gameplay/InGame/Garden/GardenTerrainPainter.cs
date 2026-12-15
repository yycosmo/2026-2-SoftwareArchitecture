using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 정원 지형의 높이·흙 칠·지형 풀·벽 밖 지형 나무를 만듭니다.
/// 높이는 바닥 격자(GardenMap)에 먼저 계산해 오브젝트 배치가 같은 높이를 읽게 하고, 그다음 지형 데이터 복사본에 옮겨 씁니다.
/// 노이즈 원점은 시드에서 정수로 뽑아 모든 컴퓨터에서 같은 지형이 나옵니다.
/// </summary>
[Serializable]
public sealed class GardenTerrainPainter
{
    [Header("높이")]
    [Tooltip("큰 지형(넓게 기운 땅·움푹한 곳)의 주기(m)입니다.")]
    public float landformScale = 100f;
    [Tooltip("큰 지형의 높이차(±m)입니다. 땅의 98%가 이 범위 안에 듭니다.")]
    public float landformHeight = 1.1f;
    [Tooltip("잔굴곡의 언덕 간격(m)입니다. 이 간격부터 절반씩 줄인 3단을 겹칩니다.")]
    public float noiseScale = 20f;
    [Tooltip("잔굴곡의 높이차(±m)입니다. 지역 세기를 곱하기 전 땅의 98%가 이 범위 안에 듭니다.")]
    public float noiseHeight = 1.8f;
    [Tooltip("잔굴곡 세기를 지역마다 바꾸는 노이즈의 주기(m)입니다. 평평한 풀밭과 둔덕진 곳이 섞입니다.")]
    public float roughnessScale = 70f;
    [Tooltip("잔굴곡이 가장 약한 곳의 세기 배율입니다.")]
    [Range(0f, 1f)] public float roughnessMin = 0.5f;
    [Tooltip("건물 둘레(저택·교회·지하묘실·트럭 자리)의 잔굴곡 세기 배율입니다. 고른 땅에 큰 지형의 완만한 기울기만 남깁니다.")]
    [Range(0f, 1f)] public float usedRoughness = 0.15f;
    [Tooltip("쓰는 땅 가장자리에서 잔굴곡이 본래 세기로 돌아가는 거리(m)입니다.")]
    public float usedReach = 5f;
    [Tooltip("쓰는 땅 경계를 흔드는 폭(±m)입니다. 언덕 간격 주기로 흔들어 테두리 모양이 드러나지 않게 합니다.")]
    public float usedWarp = 2f;
    [Tooltip("다지기 전 지형의 가장 가파른 경사(도)입니다. 이보다 가파른 봉우리·둔덕 꼭대기는 깎습니다.")]
    public float maxSlope = 20f;
    [Tooltip("건물·도착 자리를 다진 둘레와 길 둘레 둑의 가장 가파른 경사(도)입니다. 그 바깥은 이 경사 안으로 깎거나 메워 주변 지형과 만납니다.")]
    public float padBankSlope = 20f;
    [Tooltip("울타리 밖에서 땅이 솟기 시작하는 거리(m)입니다.")]
    public float riseStart = 4f;
    [Tooltip("솟음이 다 오르는 데 걸리는 거리(m)입니다. 투명 벽 밖에서는 벽 선 높이에서 멈춥니다.")]
    public float riseDistance = 40f;
    [Tooltip("울타리 밖에서 솟는 높이(m)입니다.")]
    public float riseHeight = 6f;
    [Tooltip("투명 벽에서 테두리 꼭대기까지의 거리(m)입니다. 꼭대기를 지형 끝보다 안쪽에 두어 지형 끝이 하늘선에 드러나지 않게 합니다.")]
    public float edgeRiseDistance = 20f;
    [Tooltip("테두리 꼭대기가 벽 선보다 더 솟는 높이(m)입니다. 안개가 없으므로 이 테두리가 지형 끝을 가립니다.")]
    public float edgeRiseHeight = 4.5f;
    [Tooltip("테두리 꼭대기에서 지형 끝까지 내려가는 높이(m)입니다.")]
    public float edgeFall = 1f;
    [Tooltip("울타리 선을 좌우로 평평하게 다지는 거리이자, 다진 자리·길 둘레 둑의 위아래가 둥글게 넘어가는 폭(m)입니다.")]
    public float flattenDistance = 3f;
    [Tooltip("평탄화에 쓰는 이웃 평균의 반지름(m)입니다. 길은 길 방향으로만 이 거리만큼 앞뒤를 평균합니다.")]
    [Min(1)] public int flattenBlurRadius = 4;

    [Header("흙 칠 (길에만)")]
    [Tooltip("길 가장자리를 들쭉날쭉하게 하는 폭(±m)입니다.")]
    public float pathEdgeNoise = 0.3f;
    [Tooltip("길 가장자리가 풀로 넘어가는 폭(m)입니다.")]
    public float pathEdgeSoftness = 0.4f;

    [Header("지형 풀")]
    [Tooltip("지형 풀 종류별 최대 밀도(0~255)입니다. 지형 데이터의 풀 순서와 같습니다.")]
    public int[] detailCoverage = { 80, 190, 25, 0, 25, 25 };
    [Tooltip("이 번호부터의 풀 종류는 덤불 노이즈를 한 번 더 곱해 듬성듬성 심습니다.")]
    public int detailPlantStart = 3;
    [Tooltip("풀 밀도 노이즈의 간격(m)입니다.")]
    public float detailNoiseScale = 15f;

    [Header("벽 밖 지형 나무")]
    [Tooltip("지형 나무를 심는 격자 간격(m)입니다.")]
    public float terrainTreeSpacing = 4f;
    [Tooltip("격자 칸마다 나무를 남길 확률입니다.")]
    [Range(0f, 1f)] public float terrainTreeKeep = 0.85f;
    [Tooltip("지형 나무 크기 배율 범위입니다(에셋 데모 지형 나무 0.95~1.52).")]
    public Vector2 terrainTreeScale = new(0.95f, 1.52f);
    [Tooltip("지형 나무를 투명 벽에서 띄울 거리(m)입니다.")]
    public float terrainTreeWallGap = 1f;
    [Tooltip("지형 나무를 차가 온 길 가장자리에서 띄울 거리(m)입니다. 테두리 꼭대기 너머는 띄우지 않고 길 위에도 심습니다.")]
    public float terrainTreeRoadGap = 2f;

    private const int StageTerrainTree = 401;
    // Unity 펄린 노이즈로 만든 값의 실측 분포(표본 200만 개)입니다. 가운데를 0, 1~99% 범위를 ±1로 맞춰 높이 값이 실제 높이(±m)를 뜻하게 합니다.
    private const float FbmCenter = -0.0682f;
    private const float FbmHalfRange = 0.5109f;
    private const float NoiseCenter = -0.0617f;
    private const float NoiseHalfRange = 0.7497f;

    /// <summary>
    /// 다지기 전 땅 높이를 계산합니다. 큰 지형 + 잔굴곡 + 울타리 밖 분지 솟음 + 지형 끝 테두리이고, 봉우리 깎기까지 합니다.
    /// anchor는 높이를 옮기지 않는 저택 자리입니다. 그 안 땅 평균이 저택 바닥 높이가 되게 땅 전체를 올리거나 내려, 깎는 양과 메우는 양을 맞춥니다.
    /// 길과 다진 자리 높이는 쓰지 않으므로, 건물을 놓은 뒤 길을 찾기 전에도 부를 수 있습니다.
    /// </summary>
    public float[] ComputeGround(GardenMap map, Rect wallRect, GardenPad anchor, int seed)
    {
        int size = map.Size;
        float[] ground = new float[size * size];
        Vector2 offset = NoiseOffset(seed, 1);
        Vector2 landformOffset = NoiseOffset(seed, 6);
        Vector2 roughnessOffset = NoiseOffset(seed, 7);
        Vector2 usedWarpOffset = NoiseOffset(seed, 8);
        // 투명 벽에서 지형 끝까지의 거리입니다. 지형은 벽과 가운데가 같은 정사각형입니다.
        float edgeMargin = map.Origin.x + (map.Size - 1) - wallRect.xMax;
        for (int i = 0; i < ground.Length; i++)
        {
            Vector2 point = map.PointOf(i);
            float wallDistance = Mathf.Max(
                Mathf.Abs(point.x - wallRect.center.x) - wallRect.width * 0.5f,
                Mathf.Abs(point.y - wallRect.center.y) - wallRect.height * 0.5f);
            // 분지 솟음은 벽 선 높이에서 멈추고, 벽 밖은 테두리 꼭대기까지 솟은 뒤 지형 끝으로 조금 내려갑니다.
            float fenceDistance = wallDistance > 0f
                ? map.Sample(map.FenceDistance, new Vector2(Mathf.Clamp(point.x, wallRect.xMin, wallRect.xMax), Mathf.Clamp(point.y, wallRect.yMin, wallRect.yMax)))
                : map.FenceDistance[i];
            float outside = wallDistance > 0f ? SmoothStep(wallDistance / edgeRiseDistance) : 0f;
            float rise = SmoothStep((fenceDistance - riseStart) / riseDistance) * riseHeight +
                         outside * edgeRiseHeight -
                         SmoothStep((wallDistance - edgeRiseDistance) / Mathf.Max(edgeMargin - edgeRiseDistance, 1f)) * edgeFall;

            float landform = ((Mathf.PerlinNoise(point.x / landformScale + landformOffset.x, point.y / landformScale + landformOffset.y) - 0.5f) * 2f - NoiseCenter) /
                             NoiseHalfRange;
            // 잔굴곡은 테두리 꼭대기로 갈수록 줄여, 꼭대기 너머가 다시 솟아 하늘선이 되지 않게 합니다.
            float roughness = Mathf.Lerp(roughnessMin, 1f, SmoothStep((Mathf.PerlinNoise(
                point.x / roughnessScale + roughnessOffset.x,
                point.y / roughnessScale + roughnessOffset.y) - 0.3f) / 0.4f)) * UsedFactor(map, i, usedWarpOffset) * (1f - outside);
            ground[i] = landform * landformHeight + Fbm(point, offset) * noiseHeight * roughness + rise;
        }

        LimitSlope(ground, size, Mathf.Tan(maxSlope * Mathf.Deg2Rad), false);
        float shift = anchor.Height - PadAverage(map, ground, anchor);
        for (int i = 0; i < ground.Length; i++)
        {
            ground[i] += shift;
        }

        return ground;
    }

    /// <summary>
    /// 바닥 격자의 높이를 계산합니다. anchor는 저택 자리, roadGrade는 찻길이 1m에 오르내릴 수 있는 높이입니다.
    /// 다지기 전 땅(ComputeGround) 위에 울타리 선 펴기, 길 높이 곡선, 건물 자리 다짐을 얹습니다.
    /// 높이를 정하지 않은 다진 자리(NaN)는 그 자리 땅 평균 높이로 정해 깎는 양과 메우는 양을 맞춥니다.
    /// </summary>
    public void ComputeHeights(GardenMap map, Rect wallRect, GardenPad anchor, int seed, float roadGrade)
    {
        int size = map.Size;
        float[] raw = ComputeGround(map, wallRect, anchor, seed);
        float[] blurred = BoxBlur(raw, size, flattenBlurRadius);
        float bank = Mathf.Tan(padBankSlope * Mathf.Deg2Rad);
        List<GardenPad> pads = map.Pads;
        for (int j = 0; j < pads.Count; j++)
        {
            if (!float.IsNaN(pads[j].Height))
            {
                continue;
            }

            // 앞서 정한 가까운 자리와는 둑 경사로 이을 수 있는 높이 차 안으로 맞춥니다.
            float height = PadAverage(map, raw, pads[j]);
            for (int i = 0; i < j; i++)
            {
                float reach = bank * PadGap(pads[i], pads[j]);
                height = Mathf.Clamp(height, pads[i].Height - reach, pads[i].Height + reach);
            }

            pads[j].Height = height;
        }

        float[] pathHeight = new float[raw.Length];
        float[] pathEdge = new float[raw.Length];
        GardenPathProfile.Build(map, raw, flattenBlurRadius, roadGrade, bank, flattenDistance, pathHeight, pathEdge);

        // 울타리 선은 주변 평균 높이로 펴고, 길과 다진 자리 안은 그 높이로 맞춥니다. 그 바깥은 둑 안으로 깎거나 메웁니다.
        float[] shaped = new float[raw.Length];
        bool[] isPadded = new bool[raw.Length];
        for (int i = 0; i < raw.Length; i++)
        {
            Vector2 point = map.PointOf(i);
            float height = Mathf.Lerp(raw[i], blurred[i], 1f - SmoothStep(Mathf.Abs(map.FenceDistance[i]) / flattenDistance));
            if (pathEdge[i] <= 0f)
            {
                height = pathHeight[i];
            }
            else if (pathEdge[i] < float.MaxValue)
            {
                height = Bank(height, pathHeight[i], pathEdge[i], bank);
            }

            foreach (GardenPad pad in pads)
            {
                float distance = pad.Pose.DistanceToRect(pad.LocalRect, point);
                if (distance <= 0f)
                {
                    height = pad.Height;
                    isPadded[i] = true;
                    break;
                }

                // 길 안은 둑을 얹지 않습니다. 길 높이 곡선이 이미 다진 자리 둑 범위를 지키므로, 여기서 얹으면 길이 옆으로 기웁니다.
                if (pathEdge[i] > 0f)
                {
                    height = Bank(height, pad.Height, distance, bank);
                }
            }

            shaped[i] = height;
        }

        // 굽은 길 안쪽처럼 둑이 겹쳐 가팔라진 곳은, 길과 다진 자리는 그대로 두고 둘레만 둑 경사 안으로 메우고 깎습니다.
        bool[] isFixed = new bool[raw.Length];
        for (int i = 0; i < isFixed.Length; i++)
        {
            isFixed[i] = isPadded[i] || pathEdge[i] <= 0f;
        }

        LimitSlope(shaped, size, bank, true, isFixed);
        LimitSlope(shaped, size, bank, false, isFixed);
        float[] smoothed = BoxBlur(shaped, size, 1);
        for (int i = 0; i < smoothed.Length; i++)
        {
            // 다진 자리와 길 안은 뭉개지 않아 건물·트럭 바닥 높이와 길의 가로 수평이 그대로 남게 합니다.
            map.Height[i] = isFixed[i] ? shaped[i] : smoothed[i];
        }
    }

    // 건물·트럭 자리 둘레는 잔굴곡을 usedRoughness로 줄이고, 가장자리에서 usedReach에 걸쳐 본래 세기로 되돌립니다.
    // 길과 묘지는 넣지 않습니다. 길은 길 높이 곡선으로 따로 다듬고, 묘비는 종류별 최대 경사로 비탈을 거릅니다.
    // 거리를 ±usedWarp 흔들되 그만큼 띄워 시작하므로 건물 자리 안은 늘 고릅니다.
    private float UsedFactor(GardenMap map, int index, Vector2 warpOffset)
    {
        Vector2 point = map.PointOf(index);
        float distance = float.MaxValue;
        // 굴곡 세기는 몇 m 차이에 민감하지 않아 실제 평면 상자 대신 바닥 사각형까지 잽니다.
        foreach (GardenFootprint footprint in map.Footprints)
        {
            distance = Mathf.Min(distance, footprint.Pose.DistanceToRect(footprint.LocalRect, point));
        }

        float warp = (Mathf.PerlinNoise(point.x / noiseScale + warpOffset.x, point.y / noiseScale + warpOffset.y) - 0.5f) * 2f * usedWarp;
        return Mathf.Lerp(usedRoughness, 1f, SmoothStep((distance - usedWarp + warp) / usedReach));
    }

    /// <summary>
    /// 다진 자리·길 가장자리에서 distance만큼 떨어진 곳이 그 높이와 벌어질 수 있는 높이입니다.
    /// slope는 둑의 가장 가파른 기울기(1m당 높이), width는 가장자리에서 경사가 0부터 slope까지 둥글게 가팔라지는 폭입니다.
    /// </summary>
    public static float BankLimit(float distance, float slope, float width)
    {
        if (distance <= 0f)
        {
            return 0f;
        }

        return slope * (distance < width ? distance * distance / (2f * width) : distance - width * 0.5f);
    }

    // 다진 자리 사각형 안을 1m 간격으로 짚은 높이 평균입니다. 이 높이로 다지면 깎는 양과 메우는 양이 같습니다.
    private static float PadAverage(GardenMap map, float[] field, GardenPad pad)
    {
        float sum = 0f;
        int count = 0;
        for (float y = pad.LocalRect.yMin + 0.5f; y < pad.LocalRect.yMax; y += 1f)
        {
            for (float x = pad.LocalRect.xMin + 0.5f; x < pad.LocalRect.xMax; x += 1f)
            {
                sum += map.Sample(field, pad.Pose.ToWorld(new Vector2(x, y)));
                count++;
            }
        }

        return sum / count;
    }

    // 기준 높이(다진 자리·길)에서 가장자리 거리만큼 떨어진 칸의 높이를 둑 안으로 넣습니다. slope는 둑의 가장 가파른 기울기입니다.
    // 둑은 가장자리에서 flattenDistance에 걸쳐 0에서 slope까지 둥글게 가팔라지고, 원래 땅과 만나는 곳도 같은 폭으로 둥글게 잇습니다.
    private float Bank(float height, float baseHeight, float distance, float slope)
    {
        float limit = BankLimit(distance, slope, flattenDistance);
        // 둥글게 잇는 폭을 허용 높이 차보다 작게 두어 다진 자리 높이 너머로 꺼지지 않게 합니다.
        float round = Mathf.Min(limit, slope * flattenDistance);
        float offset = height - baseHeight;
        return offset >= 0f ? baseHeight + SmoothMin(offset, limit, round) : baseHeight - SmoothMin(-offset, limit, round);
    }

    // 두 값 중 작은 값을 고르되, 차이가 k보다 작은 곳은 곡선으로 잇습니다(다항식 부드러운 최솟값).
    private static float SmoothMin(float a, float b, float k)
    {
        if (k <= 0f)
        {
            return Mathf.Min(a, b);
        }

        float h = Mathf.Clamp01(0.5f + 0.5f * (b - a) / k);
        return Mathf.Lerp(b, a, h) - k * h * (1f - h);
    }

    // 두 다질 자리 사각형 사이의 가장 가까운 거리(m)입니다. 서로의 둘레를 1m 간격으로 짚어 잽니다.
    private static float PadGap(GardenPad a, GardenPad b)
    {
        float gap = float.MaxValue;
        foreach (Vector2 local in GardenLayout.RectEdgePoints(b.LocalRect, 1f))
        {
            gap = Mathf.Min(gap, a.Pose.DistanceToRect(a.LocalRect, b.Pose.ToWorld(local)));
        }

        foreach (Vector2 local in GardenLayout.RectEdgePoints(a.LocalRect, 1f))
        {
            gap = Mathf.Min(gap, b.Pose.DistanceToRect(b.LocalRect, a.Pose.ToWorld(local)));
        }

        return gap;
    }

    // 어느 칸도 이웃과 slope(1m당 높이) 넘게 차이 나지 않게 맞춥니다. raise가 거짓이면 높은 쪽을 깎고, 참이면 낮은 쪽을 메웁니다.
    // fixedCells에 든 칸(다진 자리·길 안)은 고치지 않고 기준으로만 씁니다.
    // 앞뒤 두 번 훑는 거리 변환과 같은 방식이라 한 번에 끝나며, 깎을 때 결과는 "각 칸 높이 ≤ 다른 칸 높이 + 기울기 × 거리" 중 가장 높은 지형입니다.
    private static void LimitSlope(float[] heights, int size, float slope, bool raise, bool[] fixedCells = null)
    {
        float straight = slope;
        float diagonal = slope * 1.41421356f;
        for (int z = 0; z < size; z++)
        {
            for (int x = 0; x < size; x++)
            {
                int i = z * size + x;
                if (fixedCells != null && fixedCells[i])
                {
                    continue;
                }

                float value = heights[i];
                if (x > 0) value = Limit(value, heights[i - 1], straight, raise);
                if (z > 0) value = Limit(value, heights[i - size], straight, raise);
                if (x > 0 && z > 0) value = Limit(value, heights[i - size - 1], diagonal, raise);
                if (x < size - 1 && z > 0) value = Limit(value, heights[i - size + 1], diagonal, raise);
                heights[i] = value;
            }
        }

        for (int z = size - 1; z >= 0; z--)
        {
            for (int x = size - 1; x >= 0; x--)
            {
                int i = z * size + x;
                if (fixedCells != null && fixedCells[i])
                {
                    continue;
                }

                float value = heights[i];
                if (x < size - 1) value = Limit(value, heights[i + 1], straight, raise);
                if (z < size - 1) value = Limit(value, heights[i + size], straight, raise);
                if (x < size - 1 && z < size - 1) value = Limit(value, heights[i + size + 1], diagonal, raise);
                if (x > 0 && z < size - 1) value = Limit(value, heights[i + size - 1], diagonal, raise);
                heights[i] = value;
            }
        }
    }

    private static float Limit(float value, float neighbour, float step, bool raise)
    {
        return raise ? Mathf.Max(value, neighbour - step) : Mathf.Min(value, neighbour + step);
    }

    /// <summary>
    /// 바닥 격자를 지형 데이터 복사본에 옮겨 씁니다. 지형 나무 수를 돌려줍니다.
    /// </summary>
    public int Apply(TerrainData data, Vector3 terrainPosition, GardenMap map, Rect wallRect, int seed)
    {
        WriteHeights(data, terrainPosition, map);
        float[] mud = WriteAlphamaps(data, terrainPosition, map, seed);
        WriteDetails(data, terrainPosition, map, mud, seed);
        return WriteTrees(data, terrainPosition, map, wallRect, seed);
    }

    private static void WriteHeights(TerrainData data, Vector3 terrainPosition, GardenMap map)
    {
        int resolution = data.heightmapResolution;
        Vector3 size = data.size;
        float spacing = size.x / (resolution - 1);
        float[,] heights = new float[resolution, resolution];
        for (int z = 0; z < resolution; z++)
        {
            for (int x = 0; x < resolution; x++)
            {
                Vector2 world = new(terrainPosition.x + x * spacing, terrainPosition.z + z * spacing);
                heights[z, x] = Mathf.Clamp01((map.SampleHeight(world) - terrainPosition.y) / size.y);
            }
        }

        data.SetHeights(0, 0, heights);
    }

    private float[] WriteAlphamaps(TerrainData data, Vector3 terrainPosition, GardenMap map, int seed)
    {
        int resolution = data.alphamapResolution;
        int layers = data.alphamapLayers;
        float texel = data.size.x / resolution;
        Vector2 edgeOffset = NoiseOffset(seed, 2);
        float[,,] alphas = new float[resolution, resolution, layers];
        float[] mud = new float[resolution * resolution];
        float edgeReach = pathEdgeNoise + pathEdgeSoftness + 1f;
        for (int z = 0; z < resolution; z++)
        {
            for (int x = 0; x < resolution; x++)
            {
                Vector2 world = new(terrainPosition.x + (x + 0.5f) * texel, terrainPosition.z + (z + 0.5f) * texel);
                float value = 0f;
                float pathDistance = map.Sample(map.PathDistance, world);
                // 흙은 길에만 칠합니다. 길 안쪽 거리는 음수라 가장자리 흔들림이 한가운데를 깎지 않습니다.
                if (pathDistance < edgeReach)
                {
                    pathDistance += (Mathf.PerlinNoise(world.x * 0.5f + edgeOffset.x, world.y * 0.5f + edgeOffset.y) - 0.5f) *
                                    2f * pathEdgeNoise;
                    value = 1f - SmoothStep(pathDistance / pathEdgeSoftness);
                }

                mud[z * resolution + x] = value;
                alphas[z, x, 0] = 1f - value;
                if (layers > 1)
                {
                    alphas[z, x, 1] = value;
                }
            }
        }

        data.SetAlphamaps(0, 0, alphas);
        return mud;
    }

    private void WriteDetails(TerrainData data, Vector3 terrainPosition, GardenMap map, float[] mud, int seed)
    {
        int resolution = data.detailResolution;
        int alphaResolution = data.alphamapResolution;
        float texel = data.size.x / resolution;
        Vector2 coverOffset = NoiseOffset(seed, 4);
        Vector2 plantOffset = NoiseOffset(seed, 5);
        float[] cover = new float[resolution * resolution];
        float[] plant = new float[resolution * resolution];
        for (int z = 0; z < resolution; z++)
        {
            for (int x = 0; x < resolution; x++)
            {
                Vector2 world = new(terrainPosition.x + (x + 0.5f) * texel, terrainPosition.z + (z + 0.5f) * texel);
                int alphaIndex = (z * alphaResolution / resolution) * alphaResolution + x * alphaResolution / resolution;
                // 풀은 흙길 가장자리에서 서서히 성겨지고, 바닥 지도가 비워 둔 자리(교회·지하묘실 안)만 빠집니다.
                // 울타리·저택·묘비·나무 둘레는 비우지 않아 풀이 물체 바로 앞까지 자랍니다.
                float keep = (1f - SmoothStep(mud[alphaIndex] / 0.5f)) * map.GrassDensity(world);
                int index = z * resolution + x;
                cover[index] = keep * (0.55f + 0.45f * Mathf.PerlinNoise(
                    world.x / detailNoiseScale + coverOffset.x,
                    world.y / detailNoiseScale + coverOffset.y));
                plant[index] = SmoothStep((Mathf.PerlinNoise(
                    world.x / detailNoiseScale + plantOffset.x,
                    world.y / detailNoiseScale + plantOffset.y) - 0.45f) / 0.2f);
            }
        }

        int[,] buffer = new int[resolution, resolution];
        int layerCount = Mathf.Min(data.detailPrototypes.Length, detailCoverage.Length);
        for (int layer = 0; layer < layerCount; layer++)
        {
            for (int z = 0; z < resolution; z++)
            {
                for (int x = 0; x < resolution; x++)
                {
                    int index = z * resolution + x;
                    float density = layer >= detailPlantStart ? cover[index] * plant[index] : cover[index];
                    buffer[z, x] = Mathf.RoundToInt(detailCoverage[layer] * density);
                }
            }

            data.SetDetailLayer(0, 0, layer, buffer);
        }
    }

    private int WriteTrees(TerrainData data, Vector3 terrainPosition, GardenMap map, Rect wallRect, int seed)
    {
        int prototypeCount = data.treePrototypes.Length;
        if (prototypeCount == 0)
        {
            data.SetTreeInstances(Array.Empty<TreeInstance>(), true);
            return 0;
        }

        Vector3 size = data.size;
        Rect clearRect = GardenLayout.Expand(wallRect, terrainTreeWallGap);
        Rect crestRect = GardenLayout.Expand(wallRect, edgeRiseDistance);
        int count = Mathf.FloorToInt(size.x / terrainTreeSpacing);
        int stageSeed = GardenHash.Mix(seed, StageTerrainTree);
        List<TreeInstance> trees = new();
        for (int z = 0; z < count; z++)
        {
            for (int x = 0; x < count; x++)
            {
                if (GardenHash.Unit(stageSeed, x, z, 0) >= terrainTreeKeep)
                {
                    continue;
                }

                Vector2 world = new(
                    terrainPosition.x + (x + 0.15f + 0.7f * GardenHash.Unit(stageSeed, x, z, 1)) * terrainTreeSpacing,
                    terrainPosition.z + (z + 0.15f + 0.7f * GardenHash.Unit(stageSeed, x, z, 2)) * terrainTreeSpacing);
                // 차가 온 길은 테두리 꼭대기까지만 비웁니다. 꼭대기 너머는 길 위에도 심어, 길이 숲으로 사라지고 지형 끝이 가려지게 합니다.
                if (clearRect.Contains(world) || (crestRect.Contains(world) && map.Sample(map.PathDistance, world) < terrainTreeRoadGap))
                {
                    continue;
                }

                float scale = Mathf.Lerp(terrainTreeScale.x, terrainTreeScale.y, GardenHash.Unit(stageSeed, x, z, 3));
                trees.Add(new TreeInstance
                {
                    position = new Vector3((world.x - terrainPosition.x) / size.x, 0f, (world.y - terrainPosition.z) / size.z),
                    widthScale = scale,
                    heightScale = scale,
                    rotation = GardenHash.Unit(stageSeed, x, z, 4) * Mathf.PI * 2f,
                    color = Color.white,
                    lightmapColor = Color.white,
                    prototypeIndex = (int)((uint)GardenHash.Mix(stageSeed, x, z, 5) % (uint)prototypeCount)
                });
            }
        }

        data.SetTreeInstances(trees.ToArray(), true);
        return trees.Count;
    }

    private float Fbm(Vector2 point, Vector2 offset)
    {
        float sum = 0f;
        float amplitude = 1f;
        float frequency = 1f / noiseScale;
        for (int octave = 0; octave < 3; octave++)
        {
            sum += (Mathf.PerlinNoise(point.x * frequency + offset.x, point.y * frequency + offset.y) - 0.5f) * 2f * amplitude;
            amplitude *= 0.5f;
            frequency *= 2f;
        }

        return (sum / 1.75f - FbmCenter) / FbmHalfRange;
    }

    /// <summary>
    /// 노이즈 원점을 시드에서 정수로 뽑습니다. 너무 큰 원점은 정밀도가 떨어져 4096 안으로 둡니다.
    /// </summary>
    private static Vector2 NoiseOffset(int seed, int stage)
    {
        return new Vector2(
            (GardenHash.Mix(seed, stage, 0) & 0xFFF) + 0.5f,
            (GardenHash.Mix(seed, stage, 1) & 0xFFF) + 0.5f);
    }

    public static float SmoothStep(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    private static float[] BoxBlur(float[] source, int size, int radius)
    {
        float[] horizontal = new float[source.Length];
        float[] result = new float[source.Length];
        for (int z = 0; z < size; z++)
        {
            for (int x = 0; x < size; x++)
            {
                float sum = 0f;
                int count = 0;
                for (int k = Mathf.Max(0, x - radius); k <= Mathf.Min(size - 1, x + radius); k++)
                {
                    sum += source[z * size + k];
                    count++;
                }

                horizontal[z * size + x] = sum / count;
            }
        }

        for (int z = 0; z < size; z++)
        {
            for (int x = 0; x < size; x++)
            {
                float sum = 0f;
                int count = 0;
                for (int k = Mathf.Max(0, z - radius); k <= Mathf.Min(size - 1, z + radius); k++)
                {
                    sum += horizontal[k * size + x];
                    count++;
                }

                result[z * size + x] = sum / count;
            }
        }

        return result;
    }
}
