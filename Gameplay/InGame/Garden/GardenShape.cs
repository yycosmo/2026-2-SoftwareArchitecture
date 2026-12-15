using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 닫힌 꺾은선 둘레입니다. 둘레 점은 Center를 기준으로 각도가 커지는 순서(위에서 볼 때 반시계)로 이어지고,
/// Center에서 둘레 어디든 가리지 않고 보입니다. 울타리는 꼭짓점 몇 개의 다각형, 무덤 영역은 촘촘한 점의 둥근 둘레로 만듭니다.
/// </summary>
public sealed class GardenShape
{
    private readonly List<Vector2> outline;

    private GardenShape(Vector2 center, List<Vector2> outline, float longAxisAngle, float longRadius, float shortRadius)
    {
        Center = center;
        this.outline = outline;
        LongAxisAngle = longAxisAngle;
        LongRadius = longRadius;
        ShortRadius = shortRadius;
        Vector2 min = new(float.MaxValue, float.MaxValue);
        Vector2 max = new(float.MinValue, float.MinValue);
        foreach (Vector2 point in outline)
        {
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }

        Bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    public Vector2 Center { get; }
    public Rect Bounds { get; }
    public IReadOnlyList<Vector2> Outline => outline;
    /// <summary>바탕 타원의 긴 축 방향(라디안, +X에서 +Z로 잰 각)입니다.</summary>
    public float LongAxisAngle { get; }
    public float LongRadius { get; }
    public float ShortRadius { get; }

    /// <summary>
    /// 꼭짓점을 그대로 잇는 다각형입니다. 꼭짓점은 Center 기준 반시계 순서여야 합니다.
    /// </summary>
    public static GardenShape Polygon(Vector2 center, List<Vector2> vertices, float longAxisAngle, float longRadius, float shortRadius)
    {
        return new GardenShape(center, vertices, longAxisAngle, longRadius, shortRadius);
    }

    /// <summary>
    /// 타원 반지름에 몇 번 오르내리는 물결을 더한 둥근 둘레를 count개 점으로 만듭니다.
    /// </summary>
    public static GardenShape Wavy(
        Vector2 center,
        float radiusX,
        float radiusZ,
        float rotation,
        int[] frequencies,
        float[] amplitudes,
        float[] phases,
        int count)
    {
        List<Vector2> points = new(count);
        for (int i = 0; i < count; i++)
        {
            float theta = i * Mathf.PI * 2f / count;
            float local = theta - rotation;
            float cos = Mathf.Cos(local) * radiusZ;
            float sin = Mathf.Sin(local) * radiusX;
            float radius = radiusX * radiusZ / Mathf.Sqrt(cos * cos + sin * sin);
            float wave = 1f;
            for (int k = 0; k < frequencies.Length; k++)
            {
                wave += amplitudes[k] * Mathf.Sin(frequencies[k] * theta + phases[k]);
            }

            points.Add(center + new Vector2(Mathf.Cos(theta), Mathf.Sin(theta)) * (radius * wave));
        }

        float longAxis = radiusX >= radiusZ ? rotation : rotation + Mathf.PI * 0.5f;
        return new GardenShape(center, points, longAxis, Mathf.Max(radiusX, radiusZ), Mathf.Min(radiusX, radiusZ));
    }

    /// <summary>
    /// 점이 둘레 안에 있는지 봅니다(교차 판정).
    /// </summary>
    public bool Contains(Vector2 point)
    {
        bool isInside = false;
        int count = outline.Count;
        for (int i = 0, j = count - 1; i < count; j = i++)
        {
            Vector2 a = outline[i];
            Vector2 b = outline[j];
            if ((a.y > point.y) != (b.y > point.y) &&
                point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
            {
                isInside = !isInside;
            }
        }

        return isInside;
    }

    /// <summary>
    /// 둘레선까지의 거리입니다. 안팎을 가리지 않습니다.
    /// </summary>
    public float Distance(Vector2 point)
    {
        int count = outline.Count;
        float best = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            Vector2 a = outline[i];
            Vector2 ab = outline[(i + 1) % count] - a;
            float t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / ab.sqrMagnitude);
            best = Mathf.Min(best, (a + ab * t - point).sqrMagnitude);
        }

        return Mathf.Sqrt(best);
    }

    /// <summary>
    /// 안쪽이면 음수, 바깥이면 양수인 둘레까지의 거리입니다.
    /// </summary>
    public float SignedDistance(Vector2 point)
    {
        float distance = Distance(point);
        return Contains(point) ? -distance : distance;
    }

    /// <summary>
    /// 점이 둘레 안쪽으로 depth(m) 이상 들어와 있는지 봅니다.
    /// </summary>
    public bool IsInsideBy(Vector2 point, float depth)
    {
        return Contains(point) && (depth <= 0f || Distance(point) >= depth);
    }

    /// <summary>
    /// Center에서 theta(라디안) 방향으로 둘레까지의 거리입니다.
    /// </summary>
    public float Radius(float theta)
    {
        Vector2 direction = new(Mathf.Cos(theta), Mathf.Sin(theta));
        float best = float.MaxValue;
        int count = outline.Count;
        for (int i = 0; i < count; i++)
        {
            Vector2 a = outline[i] - Center;
            Vector2 b = outline[(i + 1) % count] - Center;
            Vector2 edge = b - a;
            float denominator = Cross(direction, edge);
            if (Mathf.Abs(denominator) < 0.000001f)
            {
                continue;
            }

            float distance = Cross(a, edge) / denominator;
            float along = Cross(a, direction) / denominator;
            if (distance > 0f && along >= 0f && along <= 1f)
            {
                best = Mathf.Min(best, distance);
            }
        }

        return best == float.MaxValue ? 0f : best;
    }

    /// <summary>
    /// 둘레가 감싼 넓이(m²)입니다.
    /// </summary>
    public float Area()
    {
        return Area(outline);
    }

    /// <summary>
    /// 닫힌 꺾은선이 감싼 넓이(m²)입니다.
    /// </summary>
    public static float Area(IReadOnlyList<Vector2> points)
    {
        float sum = 0f;
        int count = points.Count;
        for (int i = 0; i < count; i++)
        {
            sum += Cross(points[i], points[(i + 1) % count]);
        }

        return Mathf.Abs(sum) * 0.5f;
    }

    private static float Cross(Vector2 a, Vector2 b)
    {
        return a.x * b.y - a.y * b.x;
    }
}
