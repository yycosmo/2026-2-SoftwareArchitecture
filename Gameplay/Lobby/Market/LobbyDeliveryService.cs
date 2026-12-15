using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터 배송] State Authority에서 장바구니 결제, 배송 상자 던지기, 상자 열기를 처리합니다.
/// 결제하면 공동 자금을 바로 빼고 주문이 끝납니다. 아이템은 LobbyMarketState의 배송으로 남고 LobbyTruckDispatcher의 트럭 묶음에 들어갑니다.
/// 트럭 트렁크가 배송 지점 옆을 지나는 Tick이 도착 시각이며, 그 Tick을 가운데에 두고 아이템 하나마다 상자를 하나씩 트렁크 뒤에서
/// 배송 지점 둘레 범위로 물리로 던지고, 던진 아이템은 배송에서 뺍니다. 상자가 많으면 간격을 줄여 트럭이 배송 지점 앞뒤 몇 m를 지나는 동안 던지되,
/// 던지는 자리가 앞 상자로 차 있으면 빌 때까지 미룹니다. 마지막 상자를 던지면 배송 칸이 빕니다.
/// 배송 지점이 없는 씬(인게임)에서는 기다렸다가, 로비로 돌아오면 남은 아이템을 트럭 없이 배송 지점 위에서 떨어뜨립니다.
/// 던진 상자는 추적하지 않아서, 열지 않고 씬이 바뀌면 로비 바닥의 다른 물건처럼 사라집니다.
/// LobbyMarketGateway가 소유합니다.
/// </summary>
public sealed class LobbyDeliveryService
{
    // 한 배송의 상자를 모두 던지는 시간(초)입니다. 트럭이 이만큼 달리는 동안(10m/s면 배송 지점 앞뒤 3m) 다 던지고,
    // 상자가 많아 Tick마다 하나씩 던져도 모자라면 그만큼 길어집니다.
    private const float ThrowWindowSeconds = 0.6f;

    // 상자가 적을 때 던지는 간격의 상한(초)이자, 트럭 없이 같은 자리에 떨어뜨리는 간격입니다.
    private const float ThrowIntervalSeconds = 0.15f;

    // 트렁크 소켓이 트럭 짐칸 콜라이더 뒷면에 거의 붙어 있어, 상자가 짐칸과 겹치지 않도록 이만큼(m) 뒤에서 던집니다.
    private const float TrunkClearance = 0.5f;

    // 상자는 트럭 뒷문 영역의 무작위 자리 중 다른 상자와 겹치지 않는 곳에서 나오며, 한 Tick에 이만큼까지 자리를 찾아봅니다.
    // 상자는 트럭 기준 초당 6m 넘게 멀어져 뒷문 앞에 약 0.1초(6 Tick)만 머물러서, Tick마다 하나씩 던져도 뒷문(상자 열 개 남짓 들어감)의 절반쯤만 찹니다.
    // 그래서 네 번 안에 대부분 빈 자리를 찾고, 못 찾으면 다음 Tick에 다시 봅니다.
    private const int TrunkSpotAttempts = 4;

    // 던진 상자가 굴러가며 날도록 주는 무작위 회전 속도(rad/s)의 최대값입니다.
    private const float ThrowSpinSpeed = 6f;

    // 상자마다 날아가는 시간을 DeliveryThrowSeconds의 이 배율 사이에서 무작위로 정해, 궤적이 같은 모양으로 줄지어 보이지 않게 합니다.
    // 1초 기준 뒷문 아래쪽에서 나온 상자는 0.8배면 약 0.4m 솟는 낮은 토스, 1.25배면 약 1.5m 솟아 지붕 바로 아래까지 가는 높은 포물선이고,
    // 뒷문 위쪽에서 나온 상자는 0.8배면 거의 솟지 않고 미끄러지듯 떨어지며 1.25배면 지붕보다 조금 위로 솟습니다.
    // 이보다 넓히면 떨어뜨리기만 하는 상자나 지붕 위로 높이 솟아 공중에 오래 머무는 상자가 생깁니다.
    private const float MinThrowSecondsScale = 0.8f;
    private const float MaxThrowSecondsScale = 1.25f;

    // 트럭 없이 도착한 배송(로비 밖에서 도착 시각이 지남)의 상자를 떨어뜨리는 높이(m)입니다.
    private const float DropHeight = 1f;

