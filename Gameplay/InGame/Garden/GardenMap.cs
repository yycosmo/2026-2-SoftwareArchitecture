using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 평평하게 다질 자리 하나입니다. 사각형 안은 Height로 맞추고, 바깥은 둑 경사로 깎거나 메워 주변 지형과 잇습니다.
/// Height가 NaN이면 그 자리 주변 지형 높이를 평균 내서 씁니다.
/// </summary>
public sealed class GardenPad
{
    public GardenPad(GardenPose pose, Rect localRect, float height)
    {
        Pose = pose;
        LocalRect = localRect;
        Height = height;
    }

    public GardenPose Pose { get; }
    public Rect LocalRect { get; }
    public float Height { get; set; }
}

public enum GardenFootprintKind
{
    Mansion,
    Church,
    Crypt,
    Arrival
}

/// <summary>
/// 로컬 평면(x는 로컬 X, y는 로컬 Z) 위에서 돌아간 상자 하나입니다. 건물·장식의 실제 평면을 콜라이더에서 뽑아 둡니다.
/// </summary>
public readonly struct GardenBox
{
    public GardenBox(Vector2 center, Vector2 axis, Vector2 halfSize)
    {
        Center = center;
        Axis = axis;
        HalfSize = halfSize;
    }

    public Vector2 Center { get; }
    /// <summary>상자 X축 방향(단위 벡터)입니다. Z축은 이를 반시계로 90° 돌린 방향입니다.</summary>
    public Vector2 Axis { get; }
    public Vector2 HalfSize { get; }

    public float Distance(Vector2 local)
    {
        Vector2 offset = local - Center;
        float dx = Mathf.Max(0f, Mathf.Abs(offset.x * Axis.x + offset.y * Axis.y) - HalfSize.x);
        float dz = Mathf.Max(0f, Mathf.Abs(offset.y * Axis.x - offset.x * Axis.y) - HalfSize.y);
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// 상자 합집합 바깥까지의 거리(m)입니다. 어느 상자 안이든 0입니다.
    /// </summary>
    public static float Distance(IReadOnlyList<GardenBox> boxes, Vector2 local)
    {
        float best = float.MaxValue;
        foreach (GardenBox box in boxes)
        {
            best = Mathf.Min(best, box.Distance(local));
        }

        return best;
    }

    /// <summary>
    /// root 아래 트리거가 아닌 Box·Mesh 콜라이더를 root 기준 평면 상자로 모읍니다.
    /// 바닥이 root 높이에서 maxHeight(m) 안에 걸친 콜라이더만 씁니다. 바닥 평면은 작은 값, 위에서 본 전체 평면은 무한대로 줍니다.
    /// </summary>
    public static List<GardenBox> FromColliders(GameObject root, float maxHeight)
    {
        List<GardenBox> boxes = new();
        Matrix4x4 toRoot = root.transform.worldToLocalMatrix;
        Vector3[] corners = new Vector3[8];
        foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
        {
            Bounds local;
            if (collider.isTrigger)
            {
                continue;
            }

            if (collider is BoxCollider box)
            {
                local = new Bounds(box.center, box.size);
            }
            else if (collider is MeshCollider mesh && mesh.sharedMesh != null)
            {
                local = mesh.sharedMesh.bounds;
            }
            else
            {
                continue;
            }

            Matrix4x4 matrix = toRoot * collider.transform.localToWorldMatrix;
            float bottom = float.MaxValue;
            for (int i = 0; i < corners.Length; i++)
            {
                corners[i] = matrix.MultiplyPoint3x4(new Vector3(
                    (i & 1) == 0 ? local.min.x : local.max.x,
                    (i & 2) == 0 ? local.min.y : local.max.y,
                    (i & 4) == 0 ? local.min.z : local.max.z));
                bottom = Mathf.Min(bottom, corners[i].y);
            }

            Vector3 right = matrix.MultiplyVector(Vector3.right);
            Vector2 axis = new(right.x, right.z);
            if (bottom > maxHeight || axis.sqrMagnitude < 0.000001f)
            {
                continue;
            }

            axis.Normalize();
            Vector2 across = new(-axis.y, axis.x);
            Vector2 min = new(float.MaxValue, float.MaxValue);
            Vector2 max = new(float.MinValue, float.MinValue);
            foreach (Vector3 corner in corners)
            {
                Vector2 point = new(corner.x, corner.z);
                Vector2 projected = new(Vector2.Dot(point, axis), Vector2.Dot(point, across));
                min = Vector2.Min(min, projected);
                max = Vector2.Max(max, projected);
            }

            Vector2 middle = (min + max) * 0.5f;
            boxes.Add(new GardenBox(axis * middle.x + across * middle.y, axis, (max - min) * 0.5f));
        }

        return boxes;
    }

    /// <summary>
    /// root 아래 LOD0 렌더러(LODGroup이 없으면 모든 렌더러)의 메시 상자를 root 기준 평면 상자 하나로 모읍니다.
    /// 나무 가지처럼 콜라이더가 없는 부분이 위에서 봤을 때 차지하는 폭을 잽니다.
    /// </summary>
    public static GardenBox FromRenderers(GameObject root)
    {
        LODGroup lodGroup = root.GetComponentInChildren<LODGroup>(true);
        Renderer[] renderers = lodGroup != null ? lodGroup.GetLODs()[0].renderers : root.GetComponentsInChildren<Renderer>(true);
        Matrix4x4 toRoot = root.transform.worldToLocalMatrix;
        Vector2 min = new(float.MaxValue, float.MaxValue);
        Vector2 max = new(float.MinValue, float.MinValue);
        foreach (Renderer renderer in renderers)
        {
            MeshFilter filter = renderer != null ? renderer.GetComponent<MeshFilter>() : null;
            if (filter == null || filter.sharedMesh == null)
            {
                continue;
            }

            Matrix4x4 matrix = toRoot * filter.transform.localToWorldMatrix;
            Bounds local = filter.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = matrix.MultiplyPoint3x4(new Vector3(
                    (i & 1) == 0 ? local.min.x : local.max.x,
                    (i & 2) == 0 ? local.min.y : local.max.y,
                    (i & 4) == 0 ? local.min.z : local.max.z));
                min = Vector2.Min(min, new Vector2(corner.x, corner.z));
                max = Vector2.Max(max, new Vector2(corner.x, corner.z));
            }
        }

        return new GardenBox((min + max) * 0.5f, Vector2.right, (max - min) * 0.5f);
    }

    /// <summary>
    /// 같은 평면 위 다른 상자와 겹치는지 봅니다. 두 상자의 축 네 개 어느 쪽으로 비춰도 떨어져 있지 않으면 겹칩니다.
    /// </summary>
    public bool Overlaps(GardenBox other)
    {
        Vector2 offset = other.Center - Center;
        return !IsSeparated(offset, other, Axis) &&
               !IsSeparated(offset, other, Across) &&
               !IsSeparated(offset, other, other.Axis) &&
               !IsSeparated(offset, other, other.Across);
    }

    private Vector2 Across => new(-Axis.y, Axis.x);

    private bool IsSeparated(Vector2 offset, GardenBox other, Vector2 axis)
    {
        return Mathf.Abs(Vector2.Dot(offset, axis)) > Extent(axis) + other.Extent(axis);
    }

    // axis 방향으로 비췄을 때의 반폭입니다.
    private float Extent(Vector2 axis)
    {
        return HalfSize.x * Mathf.Abs(Vector2.Dot(Axis, axis)) + HalfSize.y * Mathf.Abs(Vector2.Dot(Across, axis));
    }
}

