using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터 발송] State Authority에서 발송 구역(ShippingDropZone)의 판매 상자를 트럭으로 수거해 팝니다.
/// 발송 구역 옆 버튼으로 트럭을 부르면 LobbyTruckDispatcher의 트럭 묶음에 수거를 넣고,
/// 트럭이 발송 구역 앞에 멈춘 순간 구역 안 판매 상자로 판매를 시작합니다.
/// 판매대와 같은 LobbyPlateSaleService로 판매 확정 시간(상자가 떨렸다가 트렁크로 빨려 들어가는 시간) 뒤 회수와 공동 자금 지급을 확정합니다.
/// 시작·확정 알림 RPC는 LobbyMarketGateway가 구역 ID로 보냅니다.
/// </summary>
public sealed class LobbyShippingService
{
    private readonly LobbyPlateSaleService saleService;
    private readonly LobbyTruckDispatcher truckDispatcher;
    private readonly List<InventoryItem> zoneItems = new();

    public LobbyShippingService(
        NetworkRunner runner,
        LobbyShopService shopService,
        LobbyTruckDispatcher truckDispatcher)
    {
        this.truckDispatcher = truckDispatcher;
        saleService = new LobbyPlateSaleService(runner, shopService);
    }

    /// <summary>
    /// 발송 구역의 판매 상자를 수거할 트럭을 부릅니다. 구역에 판매 상자가 없으면 EmptySalePlate,
    /// 트럭이 오는 중이거나 상자가 트렁크로 빨려 들어가는 중이면 SaleInProgress를 반환합니다.
    /// </summary>
    public LobbyCommandResultCode TryRequestPickup(
        PlayerRef requester,
        ShippingDropZone zone,
        DeliveryTruckRoute truckRoute)
    {
        if (zone == null || zone.Zone == null)
        {
            return LobbyCommandResultCode.EmptySalePlate;
        }

        if (IsBusy(zone))
        {
            return LobbyCommandResultCode.SaleInProgress;
        }

        zone.Zone.CollectSalePackages(zoneItems);
        int itemCount = zoneItems.Count;
        zoneItems.Clear();
        return itemCount > 0
            ? truckDispatcher.TryAddPickup(zone, requester, truckRoute)
            : LobbyCommandResultCode.EmptySalePlate;
    }

    /// <summary>
    /// 이 구역으로 트럭이 오는 중이거나 상자가 트렁크로 빨려 들어가는 중이면 true입니다.
    /// </summary>
    public bool IsBusy(ShippingDropZone zone)
    {
        return saleService.IsPending || truckDispatcher.HasPendingPickup(zone);
    }

    /// <summary>
    /// 트럭이 발송 구역 앞에 멈췄으면 판매를 시작하고, 판매 확정 시간이 지난 판매를 확정합니다.
    /// 새 판매를 시작했으면 시작한 구역과 트렁크 위치·트럭 진행 방향을, 판매가 확정됐으면 completedResult를 채웁니다.
    /// </summary>
    public void Tick(
        out bool hasStarted,
        out byte startedZoneId,
        out Vector3 trunkPosition,
        out Vector3 truckForward,
        out bool hasCompleted,
        out LobbyPlateSaleResult completedResult)
    {
        hasStarted = false;
        startedZoneId = 0;
        hasCompleted = saleService.TryComplete(out completedResult);
        if (!truckDispatcher.TryTakeArrivedPickup(
                out ShippingDropZone zone,
                out PlayerRef requester,
                out trunkPosition,
                out truckForward))
        {
            return;
        }

        // 호출한 뒤 상자를 모두 집어 갔으면 트럭은 빈 채로 떠납니다.
        LobbyCommandResultCode result = zone != null
            ? saleService.TryBegin(requester, zone.Zone, zone.ZoneId)
            : LobbyCommandResultCode.EmptySalePlate;
        if (result == LobbyCommandResultCode.Success)
        {
            // 상자가 하나씩 빨려 들어가는 동안 트럭이 떠나지 않도록, 실제 판매할 상자 수로 정한 확정 시간만큼 정차를 늘립니다.
            truckDispatcher.ExtendPickupStop(saleService.PendingCompletionDelay);
            hasStarted = true;
            startedZoneId = zone.ZoneId;
            return;
        }

        Debug.Log($"[LobbyMarket] 트럭이 발송 구역에 도착했지만 판매하지 않았습니다: {LobbyMarketMessages.GetFailureReason(result)}");
    }
}
