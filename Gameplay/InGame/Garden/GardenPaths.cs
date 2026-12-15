using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 울타리 안에서 정문부터 걸어간 거리를 가장 먼 곳 대비 0~1로 담은 1m 격자 지도입니다. 울타리 띠 같은 막힌 칸과 격자 밖은 0입니다.
/// </summary>
public sealed class GardenDepth
{
    private readonly int originX;
    private readonly int originZ;
    private readonly int width;
    private readonly int height;
    private readonly float[] values;

    public GardenDepth(int originX, int originZ, int width, int height, float[] values)
    {
        this.originX = originX;
        this.originZ = originZ;
        this.width = width;
        this.height = height;
        this.values = values;
    }

    public float Sample(Vector2 point)
    {
        int x = Mathf.FloorToInt(point.x) - originX;
        int z = Mathf.FloorToInt(point.y) - originZ;
        return x < 0 || z < 0 || x >= width || z >= height ? 0f : values[z * width + x];
    }
}

/// <summary>
/// 1m 격자 위에서 정문 → 저택 현관 큰 길을 찾고, 교회 정문 앞과 지하묘실마다 정면 앞에서 가장 가까운 길 칸으로 곁길을 잇습니다.
/// 정문 밖으로는 트럭이 들어온 길을 지형 끝까지 내고, 건물 배치 전에 정문 거리 지도도 만듭니다.
/// 칸 비용과 우선순위가 모두 정수라 같은 배치면 모든 컴퓨터에서 같은 길이 나옵니다.
/// 노이즈 비용이 길을 구불거리게 하고, 곁길은 앞서 낸 길에 닿는 순간 멈춰 Y자로 합류합니다.
/// 찾은 계단 모양 칸들은 꺾임을 줄인 뒤 부드럽게 다듬고, 마지막에 현관·교회 정문·지하묘실 문까지 곧게 잇습니다.
/// </summary>
public static class GardenPaths
{
    private const int OrthogonalCost = 10;
    private const int DiagonalCost = 14;
    // 한 걸음 경사 비용의 상한입니다. 비용을 묶어 두는 정수 키(f < 2^21)를 넘지 않게 합니다.
    private const int MaxSlopeCost = 1000;
    // 목표 칸 없이 닿을 수 있는 칸 전체로 퍼뜨릴 때 쓰는 목표 값입니다.
    private const int FloodAll = -2;
    // 차가 온 길이 지형 끝에서 안쪽으로 멈추는 거리(m)입니다.
    private const float RoadEdgeInset = 2f;
    private const int SmoothIterations = 3;
    // 꺾임을 줄일 때 원래 칸에서 벗어나도 되는 거리(m)입니다.
    private const float SimplifyTolerance = 1f;
    // 길이 정문 밖으로 이어지는 거리(m)입니다. 문 아래로 흙이 끊기지 않게 합니다.
    private const float GateOutside = 1.5f;
    // 정문 둘레는 울타리 띠라도 길이 지나가도록 엽니다.
    private const float GateOpening = 3.5f;
    private static readonly int[] OffsetX = { 1, -1, 0, 0, 1, 1, -1, -1 };
    private static readonly int[] OffsetZ = { 0, 0, 1, -1, 1, -1, 1, -1 };

    private sealed class Grid
    {
        public int OriginX;
        public int OriginZ;
        public int Width;
        public int Height;
        public bool[] Blocked;
        public bool[] IsGrave;
        public int[] Noise;
        public bool[] IsPath;
        // 칸 가운데 땅 높이입니다. 없으면 경사 비용을 매기지 않습니다(정문 거리 지도).
        public float[] Ground;
        // 기준 경사(1m당 높이)입니다. 이 경사에서 경사 비용이 기본 걸음 비용과 같습니다.
        public float Grade;

        public Vector2 Center(int index)
        {
            return new Vector2(OriginX + index % Width + 0.5f, OriginZ + index / Width + 0.5f);
        }

        public int CellOf(Vector2 point)
        {
            int x = Mathf.FloorToInt(point.x) - OriginX;
            int z = Mathf.FloorToInt(point.y) - OriginZ;
            return x < 0 || z < 0 || x >= Width || z >= Height ? -1 : z * Width + x;
        }
    }