/// <summary>
/// 건물·도착 자리가 차지하는 바닥입니다. 배치 계산은 사각형을 쓰고, 나무·소품이 건물을 피할 때는 실제 평면 상자(Boxes)가 있으면 그것을 씁니다.
/// </summary>
public readonly struct GardenFootprint
{
    // 사각형에서 이보다 먼 점은 사각형 거리로 끝내 상자 계산을 줄입니다.
    private const float BoxReach = 10f;

    public GardenFootprint(GardenFootprintKind kind, GardenPose pose, Rect localRect, IReadOnlyList<GardenBox> boxes = null)
    {
        Kind = kind;
        Pose = pose;
        LocalRect = localRect;
        Boxes = boxes;
    }

    public GardenFootprintKind Kind { get; }
    public GardenPose Pose { get; }
    public Rect LocalRect { get; }
    /// <summary>위에서 본 실제 평면 상자입니다. 없으면 사각형만 씁니다.</summary>
    public IReadOnlyList<GardenBox> Boxes { get; }

    /// <summary>
    /// 바닥 바깥까지의 거리(m)입니다. 안이면 0입니다.
    /// </summary>
    public float DistanceTo(Vector2 world)
    {
        float rectDistance = Pose.DistanceToRect(LocalRect, world);
        return Boxes == null || rectDistance > BoxReach ? rectDistance : GardenBox.Distance(Boxes, Pose.ToLocal(world));
    }

    /// <summary>
    /// pose 기준 로컬 상자(scale배)가 이 바닥과 겹치는지 봅니다. 실제 평면 상자가 있으면 그것과, 없으면 사각형과 견줍니다.
    /// </summary>
    public bool Overlaps(GardenPose pose, GardenBox box, float scale)
    {
        // 상자가 닿을 수 있는 가장 먼 거리보다 멀면 바로 끝냅니다.
        if (DistanceTo(pose.Position) > (box.Center.magnitude + box.HalfSize.magnitude) * scale)
        {
            return false;
        }

        Vector2 axis = pose.Right * box.Axis.x + pose.Forward * box.Axis.y;
        GardenBox local = new(
            Pose.ToLocal(pose.ToWorld(box.Center * scale)),
            new Vector2(Vector2.Dot(axis, Pose.Right), Vector2.Dot(axis, Pose.Forward)),
            box.HalfSize * scale);
        if (Boxes == null)
        {
            return new GardenBox(LocalRect.center, Vector2.right, LocalRect.size * 0.5f).Overlaps(local);
        }

        foreach (GardenBox floor in Boxes)
        {
            if (floor.Overlaps(local))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// 지형 전체를 1m 간격 점으로 덮는 바닥 정보입니다. 울타리·길까지의 거리, 다질 자리, 최종 높이를 담고,
/// 0.5m 간격 점유 격자로 묘비·소품·나무가 겹치지 않게 합니다. 지형 칠과 오브젝트 배치가 같이 읽습니다.
/// 지형 풀 밀도는 0.25m 칸에 따로 두어, 놓은 건물·장식의 실제 바닥 아래만 부드러운 가장자리로 비웁니다.
/// </summary>
public sealed class GardenMap
{
    private const float Diagonal = 1.41421356f;
    private const float SeedRadius = 1.5f;
    private const float SampleStep = 0.25f;
    private const float OccupancyCell = 0.5f;
    private const float GrassCell = 0.25f;
    // 건물 바닥 바깥으로 풀이 되살아나는 폭(m)입니다.
    private const float FloorGrassSoftness = 0.3f;

    private readonly bool[] occupancy;
    private readonly int occupancySize;
    private readonly float[] grassDensity;
    private readonly int grassSize;

    public GardenMap(Rect terrainRect, GardenLayout.Result layout, List<GardenPad> pads, List<GardenFootprint> footprints)
    {
        Origin = terrainRect.min;
        Size = Mathf.RoundToInt(terrainRect.width) + 1;
        Layout = layout;
        Pads = pads;
        Footprints = footprints;
        int count = Size * Size;
        FenceDistance = new float[count];
        PathDistance = new float[count];
        Height = new float[count];
        occupancySize = Mathf.CeilToInt(terrainRect.width / OccupancyCell);
        occupancy = new bool[occupancySize * occupancySize];
        grassSize = Mathf.CeilToInt(terrainRect.width / GrassCell);
        grassDensity = new float[grassSize * grassSize];
        Fill(grassDensity, 1f);

        BuildFenceDistance();
        BuildPathDistance();
    }

    public Vector2 Origin { get; }
    /// <summary>한 변의 점 개수입니다. 점 간격은 1m입니다.</summary>
    public int Size { get; }
    public GardenLayout.Result Layout { get; }
    public List<GardenPad> Pads { get; }
    public List<GardenFootprint> Footprints { get; }
    /// <summary>울타리 둘레까지의 거리(m)입니다. 안쪽은 음수입니다.</summary>
    public float[] FenceDistance { get; }
    /// <summary>가장 가까운 길 가장자리까지의 거리(m)입니다. 길 안쪽은 음수라 가장자리 흔들림이 길 한가운데까지 닿지 않습니다.</summary>
    public float[] PathDistance { get; }
    public float[] Height { get; }

    public Vector2 PointOf(int index)
    {
        return Origin + new Vector2(index % Size, index / Size);
    }

    public float Sample(float[] field, Vector2 world)
    {
        float x = Mathf.Clamp(world.x - Origin.x, 0f, Size - 1.001f);
        float z = Mathf.Clamp(world.y - Origin.y, 0f, Size - 1.001f);
        int x0 = (int)x;
        int z0 = (int)z;
        float tx = x - x0;
        float tz = z - z0;
        int i = z0 * Size + x0;
        float bottom = Mathf.Lerp(field[i], field[i + 1], tx);
        float top = Mathf.Lerp(field[i + Size], field[i + Size + 1], tx);
        return Mathf.Lerp(bottom, top, tz);
    }

    /// <summary>
    /// 땅 높이입니다. 1m 칸 사이를 Catmull-Rom 곡선으로 이어 칸 경계에서 경사가 꺾이지 않게 합니다.
    /// 지형에 옮겨 쓰는 높이와 물체를 세우는 높이가 모두 이 값을 씁니다.
    /// </summary>
    public float SampleHeight(Vector2 world)
    {
        float x = Mathf.Clamp(world.x - Origin.x, 0f, Size - 1.001f);
        float z = Mathf.Clamp(world.y - Origin.y, 0f, Size - 1.001f);
        int x0 = (int)x;
        int z0 = (int)z;
        float tx = x - x0;
        float tz = z - z0;
        return CatmullRom(HeightRow(x0, z0 - 1, tx), HeightRow(x0, z0, tx), HeightRow(x0, z0 + 1, tx), HeightRow(x0, z0 + 2, tx), tz);
    }

    private float HeightRow(int x0, int z, float t)
    {
        int row = Mathf.Clamp(z, 0, Size - 1) * Size;
        return CatmullRom(
            Height[row + Mathf.Max(x0 - 1, 0)],
            Height[row + x0],
            Height[row + x0 + 1],
            Height[row + Mathf.Min(x0 + 2, Size - 1)],
            t);
    }

    private static float CatmullRom(float p0, float p1, float p2, float p3, float t)
    {
        return 0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t * t + (3f * (p1 - p2) + p3 - p0) * t * t * t);
    }

    public Vector3 GroundPoint(Vector2 world, float offset = 0f)
    {
        return new Vector3(world.x, SampleHeight(world) + offset, world.y);
    }

    /// <summary>
    /// 경사진 땅에 반경 radius(m)인 바닥을 똑바로 세울 때, 내리막 쪽 가장자리가 뜨지 않게 반경 × 경사만큼 더 묻은 점입니다.
    /// </summary>
    public Vector3 GroundPointOnSlope(Vector2 world, float radius, float offset = 0f)
    {
        return GroundPoint(world, offset - radius * Gradient(world));
    }

    /// <summary>
    /// 그 자리 땅의 경사각(도)입니다.
    /// </summary>
    public float Slope(Vector2 world)
    {
        return Mathf.Atan(Gradient(world)) * Mathf.Rad2Deg;
    }

    // 1m 갈 때 오르내리는 높이(가장 가파른 방향)입니다.
    private float Gradient(Vector2 world)
    {
        float dx = SampleHeight(world + new Vector2(0.5f, 0f)) - SampleHeight(world - new Vector2(0.5f, 0f));
        float dz = SampleHeight(world + new Vector2(0f, 0.5f)) - SampleHeight(world - new Vector2(0f, 0.5f));
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    public bool IsFree(Vector2 world, float radius)
    {
        bool isFree = true;
        VisitOccupancy(world, radius, index => isFree &= !occupancy[index]);
        return isFree;
    }

    public void Occupy(Vector2 world, float radius)
    {
        VisitOccupancy(world, radius, index => occupancy[index] = true);
    }

    public void OccupyRect(GardenPose pose, Rect localRect)
    {
        VisitRect(pose, localRect, point => Occupy(point, 0f));
    }

    /// <summary>
    /// 자세를 둔 평면 상자 합집합에서 margin(m) 안쪽 칸을 점유합니다. 건물 모양 밖 빈 모서리는 비워 둡니다.
    /// </summary>
    public void OccupyBoxes(GardenPose pose, IReadOnlyList<GardenBox> boxes, float margin)
    {
        foreach (GardenBox box in boxes)
        {
            Vector2 extent = new(
                Mathf.Abs(box.Axis.x) * box.HalfSize.x + Mathf.Abs(box.Axis.y) * box.HalfSize.y + margin,
                Mathf.Abs(box.Axis.y) * box.HalfSize.x + Mathf.Abs(box.Axis.x) * box.HalfSize.y + margin);
            Rect around = Rect.MinMaxRect(box.Center.x - extent.x, box.Center.y - extent.y, box.Center.x + extent.x, box.Center.y + extent.y);
            VisitRect(pose, around, point =>
            {
                if (box.Distance(pose.ToLocal(point)) <= margin)
                {
                    Occupy(point, 0f);
                }
            });
        }
    }

    private void VisitRect(GardenPose pose, Rect localRect, System.Action<Vector2> visit)
    {
        Rect bounds = WorldBounds(pose, localRect);
        for (float z = bounds.yMin; z <= bounds.yMax; z += OccupancyCell)
        {
            for (float x = bounds.xMin; x <= bounds.xMax; x += OccupancyCell)
            {
                Vector2 point = new(x, z);
                if (pose.DistanceToRect(localRect, point) <= 0f)
                {
                    visit(point);
                }
            }
        }
    }

    /// <summary>
    /// 그 자리 지형 풀 밀도 배율(0~1)입니다.
    /// </summary>
    public float GrassDensity(Vector2 world)
    {
        int x = Mathf.FloorToInt((world.x - Origin.x) / GrassCell);
        int z = Mathf.FloorToInt((world.y - Origin.y) / GrassCell);
        return x >= 0 && z >= 0 && x < grassSize && z < grassSize ? grassDensity[z * grassSize + x] : 1f;
    }

    /// <summary>
    /// 자세를 둔 건물·장식의 바닥 평면 상자 아래 풀을 지우고, 상자 합집합 바깥으로 짧게 원래 밀도로 돌아오게 합니다.
    /// 합집합까지의 거리로 계산해 상자 이음매에 풀이 비치지 않습니다.
    /// </summary>
    public void ClearGrassUnder(GardenPose pose, IReadOnlyList<GardenBox> floor)
    {
        if (floor.Count == 0)
        {
            return;
        }

        Vector2 min = new(float.MaxValue, float.MaxValue);
        Vector2 max = new(float.MinValue, float.MinValue);
        foreach (GardenBox box in floor)
        {
            Vector2 extent = new(
                Mathf.Abs(box.Axis.x) * box.HalfSize.x + Mathf.Abs(box.Axis.y) * box.HalfSize.y,
                Mathf.Abs(box.Axis.y) * box.HalfSize.x + Mathf.Abs(box.Axis.x) * box.HalfSize.y);
            Rect bounds = WorldBounds(pose, Rect.MinMaxRect(
                box.Center.x - extent.x - FloorGrassSoftness,
                box.Center.y - extent.y - FloorGrassSoftness,
                box.Center.x + extent.x + FloorGrassSoftness,
                box.Center.y + extent.y + FloorGrassSoftness));
            min = Vector2.Min(min, bounds.min);
            max = Vector2.Max(max, bounds.max);
        }

        VisitGrass(min, max, point =>
            GardenTerrainPainter.SmoothStep(GardenBox.Distance(floor, pose.ToLocal(point)) / FloorGrassSoftness));
    }

    private void VisitGrass(Vector2 min, Vector2 max, System.Func<Vector2, float> density)
    {
        int minX = Mathf.Max(0, Mathf.FloorToInt((min.x - Origin.x) / GrassCell));
        int maxX = Mathf.Min(grassSize - 1, Mathf.FloorToInt((max.x - Origin.x) / GrassCell));
        int minZ = Mathf.Max(0, Mathf.FloorToInt((min.y - Origin.y) / GrassCell));
        int maxZ = Mathf.Min(grassSize - 1, Mathf.FloorToInt((max.y - Origin.y) / GrassCell));
        for (int z = minZ; z <= maxZ; z++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                Vector2 point = Origin + new Vector2((x + 0.5f) * GrassCell, (z + 0.5f) * GrassCell);
                int index = z * grassSize + x;
                grassDensity[index] = Mathf.Min(grassDensity[index], density(point));
            }
        }
    }

    /// <summary>
    /// 해당 종류 자리 가운데 가장 가까운 바닥까지의 거리(m)입니다. 실제 평면 상자가 있으면 그것을 씁니다. 안이면 0, 그런 자리가 없으면 아주 큰 값입니다.
    /// </summary>
    public float DistanceToFootprint(Vector2 world, GardenFootprintKind kind)
    {
        float best = float.MaxValue;
        foreach (GardenFootprint footprint in Footprints)
        {
            if (footprint.Kind == kind)
            {
                best = Mathf.Min(best, footprint.DistanceTo(world));
            }
        }

        return best;
    }

    /// <summary>
    /// 저택·교회·지하묘실 바닥에서 margin(m) 안에 있는지 봅니다.
    /// </summary>
    public bool IsNearBuilding(Vector2 world, float margin)
    {
        foreach (GardenFootprint footprint in Footprints)
        {
            if (footprint.Kind is GardenFootprintKind.Mansion or GardenFootprintKind.Church or GardenFootprintKind.Crypt &&
                footprint.DistanceTo(world) <= margin)
            {
                return true;
            }
        }

        return false;
    }

    private void VisitOccupancy(Vector2 world, float radius, System.Action<int> visit)
    {
        int minX = Mathf.FloorToInt((world.x - radius - Origin.x) / OccupancyCell);
        int maxX = Mathf.FloorToInt((world.x + radius - Origin.x) / OccupancyCell);
        int minZ = Mathf.FloorToInt((world.y - radius - Origin.y) / OccupancyCell);
        int maxZ = Mathf.FloorToInt((world.y + radius - Origin.y) / OccupancyCell);
        for (int z = Mathf.Max(0, minZ); z <= Mathf.Min(occupancySize - 1, maxZ); z++)
        {
            for (int x = Mathf.Max(0, minX); x <= Mathf.Min(occupancySize - 1, maxX); x++)
            {
                visit(z * occupancySize + x);
            }
        }
    }

    private static Rect WorldBounds(GardenPose pose, Rect localRect)
    {
        Vector2 min = new(float.MaxValue, float.MaxValue);
        Vector2 max = new(float.MinValue, float.MinValue);
        foreach (Vector2 corner in new[]
                 {
                     new Vector2(localRect.xMin, localRect.yMin), new Vector2(localRect.xMax, localRect.yMin),
                     new Vector2(localRect.xMin, localRect.yMax), new Vector2(localRect.xMax, localRect.yMax)
                 })
        {
            Vector2 world = pose.ToWorld(corner);
            min = Vector2.Min(min, world);
            max = Vector2.Max(max, world);
        }

        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    // 울타리 선 가까운 점에 정확한 거리를 심고 나머지는 두 번 훑어 퍼뜨립니다(챔퍼 거리 변환). 그 뒤 안쪽을 음수로 바꿉니다.
    private void BuildFenceDistance()
    {
        Fill(FenceDistance, float.MaxValue);
        IReadOnlyList<Vector2> outline = Layout.Fence.Outline;
        for (int i = 0; i < outline.Count; i++)
        {
            SeedSegment(FenceDistance, outline[i], outline[(i + 1) % outline.Count], 0f);
        }

        Propagate(FenceDistance);
        for (int i = 0; i < FenceDistance.Length; i++)
        {
            if (Layout.Fence.Contains(PointOf(i)))
            {
                FenceDistance[i] = -FenceDistance[i];
            }
        }
    }

    // 길 가까운 점에는 길 안쪽이 음수인 정확한 거리를 심고, 먼 점은 바깥쪽 거리만 퍼뜨립니다.
    // 음수를 그대로 퍼뜨리면 길 가장자리 바깥 값이 안쪽 값에 끌려 작아지므로, 퍼뜨릴 때는 0 아래를 잘라 둡니다.
    private void BuildPathDistance()
    {
        float[] exact = new float[PathDistance.Length];
        Fill(exact, float.MaxValue);
        foreach (GardenPath path in Layout.Paths)
        {
            for (int i = 0; i < path.Points.Count - 1; i++)
            {
                SeedSegment(exact, path.Points[i], path.Points[i + 1], path.Width * 0.5f);
            }
        }

        for (int i = 0; i < exact.Length; i++)
        {
            PathDistance[i] = Mathf.Max(0f, exact[i]);
        }

        Propagate(PathDistance);
        for (int i = 0; i < exact.Length; i++)
        {
            if (exact[i] != float.MaxValue)
            {
                PathDistance[i] = exact[i];
            }
        }
    }

    private void SeedSegment(float[] field, Vector2 a, Vector2 b, float halfWidth)
    {
        float length = Vector2.Distance(a, b);
        int steps = Mathf.Max(1, Mathf.CeilToInt(length / SampleStep));
        float radius = SeedRadius + halfWidth;
        for (int s = 0; s <= steps; s++)
        {
            Vector2 sample = Vector2.Lerp(a, b, (float)s / steps);
            int minX = Mathf.Max(0, Mathf.FloorToInt(sample.x - radius - Origin.x));
            int maxX = Mathf.Min(Size - 1, Mathf.CeilToInt(sample.x + radius - Origin.x));
            int minZ = Mathf.Max(0, Mathf.FloorToInt(sample.y - radius - Origin.y));
            int maxZ = Mathf.Min(Size - 1, Mathf.CeilToInt(sample.y + radius - Origin.y));
            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    int index = z * Size + x;
                    float distance = Vector2.Distance(PointOf(index), sample) - halfWidth;
                    if (distance < field[index])
                    {
                        field[index] = distance;
                    }
                }
            }
        }
    }

    private void Propagate(float[] field)
    {
        for (int z = 0; z < Size; z++)
        {
            for (int x = 0; x < Size; x++)
            {
                int i = z * Size + x;
                float value = field[i];
                if (x > 0) value = Mathf.Min(value, field[i - 1] + 1f);
                if (z > 0) value = Mathf.Min(value, field[i - Size] + 1f);
                if (x > 0 && z > 0) value = Mathf.Min(value, field[i - Size - 1] + Diagonal);
                if (x < Size - 1 && z > 0) value = Mathf.Min(value, field[i - Size + 1] + Diagonal);
                field[i] = value;
            }
        }

        for (int z = Size - 1; z >= 0; z--)
        {
            for (int x = Size - 1; x >= 0; x--)
            {
                int i = z * Size + x;
                float value = field[i];
                if (x < Size - 1) value = Mathf.Min(value, field[i + 1] + 1f);
                if (z < Size - 1) value = Mathf.Min(value, field[i + Size] + 1f);
                if (x < Size - 1 && z < Size - 1) value = Mathf.Min(value, field[i + Size + 1] + Diagonal);
                if (x > 0 && z < Size - 1) value = Mathf.Min(value, field[i + Size - 1] + Diagonal);
                field[i] = value;
            }
        }
    }

    private static void Fill(float[] field, float value)
    {
        for (int i = 0; i < field.Length; i++)
        {
            field[i] = value;
        }
    }
}
