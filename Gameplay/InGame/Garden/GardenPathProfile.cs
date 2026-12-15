using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 길마다 가운데 선을 따라 높이 곡선을 만들고, 격자 칸마다 가장 가까운 길의 높이와 길 가장자리까지의 거리를 담습니다.
/// 길은 길 방향으로만 다듬어 언덕을 따라 오르내리고, 가로로는 같은 높이라 옆으로 기울지 않습니다.
/// 다진 자리 안과 앞서 낸 길과 만나는 곳은 그 높이로 고정하고, 고정 구간 앞뒤는 길 다듬기 폭에 걸쳐 곡선으로 이어 붙여 턱이 없게 합니다.
/// 길이 다진 자리 옆을 지날 때는 그 자리 둑 범위 안으로 맞춰, 가로 수평을 지킨 채 바닥과 이어지게 합니다.
/// 찻길은 정문 쪽부터 경사 상한 안으로 자르므로, 더 가파른 땅은 높이 계산에서 둑으로 깎거나 메웁니다.
/// </summary>
public static class GardenPathProfile
{
    private const float SampleSpacing = 1f;
    // 길 높이를 둘레 칸에 옮기는 거리(m)입니다. 찻길을 깊게 깎은 둑 바깥까지 닿게 넉넉히 잡습니다.
    private const float Reach = 40f;

    private sealed class Profile
    {
        public List<Vector2> Points;
        public float[] Heights;
        public float HalfWidth;
    }

    /// <summary>
    /// ground는 다지기 전 땅 높이, smoothRadius는 길 방향으로 평균할 앞뒤 칸 수, roadGrade는 찻길이 1m에 오르내릴 수 있는 높이입니다.
    /// bankSlope·bankWidth는 다진 자리 둘레 둑의 가장 가파른 기울기와 둥근 폭입니다(GardenTerrainPainter.BankLimit).
    /// height와 edgeDistance는 격자 크기 배열로, 길이 닿지 않는 칸의 edgeDistance는 float.MaxValue입니다. 길 안쪽 거리는 음수입니다.
    /// </summary>
    public static void Build(
        GardenMap map,
        float[] ground,
        int smoothRadius,
        float roadGrade,
        float bankSlope,
        float bankWidth,
        float[] height,
        float[] edgeDistance)
    {
        Array.Fill(edgeDistance, float.MaxValue);
        // 고정 높이에 이어 붙이는 거리(칸 수)입니다. 길을 다듬는 평균 폭과 같습니다.
        int tieIn = smoothRadius * 2 + 1;
        List<Profile> done = new();
        foreach (GardenPath path in map.Layout.Paths)
        {
            float halfWidth = path.Width * 0.5f;
            List<Vector2> points = Resample(path.Points);
            float[] target = new float[points.Count];
            bool[] pinned = new bool[points.Count];
            for (int k = 0; k < points.Count; k++)
            {
                if (TryPadHeight(map, points[k], out float padHeight))
                {
                    target[k] = padHeight;
                    pinned[k] = true;
                }
                else if (TryProfileHeight(done, points[k], out float joined))
                {
                    target[k] = joined;
                    pinned[k] = true;
                }
                else
                {
                    target[k] = map.Sample(ground, points[k]);
                }
            }

            float[] heights = Settle(map, points, halfWidth, target, pinned, smoothRadius, tieIn, bankSlope, bankWidth);
            if (path.IsRoad)
            {
                LimitGrade(points, heights, roadGrade);
                // 자른 곳의 꺾임을 둥글게 다듬은 뒤, 고정 자리와 만나는 곳이 상한을 넘지 않게 한 번 더 자릅니다.
                heights = Settle(map, points, halfWidth, heights, pinned, smoothRadius, tieIn, bankSlope, bankWidth);
                LimitGrade(points, heights, roadGrade);
                CrossCrest(map, ground, points, heights, roadGrade);
            }

            Profile profile = new() { Points = points, Heights = heights, HalfWidth = halfWidth };
            done.Add(profile);
            Stamp(map, profile, height, edgeDistance);
        }
    }