    private readonly NetworkRunner runner;
    private readonly LobbySessionState lobbyState;
    private readonly LobbyMarketState marketState;
    private readonly LobbySessionCatalog catalog;
    private readonly LobbyMarketSettings settings;
    private readonly LobbyTruckDispatcher truckDispatcher;

    private int nextDropTick;

    public LobbyDeliveryService(
        NetworkRunner runner,
        LobbySessionState lobbyState,
        LobbyMarketState marketState,
        LobbySessionCatalog catalog,
        LobbyMarketSettings settings,
        LobbyTruckDispatcher truckDispatcher)
    {
        this.runner = runner;
        this.lobbyState = lobbyState;
        this.marketState = marketState;
        this.catalog = catalog;
        this.settings = settings;
        this.truckDispatcher = truckDispatcher;
    }

    /// <summary>
    /// 장바구니를 검증하고 결제합니다. 성공하면 공동 자금을 빼고 주문을 끝내며, 아이템을 배송으로 남겨 트럭 묶음에 넣습니다.
    /// 도착 시각은 그 묶음의 트럭 트렁크가 배송 지점 옆을 지나는 Tick입니다.
    /// </summary>
    public LobbyCommandResultCode TryPlaceOrder(
        PlayerRef requester,
        ulong packedCart,
        IReadOnlyList<DeliveryDropPoint> dropPoints,
        DeliveryTruckRoute truckRoute)
    {
        if (!HasAuthority())
        {
            return LobbyCommandResultCode.NotStateAuthority;
        }

        int itemCount = LobbyCartCodec.GetTotalCount(packedCart);
        if (itemCount <= 0)
        {
            return LobbyCommandResultCode.CartEmpty;
        }

        if (!TryCalculateTotalPrice(packedCart, out int totalPrice))
        {
            return LobbyCommandResultCode.InvalidProduct;
        }

        if (lobbyState.PartyFunds < totalPrice)
        {
            return LobbyCommandResultCode.InsufficientFunds;
        }

        if (!marketState.TryFindFreeSlot(out int slot))
        {
            return LobbyCommandResultCode.OrderQueueFull;
        }

        // 상자를 놓을 배송 지점은 주문 칸으로 정해지므로, 그 지점을 트럭 경로에 투영한 거리로 도착 시각을 계산합니다.
        DeliveryDropPoint dropPoint = GetDropPoint(slot, dropPoints);
        if (truckRoute == null || !truckRoute.IsValid || dropPoint == null)
        {
            Debug.LogError("[LobbyMarket] 로비에 배송 지점이나 배송 트럭 경로가 없어 결제를 받을 수 없습니다.");
            return LobbyCommandResultCode.NotStateAuthority;
        }

        Vector3 start = truckRoute.StartPosition;
        Vector3 route = truckRoute.EndPosition - start;
        float dropDistance = Vector3.Dot(dropPoint.transform.position - start, route.normalized);
        if (dropDistance <= 0f)
        {
            Debug.LogError("[LobbyMarket] 배송 지점이 배송 트럭 경로 시작점보다 뒤에 있어 결제를 받을 수 없습니다.", truckRoute);
            return LobbyCommandResultCode.NotStateAuthority;
        }

        if (!marketState.TryAddOrder(
                slot,
                requester,
                packedCart,
                totalPrice,
                out int orderId))
        {
            return LobbyCommandResultCode.OrderQueueFull;
        }

        // 주문을 먼저 넣고 자금을 빼며, 자금 차감이 실패하면 주문을 되돌려 돈 없이 배송되지 않게 합니다.
        if (!lobbyState.TrySpendFunds(totalPrice))
        {
            marketState.TryRemoveOrder(orderId);
            return LobbyCommandResultCode.InsufficientFunds;
        }

        // 트럭 묶음이 도착 시각을 정합니다. 트럭을 만들지 못해도 그 도착 시각에 트럭 없이 배송 지점 위에서 떨어뜨립니다.
        truckDispatcher.AddOrder(orderId, dropDistance, truckRoute);
        return LobbyCommandResultCode.Success;
    }

