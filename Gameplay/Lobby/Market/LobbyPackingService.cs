using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// [로비 포장] State Authority에서 영역 위 포장하지 않은 아이템을 하나씩 판매 상자로 바꿉니다.
/// 시작할 때 포장대(UnpackedValuables)나 SELL 발송 구역(AllSellable) 위의 판매 상자가 아닌 아이템을 NetworkId 순서로 정해 두고,
/// i번째 아이템은 시작 + 떨림 시간 + i × 간격 Tick에 그 자리에서 판매 상자로 바뀝니다(상자 생성 뒤 아이템 회수).
/// 클라이언트의 PackingTableFeedback도 같은 순서·시간으로 아이템을 떨게 하고, 상자는 SalePackagePopInView가 튀어나오게 보여 줍니다.
/// LobbySessionGateway가 포장대 버튼(PackItems)이나 SELL 버튼(CallShippingTruck) 요청으로 시작하고 매 Tick 진행합니다.
/// </summary>
public sealed class LobbyPackingService
{
    // 상자를 아이템 기준점보다 이만큼(m) 위에 만들어 바닥에 묻히지 않게 합니다.
    private const float PackageSpawnLift = 0.15f;

    private readonly NetworkRunner runner;
    private readonly LobbyMarketState marketState;
    private readonly LobbyMarketSettings settings;

    // [의뢰] 포장하는 아이템이 의뢰 목표면 의뢰 ID를 판매 상자에 기록합니다. 없으면 기록하지 않습니다.
    private readonly LobbyRequestBoard requestBoard;
    private readonly List<int> packedRequestIds = new();

    private readonly List<InventoryItem> pendingItems = new();
    private PlayerRef pendingRequester;
    private byte pendingOptionId;
    private Quaternion pendingRotation;
    private int firstPackTick;
    private int intervalTicks;
    private int nextIndex;
    private int packedCount;
    private long packedTotalValue;
    private bool isPending;

    public LobbyPackingService(
        NetworkRunner runner,
        LobbyMarketState marketState,
        LobbyMarketSettings settings,
        LobbyRequestBoard requestBoard = null)
    {
        this.runner = runner;
        this.marketState = marketState;
        this.settings = settings;
        this.requestBoard = requestBoard;
    }

    /// <summary>
    /// 버튼에 연결된 영역 위 포장하지 않은 아이템으로 포장을 시작합니다. 성공하면 Tick이 아이템을 하나씩 판매 상자로 바꿉니다.
    /// optionId는 완료 결과에 담아 돌려줄 버튼 ID입니다.
    /// </summary>
    public LobbyCommandResultCode TryBegin(
        PlayerRef requester,
        SalePlateValueZone packingZone,
        byte optionId)
    {
        if (runner == null ||
            !runner.IsRunning ||
            marketState == null ||
            !marketState.HasStateAuthority ||
            settings == null ||
            settings.SalePackageDefinition == null ||
            settings.SalePackageDefinition.Prefab == null)
        {
            return LobbyCommandResultCode.NotStateAuthority;
        }

        if (isPending)
        {
            return LobbyCommandResultCode.PackingInProgress;
        }

        if (packingZone == null || packingZone.ItemFilter == SalePlateItemFilter.SalePackagesOnly)
        {
            return LobbyCommandResultCode.NothingToPack;
        }

        CollectPackOrder(packingZone, pendingItems);
        if (pendingItems.Count == 0)
        {
            return LobbyCommandResultCode.NothingToPack;
        }

        pendingRequester = requester;
        pendingOptionId = optionId;
        pendingRotation = packingZone.transform.rotation;
        firstPackTick = runner.Tick + SecondsToTicks(settings.PackWindupSeconds);
        intervalTicks = SecondsToTicks(settings.PackItemIntervalSeconds);
        nextIndex = 0;
        packedCount = 0;
        packedTotalValue = 0;
        isPending = true;
        return LobbyCommandResultCode.Success;
    }

    /// <summary>
    /// 이 버튼으로 시작한 포장이 진행 중이면 true입니다. LobbySessionGateway가 SELL 진행 상태를 정할 때 씁니다.
    /// </summary>
    public bool IsPacking(byte optionId)
    {
        return isPending && pendingOptionId == optionId;
    }

