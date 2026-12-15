using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터] 판매대 영역이 모을 아이템 종류입니다. 같은 영역 감지를 포장대와 발송 구역에서 쓰려고 나눕니다.
/// </summary>
public enum SalePlateItemFilter : byte
{
    // 포장대: 판매 가치(IRewardableItem)가 있는 아이템 중 판매 상자가 아닌 것입니다. 판매 상자는 다시 포장하지 않습니다.
    UnpackedValuables = 0,
    // 발송 구역(SELL): 판매 상자와 아직 포장하지 않은 판매 가치 아이템을 모두 모읍니다. SELL을 누르면 포장하지 않은 아이템부터 판매 상자로 바꿉니다.
    AllSellable = 1,
    // 발송 구역: 포장된 판매 상자(SalePackageItem)만 모읍니다. 씬에 직렬화된 값(2)을 유지합니다.
    SalePackagesOnly = 2
}

/// <summary>
/// 발송 구역·포장대 Trigger 영역에 바닥 상태로 놓인 아이템들의 판매 가치 합계를 계산합니다.
/// 아이템의 위치와 상태는 이미 모든 클라이언트에 복제되므로 각 기기가 로컬에서 같은 합계를 계산하며,
/// 별도의 네트워크 상태를 두지 않습니다. 실제 판매와 자금 지급은 LobbyShopService가 담당하고,
/// 이 컴포넌트는 버튼 안내 판단에 합계를 제공합니다.
/// 판매·포장이 시작·확정되면 LobbyMarketGateway·LobbySessionGateway의 RPC가 Notify 메서드를 호출하고,
/// SalePlateSaleFeedback(발송 구역)·PackingTableFeedback(포장대)이 SaleStarted 이벤트를 받아 연출을 재생하고, SaleCompleted는 진행 상태 해제와 합계 재계산에 씁니다.
/// 판매 시작 지연·페이드 시간 같은 판매 수치는 연결된 SalePlateSaleSettings에서 읽으며,
/// State Authority(LobbyPlateSaleService)와 클라이언트 연출이 모두 이 컴포넌트를 통해 같은 설정을 봅니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class SalePlateValueZone : MonoBehaviour
{
    // 아이템 하나가 콜라이더를 여러 개 가질 수 있어 여유 있게 잡은 물리 질의 버퍼 크기입니다.
    private const int OverlapBufferSize = 64;

    [Header("판정 영역")]
    [Tooltip("[판매 플레이트 합계] SalePlateValueZone이 영역 안 아이템을 찾는 물리 질의에 쓰는 레이어입니다. 아이템 몸체 콜라이더가 있는 WorldItem 레이어를 지정합니다.")]
    [SerializeField] private LayerMask itemLayers;

    [Tooltip("[판매 플레이트 합계] SalePlateValueZone이 영역 안 아이템 합계를 다시 계산하는 간격(초)입니다. 작을수록 표시가 빨리 바뀌지만 물리 질의가 잦아집니다.")]
    [Min(0.05f)]
    [SerializeField] private float refreshInterval = 0.25f;

    [Header("판매")]
    [Tooltip("[판매대 판매] 판매 시작 지연, 페이드 시간, 아이템별 연출과 +금액 연출 수치를 모은 설정(SalePlateSaleSettings)입니다. LobbyPlateSaleService의 아이템 회수 시점과 SalePlateSaleFeedback의 연출이 모두 이 설정을 읽어 시점이 어긋나지 않습니다. 비어 있으면 판매대 판매가 진행되지 않습니다.")]
    [SerializeField] private SalePlateSaleSettings settings;

    [Header("모을 아이템")]
    [Tooltip("[로비 컴퓨터] 이 영역이 모을 아이템 종류입니다. 포장대는 UnpackedValuables(판매 상자가 아닌 판매 가치 아이템), SELL 발송 구역은 AllSellable(판매 상자와 포장 전 아이템 모두), 판매 상자만 받는 발송 구역은 SalePackagesOnly로 둡니다. 합계·판매·포장·연출이 모두 이 기준을 씁니다.")]
    [SerializeField] private SalePlateItemFilter itemFilter = SalePlateItemFilter.UnpackedValuables;

    private readonly Collider[] overlapBuffer = new Collider[OverlapBufferSize];

    // 콜라이더가 여러 개인 아이템을 한 번만 담기 위한 계산용 집합입니다.
    private readonly HashSet<InventoryItem> collectedItems = new();

    // 합계 계산 때마다 새 목록을 만들지 않도록 재사용하는 버퍼입니다.
    private readonly List<InventoryItem> sellableBuffer = new();

    private BoxCollider zoneCollider;
    private float nextRefreshTime;
    private float saleStartedTime;

    // 판매 시작 알림을 받았을 때 영역에 있던 판매 상자 수입니다. 아이템 간격이 늘어난 만큼 안전 해제 시점도 늦추는 데 씁니다.
    private int saleItemCount = 1;
    private bool hasCalculated;
    private bool hasWarnedBufferFull;

    /// <summary>
    /// 영역 안 아이템 가치의 합계가 바뀌면 새 합계를 전달합니다.
    /// </summary>
    public event Action<int> TotalValueChanged;

    /// <summary>
    /// 판매대 판매가 시작돼 아이템 페이드 아웃을 재생해야 할 때 발생합니다.
    /// </summary>
    public event Action SaleStarted;

    /// <summary>
    /// 판매대 판매가 확정되면 판매 금액과 함께 발생합니다. 판매한 아이템이 없으면 0입니다.
    /// </summary>
    public event Action<int> SaleCompleted;

    /// <summary>
    /// [로비 포장] 영역 위 포장하지 않은 아이템을 판매 상자로 바꾸기 시작할 때 발생합니다. PackingTableFeedback이 아이템을 떨게 합니다.
    /// 발송 구역의 트렁크 흡입 연출(SaleStarted)과 섞이지 않게 따로 둡니다.
    /// </summary>
    public event Action PackingStarted;

    /// <summary>
    /// 마지막으로 계산한 영역 안 아이템 가치의 합계입니다.
    /// </summary>
    public int TotalValue { get; private set; }

    /// <summary>
    /// 판매 시작 알림을 받은 뒤 확정 알림을 받기 전까지 true입니다. LobbyWorldButton이 판매 안내를 숨길 때 씁니다.
    /// </summary>
    public bool IsSaleInProgress { get; private set; }

    /// <summary>
    /// 판매 설정이 연결됐는지 여부입니다. 없으면 판매 가능 아이템을 비워 판매를 막습니다.
    /// </summary>
    public bool HasRequiredReferences => settings != null;

    /// <summary>
    /// 판매 타이밍과 연출 수치 설정입니다. LobbyPlateSaleService(회수 시점)와 SalePlateSaleFeedback(연출)이 읽습니다.
    /// </summary>
    public SalePlateSaleSettings Settings => settings;

    /// <summary>
    /// [로비 컴퓨터] 이 영역이 모을 아이템 종류입니다.
    /// </summary>
    public SalePlateItemFilter ItemFilter => itemFilter;

    /// <summary>
    /// 판정 영역 바닥면의 중심 월드 좌표입니다. 판매 금액 연출이 떠오르기 시작하는 기준점입니다.
    /// </summary>
    public Vector3 SaleSurfaceCenter
    {
        get
        {
            BoxCollider box = zoneCollider != null ? zoneCollider : GetComponent<BoxCollider>();
            Vector3 bottomCenter = box.center + Vector3.down * (box.size.y * 0.5f);
            return box.transform.TransformPoint(bottomCenter);
        }
    }

    private void Reset()
    {
        // 컴포넌트를 처음 붙일 때 아이템 레이어와 Trigger 설정을 기본값으로 맞춥니다.
        itemLayers = LayerMask.GetMask("WorldItem");
        if (TryGetComponent(out BoxCollider box))
        {
            box.isTrigger = true;
        }
    }

    private void Awake()
    {
        zoneCollider = GetComponent<BoxCollider>();
        if (!zoneCollider.isTrigger)
        {
            Debug.LogWarning(
                $"{nameof(SalePlateValueZone)}: 판정 영역 BoxCollider의 Is Trigger가 꺼져 있어 플레이어와 아이템이 영역에 막힙니다.",
                this);
        }

        if (!HasRequiredReferences)
        {
            Debug.LogError(
                $"{nameof(SalePlateValueZone)}: 판매 설정(SalePlateSaleSettings)이 연결되지 않아 판매대 판매를 진행하지 않습니다.",
                this);
        }
    }

    private void OnEnable()
    {
        // 다시 켜질 때 바로 계산해 이전 합계가 남아 보이지 않게 합니다.
        nextRefreshTime = 0f;
    }

    private void Update()
    {
        // 확정 알림이 오지 않아도 판매 안내가 영구히 숨지 않게 합니다.
        // 판매 확정 시간(판매 시작 지연 + 아이템 간격 + 페이드 시간)이 지난 뒤 추가 유예 시간까지 기다립니다.
        if (IsSaleInProgress &&
            HasRequiredReferences &&
            Time.time > saleStartedTime + settings.GetSaleCompletionDelay(saleItemCount) + settings.SaleCompletionTimeout)
        {
            IsSaleInProgress = false;
        }

        if (Time.time < nextRefreshTime)
        {
            return;
        }

        nextRefreshTime = Time.time + refreshInterval;
        Refresh();
    }

    /// <summary>
    /// 영역 안 아이템을 다시 찾아 합계를 갱신하고, 합계가 바뀌었으면 TotalValueChanged를 발생시킵니다.
    /// </summary>
    public void Refresh()
    {
        int totalValue = CalculateTotalValue();
        if (hasCalculated && totalValue == TotalValue)
        {
            return;
        }

        hasCalculated = true;
        TotalValue = totalValue;
        TotalValueChanged?.Invoke(totalValue);
    }

    /// <summary>
    /// [로비 컴퓨터 발송] 영역 안에 바닥 상태로 놓인 판매 상자만 results에 채웁니다.
    /// 트럭은 포장된 상자만 수거하므로 State Authority의 수거 판매와 클라이언트의 흡수 연출이 이 기준을 함께 씁니다.
    /// </summary>
    public void CollectSalePackages(List<InventoryItem> results)
    {
        CollectSellableItems(results);
        results.RemoveAll(item => item is not SalePackageItem);
    }

    /// <summary>
    /// 영역 안에 바닥 상태로 놓인 판매 가능 아이템(IRewardableItem)을 results에 채웁니다.
    /// 합계 표시, State Authority의 판매, 클라이언트의 페이드 연출이 모두 같은 기준을 쓰도록 이 메서드를 공유합니다.
    /// </summary>
    public void CollectSellableItems(List<InventoryItem> results)
    {
        if (results == null)
        {
            return;
        }

        results.Clear();

        // 판매 설정이 없으면 회수 시점을 정할 수 없으므로 판매 가능 아이템을 비워 둡니다.
        // 합계가 0이 돼 LobbyWorldButton이 판매 안내를 숨기고, LobbyPlateSaleService도 EmptySalePlate로 판매를 거부합니다.
        if (!HasRequiredReferences)
        {
            return;
        }

        if (zoneCollider == null)
        {
            zoneCollider = GetComponent<BoxCollider>();
        }

        // 클라이언트의 물리 질의용 Transform 동기화는 RunnerPhysicsConfiguration의
        // ClientPhysicsSimulation.SyncTransforms 설정이 매 Tick 처리합니다.
        Transform zoneTransform = zoneCollider.transform;
        Vector3 lossyScale = zoneTransform.lossyScale;
        Vector3 absoluteScale = new(
            Mathf.Abs(lossyScale.x),
            Mathf.Abs(lossyScale.y),
            Mathf.Abs(lossyScale.z));
        Vector3 halfExtents = Vector3.Scale(zoneCollider.size, absoluteScale) * 0.5f;

        // 판정 영역 자신은 Trigger이므로 Trigger를 무시해 아이템 몸체 콜라이더만 찾습니다.
        int count = Physics.OverlapBoxNonAlloc(
            zoneTransform.TransformPoint(zoneCollider.center),
            halfExtents,
            overlapBuffer,
            zoneTransform.rotation,
            itemLayers,
            QueryTriggerInteraction.Ignore);
        WarnIfBufferFull(count);

        collectedItems.Clear();
        for (int index = 0; index < count; index++)
        {
            InventoryItem item = overlapBuffer[index] != null
                ? overlapBuffer[index].GetComponentInParent<InventoryItem>()
                : null;

            // 디스폰 직후 아직 파괴되지 않은 아이템은 네트워크 상태를 읽지 않고 건너뜁니다.
            if (item == null ||
                item.Object == null ||
                !item.Object.IsValid)
            {
                continue;
            }

            // 손에 들었거나 가방에 넣은 아이템, 판매 가치가 없는 아이템, 이 영역 종류에 맞지 않는 아이템은 제외하고 한 번씩만 담습니다.
            if (!item.IsWorldItemReadyAndFree ||
                !item.TryGetComponent(out IRewardableItem _) ||
                !PassesItemFilter(item) ||
                !collectedItems.Add(item))
            {
                continue;
            }

            results.Add(item);
        }

        collectedItems.Clear();
    }

    /// <summary>
    /// 판매대 판매가 시작됐음을 알립니다. LobbySessionGateway의 RPC가 모든 클라이언트에서 호출합니다.
    /// </summary>
    public void NotifySaleStarted()
    {
        IsSaleInProgress = true;
        saleStartedTime = Time.time;

        // State Authority가 판매를 시작한 시점과 같은 기준으로 상자 수를 세어 둡니다. 합계 버퍼는 다음 Refresh가 다시 채웁니다.
        CollectSalePackages(sellableBuffer);
        saleItemCount = Mathf.Max(1, sellableBuffer.Count);
        sellableBuffer.Clear();
        SaleStarted?.Invoke();
    }

    /// <summary>
    /// 판매대 판매가 확정됐음을 알립니다. LobbySessionGateway의 RPC가 모든 클라이언트에서 호출합니다.
    /// </summary>
    public void NotifySaleCompleted(int soldValue)
    {
        IsSaleInProgress = false;
        SaleCompleted?.Invoke(Mathf.Max(0, soldValue));

        // 회수된 아이템이 합계에서 바로 빠지도록 다음 프레임에 다시 계산합니다.
        nextRefreshTime = 0f;
    }

    /// <summary>
    /// [로비 포장] 포장이 시작됐음을 알립니다. 끝날 때까지 버튼 안내를 숨깁니다. LobbySessionGateway의 RPC가 모든 클라이언트에서 호출합니다.
    /// </summary>
    public void NotifyPackingStarted()
    {
        IsSaleInProgress = true;
        saleStartedTime = Time.time;

        // 포장은 아이템 간격 연출이 없어 한 개짜리 판매와 같은 유예로 둡니다.
        saleItemCount = 1;
        PackingStarted?.Invoke();
    }

    /// <summary>
    /// [로비 포장] 포장이 끝났음을 알립니다. LobbySessionGateway의 RPC가 모든 클라이언트에서 호출합니다.
    /// </summary>
    public void NotifyPackingCompleted()
    {
        IsSaleInProgress = false;

        // 아이템이 판매 상자로 바뀐 합계를 바로 다시 계산합니다.
        nextRefreshTime = 0f;
    }

    // [로비 컴퓨터] 포장대는 판매 상자가 아닌 아이템만, 판매 상자 전용 발송 구역은 판매 상자만, SELL 발송 구역은 둘 다 받습니다.
    private bool PassesItemFilter(InventoryItem item)
    {
        return itemFilter switch
        {
            SalePlateItemFilter.SalePackagesOnly => item is SalePackageItem,
            SalePlateItemFilter.UnpackedValuables => item is not SalePackageItem,
            _ => true
        };
    }

    private int CalculateTotalValue()
    {
        CollectSellableItems(sellableBuffer);
        long totalValue = 0;
        foreach (InventoryItem item in sellableBuffer)
        {
            // LobbyShopService.TrySell과 같은 기준으로 판매 가치를 읽습니다.
            if (item.TryGetComponent(out IRewardableItem rewardableItem))
            {
                totalValue += Mathf.Max(0, rewardableItem.Value);
            }
        }

        sellableBuffer.Clear();
        return (int)Math.Min(int.MaxValue, totalValue);
    }

    private void WarnIfBufferFull(int count)
    {
        if (count < overlapBuffer.Length || hasWarnedBufferFull)
        {
            return;
        }

        // 버퍼가 가득 차면 일부 아이템이 합계에서 빠질 수 있어 최초 1회만 알립니다.
        hasWarnedBufferFull = true;
        Debug.LogWarning(
            $"{nameof(SalePlateValueZone)}: 영역 안 콜라이더가 {OverlapBufferSize}개 이상이라 일부 아이템이 합계에서 빠질 수 있습니다.",
            this);
    }
}