    /// <summary>
    /// 던질 차례가 된 배송의 상자를 Tick마다 하나씩 던집니다. 배송 지점이 없으면(로비가 아니면) 아무것도 하지 않습니다.
    /// </summary>
    public void Tick(IReadOnlyList<DeliveryDropPoint> dropPoints)
    {
        if (!HasAuthority() ||
            dropPoints == null ||
            dropPoints.Count == 0 ||
            settings.DeliveryBoxPrefab == null)
        {
            return;
        }

        // 생성 위치가 겹치지 않도록 한 Tick에 상자는 하나만 던지고, 먼저 살펴볼 배송 칸을 Tick마다 돌려 한 배송이 다른 배송을 막지 않게 합니다.
        int now = runner.Tick;
        for (int offset = 0; offset < LobbyMarketState.OrderCapacity; offset++)
        {
            int slot = (now + offset) % LobbyMarketState.OrderCapacity;
            if (marketState.TryGetOrder(slot, out LobbyDeliveryOrder order) &&
                IsBoxDue(order, now) &&
                TryThrowNextBox(slot, order, dropPoints, now))
            {
                return;
            }
        }
    }

    /// <summary>
    /// 배송 상자를 열어 담긴 상품을 상자 주변에 월드 아이템으로 꺼내고 상자를 지웁니다.
    /// </summary>
    public InteractionResult TryOpenBox(DeliveryBox box)
    {
        if (!HasAuthority() ||
            box == null ||
            box.Object == null ||
            !box.Object.IsValid)
        {
            return InteractionResult.DomainRejected;
        }

        // 같은 상자를 두 사람이 동시에 열어도 한 번만 꺼내도록 열림 표시부터 합니다.
        if (!box.TryMarkOpened())
        {
            return InteractionResult.Unavailable;
        }

        ulong packedCart = box.PackedCart;
        int totalCount = Mathf.Max(1, LobbyCartCodec.GetTotalCount(packedCart));
        Vector3 origin = box.transform.position + Vector3.up * settings.UnpackSpawnHeight;
        int spawnIndex = 0;
        for (int productIndex = 0; productIndex < LobbyCartCodec.MaxProductKinds; productIndex++)
        {
            LobbyProductId productId = (LobbyProductId)productIndex;
            int quantity = LobbyCartCodec.GetQuantity(packedCart, productId);
            if (quantity <= 0)
            {
                continue;
            }

            if (catalog == null ||
                !catalog.TryGetProduct(productId, out LobbyProductDefinition product) ||
                product.Prefab == null)
            {
                Debug.LogError($"[LobbyMarket] 배송 상자에 지원하지 않는 상품 '{productId}'이 있어 꺼내지 못했습니다.");
                continue;
            }

            for (int count = 0; count < quantity; count++)
            {
                SpawnUnpackedItem(product.Prefab, origin, spawnIndex, totalCount);
                spawnIndex++;
            }
        }

        TryDespawn(box.Object);
        return InteractionResult.Success;
    }

    private bool TryCalculateTotalPrice(ulong packedCart, out int totalPrice)
    {
        totalPrice = 0;
        if (catalog == null)
        {
            return false;
        }

        long total = 0;
        for (int productIndex = 0; productIndex < LobbyCartCodec.MaxProductKinds; productIndex++)
        {
            LobbyProductId productId = (LobbyProductId)productIndex;
            int quantity = LobbyCartCodec.GetQuantity(packedCart, productId);
            if (quantity <= 0)
            {
                continue;
            }

            // 클라이언트가 보낸 값이므로 정의되지 않은 상품 ID나 카탈로그에 없는 상품은 거부합니다.
            if (!Enum.IsDefined(typeof(LobbyProductId), productId) ||
                !catalog.TryGetProduct(productId, out LobbyProductDefinition product) ||
                product.Prefab == null)
            {
                return false;
            }

            total += (long)product.Price * quantity;
        }

        if (total > int.MaxValue)
        {
            return false;
        }

        totalPrice = (int)total;
        return true;
    }

    /// <summary>
    /// 이 배송의 상자를 지금 하나 더 던질 차례인지 봅니다. 상자는 도착 시각을 가운데에 두고 고른 간격으로 던집니다.
    /// 간격은 상자가 많을수록 줄여 ThrowWindowSeconds 안에 다 던지되, ThrowIntervalSeconds보다 길거나 Tick 하나보다 짧지 않습니다.
    /// </summary>
    private bool IsBoxDue(LobbyDeliveryOrder order, int now)
    {
        float spacingTicks = Mathf.Clamp(
            ThrowWindowSeconds / order.ItemCount / runner.DeltaTime,
            1f,
            ThrowIntervalSeconds / runner.DeltaTime);
        float startTick = order.ArrivalTick - 0.5f * (order.ItemCount - 1) * spacingTicks;
        if (now < startTick)
        {
            return false;
        }

        int dueCount = Mathf.FloorToInt((now - startTick) / spacingTicks) + 1;
        int thrownCount = order.ItemCount - LobbyCartCodec.GetTotalCount(order.PackedCart);
        return thrownCount < dueCount;
    }

