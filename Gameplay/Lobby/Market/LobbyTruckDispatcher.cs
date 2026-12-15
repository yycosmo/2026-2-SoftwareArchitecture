using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// [로비 트럭] State Authority에서 구매 배송과 판매 상자 수거를 트럭 한 대씩 묶어 보냅니다.
/// 도로에는 트럭이 한 대만 있습니다. 첫 요청부터 모으는 시간 동안 들어온 결제·발송 호출을 한 묶음에 넣고,
/// 그 사이 결제가 더 들어오면 그 결제부터 모으는 시간을 다시 잽니다(발송 호출은 늘리지 않음).
/// 모으는 시간이 끝나면 경로 시작점에 트럭을 만들어 바로 출발시킵니다. 그 뒤 들어온 요청은 다음 묶음에 모았다가 앞 트럭이 사라지면 같은 순서로 보냅니다.
/// 트럭을 만들 때 묶음을 확정합니다. 판매가 있으면 트렁크가 발송 구역보다 조금 앞에 오는 곳에 판매 확정 시간만큼 세우고,
/// 주문마다 트럭 트렁크가 배송 지점 옆을 지나는 Tick을 도착 시각으로 씁니다.
/// LobbyMarketGateway가 소유하고, LobbyDeliveryService(상자 던지기)와 LobbyShippingService(판매 시작)가 씁니다.
/// </summary>
public sealed class LobbyTruckDispatcher
{
    // 마지막 판매 상자가 트렁크에 들어간 뒤 바로 떠나지 않도록 판매 확정 시간 뒤에 더 서 있는 시간(초)입니다.
    private const float PickupDepartMarginSeconds = 1f;

    // 판매 상자를 수거하려고 멈출 때 트렁크가 발송 구역보다 진행 방향으로 앞서 서는 거리(m)입니다.
    // 상자가 트렁크 뒤쪽을 거쳐 들어가는 곡선(SalePackagePickupView.entryBackDistance)과 같게 두면 경유점이 구역 옆에 와서 덜 돌아갑니다.
    private const float PickupStopAheadDistance = 1.5f;

    private readonly NetworkRunner runner;
    private readonly LobbyMarketState marketState;
    private readonly LobbyMarketSettings settings;

    // 트럭이 도로에 있는 묶음과, 그 트럭이 사라지길 기다리며 모으는 다음 묶음입니다.
    private Trip activeTrip;
    private Trip queuedTrip;

    // 출발할 때 발송 구역의 상자 수를 세어 첫 정차 시간을 어림하는 버퍼입니다.
    private readonly List<InventoryItem> pickupItems = new();

    private sealed class Trip
    {
        // 묶음에 든 주문과 그 주문의 배송 지점을 트럭 경로에 투영한 거리(m)입니다.
        public readonly List<(int OrderId, float DropDistance)> Orders = new();
        public ShippingDropZone PickupZone;
        public PlayerRef PickupRequester;
        public NetworkId TruckId;
        public int GatherEndTick;
        public int PickupTick;
        public bool IsFinalized;
        public bool IsPickupHandedOver;
    }

    public LobbyTruckDispatcher(
        NetworkRunner runner,
        LobbyMarketState marketState,
        LobbyMarketSettings settings)
    {
        this.runner = runner;
        this.marketState = marketState;
        this.settings = settings;
    }

    /// <summary>
    /// 결제한 주문을 트럭 묶음에 넣고, 묶음이 확정되기 전까지 쓸 잠정 도착 시각(정차 없이 달린다고 본 값)을 주문에 씁니다.
    /// 모으는 중인 묶음에 들어가면 이 결제부터 모으는 시간을 다시 잽니다.
    /// </summary>
    public void AddOrder(int orderId, float dropDistance, DeliveryTruckRoute route)
    {
        Trip trip = GetJoinableTrip();
        trip.Orders.Add((orderId, dropDistance));
        TryStartQueuedTrip(route);
        if (trip == activeTrip)
        {
            trip.GatherEndTick = runner.Tick + SecondsToTicks(settings.TruckGatherSeconds);
        }

        // 출발이 늦춰졌을 수 있으므로 묶음의 모든 주문에 다시 씁니다.
        // 앞 주문의 옛 잠정 시각이 지나면 LobbyDeliveryService가 트럭 없이 상자를 떨어뜨리기 때문입니다.
        WriteEstimatedArrivalTicks(trip);
    }

