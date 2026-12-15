using System.Collections.Generic;
using Fusion;

/// <summary>
/// State Authority에서 SalePlateValueZone 위 아이템 판매를 진행합니다.
/// 판매를 시작할 때 영역 위 아이템을 정해 두고, 각 클라이언트가 아이템이 사라지는 연출을 재생하는 동안 기다린 뒤
/// LobbyShopService로 아이템 회수와 공동 자금 지급을 확정합니다.
/// 발송 구역 트럭 수거 판매(LobbyShippingService)가 소유하며 판매 시작·확정 RPC는 LobbyMarketGateway가 담당합니다.
/// </summary>
public sealed class LobbyPlateSaleService
{
    private readonly NetworkRunner runner;
    private readonly LobbyShopService shopService;

    // 판매를 시작한 시점에 판매대 위에 있던 아이템입니다. 확정할 때 다시 검사해 주워 간 아이템은 뺍니다.
    private readonly List<InventoryItem> pendingItems = new();

    private PlayerRef pendingRequester;
    private byte pendingOptionId;
    private TickTimer completeTimer;
    private bool isPending;

    public LobbyPlateSaleService(
        NetworkRunner runner,
        LobbyShopService shopService)
    {
        this.runner = runner;
        this.shopService = shopService;
    }

    /// <summary>
    /// 시작한 판매가 아직 확정되지 않았는지 여부입니다.
    /// </summary>
    public bool IsPending => isPending;

    /// <summary>
    /// 진행 중인 판매의 확정 시간(초)입니다. 판매 중이 아니면 0입니다.
    /// LobbyShippingService가 트럭 정차 시간을 아이템 수에 맞춰 늘릴 때 읽습니다.
    /// </summary>
    public float PendingCompletionDelay { get; private set; }

    /// <summary>
    /// 영역 위 아이템으로 판매를 시작합니다. notifyId는 확정 결과의 OptionId로 그대로 돌려줍니다.
    /// 성공하면 SalePlateSaleSettings.GetSaleCompletionDelay(아이템 수)(판매 시작 지연 + 아이템 간격 + 사라지는 시간) 뒤에 TryComplete가 판매를 확정합니다.
    /// </summary>
    public LobbyCommandResultCode TryBegin(
        PlayerRef requester,
        SalePlateValueZone saleZone,
        byte notifyId)
    {
        if (runner == null || !runner.IsRunning || shopService == null)
        {
            return LobbyCommandResultCode.NotStateAuthority;
        }

        // 한 번에 하나의 판매만 진행해 같은 아이템을 두 번 팔지 않게 합니다.
        if (isPending)
        {
            return LobbyCommandResultCode.SaleInProgress;
        }

        if (saleZone == null)
        {
            return LobbyCommandResultCode.EmptySalePlate;
        }

        pendingItems.Clear();
        saleZone.CollectSalePackages(pendingItems);
        if (pendingItems.Count == 0)
        {
            return LobbyCommandResultCode.EmptySalePlate;
        }

        // 상자가 떨다가 트렁크로 빨려 들어가는 동안 집거나 밀어서 판매대 밖으로 빼지 못하게 잠급니다.
        foreach (InventoryItem item in pendingItems)
        {
            item.SetPickupLocked(true);
        }

        pendingRequester = requester;
        pendingOptionId = notifyId;
        // 클라이언트가 판매 시작 지연 뒤 아이템을 차례로 페이드하고 마지막 아이템까지 끝내는 시점에 맞춰 회수합니다.
        // 아이템 사이 간격이 페이드 안에 묶이지 않으면 아이템이 많을수록 확정이 늦어집니다.
        // 설정이 없으면 CollectSellableItems가 빈 목록을 돌려 위에서 EmptySalePlate로 끝나므로 여기서는 null이 아닙니다.
        PendingCompletionDelay = saleZone.Settings.GetSaleCompletionDelay(pendingItems.Count);
        completeTimer = TickTimer.CreateFromSeconds(runner, PendingCompletionDelay);
        isPending = true;
        return LobbyCommandResultCode.Success;
    }

    /// <summary>
    /// 판매 시작 지연과 페이드 시간이 지난 판매를 확정합니다. 확정할 판매가 없으면 false를 반환합니다.
    /// </summary>
    public bool TryComplete(out LobbyPlateSaleResult saleResult)
    {
        saleResult = default;
        if (!isPending || runner == null || !completeTimer.Expired(runner))
        {
            return false;
        }

        isPending = false;
        PendingCompletionDelay = 0f;
        completeTimer = TickTimer.None;
        LobbyCommandResultCode resultCode = shopService.TrySellWorldItems(
            pendingItems,
            out int soldValue);
        saleResult = new LobbyPlateSaleResult(
            pendingRequester,
            pendingOptionId,
            resultCode,
            soldValue);

        // 회수에 실패해 남은 상자는 다시 집을 수 있게 풉니다.
        foreach (InventoryItem item in pendingItems)
        {
            if (item != null && item.Object != null && item.Object.IsValid)
            {
                item.SetPickupLocked(false);
            }
        }

        pendingItems.Clear();
        return true;
    }
}

/// <summary>
/// 확정된 판매·포장의 요청자, 알림 ID(발송 구역 ID 또는 포장대 버튼 옵션), 결과와 금액입니다.
/// </summary>
public readonly struct LobbyPlateSaleResult
{
    public LobbyPlateSaleResult(
        PlayerRef requester,
        byte optionId,
        LobbyCommandResultCode resultCode,
        int soldValue)
    {
        Requester = requester;
        OptionId = optionId;
        ResultCode = resultCode;
        SoldValue = soldValue;
    }

    public PlayerRef Requester { get; }
    public byte OptionId { get; }
    public LobbyCommandResultCode ResultCode { get; }
    public int SoldValue { get; }
}
