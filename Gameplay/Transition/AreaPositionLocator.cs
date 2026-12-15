using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// [구역 판정] 월드 위치가 정원인지 저택 내부인지 판정하고, 다른 구역으로 가는 가장 가까운 문(AreaTeleporter)을 찾습니다.
/// 저택 내부는 정원 아래 멀리(도착 높이 약 -96.5) 따로 있고 문으로 순간이동해 들어가므로, 위치의 높이가
/// 씬의 도착 지점(AreaTransitionDestination) 가운데 세로로 가장 가까운 것의 구역을 그 위치의 구역으로 봅니다.
/// 저택 1층·2층은 같은 내부 공간이므로 PlayerArea.IsMansionInterior로 정원 / 내부 두 묶음만 구분합니다.
/// 도착 지점이 없는 씬(로비 등)에서는 판정하지 못하므로(false) 호출하는 쪽이 구역을 가리지 않게 합니다.
/// 지금은 나침반(RequestItemLocator)이 씁니다. 씬 검색은 여러 호출이 함께 쓰도록 정적 캐시에 모아 일정 간격으로만 다시 합니다.
/// </summary>
public static class AreaPositionLocator
{
    // 씬의 도착 지점·문을 다시 찾는 간격(초)입니다. 씬이 바뀌어도 늦어도 이 시간 뒤에는 새 씬 기준으로 판정합니다.
    private const float RescanInterval = 1f;

    private static readonly List<AreaTransitionDestination> cachedDestinations = new();
    private static readonly List<AreaTeleporter> cachedTeleporters = new();
    private static float nextRescanTime = float.NegativeInfinity;

    // 도메인 리로드를 끈 에디터에서 이전 플레이의 캐시가 남지 않게 플레이 시작 때 비웁니다.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetCache()
    {
        cachedDestinations.Clear();
        cachedTeleporters.Clear();
        nextRescanTime = float.NegativeInfinity;
    }

    /// <summary>
    /// position이 저택 내부인지 판정합니다. 씬에 도착 지점이 없어 판정할 수 없으면 false입니다.
    /// </summary>
    public static bool TryIsMansionInterior(Vector3 position, out bool isInterior)
    {
        RescanIfNeeded();
        return TryIsMansionInteriorCached(position, out isInterior);
    }

    /// <summary>
    /// origin과 같은 구역에 있으면서 toInterior 쪽 구역(true면 저택 내부, false면 정원)으로 보내는 문 가운데
    /// origin에서 가장 가까운 문의 위치를 찾습니다. 그런 문이 없으면 false입니다.
    /// </summary>
    public static bool TryFindNearestEntrance(Vector3 origin, bool toInterior, out Vector3 entrancePosition)
    {
        entrancePosition = default;
        RescanIfNeeded();
        if (!TryIsMansionInteriorCached(origin, out bool originIsInterior))
        {
            return false;
        }

        bool found = false;
        float nearestSqrDistance = float.PositiveInfinity;
        foreach (AreaTeleporter teleporter in cachedTeleporters)
        {
            // 디스폰돼 파괴된 문과 목적지가 연결되지 않은 문은 건너뜁니다.
            if (teleporter == null || teleporter.Destination == null)
            {
                continue;
            }

            // 문은 들어가는 쪽 구역에 놓여 있으므로, 문 위치가 origin과 같은 구역이고 도착지가 원하는 구역이어야 합니다.
            Vector3 position = teleporter.transform.position;
            if (teleporter.Destination.Area.IsMansionInterior() != toInterior ||
                !TryIsMansionInteriorCached(position, out bool doorIsInterior) ||
                doorIsInterior != originIsInterior)
            {
                continue;
            }

            float sqrDistance = (position - origin).sqrMagnitude;
            if (sqrDistance < nearestSqrDistance)
            {
                nearestSqrDistance = sqrDistance;
                entrancePosition = position;
                found = true;
            }
        }

        return found;
    }

    // 캐시된 도착 지점 가운데 도착 높이가 position 높이와 가장 가까운 것의 구역으로 판정합니다.
    private static bool TryIsMansionInteriorCached(Vector3 position, out bool isInterior)
    {
        isInterior = false;
        bool found = false;
        float nearestHeightGap = float.PositiveInfinity;
        foreach (AreaTransitionDestination destination in cachedDestinations)
        {
            if (destination == null)
            {
                continue;
            }

            float heightGap = Mathf.Abs(destination.GetArrivalPosition().y - position.y);
            if (heightGap < nearestHeightGap)
            {
                nearestHeightGap = heightGap;
                isInterior = destination.Area.IsMansionInterior();
                found = true;
            }
        }

        return found;
    }

    private static void RescanIfNeeded()
    {
        if (Time.time < nextRescanTime)
        {
            return;
        }

        nextRescanTime = Time.time + RescanInterval;
        cachedDestinations.Clear();
        cachedDestinations.AddRange(Object.FindObjectsByType<AreaTransitionDestination>(FindObjectsSortMode.None));
        cachedTeleporters.Clear();
        cachedTeleporters.AddRange(Object.FindObjectsByType<AreaTeleporter>(FindObjectsSortMode.None));
    }
}