    // 아직 출발하지 않은 묶음의 주문마다, 어림한 출발 Tick에서 정차 없이 달린다고 본 잠정 도착 시각을 씁니다.
    private void WriteEstimatedArrivalTicks(Trip trip)
    {
        int departTick = EstimateDepartTick(trip);
        foreach ((int tripOrderId, float tripDropDistance) in trip.Orders)
        {
            marketState.SetOrderArrivalTick(
                tripOrderId,
                departTick + SecondsToTicks(tripDropDistance / settings.TruckSpeed));
        }
    }

    // 출발한 묶음의 주문마다 트럭 트렁크가 배송 지점 옆을 지나는 Tick을 도착 시각으로 씁니다. 상자는 트렁크에서 던지기 때문입니다.
    private void WriteArrivalTicks(Trip trip, DeliveryTruck truck)
    {
        foreach ((int orderId, float dropDistance) in trip.Orders)
        {
            marketState.SetOrderArrivalTick(
                orderId,
                truck.GetTickAtDistance(dropDistance - truck.TrunkLocalPosition.z));
        }
    }

    /// <summary>
    /// 발송 구역의 판매 상자를 수거하도록 트럭 묶음에 넣습니다.
    /// 이 구역으로 오는 트럭이 아직 수거하지 않았거나 다음 묶음에 이미 들어 있으면 SaleInProgress를 반환합니다.
    /// </summary>
    public LobbyCommandResultCode TryAddPickup(
        ShippingDropZone zone,
        PlayerRef requester,
        DeliveryTruckRoute route)
    {
        if (HasPendingPickup(zone))
        {
            return LobbyCommandResultCode.SaleInProgress;
        }

        Trip trip = GetJoinableTrip();
        trip.PickupZone = zone;
        trip.PickupRequester = requester;
        TryStartQueuedTrip(route);
        return LobbyCommandResultCode.Success;
    }

    /// <summary>
    /// 사라진 트럭의 묶음을 정리하고, 도로가 비었으면 다음 묶음을 모으기 시작하며, 모으는 시간이 끝난 묶음의 트럭을 출발시킵니다.
    /// </summary>
    public void Tick(DeliveryTruckRoute route)
    {
        // 출발한 트럭이 끝 Tick에 Despawn됐거나 씬 전환으로 사라졌으면 그 묶음은 끝난 것으로 봅니다.
        if (activeTrip != null && activeTrip.IsFinalized && !TryGetTruck(out _))
        {
            activeTrip = null;
        }

        TryStartQueuedTrip(route);
        if (activeTrip != null &&
            !activeTrip.IsFinalized &&
            runner.Tick >= activeTrip.GatherEndTick)
        {
            DispatchTrip(activeTrip, route);
        }
    }

    /// <summary>
    /// 이 주문을 실은 트럭이 아직 도로에 있으면 그 트럭을 돌려줍니다. LobbyDeliveryService가 상자를 던질 트렁크 위치를 읽습니다.
    /// </summary>
    public bool TryGetTruckCarrying(int orderId, out DeliveryTruck truck)
    {
        truck = null;
        return activeTrip != null &&
               activeTrip.Orders.Exists(order => order.OrderId == orderId) &&
               TryGetTruck(out truck);
    }

    private bool TryGetTruck(out DeliveryTruck truck)
    {
        truck = null;
        return activeTrip != null &&
               runner.TryFindObject(activeTrip.TruckId, out NetworkObject truckObject) &&
               truckObject != null &&
               truckObject.TryGetComponent(out truck);
    }