    /// <summary>
    /// 배송에서 아직 던지지 않은 아이템 하나를 상자에 담아 던지고, 그 아이템을 배송에서 뺍니다.
    /// 상자는 배송 지점 둘레 반지름(DeliveryDropPoint) 안의 무작위 자리에 떨어집니다.
    /// 이 배송을 실은 트럭이 아직 달리고 있으면 트렁크 뒤의 빈 자리에서 그 자리에 닿는 포물선 속도로 던지고,
    /// 씬 전환으로 트럭이 사라졌으면 ThrowIntervalSeconds 간격으로 그 자리 위에서 떨어뜨립니다.
    /// 상자를 만들었으면 true이고, 던지는 자리가 다 찼거나 생성에 실패하면 다음 차례에 다시 던집니다.
    /// </summary>
    private bool TryThrowNextBox(
        int slot,
        LobbyDeliveryOrder order,
        IReadOnlyList<DeliveryDropPoint> dropPoints,
        int now)
    {
        DeliveryDropPoint dropPoint = GetDropPoint(slot, dropPoints);
        if (dropPoint == null || !TryGetFirstProduct(order.PackedCart, out LobbyProductId productId))
        {
            return false;
        }

        Vector3 target = dropPoint.GetRandomLandingPoint();

        // 상자는 바닥이 정사각형이라 아무 방향으로 돌려 놓아도 어색하지 않고, 같은 자세로 줄지어 나오지 않습니다.
        Quaternion rotation = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);
        Vector3 origin;
        Vector3 velocity;
        Vector3 angularVelocity;
        if (truckDispatcher.TryGetTruckCarrying(order.OrderId, out DeliveryTruck truck))
        {
            if (!TryFindFreeTrunkSpot(truck, rotation, now, out origin))
            {
                return false;
            }

            // 땅 기준으로 목표에 닿는 속도입니다. 트럭 속도를 물려받은 상자를 트럭 기준 뒤쪽 대각선으로 던진 것과 같아서,
            // 배송 지점을 지난 뒤 던진 상자도 지나온 범위로 되돌아가 떨어집니다.
            float flightSeconds = settings.DeliveryThrowSeconds *
                                  UnityEngine.Random.Range(MinThrowSecondsScale, MaxThrowSecondsScale);
            velocity = (target - origin) / flightSeconds - 0.5f * flightSeconds * Physics.gravity;
            angularVelocity = UnityEngine.Random.insideUnitSphere * ThrowSpinSpeed;
        }
        else
        {
            // 트럭 없이 같은 자리에 빠르게 떨어뜨리면 상자가 겹쳐 튀므로 떨어뜨리는 간격은 줄이지 않습니다.
            if (now < nextDropTick)
            {
                return false;
            }

            nextDropTick = now + Mathf.CeilToInt(ThrowIntervalSeconds / runner.DeltaTime);
            origin = target + Vector3.up * DropHeight;
            velocity = Vector3.zero;
            angularVelocity = Vector3.zero;
        }

        ulong boxCart = LobbyCartCodec.Pack(productId, 1);
        if (!TrySpawnBox(boxCart, origin, rotation, velocity, angularVelocity))
        {
            return false;
        }