    public static bool TryBuild(GardenLayout.Settings settings, GardenLayout.Result result, Func<Vector2, float> ground)
    {
        Grid grid = CreateGrid(settings, result);
        SetGround(grid, ground, settings.pathMaxSlope);
        Vector2 start = result.Gate.Position + result.Gate.Forward * GateOutside;
        int startCell = grid.CellOf(start);
        int goalCell = grid.CellOf(result.MansionApproach);
        List<int> cells = new();
        if (!IsOpen(grid, startCell) || !IsOpen(grid, goalCell) || !Search(grid, startCell, goalCell, cells))
        {
            return false;
        }

        List<Vector2> main = ToPoints(grid, cells, start, result.MansionApproach);
        main.Add(result.MansionPorch);
        result.Paths.Add(new GardenPath(main, settings.mainPathWidth));

        if (!TryBuildBranch(settings, result, grid, result.ChurchApproach, result.ChurchDoor, cells))
        {
            return false;
        }

        foreach (GardenPose crypt in result.Crypts)
        {
            if (!TryBuildBranch(settings, result, grid, GardenLayout.CryptApproach(settings, crypt), GardenLayout.CryptDoor(settings, crypt), cells))
            {
                return false;
            }
        }

        return true;
    }

    // approach 칸에서 이미 낸 길 칸 가운데 가장 가까운 곳까지 찾고, 길 쪽에서 출발해 door에서 끝나도록 뒤집어 잇습니다.
    // 시작점은 지금까지 낸 길 중심선 위 가장 가까운 점으로 옮겨 갈림길이 끊기지 않게 합니다.
    private static bool TryBuildBranch(
        GardenLayout.Settings settings,
        GardenLayout.Result result,
        Grid grid,
        Vector2 approach,
        Vector2 door,
        List<int> cells)
    {
        int cell = grid.CellOf(approach);
        if (!IsOpen(grid, cell) || !Search(grid, cell, -1, cells))
        {
            return false;
        }

        cells.Reverse();
        Vector2 junction = ClosestPointOnPaths(result.Paths, grid.Center(cells[0]));
        List<Vector2> branch = ToPoints(grid, cells, junction, approach);
        branch.Add(door);
        result.Paths.Add(new GardenPath(branch, settings.branchPathWidth));
        return true;
    }

    private static Vector2 ClosestPointOnPaths(List<GardenPath> paths, Vector2 point)
    {
        Vector2 best = point;
        float bestDistance = float.MaxValue;
        foreach (GardenPath path in paths)
        {
            Vector2 candidate = ClosestPointOn(path.Points, point);
            float distance = (candidate - point).sqrMagnitude;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }
        }

