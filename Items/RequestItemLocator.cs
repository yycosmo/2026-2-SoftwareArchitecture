using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// [나침반] 납품하지 않은 의뢰 가운데 아직 수집되지 않은 의뢰의 아이템 중에서, 월드(바닥·가구 위)에 놓인 가장 가까운 아이템을 찾습니다.
/// 의뢰가 올라온 뒤의 탐험에서 얻은 아이템만 의뢰로 인정되므로, 그 전에 가져와 내려놓은 같은 아이템은 가리키지 않습니다.
/// 의뢰 상태는 LobbyRequestBoard가 모든 클라이언트에 복제하므로 네트워크 요청 없이 각 기기에서 직접 계산합니다.
/// 누가 의뢰 아이템을 주워 그 의뢰가 수집됨(LobbyRequest.IsCollected)이 되면 그 의뢰의 아이템은 대상에서 빠지고
/// 다음으로 가까운 다른 의뢰의 아이템이 대상이 됩니다. 수집 여부는 InGame에서 LobbyRequestBoard가 주기적으로 갱신합니다.
/// 저택 내부는 정원 아래 멀리 따로 있어 수평 방향만으로는 갈 수 없는 곳을 가리키게 되므로, 구역(AreaPositionLocator)을 나눠 찾습니다.
/// 지금 있는 구역(정원 / 저택 내부)의 아이템을 먼저 가리키고, 그 구역엔 없고 다른 구역에만 있으면 그 구역으로 가는 가장 가까운 문을 가리킵니다.
/// 구역을 판정할 수 없는 씬(로비 등)에서는 구역을 가리지 않고 가장 가까운 아이템을 가리킵니다.
/// 씬의 수집품 목록은 여러 나침반이 함께 쓰도록 정적 캐시에 모아 두고 일정 간격으로만 다시 찾습니다.
/// </summary>
public static class RequestItemLocator
{
    // 씬의 수집품을 다시 찾는 간격(초)입니다. 새로 스폰된 의뢰 아이템은 늦어도 이 시간 뒤에 대상에 들어갑니다.
    private const float RescanInterval = 1f;

    private static readonly List<ValuableItem> cachedItems = new();
    private static float nextRescanTime = float.NegativeInfinity;

    // 이번 검색에서 쓰는 '납품하지 않았고 아직 수집되지 않은 의뢰' 목록입니다. 검색할 때마다 다시 채웁니다.
    private static readonly List<LobbyRequest> pendingRequests = new();

    // 도메인 리로드를 끈 에디터에서 이전 플레이의 캐시가 남지 않게 플레이 시작 때 비웁니다.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetCache()
    {
        cachedItems.Clear();
        pendingRequests.Clear();
        nextRescanTime = float.NegativeInfinity;
    }

    /// <summary>
    /// origin에서 가리킬 위치를 찾습니다. 같은 구역의 가장 가까운 의뢰 아이템이 있으면 그 위치를,
    /// 다른 구역에만 있으면 그 구역으로 가는 가장 가까운 문의 위치를 돌려줍니다. 가리킬 곳이 없으면 false입니다.
    /// (로비 세션이 없음, 납품할 의뢰가 없음, 모두 수집됨, 의뢰 아이템이 모두 누군가의 손·가방에 있음)
    /// </summary>
    public static bool TryFindNearest(NetworkRunner runner, Vector3 origin, out Vector3 targetPosition)
    {
        targetPosition = default;
        LobbyRequestBoard board = LobbyRequestBoard.Resolve(runner);
        if (board == null || !CollectPendingRequests(board))
        {
            return false;
        }

        RescanIfNeeded();

        // 구역을 판정할 수 없으면(로비 등) 모든 아이템을 같은 구역으로 봅니다.
        bool hasArea = AreaPositionLocator.TryIsMansionInterior(origin, out bool originIsInterior);
        bool hasOtherAreaItem = false;

        bool found = false;
        float nearestSqrDistance = float.PositiveInfinity;
        foreach (ValuableItem item in cachedItems)
        {
            // 디스폰돼 파괴된 아이템은 다음 재검색 전까지 목록에 남아 있으므로 건너뜁니다.
            // 손·가방·트렁크 등 컨테이너에 든 아이템은 이미 누가 가진 것이므로 월드에 자유롭게 놓인 것만 셉니다.
            if (item == null ||
                !item.IsWorldItemReadyAndFree ||
                item.Definition == null ||
                !MatchesPendingRequest(board, item))
            {
                continue;
            }

            Vector3 position = item.transform.position;

            // 다른 구역의 아이템은 직접 가리키지 않고, 같은 구역에 하나도 없을 때 문을 가리키기 위해 있다는 것만 기록합니다.
            if (hasArea &&
                AreaPositionLocator.TryIsMansionInterior(position, out bool itemIsInterior) &&
                itemIsInterior != originIsInterior)
            {
                hasOtherAreaItem = true;
                continue;
            }

            float sqrDistance = (position - origin).sqrMagnitude;
            if (sqrDistance < nearestSqrDistance)
            {
                nearestSqrDistance = sqrDistance;
                targetPosition = position;
                found = true;
            }
        }

        if (found)
        {
            return true;
        }

        // 같은 구역에는 없고 다른 구역에만 남았으면 그 구역으로 가는 문을 가리킵니다. 문이 없으면 대상 없음으로 둡니다.
        return hasOtherAreaItem &&
               AreaPositionLocator.TryFindNearestEntrance(origin, !originIsInterior, out targetPosition);
    }

    // 납품하지 않은 의뢰 가운데 아직 수집되지 않은 의뢰만 모읍니다. 하나도 없으면 false입니다.
    private static bool CollectPendingRequests(LobbyRequestBoard board)
    {
        pendingRequests.Clear();
        for (int index = 0; index < LobbyRequestBoard.RequestCapacity; index++)
        {
            if (board.TryGetRequest(index, out LobbyRequest request) &&
                board.IsPendingRequest(request) &&
                !request.IsCollected)
            {
                pendingRequests.Add(request);
            }
        }

        return pendingRequests.Count > 0;
    }

    // 아이템이 남은 의뢰 중 하나를 채우는지 확인합니다. 목표 아이템이 같고 의뢰가 올라온 뒤의 탐험에서 얻은 아이템이어야 합니다.
    private static bool MatchesPendingRequest(LobbyRequestBoard board, ValuableItem item)
    {
        foreach (LobbyRequest request in pendingRequests)
        {
            if (LobbyRequestBoard.IsFoundForRequest(item.FoundExpedition, request) &&
                board.MatchesDefinition(request, item.Definition))
            {
                return true;
            }
        }

        return false;
    }

    // 의뢰 대상은 모두 수집품(ValuableItemDefinition)이므로 수집품 아이템만 모읍니다.
    private static void RescanIfNeeded()
    {
        if (Time.time < nextRescanTime)
        {
            return;
        }

        nextRescanTime = Time.time + RescanInterval;
        cachedItems.Clear();
        cachedItems.AddRange(Object.FindObjectsByType<ValuableItem>(FindObjectsSortMode.None));
    }
}
