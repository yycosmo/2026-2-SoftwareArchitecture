using System;
using System.Collections.Generic;
using Fusion;

/// <summary>
/// [로비 컴퓨터] 구매 사이트가 State Authority에 보내는 요청입니다. LobbyMarketGateway가 구현합니다.
/// 결과는 요청한 클라이언트에서만 CommandCompleted로 돌아옵니다.
/// </summary>
public interface ILobbyMarketCommands
{
    event Action<LobbyCommandResult> CommandCompleted;

    /// <summary>
    /// LobbyCartCodec으로 묶은 장바구니를 결제합니다. 성공하면 공동 자금이 바로 빠지고 주문이 끝나며, 트럭 배송이 잡힙니다.
    /// </summary>
    void RequestCheckout(ulong packedCart);

    /// <summary>
    /// [로비 컴퓨터] 시작 메뉴 Spawn Item 창에서 고른 아이템(LobbySessionCatalog.SpawnableItems의 인덱스)을 배송 지점에 떨어뜨립니다.
    /// </summary>
    void RequestSpawnItem(int itemIndex);

    /// <summary>
    /// [로비 컴퓨터] Spawn Item 창의 Spawn All 버튼으로 LobbySessionCatalog.SpawnableItems의 모든 아이템을 배송 지점에 떨어뜨립니다.
    /// </summary>
    void RequestSpawnAllItems();
}

/// <summary>
/// [로비 컴퓨터] 결제가 끝난 뒤 트럭이 가져올 배송 하나입니다. 주문은 결제로 끝나고, 이 배송은 그 뒤 따로 확정된 일정입니다.
/// LobbyMarketState가 세션 전역에 보관하고, 도착 시각 앞뒤로 아이템 하나마다 배송 상자를 하나씩 던집니다. OrderId가 0이면 빈 칸입니다.
/// </summary>
public struct LobbyDeliveryOrder : INetworkStruct
{
    public int OrderId;
    public PlayerRef Requester;

    // 트럭이 아직 던지지 않은 상품별 수량을 LobbyCartCodec 형식으로 묶은 값입니다. 상자를 하나 던질 때마다 그 아이템이 빠집니다.
    public ulong PackedCart;

    // 결제한 아이템 수입니다. 남은 수와 비교해 던진 상자 수를 알고, 상자를 던지는 간격을 정합니다.
    public int ItemCount;
    public int TotalPrice;
    public int OrderedTick;

    // 배송 트럭의 트렁크가 배송 지점 옆을 지나는 Tick입니다. 상자는 이 Tick을 가운데에 두고 앞뒤로 나눠 던집니다.
    public int ArrivalTick;
}

/// <summary>
/// [로비 컴퓨터] 장바구니(상품별 수량)를 ulong 하나로 묶고 푸는 도구입니다.
/// 상품 ID(최대 8종)마다 8비트(최대 255개)를 써서 RPC 매개변수 하나로 장바구니 전체를 보냅니다.
/// </summary>
public static class LobbyCartCodec
{
    public const int MaxProductKinds = 8;
    public const int MaxQuantityPerProduct = 255;
    private const int BitsPerProduct = 8;
    private const ulong QuantityMask = 0xFF;

    /// <summary>
    /// 상품별 수량을 묶습니다. 지원하지 않는 상품 ID나 수량 범위를 벗어나면 false를 반환합니다.
    /// </summary>
    public static bool TryEncode(
        IReadOnlyDictionary<LobbyProductId, int> quantities,
        out ulong packedCart)
    {
        packedCart = 0;
        if (quantities == null)
        {
            return true;
        }

        foreach (KeyValuePair<LobbyProductId, int> pair in quantities)
        {
            int index = (int)pair.Key;
            if (index < 0 ||
                index >= MaxProductKinds ||
                pair.Value < 0 ||
                pair.Value > MaxQuantityPerProduct)
            {
                packedCart = 0;
                return false;
            }

            packedCart |= (ulong)pair.Value << (index * BitsPerProduct);
        }

        return true;
    }

    /// <summary>
    /// 상품 한 종류만 담은 장바구니를 만듭니다. 배송 상자 하나에 아이템 하나를 담을 때 씁니다.
    /// </summary>
    public static ulong Pack(LobbyProductId productId, int quantity)
    {
        int index = (int)productId;
        return (ulong)Math.Clamp(quantity, 0, MaxQuantityPerProduct) << (index * BitsPerProduct);
    }

    /// <summary>
    /// 상품별 수량에서 removedCart의 수량을 뺍니다. 0보다 작아지면 0으로 둡니다.
    /// </summary>
    public static ulong Subtract(ulong packedCart, ulong removedCart)
    {
        ulong result = 0;
        for (int index = 0; index < MaxProductKinds; index++)
        {
            int shift = index * BitsPerProduct;
            int remaining = (int)((packedCart >> shift) & QuantityMask) -
                            (int)((removedCart >> shift) & QuantityMask);
            result |= (ulong)Math.Max(0, remaining) << shift;
        }

        return result;
    }

    public static int GetQuantity(ulong packedCart, LobbyProductId productId)
    {
        int index = (int)productId;
        if (index < 0 || index >= MaxProductKinds)
        {
            return 0;
        }

        return (int)((packedCart >> (index * BitsPerProduct)) & QuantityMask);
    }

    public static int GetTotalCount(ulong packedCart)
    {
        int total = 0;
        for (int index = 0; index < MaxProductKinds; index++)
        {
            total += (int)((packedCart >> (index * BitsPerProduct)) & QuantityMask);
        }

        return total;
    }
}