        return best;
    }

    /// <summary>
    /// 울타리 안 1m 격자에서 정문 안쪽 칸부터 걸어간 거리를 끝까지 퍼뜨려 0~1로 담습니다. 막힘은 울타리 띠뿐입니다.
    /// 정문 안쪽 칸이 막혀 있으면 null입니다.
    /// </summary>
    public static GardenDepth BuildGateDepth(GardenLayout.Settings settings, GardenLayout.Result result)
    {
        Grid grid = NewGrid(result.Fence.Bounds, 2);
        int count = grid.Width * grid.Height;
        for (int index = 0; index < count; index++)
        {
            grid.Blocked[index] = !result.Fence.IsInsideBy(grid.Center(index), settings.pathFenceDistance);
        }

        int start = grid.CellOf(result.Gate.Position - result.Gate.Forward * (settings.pathFenceDistance + 1f));
        if (!IsOpen(grid, start))
        {
            return null;
        }

        int[] costs = new int[count];
        Run(grid, start, FloodAll, costs, new int[count]);
        int farthest = 0;
        foreach (int cost in costs)
        {
            if (cost != int.MaxValue)
            {
                farthest = Mathf.Max(farthest, cost);
            }
        }

        float[] values = new float[count];
        for (int i = 0; i < count; i++)
        {
            values[i] = costs[i] == int.MaxValue || farthest == 0 ? 0f : (float)costs[i] / farthest;
        }

        return new GardenDepth(grid.OriginX, grid.OriginZ, grid.Width, grid.Height, values);
    }

    /// <summary>
    /// 정문 밖으로 트럭이 들어온 흙길을 냅니다. 정문 앞은 바깥으로 곧게 내고, 그 끝에서 정문 바깥 방향을 turn(도)만큼 돌린 쪽의
    /// 지형 끝까지 A*로 잇습니다. 울타리 안과 울타리 바깥 띠는 지나지 않고, 정원 길보다 긴 주기의 노이즈로 크게 굽이칩니다.
    /// </summary>
    public static bool TryBuildRoad(GardenLayout.Settings settings, GardenLayout.Result result, Rect terrainRect, float turn, Func<Vector2, float> ground)
    {
        GardenPose gate = result.Gate;
        Rect area = GardenLayout.Expand(terrainRect, -RoadEdgeInset);
        Vector2 start = gate.Position + gate.Forward * GateOutside;
        Vector2 straightEnd = gate.Position + gate.Forward * settings.roadStraight;
        if (!area.Contains(straightEnd))
        {
            return false;
        }

        float angle = Mathf.Atan2(gate.Forward.y, gate.Forward.x) + turn * Mathf.Deg2Rad;
        Vector2 direction = new(Mathf.Cos(angle), Mathf.Sin(angle));
        // 둘레에 딱 붙은 점은 격자 밖으로 잡히므로 1m 안쪽에서 멈춥니다.
        Vector2 goal = straightEnd + direction * (GardenLayout.DistanceToRectExit(straightEnd, direction, area) - 1f);

        Grid grid = NewGrid(area, 0);
        int count = grid.Width * grid.Height;
        int noiseSeed = GardenHash.Mix(result.Seed, 102);
        for (int index = 0; index < count; index++)
        {
            grid.Blocked[index] = result.Fence.SignedDistance(grid.Center(index)) < settings.roadFenceGap;
            grid.Noise[index] = ValueNoise(
                noiseSeed,
                grid.OriginX + index % grid.Width,
                grid.OriginZ + index / grid.Width,
                settings.roadNoisePeriod,
                settings.pathNoiseCost);
        }

        SetGround(grid, ground, settings.roadMaxSlope);

        int startCell = grid.CellOf(straightEnd);
        int goalCell = grid.CellOf(goal);
        List<int> cells = new();
        if (!IsOpen(grid, startCell) || !IsOpen(grid, goalCell) || !Search(grid, startCell, goalCell, cells))
        {
            return false;
        }

        List<Vector2> points = ToPoints(grid, cells, straightEnd, goal);
        points.Insert(0, start);
        result.Paths.Add(new GardenPath(points, settings.roadWidth, true));
        return true;
    }

    // 칸 중심을 잇되 양 끝은 정확한 위치로 바꾸고, 꺾임을 줄인 뒤 부드럽게 다듬습니다.
    private static List<Vector2> ToPoints(Grid grid, List<int> cells, Vector2 first, Vector2 last)
    {
        List<Vector2> points = new(cells.Count);
        foreach (int cell in cells)
        {
            points.Add(grid.Center(cell));
        }

        points[0] = first;
        if (points.Count == 1)
        {
            points.Add(last);
        }
        else
        {
            points[points.Count - 1] = last;
        }

        return Smooth(Simplify(grid, points));
    }

    /// <summary>
    /// 계단 모양 점들 가운데 직선으로 건너뛰어도 원래 칸에서 1m 넘게 벗어나지 않고 막힌 칸을 지나지 않는 점을 지웁니다(Ramer–Douglas–Peucker).
    /// </summary>
    private static List<Vector2> Simplify(Grid grid, List<Vector2> points)
    {
        int count = points.Count;
        bool[] keep = new bool[count];
        keep[0] = true;
        keep[count - 1] = true;
        Stack<(int start, int end)> ranges = new();
        ranges.Push((0, count - 1));
        while (ranges.Count > 0)
        {
            (int start, int end) = ranges.Pop();
            if (end <= start + 1)
            {
                continue;
            }

            int farthest = start + 1;
            float farthestDistance = -1f;
            for (int i = start + 1; i < end; i++)
            {
                float distance = DistanceToSegment(points[i], points[start], points[end]);
                if (distance > farthestDistance)
                {
                    farthestDistance = distance;
                    farthest = i;
                }
            }

            if (farthestDistance > SimplifyTolerance || !IsSegmentOpen(grid, points[start], points[end]))
            {
                keep[farthest] = true;
                ranges.Push((start, farthest));
                ranges.Push((farthest, end));
            }
        }

        List<Vector2> simplified = new();
        for (int i = 0; i < count; i++)
        {
            if (keep[i])
            {
                simplified.Add(points[i]);
            }
        }

        return simplified;
    }

    private static Vector2 ClosestPointOn(List<Vector2> polyline, Vector2 point)
    {
        Vector2 best = polyline[0];
        float bestDistance = float.MaxValue;
        for (int i = 0; i < polyline.Count - 1; i++)
        {
            Vector2 a = polyline[i];
            Vector2 ab = polyline[i + 1] - a;
            float lengthSquared = ab.sqrMagnitude;
            float t = lengthSquared > 0f ? Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSquared) : 0f;
            Vector2 candidate = a + ab * t;
            float distance = (candidate - point).sqrMagnitude;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = candidate;
            }
        }

        return best;
    }

    private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float lengthSquared = ab.sqrMagnitude;
        float t = lengthSquared > 0f ? Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSquared) : 0f;
        return Vector2.Distance(point, a + ab * t);
    }

    private static bool IsSegmentOpen(Grid grid, Vector2 a, Vector2 b)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 0.5f));
        for (int s = 0; s <= steps; s++)
        {
            int cell = grid.CellOf(Vector2.Lerp(a, b, (float)s / steps));
            if (!IsOpen(grid, cell))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsOpen(Grid grid, int cell)
    {
        return cell >= 0 && !grid.Blocked[cell];
    }

    private static Grid NewGrid(Rect bounds, int margin)
    {
        Grid grid = new()
        {
            OriginX = Mathf.FloorToInt(bounds.xMin) - margin,
            OriginZ = Mathf.FloorToInt(bounds.yMin) - margin
        };
        grid.Width = Mathf.CeilToInt(bounds.xMax) + margin - grid.OriginX;
        grid.Height = Mathf.CeilToInt(bounds.yMax) + margin - grid.OriginZ;
        int count = grid.Width * grid.Height;
        grid.Blocked = new bool[count];
        grid.IsGrave = new bool[count];
        grid.Noise = new int[count];
        grid.IsPath = new bool[count];
        return grid;
    }

    // 칸 가운데 땅 높이와 기준 경사(도)를 격자에 담아, 길 찾기가 땅 경사를 보게 합니다.
    private static void SetGround(Grid grid, Func<Vector2, float> ground, float slope)
    {
        grid.Ground = new float[grid.Width * grid.Height];
        for (int index = 0; index < grid.Ground.Length; index++)
        {
            grid.Ground[index] = ground(grid.Center(index));
        }

        grid.Grade = Mathf.Tan(slope * Mathf.Deg2Rad);
    }

    // 한 걸음 경사 비용입니다. 기준 경사에서 기본 걸음 비용과 같고 경사의 제곱으로 늘어, 가파른 땅은 등고선을 따라 돌아갑니다.
    // 정수로 반올림해 모든 컴퓨터에서 같은 길이 나오고, 0 이상이라 거리 추정(휴리스틱)은 그대로 맞습니다.
    private static int SlopeCost(Grid grid, int from, int to, bool isDiagonal)
    {
        if (grid.Ground == null)
        {
            return 0;
        }

        float ratio = Mathf.Abs(grid.Ground[to] - grid.Ground[from]) / (isDiagonal ? 1.41421356f : 1f) / grid.Grade;
        return Mathf.Min(MaxSlopeCost, Mathf.RoundToInt((isDiagonal ? DiagonalCost : OrthogonalCost) * ratio * ratio));
    }

    private static Grid CreateGrid(GardenLayout.Settings settings, GardenLayout.Result result)
    {
        Grid grid = NewGrid(result.Fence.Bounds, 2);
        int count = grid.Width * grid.Height;

        // 건물 둘레는 길 반폭 + 여유만큼 막아 흙이 건물 바닥까지 칠해지지 않게 합니다.
        Rect mansionRect = GardenLayout.MansionRect(settings, settings.mainPathWidth * 0.5f + settings.pathBuildingClearance);
        float branchMargin = settings.branchPathWidth * 0.5f + settings.pathBuildingClearance;
        Rect churchRect = GardenLayout.Expand(settings.churchRect, branchMargin);
        Rect cryptRect = GardenLayout.Expand(settings.cryptRect, branchMargin);
        int noiseSeed = GardenHash.Mix(result.Seed, 101);
        for (int index = 0; index < count; index++)
        {
            Vector2 center = grid.Center(index);
            bool isBlocked = !result.Fence.IsInsideBy(center, settings.pathFenceDistance) ||
                             result.Mansion.DistanceToRect(mansionRect, center) <= 0f ||
                             result.Church.DistanceToRect(churchRect, center) <= 0f;
            foreach (GardenPose crypt in result.Crypts)
            {
                isBlocked |= crypt.DistanceToRect(cryptRect, center) <= 0f;
            }

            if (Vector2.Distance(center, result.Gate.Position) < GateOpening)
            {
                isBlocked = false;
            }

            grid.Blocked[index] = isBlocked;
            grid.IsGrave[index] = result.Grave.Bounds.Contains(center) && result.Grave.Contains(center);
            grid.Noise[index] = ValueNoise(
                noiseSeed,
                grid.OriginX + index % grid.Width,
                grid.OriginZ + index / grid.Width,
                settings.pathNoisePeriod,
                settings.pathNoiseCost);
        }

        grid.Noise = ApplyGraveCost(grid, settings.graveCostMultiplier);
        return grid;
    }

    // 무덤 영역 안 칸은 기본 이동 비용까지 배율을 곱해야 하므로, 칸마다 "배율 - 1"만큼의 기본 비용을 노이즈에 미리 더해 둡니다.
    private static int[] ApplyGraveCost(Grid grid, int multiplier)
    {
        int[] noise = grid.Noise;
        for (int i = 0; i < noise.Length; i++)
        {
            if (grid.IsGrave[i])
            {
                noise[i] = (noise[i] + OrthogonalCost) * multiplier - OrthogonalCost;
            }
        }

        return noise;
    }

    /// <summary>
    /// 격자 점마다 해시로 정한 정수를 period 간격으로 두고 정수 가중치로 이어 붙인 값(0~maxValue)입니다.
    /// </summary>
    private static int ValueNoise(int seed, int x, int z, int period, int maxValue)
    {
        int cellX = FloorDiv(x, period);
        int cellZ = FloorDiv(z, period);
        int fx = x - cellX * period;
        int fz = z - cellZ * period;
        int range = maxValue + 1;
        int v00 = Lattice(seed, cellX, cellZ, range);
        int v10 = Lattice(seed, cellX + 1, cellZ, range);
        int v01 = Lattice(seed, cellX, cellZ + 1, range);
        int v11 = Lattice(seed, cellX + 1, cellZ + 1, range);
        int sum = v00 * (period - fx) * (period - fz) +
                  v10 * fx * (period - fz) +
                  v01 * (period - fx) * fz +
                  v11 * fx * fz;
        return sum / (period * period);
    }

    private static int Lattice(int seed, int x, int z, int range)
    {
        return (int)((uint)GardenHash.Mix(seed, x, z) % (uint)range);
    }

    private static int FloorDiv(int value, int divisor)
    {
        int quotient = value / divisor;
        return value % divisor < 0 ? quotient - 1 : quotient;
    }

    /// <summary>
    /// goal이 0 이상이면 그 칸까지의 A*, -1이면 이미 깐 길 칸 가운데 가장 가까운 곳까지의 다익스트라입니다.
    /// 찾으면 출발 칸부터 도착 칸까지를 cells에 담고, 지나간 칸을 길로 표시합니다.
    /// </summary>
    private static bool Search(Grid grid, int start, int goal, List<int> cells)
    {
        cells.Clear();
        int count = grid.Width * grid.Height;
        int[] parents = new int[count];
        int found = Run(grid, start, goal, new int[count], parents);
        if (found < 0)
        {
            return false;
        }

        for (int cell = found; cell >= 0; cell = parents[cell])
        {
            cells.Add(cell);
        }

        cells.Reverse();
        foreach (int cell in cells)
        {
            grid.IsPath[cell] = true;
        }

        return true;
    }

    /// <summary>
    /// 출발 칸에서 비용 순으로 칸을 넓혀 칸마다 비용과 앞 칸을 채웁니다. goal이 0 이상이면 그 칸, -1이면 길 칸에 닿을 때 멈추고 그 칸을 돌려줍니다.
    /// FloodAll이면 닿을 수 있는 칸 전체로 퍼뜨리고 -1을 돌려줍니다. 닿지 못한 칸의 비용은 int.MaxValue입니다.
    /// </summary>
    private static int Run(Grid grid, int start, int goal, int[] costs, int[] parents)
    {
        for (int i = 0; i < costs.Length; i++)
        {
            costs[i] = int.MaxValue;
        }

        LongHeap open = new();
        costs[start] = 0;
        parents[start] = -1;
        open.Push(Key(Heuristic(grid, start, goal), Heuristic(grid, start, goal), start));
        while (open.Count > 0)
        {
            long key = open.Pop();
            int current = (int)(key & 0x1FFFFF);
            int g = costs[current];
            if ((int)(key >> 42) != g + Heuristic(grid, current, goal))
            {
                continue;
            }

            if (goal >= 0 ? current == goal : goal == -1 && grid.IsPath[current])
            {
                return current;
            }

            int x = current % grid.Width;
            int z = current / grid.Width;
            for (int d = 0; d < OffsetX.Length; d++)
            {
                int nx = x + OffsetX[d];
                int nz = z + OffsetZ[d];
                if (nx < 0 || nz < 0 || nx >= grid.Width || nz >= grid.Height)
                {
                    continue;
                }

                int next = nz * grid.Width + nx;
                if (grid.Blocked[next])
                {
                    continue;
                }

                bool isDiagonal = d >= 4;
                // 대각 이동은 양옆 두 칸이 모두 열려 있을 때만 해서 모서리를 비스듬히 뚫지 않게 합니다.
                if (isDiagonal &&
                    (grid.Blocked[z * grid.Width + nx] || grid.Blocked[nz * grid.Width + x]))
                {
                    continue;
                }

                int cost = g + (isDiagonal ? DiagonalCost : OrthogonalCost) + grid.Noise[next] + SlopeCost(grid, current, next, isDiagonal);
                if (cost >= costs[next])
                {
                    continue;
                }

                costs[next] = cost;
                parents[next] = current;
                int h = Heuristic(grid, next, goal);
                open.Push(Key(cost + h, h, next));
            }
        }

        return -1;
    }

    private static int Heuristic(Grid grid, int cell, int goal)
    {
        if (goal < 0)
        {
            return 0;
        }

        int dx = Mathf.Abs(cell % grid.Width - goal % grid.Width);
        int dz = Mathf.Abs(cell / grid.Width - goal / grid.Width);
        return DiagonalCost * Mathf.Min(dx, dz) + OrthogonalCost * Mathf.Abs(dx - dz);
    }

    // 총비용, 남은 추정 비용, 칸 번호 순으로 비교되도록 한 정수에 담아 동점도 항상 같은 칸을 먼저 꺼냅니다.
    private static long Key(int f, int h, int cell)
    {
        return ((long)f << 42) | ((long)h << 21) | (long)cell;
    }

    /// <summary>
    /// 꺾인 선의 모서리를 깎아 부드럽게 합니다(Chaikin). 양 끝점은 그대로 둡니다.
    /// </summary>
    private static List<Vector2> Smooth(List<Vector2> points)
    {
        for (int iteration = 0; iteration < SmoothIterations; iteration++)
        {
            List<Vector2> next = new(points.Count * 2) { points[0] };
            for (int i = 0; i < points.Count - 1; i++)
            {
                next.Add(Vector2.Lerp(points[i], points[i + 1], 0.25f));
                next.Add(Vector2.Lerp(points[i], points[i + 1], 0.75f));
            }

            next.Add(points[points.Count - 1]);
            points = next;
        }

        return points;
    }

    private sealed class LongHeap
    {
        private readonly List<long> items = new();

        public int Count => items.Count;

        public void Push(long value)
        {
            items.Add(value);
            int child = items.Count - 1;
            while (child > 0)
            {
                int parent = (child - 1) / 2;
                if (items[parent] <= value)
                {
                    break;
                }

                items[child] = items[parent];
                child = parent;
            }

            items[child] = value;
        }

        public long Pop()
        {
            long top = items[0];
            long last = items[items.Count - 1];
            items.RemoveAt(items.Count - 1);
            if (items.Count == 0)
            {
                return top;
            }

            int index = 0;
            while (true)
            {
                int child = index * 2 + 1;
                if (child >= items.Count)
                {
                    break;
                }

                if (child + 1 < items.Count && items[child + 1] < items[child])
                {
                    child++;
                }

                if (items[child] >= last)
                {
                    break;
                }

                items[index] = items[child];
                index = child;
            }

            items[index] = last;
            return top;
        }
    }
}