    /// <summary>
    /// 판매 상자를 수거하는 트럭이 발송 구역 앞에 완전히 멈췄으면 한 번만 구역·요청자·트렁크 위치·진행 방향을 넘깁니다.
    /// </summary>
    public bool TryTakeArrivedPickup(
        out ShippingDropZone zone,
        out PlayerRef requester,
        out Vector3 trunkPosition,
        out Vector3 truckForward)
    {
        zone = null;
        requester = PlayerRef.None;
        trunkPosition = default;
        truckForward = default;
        if (activeTrip == null ||
            activeTrip.PickupZone == null ||
            !activeTrip.IsFinalized ||
            activeTrip.IsPickupHandedOver ||
            runner.Tick < activeTrip.PickupTick ||
            !TryGetTruck(out DeliveryTruck truck))
        {
            return false;
        }

        activeTrip.IsPickupHandedOver = true;
        zone = activeTrip.PickupZone;
        requester = activeTrip.PickupRequester;
        trunkPosition = truck.GetTrunkPosition(runner.Tick);
        truckForward = truck.Forward;
        return true;
    }

    /// <summary>
    /// 판매가 시작돼 확정 시간(saleSeconds)이 정해지면, 수거 중인 트럭이 그 시간과 여유 시간만큼 서 있도록 정차를 늘립니다.
    /// 출발할 때 어림한 상자 수보다 그 뒤에 상자가 더 놓였으면 마지막 상자가 들어가기 전에 트럭이 떠나지 않게 합니다.
    /// 정차가 늘면 이 트럭이 정차 지점 뒤에서 던질 주문과 다음 묶음 주문의 도착 시각도 다시 씁니다.
    /// </summary>
    public void ExtendPickupStop(float saleSeconds)
    {
        if (activeTrip == null ||
            activeTrip.PickupZone == null ||
            !TryGetTruck(out DeliveryTruck truck))
        {
            return;
        }

        int previousEndTick = truck.EndTick;
        truck.ExtendStop(saleSeconds + PickupDepartMarginSeconds);
        if (truck.EndTick == previousEndTick)
        {
            return;
        }

        // 정차 지점 앞의 주문은 같은 Tick이 다시 나오고, 이미 던진 주문은 칸이 비어 있어 무시됩니다.
        WriteArrivalTicks(activeTrip, truck);

        // 다음 묶음은 이 트럭이 사라진 뒤 출발하므로 잠정 도착 시각을 늦춥니다.
        // 옛 시각이 먼저 지나면 LobbyDeliveryService가 트럭 없이 상자를 떨어뜨리기 때문입니다.
        if (queuedTrip != null)
        {
            WriteEstimatedArrivalTicks(queuedTrip);
        }
    }

    /// <summary>
    /// 로비를 떠날 때 묶음을 버립니다. 주문은 잠정 도착 시각대로 로비에 돌아왔을 때 던지지 않고 놓입니다.
    /// </summary>
    public void Clear()
    {
        activeTrip = null;
        queuedTrip = null;
    }

    private Trip GetJoinableTrip()
    {
        if (activeTrip != null && runner.Tick < activeTrip.GatherEndTick)
        {
            return activeTrip;
        }

        return queuedTrip ??= new Trip();
    }

    /// <summary>
    /// 이 구역으로 오는 트럭이 아직 수거하지 않았거나 다음 묶음에 이미 들어 있으면 true입니다.
    /// </summary>
    public bool HasPendingPickup(ShippingDropZone zone)
    {
        return HasPendingPickup(activeTrip, zone) || HasPendingPickup(queuedTrip, zone);
    }

    private static bool HasPendingPickup(Trip trip, ShippingDropZone zone)
    {
        return trip != null && trip.PickupZone == zone && !trip.IsPickupHandedOver;
    }