        marketState.TryTakeOrderItems(order.OrderId, boxCart);
        return true;
    }

    /// <summary>
    /// 트럭 뒷문 영역의 무작위 자리 중 다른 배송 상자와 겹치지 않는 자리를 찾습니다. 상자가 매번 다른 자리에서 나와 줄지어 보이지 않습니다.
    /// </summary>
    private bool TryFindFreeTrunkSpot(
        DeliveryTruck truck,
        Quaternion rotation,
        int now,
        out Vector3 origin)
    {
        BoxCollider boxCollider = settings.DeliveryBoxPrefab.GetComponent<BoxCollider>();
        Vector3 halfExtents = boxCollider.size * 0.5f;
        Vector2 boxSize = new(boxCollider.size.x, boxCollider.size.y);
        int boxLayerMask = 1 << settings.DeliveryBoxPrefab.gameObject.layer;
        for (int attempt = 0; attempt < TrunkSpotAttempts; attempt++)
        {
            origin = truck.GetRandomTrunkDoorPoint(now, boxSize, TrunkClearance);
            if (!Physics.CheckBox(
                    origin + rotation * boxCollider.center,
                    halfExtents,
                    rotation,
                    boxLayerMask,
                    QueryTriggerInteraction.Ignore))
            {
                return true;
            }
        }

        origin = default;
        return false;
    }

    private static bool TryGetFirstProduct(ulong packedCart, out LobbyProductId productId)
    {
        for (int productIndex = 0; productIndex < LobbyCartCodec.MaxProductKinds; productIndex++)
        {
            productId = (LobbyProductId)productIndex;
            if (LobbyCartCodec.GetQuantity(packedCart, productId) > 0)
            {
                return true;
            }
        }

        productId = default;
        return false;
    }

    private bool TrySpawnBox(
        ulong packedCart,
        Vector3 position,
        Quaternion rotation,
        Vector3 velocity,
        Vector3 angularVelocity)
    {
        try
        {
            NetworkObject box = runner.Spawn(
                settings.DeliveryBoxPrefab,
                position,
                rotation,
                PlayerRef.None,
                (spawnRunner, spawnedObject) =>
                {
                    // 생성 전에 담긴 아이템을 기록해 모든 클라이언트가 처음부터 같은 내용으로 받게 합니다.
                    if (spawnedObject.TryGetComponent(out DeliveryBox deliveryBox))
                    {
                        deliveryBox.InitializeContents(packedCart);
                    }
                });
            if (box == null)
            {
                return false;
            }

            // 생성 뒤에 속도를 줘야 State Authority의 물리 시뮬레이션에 남습니다.
            if (box.TryGetComponent(out Rigidbody body))
            {
                body.linearVelocity = velocity;
                body.angularVelocity = angularVelocity;
            }

            return true;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            return false;
        }
    }

    private static DeliveryDropPoint GetDropPoint(int slot, IReadOnlyList<DeliveryDropPoint> dropPoints)
    {
        return slot >= 0 && dropPoints != null && dropPoints.Count > 0
            ? dropPoints[slot % dropPoints.Count]
            : null;
    }

    private void SpawnUnpackedItem(
        NetworkObject prefab,
        Vector3 origin,
        int spawnIndex,
        int totalCount)
    {
        // 상품을 상자 둘레에 고르게 펼쳐 서로 겹쳐 튀지 않게 합니다.
        float angle = 360f * spawnIndex / totalCount;
        Quaternion around = Quaternion.Euler(0f, angle, 0f);
        Vector3 position = origin + around * Vector3.forward * settings.UnpackScatterRadius;
        NetworkObject spawned = SpawnWorldItem(runner, prefab, position, around);

        // 상자에서 튀어나오듯 바깥쪽 위로 날립니다. 물리를 켠 뒤라야 속도가 남습니다.
        if (spawned != null && spawned.TryGetComponent(out WorldItemPhysics itemPhysics))
        {
            itemPhysics.Launch(
                (around * Vector3.forward + Vector3.up) * settings.UnpackLaunchSpeed);
        }
    }

    /// <summary>
    /// 아이템을 만들어 월드에 놓습니다. 실패하면 null입니다. LobbyItemSpawnService도 같은 방법으로 아이템을 만듭니다.
    /// </summary>
    internal static NetworkObject SpawnWorldItem(
        NetworkRunner runner,
        NetworkObject prefab,
        Vector3 position,
        Quaternion rotation)
    {
        try
        {
            NetworkObject spawned = runner.Spawn(prefab, position, rotation);
            if (spawned != null && spawned.TryGetComponent(out InventoryItem item))
            {
                // 생성 직후 월드 상태인 아이템에 물리를 다시 켜서 바닥으로 떨어지게 놓습니다.
                item.TryPlaceInWorld(ItemLocation.World, null, position, rotation);
            }

            return spawned;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            return null;
        }
    }

    private void TryDespawn(NetworkObject target)
    {
        if (target == null || runner == null || !runner.IsRunning)
        {
            return;
        }

        try
        {
            runner.Despawn(target);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    private bool HasAuthority()
    {
        return runner != null &&
               runner.IsRunning &&
               lobbyState != null &&
               lobbyState.HasStateAuthority &&
               lobbyState.IsInitialized &&
               marketState != null &&
               marketState.HasStateAuthority &&
               settings != null;
    }
}
