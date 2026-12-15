using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 정원 오브젝트를 격자 티 없이 흩뿌리고 무리 짓는 공용 도구입니다.
/// 위치는 1/16m 정수 격자에 두고 간격은 정수 제곱거리로 비교해, 같은 시드면 모든 컴퓨터에서 같은 결과가 나옵니다.
/// </summary>
public static class GardenSampler
{
    private const int Scale = 16;
    private const int CandidatesPerPoint = 30;

    /// <summary>
    /// 서로 최소 간격을 지키며 고르게 흩뿌립니다(Bridson 방식). 간격은 자리마다 radiusAt(m)으로 달라질 수 있고,
    /// 두 점 사이는 둘 중 큰 간격을 지킵니다. 길·건물에 잘린 땅도 채우도록 최대 간격 두 배 칸마다 시작점을 하나씩 심고,
    /// 시작점이 막힌 자리에 떨어지면 칸 안에서 다시 고릅니다.
    /// </summary>
    public static List<Vector2> Poisson(
        Rect area,
        int seed,
        float minRadius,
        float maxRadius,
        Func<Vector2, float> radiusAt,
        Func<Vector2, bool> isAllowed)
    {
        System.Random random = new(seed);
        int minX = Mathf.FloorToInt(area.xMin * Scale);
        int minZ = Mathf.FloorToInt(area.yMin * Scale);
        int maxX = Mathf.CeilToInt(area.xMax * Scale);
        int maxZ = Mathf.CeilToInt(area.yMax * Scale);
        int smallest = Mathf.Max(2, Mathf.RoundToInt(minRadius * Scale));
        int largest = Mathf.Max(smallest, Mathf.RoundToInt(maxRadius * Scale));
        // 칸 한 변을 최소 간격/√2로 두어 한 칸에 점이 하나만 들어가게 합니다.
        int cell = Mathf.Max(1, smallest * 181 / 256);
        int width = (maxX - minX) / cell + 1;
        int height = (maxZ - minZ) / cell + 1;
        int reach = largest / cell + 1;
        int[] grid = new int[width * height];
        for (int i = 0; i < grid.Length; i++)
        {
            grid[i] = -1;
        }

        List<int> xs = new();
        List<int> zs = new();
        List<int> radii = new();
        List<int> active = new();

        bool TryAdd(int x, int z)
        {
            if (x < minX || z < minZ || x > maxX || z > maxZ)
            {
                return false;
            }

            Vector2 world = new(x / (float)Scale, z / (float)Scale);
            if (!isAllowed(world))
            {
                return false;
            }

            int radius = Mathf.Clamp(Mathf.RoundToInt(radiusAt(world) * Scale), smallest, largest);
            int gx = (x - minX) / cell;
            int gz = (z - minZ) / cell;
            for (int nz = Mathf.Max(0, gz - reach); nz <= Mathf.Min(height - 1, gz + reach); nz++)
            {
                for (int nx = Mathf.Max(0, gx - reach); nx <= Mathf.Min(width - 1, gx + reach); nx++)
                {
                    int other = grid[nz * width + nx];
                    if (other < 0)
                    {
                        continue;
                    }

                    long dx = x - xs[other];
                    long dz = z - zs[other];
                    long need = Math.Max(radius, radii[other]);
                    if (dx * dx + dz * dz < need * need)
                    {
                        return false;
                    }
                }
            }

            grid[gz * width + gx] = xs.Count;
            active.Add(xs.Count);
            xs.Add(x);
            zs.Add(z);
            radii.Add(radius);
            return true;
        }

        int step = largest * 2;
        for (int z = minZ; z <= maxZ; z += step)
        {
            for (int x = minX; x <= maxX; x += step)
            {
                for (int k = 0; k < CandidatesPerPoint; k++)
                {
                    if (TryAdd(x + random.Next(step), z + random.Next(step)))
                    {
                        break;
                    }
                }
            }
        }

        while (active.Count > 0)
        {
            int slot = random.Next(active.Count);
            int point = active[slot];
            int radius = radii[point];
            bool isPlaced = false;
            for (int k = 0; k < CandidatesPerPoint && !isPlaced; k++)
            {
                int dx = random.Next(-2 * radius, 2 * radius + 1);
                int dz = random.Next(-2 * radius, 2 * radius + 1);
                long distanceSquared = (long)dx * dx + (long)dz * dz;
                if (distanceSquared < (long)radius * radius || distanceSquared > 4L * radius * radius)
                {
                    continue;
                }

                isPlaced = TryAdd(xs[point] + dx, zs[point] + dz);
            }

            if (!isPlaced)
            {
                active[slot] = active[active.Count - 1];
                active.RemoveAt(active.Count - 1);
            }
        }

        List<Vector2> points = new(xs.Count);
        for (int i = 0; i < xs.Count; i++)
        {
            points.Add(new Vector2(xs[i] / (float)Scale, zs[i] / (float)Scale));
        }

        return points;
    }