    /// <summary>
    /// 도로가 비어 있으면 다음 묶음을 도로에 올리고 모으는 시간을 잽니다. 트럭은 모으는 시간이 끝날 때 만듭니다.
    /// </summary>
    private void TryStartQueuedTrip(DeliveryTruckRoute route)
    {
        if (activeTrip != null ||
            queuedTrip == null ||
            route == null ||
            !route.IsValid)
        {
            return;
        }

        activeTrip = queuedTrip;
        queuedTrip = null;
        activeTrip.GatherEndTick = runner.Tick + SecondsToTicks(settings.TruckGatherSeconds);
    }

    /// <summary>
    /// 경로 시작점에 트럭을 만들어 이번 Tick에 바로 출발시키고 묶음을 확정합니다.
    /// 판매가 있으면 트렁크가 발송 구역보다 조금 앞에 오는 곳에 판매 확정 시간만큼 세우고, 주문마다 실제 도착 시각을 씁니다.
    /// 트럭을 만들지 못하면 주문은 잠정 도착 시각에 트럭 없이 떨어지고, 묶음은 다음 Tick에 정리됩니다.
    /// </summary>
    private void DispatchTrip(Trip trip, DeliveryTruckRoute route)
    {
        trip.IsFinalized = true;
        Vector3 start = route.StartPosition;
        Vector3 end = route.EndPosition;
        int departTick = runner.Tick;
        try
        {
            NetworkObject truckObject = runner.Spawn(
                settings.DeliveryTruckPrefab,
                start,
                Quaternion.LookRotation(end - start, Vector3.up),
                PlayerRef.None,
                (spawnRunner, spawnedObject) =>
                {
                    // 생성 전에 경로와 출발 Tick을 기록해 모든 클라이언트가 같은 위치를 계산하게 합니다.
                    if (spawnedObject.TryGetComponent(out DeliveryTruck deliveryTruck))
                    {
                        deliveryTruck.InitializeRoute(start, end, departTick, settings.TruckSpeed);
                    }
                });
            if (truckObject != null)
            {
                trip.TruckId = truckObject.Id;
            }
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }

        if (!TryGetTruck(out DeliveryTruck truck))
        {
            Debug.LogError("[LobbyMarket] 배송 트럭을 만들지 못해 이번 묶음을 트럭 없이 처리합니다.");
            return;
        }

        if (trip.PickupZone != null)
        {
            float zoneDistance = truck.GetRouteDistance(trip.PickupZone.transform.position);
            float stopDistance = Mathf.Max(
                truck.BrakeDistance,
                zoneDistance - truck.TrunkLocalPosition.z + PickupStopAheadDistance);
            // 지금 구역에 놓인 상자 수로 판매 확정 시간을 어림해 세웁니다. 도착 전에 상자가 더 놓이면 판매 시작 때 ExtendPickupStop이 늘립니다.
            trip.PickupZone.Zone.CollectSalePackages(pickupItems);
            int estimatedItemCount = Mathf.Max(1, pickupItems.Count);
            pickupItems.Clear();
            truck.SetStop(
                stopDistance,
                trip.PickupZone.Zone.Settings.GetSaleCompletionDelay(estimatedItemCount) + PickupDepartMarginSeconds);
            trip.PickupTick = truck.GetStopStartTick();
        }

        WriteArrivalTicks(trip, truck);
    }

    private int EstimateDepartTick(Trip trip)
    {
        if (trip == activeTrip)
        {
            return trip.GatherEndTick;
        }

        // 다음 묶음은 앞 트럭이 사라진 뒤 같은 모으는 시간을 기다립니다.
        int roadFreeTick = TryGetTruck(out DeliveryTruck truck) ? truck.EndTick : runner.Tick;
        return roadFreeTick + SecondsToTicks(settings.TruckGatherSeconds);
    }

    private int SecondsToTicks(float seconds)
    {
        return Mathf.CeilToInt(seconds / runner.DeltaTime);
    }
}
