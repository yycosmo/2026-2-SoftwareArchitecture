using Fusion;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터] 결제가 끝난 뒤 트럭이 아직 던지지 않은 배송을 보관합니다. 주문 자체는 결제로 끝나고, 여기에는 배송만 남습니다.
/// LobbySession 프리팹(세션 전역, DontDestroyOnLoad)에 붙으므로 인게임에 다녀와도 배송이 유지되고,
/// 로비로 돌아오면 LobbyDeliveryService가 남은 아이템을 배송 지점에 떨어뜨립니다.
/// 읽기와 변경은 State Authority의 마켓 서비스만 합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class LobbyMarketState : NetworkBehaviour
{
    public const int OrderCapacity = 8;

    [Networked, Capacity(OrderCapacity)]
    private NetworkArray<LobbyDeliveryOrder> Orders => default;

    [Networked] private int LastOrderId { get; set; }

    public bool IsReady => Object != null && Object.IsValid;

    // ---- 읽기 ----

    public bool TryGetOrder(int slot, out LobbyDeliveryOrder order)
    {
        order = default;
        if (!IsReady || slot < 0 || slot >= OrderCapacity)
        {
            return false;
        }

        order = Orders[slot];
        return order.OrderId != 0;
    }

    // ---- State Authority 변경 ----

    /// <summary>
    /// 비어 있는 배송 칸을 찾습니다. 칸에 따라 배송 지점이 정해지므로 LobbyDeliveryService가 결제 전에 도착 시각을 계산할 때 씁니다.
    /// </summary>
    internal bool TryFindFreeSlot(out int slot)
    {
        for (slot = 0; slot < OrderCapacity; slot++)
        {
            if (Orders[slot].OrderId == 0)
            {
                return true;
            }
        }

        slot = -1;
        return false;
    }

    internal bool TryAddOrder(
        int slot,
        PlayerRef requester,
        ulong packedCart,
        int totalPrice,
        out int orderId)
    {
        orderId = 0;
        if (!HasStateAuthority ||
            slot < 0 ||
            slot >= OrderCapacity ||
            Orders[slot].OrderId != 0)
        {
            return false;
        }

        // 배송 ID는 0을 빈 칸으로 쓰므로 1부터 늘리고, 넘치면 다시 1로 돌립니다.
        LastOrderId = LastOrderId >= int.MaxValue - 1 ? 1 : LastOrderId + 1;
        orderId = LastOrderId;
        int now = Runner.Tick;
        Orders.Set(slot, new LobbyDeliveryOrder
        {
            OrderId = orderId,
            Requester = requester,
            PackedCart = packedCart,
            ItemCount = LobbyCartCodec.GetTotalCount(packedCart),
            TotalPrice = totalPrice,
            OrderedTick = now,
            // 도착 시각은 LobbyTruckDispatcher가 배송을 트럭 묶음에 넣으면서 씁니다.
            ArrivalTick = now
        });
        return true;
    }

    /// <summary>
    /// 배송의 도착 시각을 바꿉니다. 트럭 묶음이 확정되면 트럭 트렁크가 배송 지점 옆을 실제로 지나는 Tick으로 고쳐 씁니다.
    /// </summary>
    internal void SetOrderArrivalTick(int orderId, int arrivalTick)
    {
        if (!HasStateAuthority || orderId == 0)
        {
            return;
        }

        for (int slot = 0; slot < OrderCapacity; slot++)
        {
            LobbyDeliveryOrder order = Orders[slot];
            if (order.OrderId != orderId)
            {
                continue;
            }

            order.ArrivalTick = arrivalTick;
            Orders.Set(slot, order);
            return;
        }
    }

    /// <summary>
    /// 던진 상자의 아이템을 배송에서 뺍니다. 남은 아이템이 없으면 배송 칸을 비웁니다.
    /// </summary>
    internal bool TryTakeOrderItems(int orderId, ulong takenCart)
    {
        if (!HasStateAuthority || orderId == 0)
        {
            return false;
        }

        for (int slot = 0; slot < OrderCapacity; slot++)
        {
            LobbyDeliveryOrder order = Orders[slot];
            if (order.OrderId != orderId)
            {
                continue;
            }

            order.PackedCart = LobbyCartCodec.Subtract(order.PackedCart, takenCart);
            Orders.Set(slot, LobbyCartCodec.GetTotalCount(order.PackedCart) > 0 ? order : default);
            return true;
        }

        return false;
    }

    internal bool TryRemoveOrder(int orderId)
    {
        if (!HasStateAuthority || orderId == 0)
        {
            return false;
        }

        for (int slot = 0; slot < OrderCapacity; slot++)
        {
            if (Orders[slot].OrderId != orderId)
            {
                continue;
            }

            Orders.Set(slot, default);
            return true;
        }

        return false;
    }
}