    // 길이를 따라 SampleSpacing마다 짚습니다. 원래 점 간격과 상관없이 고르게 짚어야 평균 폭과 경사 상한이 m 단위로 맞습니다.
    private static List<Vector2> Resample(List<Vector2> source)
    {
        List<Vector2> points = new() { source[0] };
        float sinceLast = 0f;
        for (int i = 0; i < source.Count - 1; i++)
        {
            Vector2 a = source[i];
            Vector2 b = source[i + 1];
            float length = Vector2.Distance(a, b);
            float position = SampleSpacing - sinceLast;
            while (position <= length)
            {
                points.Add(Vector2.Lerp(a, b, position / length));
                position += SampleSpacing;
            }

            sinceLast = length - (position - SampleSpacing);
        }

        if (sinceLast > 0.01f)
        {
            points.Add(source[^1]);
        }

        return points;
    }

    private static bool TryPadHeight(GardenMap map, Vector2 point, out float height)
    {
        foreach (GardenPad pad in map.Pads)
        {
            if (pad.Pose.DistanceToRect(pad.LocalRect, point) <= 0f)
            {
                height = pad.Height;
                return true;
            }
        }

        height = 0f;
        return false;
    }

    // 앞서 낸 길 폭 안이면 그 길의 높이입니다. 곁길이 큰 길에 합류하는 곳에서 두 길 높이를 맞춥니다.
    private static bool TryProfileHeight(List<Profile> profiles, Vector2 point, out float height)
    {
        foreach (Profile profile in profiles)
        {
            for (int k = 0; k < profile.Points.Count - 1; k++)
            {
                float distance = SegmentDistance(profile.Points[k], profile.Points[k + 1], point, out float t);
                if (distance <= profile.HalfWidth)
                {
                    height = Mathf.Lerp(profile.Heights[k], profile.Heights[k + 1], t);
                    return true;
                }
            }
        }

        height = 0f;
        return false;
    }

    // 길 방향으로 다듬고, 고정 높이에 이어 붙인 뒤, 다진 자리 둑 범위 안으로 맞춥니다. 고정한 칸의 값은 values에 있습니다.
    private static float[] Settle(
        GardenMap map,
        List<Vector2> points,
        float halfWidth,
        float[] values,
        bool[] pinned,
        int radius,
        int tieIn,
        float bankSlope,
        float bankWidth)
    {
        float[] heights = Average(values, radius);
        TieIn(heights, values, pinned, tieIn);
        for (int k = 0; k < points.Count; k++)
        {
            if (pinned[k])
            {
                continue;
            }

            foreach (GardenPad pad in map.Pads)
            {
                // 길 폭 가운데 다진 자리에 가장 가까운 가장자리까지 둑 범위를 지켜, 길이 가로 수평인 채로 바닥과 이어지게 합니다.
                float limit = GardenTerrainPainter.BankLimit(pad.Pose.DistanceToRect(pad.LocalRect, points[k]) - halfWidth, bankSlope, bankWidth);
                heights[k] = Mathf.Clamp(heights[k], pad.Height - limit, pad.Height + limit);
            }
        }

        return heights;
    }

    // 앞뒤 radius칸을 평균합니다. 양 끝은 있는 칸만 평균합니다.
    private static float[] Average(float[] values, int radius)
    {
        float[] result = new float[values.Length];
        for (int k = 0; k < values.Length; k++)
        {
            float sum = 0f;
            int count = 0;
            for (int j = Mathf.Max(0, k - radius); j <= Mathf.Min(values.Length - 1, k + radius); j++)
            {
                sum += values[j];
                count++;
            }

            result[k] = sum / count;
        }

        return result;
    }