    /// <summary>
    /// center에서 radius(m) 원 안의 한 점입니다. 정수 격자에서 원 밖 후보를 버리는 방식이라 어느 컴퓨터에서나 같습니다.
    /// </summary>
    public static Vector2 DiskPoint(System.Random random, Vector2 center, float radius)
    {
        int reach = Mathf.Max(1, Mathf.RoundToInt(radius * Scale));
        while (true)
        {
            int dx = random.Next(-reach, reach + 1);
            int dz = random.Next(-reach, reach + 1);
            if ((long)dx * dx + (long)dz * dz <= (long)reach * reach)
            {
                return center + new Vector2(dx / (float)Scale, dz / (float)Scale);
            }
        }
    }

    /// <summary>
    /// 해시 순서로 섞은 번호 목록입니다. 앞에서부터 쓰면 공간에 고르게 퍼진 일부를 고르게 됩니다.
    /// </summary>
    public static List<int> ShuffledIndices(int count, int stage)
    {
        List<int> indices = new(count);
        for (int i = 0; i < count; i++)
        {
            indices.Add(i);
        }

        indices.Sort((left, right) =>
        {
            int compare = GardenHash.Mix(stage, left).CompareTo(GardenHash.Mix(stage, right));
            return compare != 0 ? compare : left.CompareTo(right);
        });
        return indices;
    }

    /// <summary>
    /// 가중치대로 번호 하나를 고릅니다. 가중치 합이 0이면 -1입니다.
    /// </summary>
    public static int PickWeighted(IReadOnlyList<int> weights, int hash)
    {
        int total = 0;
        foreach (int weight in weights)
        {
            total += Mathf.Max(0, weight);
        }

        if (total <= 0)
        {
            return -1;
        }

        int roll = (int)((uint)hash % (uint)total);
        for (int i = 0; i < weights.Count; i++)
        {
            roll -= Mathf.Max(0, weights[i]);
            if (roll < 0)
            {
                return i;
            }
        }

        return weights.Count - 1;
    }

    /// <summary>
    /// 이웃한 점 사이 거리의 중앙값(m)입니다. 배치 로그로 원래 정원과 밀도를 비교할 때 씁니다.
    /// </summary>
    public static float NearestNeighbourMedian(List<Vector2> points)
    {
        if (points.Count < 2)
        {
            return 0f;
        }

        List<float> distances = new(points.Count);
        for (int i = 0; i < points.Count; i++)
        {
            float best = float.MaxValue;
            for (int j = 0; j < points.Count; j++)
            {
                if (i != j)
                {
                    best = Mathf.Min(best, (points[i] - points[j]).sqrMagnitude);
                }
            }

            distances.Add(Mathf.Sqrt(best));
        }

        distances.Sort();
        return distances[distances.Count / 2];
    }
}