    /// <summary>
    /// 영역 위 판매 상자가 아닌 아이템을 포장 순서(NetworkId 순)로 채웁니다. 호스트와 클라이언트가 같은 순서로 아이템을 바꾸고 떨게 합니다.
    /// </summary>
    public static void CollectPackOrder(SalePlateValueZone packingZone, List<InventoryItem> results)
    {
        packingZone.CollectSellableItems(results);
        results.RemoveAll(item => item is SalePackageItem);
        results.Sort((left, right) => left.Object.Id.Raw.CompareTo(right.Object.Id.Raw));
    }

    /// <summary>
    /// 차례가 된 아이템을 판매 상자로 바꾸고, 마지막 아이템까지 끝났으면 결과를 채워 true를 반환합니다.
    /// </summary>
    public bool Tick(out LobbyPlateSaleResult result)
    {
        result = default;
        if (!isPending || runner == null)
        {
            return false;
        }

        int now = runner.Tick;
        while (nextIndex < pendingItems.Count &&
               now >= firstPackTick + nextIndex * intervalTicks)
        {
            TryPackItem(pendingItems[nextIndex]);
            nextIndex++;
        }

        if (nextIndex < pendingItems.Count)
        {
            return false;
        }

        isPending = false;
        pendingItems.Clear();
        result = new LobbyPlateSaleResult(
            pendingRequester,
            pendingOptionId,
            packedCount > 0 ? LobbyCommandResultCode.Success : LobbyCommandResultCode.NothingToPack,
            (int)Math.Min(int.MaxValue, packedTotalValue));
        return true;
    }

    /// <summary>
    /// 아이템 자리에 그 아이템의 가치·무게·의뢰를 담은 판매 상자를 먼저 만들고, 성공했을 때만 아이템을 회수합니다.
    /// 그 사이 누가 주워 간 아이템은 건너뜁니다.
    /// </summary>
    private void TryPackItem(InventoryItem item)
    {
        if (item == null ||
            item.Object == null ||
            !item.Object.IsValid ||
            !item.IsWorldItemReadyAndFree ||
            !item.TryGetComponent(out IRewardableItem rewardable))
        {
            return;
        }

        // [의뢰] 이 아이템으로 완료할 의뢰 ID를 판매 상자에 기록합니다.
        packedRequestIds.Clear();
        if (requestBoard != null)
        {
            requestBoard.CollectMatches(item, packedRequestIds);
        }

        int value = Mathf.Max(0, rewardable.Value);
        Vector3 position = item.transform.position + Vector3.up * PackageSpawnLift;
        if (!TrySpawnPackage(position, value, item.Weight, packedRequestIds))
        {
            return;
        }

        TryDespawn(item.Object);
        packedCount++;
        packedTotalValue += value;
    }

    private bool TrySpawnPackage(
        Vector3 position,
        int packedValue,
        float packedWeight,
        IReadOnlyList<int> requestIds)
    {
        try
        {
            NetworkObject package = runner.Spawn(
                settings.SalePackageDefinition.Prefab,
                position,
                pendingRotation,
                PlayerRef.None,
                (spawnRunner, spawnedObject) =>
                {
                    // 생성 전에 가치·무게를 기록해 모든 클라이언트가 처음부터 같은 값을 보고, 질량도 Spawned에서 이 무게로 잡힙니다.
                    if (spawnedObject.TryGetComponent(out SalePackageItem salePackage))
                    {
                        salePackage.InitializePackage(packedValue, packedWeight, 1, requestIds);
                    }

                    // 방금 포장한 상자만 모든 클라이언트에서 튀어나오는 연출을 재생합니다.
                    if (spawnedObject.TryGetComponent(out SalePackagePopInView popIn))
                    {
                        popIn.MarkPacked();
                    }
                });
            return package != null;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            return false;
        }
    }

    private void TryDespawn(NetworkObject target)
    {
        if (target == null || !runner.IsRunning)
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

    private int SecondsToTicks(float seconds)
    {
        return Mathf.CeilToInt(seconds / runner.DeltaTime);
    }
}