    // 고정한 칸은 고정 높이로 두고, 고정 구간 끝마다 "고정 높이 − 다듬은 높이" 차이를 tieIn칸에 걸쳐 S자 곡선으로 0까지 줄여 더합니다.
    // 두 고정 구간 사이가 tieIn의 두 배보다 짧으면 두 차이를 S자 곡선으로 바로 잇습니다. 그래서 고정 구간과 만나는 곳에 턱이 없습니다.
    private static void TieIn(float[] heights, float[] values, bool[] pinned, int tieIn)
    {
        int count = heights.Length;
        List<(int index, float offset)> edges = new();
        for (int k = 0; k < count; k++)
        {
            if (pinned[k] && ((k > 0 && !pinned[k - 1]) || (k < count - 1 && !pinned[k + 1])))
            {
                edges.Add((k, values[k] - heights[k]));
            }
        }

        float[] offsets = new float[count];
        int next = 0;
        for (int k = 0; k < count; k++)
        {
            if (pinned[k])
            {
                continue;
            }

            while (next < edges.Count && edges[next].index < k)
            {
                next++;
            }

            bool hasLeft = next > 0;
            bool hasRight = next < edges.Count;
            (int index, float offset) left = hasLeft ? edges[next - 1] : default;
            (int index, float offset) right = hasRight ? edges[next] : default;
            if (hasLeft && hasRight && right.index - left.index <= tieIn * 2)
            {
                offsets[k] = Mathf.Lerp(left.offset, right.offset, GardenTerrainPainter.SmoothStep((float)(k - left.index) / (right.index - left.index)));
                continue;
            }

            if (hasLeft)
            {
                offsets[k] += left.offset * (1f - GardenTerrainPainter.SmoothStep((float)(k - left.index) / tieIn));
            }

            if (hasRight)
            {
                offsets[k] += right.offset * (1f - GardenTerrainPainter.SmoothStep((float)(right.index - k) / tieIn));
            }
        }

        for (int k = 0; k < count; k++)
        {
            heights[k] = pinned[k] ? values[k] : heights[k] + offsets[k];
        }
    }

    // 찻길은 지나는 땅이 가장 높은 곳(지형 끝 테두리 꼭대기)에서 고개를 넘듯 내려가게 합니다.
    // 꼭대기를 깎은 깊이 그대로 땅을 따라 내려가되 경사 상한 안에서만 내려가고 다시 오르지 않으므로,
    // 정원에서 보면 길이 꼭대기 너머로 사라지고 그 너머 길과 지형 끝은 꼭대기에 가려집니다.
    private static void CrossCrest(GardenMap map, float[] ground, List<Vector2> points, float[] heights, float grade)
    {
        float[] along = new float[points.Count];
        int crest = 0;
        for (int k = 0; k < points.Count; k++)
        {
            along[k] = map.Sample(ground, points[k]);
            if (along[k] > along[crest])
            {
                crest = k;
            }
        }

        float cut = along[crest] - heights[crest];
        for (int k = crest + 1; k < heights.Length; k++)
        {
            float step = grade * Vector2.Distance(points[k - 1], points[k]);
            heights[k] = Mathf.Min(Mathf.Max(Mathf.Min(heights[k], along[k] - cut), heights[k - 1] - step), heights[k - 1]);
        }
    }

    // 정문 쪽부터 한 칸씩, 앞 칸보다 grade × 거리 넘게 오르내리지 않게 자릅니다.
    private static void LimitGrade(List<Vector2> points, float[] heights, float grade)
    {
        for (int k = 1; k < heights.Length; k++)
        {
            float step = grade * Vector2.Distance(points[k - 1], points[k]);
            heights[k] = Mathf.Clamp(heights[k], heights[k - 1] - step, heights[k - 1] + step);
        }
    }

    // 길 구간마다 둘레 칸에 가운데 선 높이를 옮기고, 더 가까운 길이 있으면 그 길을 씁니다.
    private static void Stamp(GardenMap map, Profile profile, float[] height, float[] edgeDistance)
    {
        float reach = Reach + profile.HalfWidth;
        for (int k = 0; k < profile.Points.Count - 1; k++)
        {
            Vector2 a = profile.Points[k];
            Vector2 b = profile.Points[k + 1];
            int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - reach - map.Origin.x));
            int maxX = Mathf.Min(map.Size - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + reach - map.Origin.x));
            int minZ = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - reach - map.Origin.y));
            int maxZ = Mathf.Min(map.Size - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + reach - map.Origin.y));
            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    int index = z * map.Size + x;
                    float edge = SegmentDistance(a, b, map.PointOf(index), out float t) - profile.HalfWidth;
                    if (edge < edgeDistance[index] && edge <= Reach)
                    {
                        edgeDistance[index] = edge;
                        height[index] = Mathf.Lerp(profile.Heights[k], profile.Heights[k + 1], t);
                    }
                }
            }
        }
    }

    private static float SegmentDistance(Vector2 a, Vector2 b, Vector2 point, out float t)
    {
        Vector2 ab = b - a;
        float lengthSquared = ab.sqrMagnitude;
        t = lengthSquared > 0f ? Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSquared) : 0f;
        return Vector2.Distance(point, a + ab * t);
    }
}
