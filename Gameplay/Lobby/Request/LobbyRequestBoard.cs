using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// [의뢰] 의뢰(목표 아이템, 보수, 탐험 번호, 수집·납품 여부)를 모든 클라이언트에 복제하고, State Authority에서 의뢰 규칙을 적용합니다.
/// LobbySession 프리팹(세션 전역)에 LobbySessionGateway와 함께 붙으므로 InGame에 다녀와도 의뢰가 유지됩니다.
/// 의뢰는 수락 없이 자동으로 진행되며, 납품 의뢰·진행 의뢰 같은 분류 없이 한 목록(최대 RequestCapacity개)으로 다룹니다.
/// 의뢰는 남은 기간(LobbyRequest.DaysLeft) 동안 탐험을 넘어 남습니다.
/// - 로비 진입: LobbyManager가 로비 씬마다 NotifyLobbyEntered를 호출하면, State Authority가 탐험 번호를 1 올리고
///   남아 있던 의뢰의 기간을 하루씩 줄입니다(AgeRequests). 0일이 된 의뢰는 이번 로비가 마지막 납품 기회입니다.
///   그다음 카탈로그(LobbyRequestCatalog)의 최소~최대 사이 무작위 수만큼 의뢰를 빈 칸에 추가합니다. 빈 칸이 모자라면 빈 칸만큼만 추가합니다.
///   이미 올라와 있는 의뢰와 같은 아이템은 뽑지 않습니다.
/// - 납품: 로비에서 의뢰 아이템을 팔면 완료되어 "납품 완료"로 남습니다. 의뢰가 올라온 뒤의 탐험에서 얻은 아이템(InventoryItem.FoundExpedition)만 인정합니다.
///   LobbyShopService가 판매 직전에 CollectMatches로 완료할 의뢰를 모으고, 판매 확정 뒤 DeliverRequests로 보수를 지급합니다.
///   LobbyPackingService는 포장할 때 완료할 의뢰 ID를 상자(SalePackageItem)에 기록해, 상자를 팔면 그 의뢰가 완료됩니다.
/// - 탐험 시작: InGameManager가 BeginExpedition을 호출하면 납품 완료한 의뢰와 0일 남은 채 납품하지 못한 의뢰를 지워 칸을 비우고,
///   살아 있는 플레이어의 손·가방과 차 트렁크에 납품하지 않은 의뢰의 아이템이 있는지 주기적으로 확인합니다.
///   로비와 씬 전환 중(플레이어·아이템이 먼저 디스폰되는 구간)에는 마지막 값을 유지합니다.
/// 미션 창은 RequestMissionUI, 사이트는 TreasureHunterSitePage가 StateChanged를 받아 그립니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject), typeof(LobbySessionState))]
public sealed class LobbyRequestBoard : NetworkBehaviour
{
    /// <summary>
    /// 동시에 올라와 있을 수 있는 의뢰의 최대 수입니다. Networked 배열 크기라 컴파일 시점에 고정됩니다.
    /// </summary>
    public const int RequestCapacity = 8;

    [Header("의뢰 설정")]
    [Tooltip("[의뢰] 의뢰 대상 아이템 목록과 생성 수량·보수 수치를 모은 카탈로그입니다. 비어 있으면 의뢰를 생성하지 않습니다.")]
    [SerializeField] private LobbyRequestCatalog catalog;

    [Header("수집 체크")]
    [Tooltip("[의뢰] InGame에서 플레이어 손·가방과 차 트렁크에 목표 아이템이 있는지 다시 확인하는 간격(초)입니다.")]
    [Min(0.05f)]
    [SerializeField] private float collectionCheckInterval = 0.25f;

    [Networked, Capacity(RequestCapacity)]
    private NetworkArray<LobbyRequest> Requests => default;

    [Networked] private int LastRequestId { get; set; }

    // 로비에 들어올 때마다 1씩 오르는 탐험 번호입니다. 첫 로비는 1이고, 이 로비에서 올린 의뢰는 이 번호의 탐험부터 아이템을 인정합니다.
    [Networked] private int Expedition { get; set; }

    // 의뢰가 바뀔 때마다 올립니다. 각 클라이언트가 Render에서 바뀐 것을 보고 StateChanged를 발생시킵니다.
    [Networked] private int Revision { get; set; }

    private LobbySessionState lobbyState;
    private int renderedRevision = -1;

    // [의뢰] 탐험 중(InGame)에만 켜는 수집 추적 상태와, 손·가방과 함께 셀 탈출 차 트렁크입니다.
    private bool isCollectionTracking;
    private VehicleTrunk trackedTrunk;
    private TickTimer nextCollectionCheck;
    private readonly List<NetworkObject> trunkItems = new();

    // 로비 진입 알림을 받았지만 아직 생성하지 못한 상태입니다. 의뢰 상태가 준비되면 State Authority가 생성합니다.
    private bool isLobbyGenerationPending;

    // 의뢰 생성 때 쓰는 재사용 목록입니다.
    private readonly HashSet<ValuableItemDefinition> usedItems = new();

    /// <summary>
    /// 의뢰가 올라오거나, 납품되거나, 사라지거나, 수집 여부가 바뀌면 발생합니다.
    /// </summary>
    public event Action StateChanged;

    public bool IsReady => Object != null && Object.IsValid;

    /// <summary>
    /// 지금 탐험 번호입니다. 로비에서는 다음에 떠날 탐험, InGame에서는 진행 중인 탐험의 번호입니다. 준비되기 전에는 0입니다.
    /// </summary>
    public int CurrentExpedition => IsReady ? Expedition : 0;

    /// <summary>
    /// 세션 Runner에 등록된 로비 세션의 의뢰 상태를 찾습니다. 로비 세션이 없으면 null입니다.
    /// </summary>
    public static LobbyRequestBoard Resolve(NetworkRunner runner)
    {
        if (runner == null ||
            !runner.TryGetComponent(out SessionRunnerContext runnerContext))
        {
            return null;
        }

        LobbyRequestBoard board = runnerContext.LobbySession.Requests;
        return board != null && board.IsReady ? board : null;
    }

    private void Awake()
    {
        lobbyState = GetComponent<LobbySessionState>();
    }

    public override void Spawned()
    {
        // 생성은 State Authority만 하므로, 준비되기 전에 받은 로비 진입 알림은 다른 기기에서 버립니다.
        if (!HasStateAuthority)
        {
            isLobbyGenerationPending = false;
        }

        if (catalog == null)
        {
            Debug.LogWarning($"{nameof(LobbyRequestBoard)}: 의뢰 카탈로그가 연결되지 않아 의뢰를 생성하지 않습니다.", this);
        }

        renderedRevision = Revision;
        StateChanged?.Invoke();
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        renderedRevision = -1;
        isCollectionTracking = false;
        trackedTrunk = null;
        isLobbyGenerationPending = false;
    }

    public override void Render()
    {
        if (renderedRevision == Revision)
        {
            return;
        }

        renderedRevision = Revision;
        StateChanged?.Invoke();
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        if (isLobbyGenerationPending)
        {
            isLobbyGenerationPending = false;
            StartLobbyVisit();
        }

        // 씬을 불러오는 동안은 수집 여부를 다시 확인하지 않고 마지막 값을 유지합니다.
        // Fusion은 Single 모드 씬 로드를 시작하자마자 플레이어와 든 아이템을 먼저 디스폰하고 새 씬을 몇 프레임에 걸쳐 불러오는데,
        // 그동안 InGame 씬(InGameManager)이 아직 남아 수집 추적이 켜져 있으면 "아무도 들고 있지 않음"으로 체크가 풀린 채 로비로 넘어갑니다.
        if (!isCollectionTracking ||
            Runner.IsSceneManagerBusy ||
            (nextCollectionCheck.IsRunning && !nextCollectionCheck.Expired(Runner)))
        {
            return;
        }

        nextCollectionCheck = TickTimer.CreateFromSeconds(Runner, collectionCheckInterval);
        UpdateCollected();
    }

    /// <summary>
    /// LobbyManager가 로비 씬마다 한 번 호출합니다(최초 접속, InGame에서 복귀).
    /// State Authority가 다음 네트워크 틱에 탐험 번호를 올리고 새 진행 의뢰를 생성합니다. 다른 기기에서는 아무것도 하지 않습니다.
    /// </summary>
    public void NotifyLobbyEntered()
    {
        // 아직 Spawn 전이면 권한을 알 수 없으므로 일단 기다렸다가 Spawned에서 권한이 없으면 버립니다.
        if (IsReady && !HasStateAuthority)
        {
            return;
        }

        isLobbyGenerationPending = true;
    }

    // ---- 읽기 ----

    /// <summary>
    /// 의뢰 칸(0 ~ RequestCapacity-1)을 읽습니다. 빈 칸이면 false를 반환합니다.
    /// </summary>
    public bool TryGetRequest(int index, out LobbyRequest request)
    {
        request = default;
        if (!IsReady || index < 0 || index >= RequestCapacity)
        {
            return false;
        }

        request = Requests[index];
        return request.IsActive;
    }

    /// <summary>
    /// 올라와 있는 의뢰를 올라온 순서(RequestId 오름차순)로 results에 채웁니다. 새 의뢰는 빈 칸 어디에 들어가든 항상 끝에 옵니다.
    /// Treasure Hunter 카드와 미션 창이 같은 순서로 그리는 데 씁니다.
    /// </summary>
    public void GetRequestsInPostedOrder(List<LobbyRequest> results)
    {
        results.Clear();
        for (int index = 0; index < RequestCapacity; index++)
        {
            if (TryGetRequest(index, out LobbyRequest request))
            {
                results.Add(request);
            }
        }

        results.Sort((a, b) => a.RequestId.CompareTo(b.RequestId));
    }

    /// <summary>
    /// 아직 납품하지 않아 아이템을 찾아 팔아야 하는 의뢰인지 확인합니다.
    /// </summary>
    public bool IsPendingRequest(in LobbyRequest request)
    {
        return IsReady && request.IsActive && !request.IsDelivered;
    }

    /// <summary>
    /// 이번 로비에 들어올 때 새로 올라온 의뢰인지 확인합니다. 의뢰는 올라온 로비의 탐험 번호를 받으므로, 그 번호가 지금 번호와 같으면 새 의뢰입니다.
    /// Treasure Hunter 의뢰 카드의 NEW 꼬리표에 씁니다. 다음 로비부터는 새 의뢰가 아닙니다.
    /// 첫 로비는 의뢰가 모두 새것이라 표시하지 않습니다.
    /// </summary>
    public bool IsNewRequest(in LobbyRequest request)
    {
        return IsReady && Expedition > 1 && request.IsActive && request.Expedition == Expedition;
    }

    /// <summary>
    /// 아이템이 의뢰를 채울 수 있는 때에 얻은 것인지 확인합니다. 의뢰가 올라온 뒤의 탐험(request.Expedition 이상)에서 얻은 아이템만 인정합니다.
    /// 탐험에서 얻지 않은 아이템(구매품 등, 0)이나 의뢰가 올라오기 전에 얻은 아이템은 인정하지 않습니다.
    /// </summary>
    public static bool IsFoundForRequest(int foundExpedition, in LobbyRequest request)
    {
        return foundExpedition > 0 && foundExpedition >= request.Expedition;
    }

    /// <summary>
    /// 의뢰의 목표 아이템을 찾습니다. 목록 설정이 비었으면 false를 반환합니다.
    /// </summary>
    public bool TryGetTargetItem(in LobbyRequest request, out ValuableItemDefinition targetItem)
    {
        targetItem = null;
        return catalog != null && catalog.TryGetItem(request.EntryIndex, out targetItem);
    }

    /// <summary>
    /// 의뢰 대상의 표시 이름(목표 아이템 이름)입니다.
    /// </summary>
    public string GetTargetName(in LobbyRequest request)
    {
        return TryGetTargetItem(request, out ValuableItemDefinition targetItem)
            ? targetItem.DisplayName
            : "Unknown item";
    }

    /// <summary>
    /// 아이템을 팔았을 때 완료할 의뢰 ID를 matchedRequestIds에 더하고, 그 의뢰들의 보수 합계를 반환합니다.
    /// 일반 아이템은 목표 아이템이 같고 의뢰가 올라온 뒤의 탐험에서 얻은 아이템일 때만, 판매 상자는 포장할 때 기록한 의뢰 ID로 찾습니다.
    /// matchedRequestIds에 이미 있는 의뢰는 건너뛰므로, 같은 판매에서 의뢰 하나를 두 번 완료하지 않습니다.
    /// 상태를 바꾸지 않으므로 판매 연출을 위해 모든 클라이언트에서 호출할 수 있습니다.
    /// </summary>
    public int CollectMatches(InventoryItem item, List<int> matchedRequestIds)
    {
        if (!IsReady ||
            item == null ||
            item.Object == null ||
            !item.Object.IsValid ||
            matchedRequestIds == null)
        {
            return 0;
        }

        if (item is SalePackageItem package)
        {
            int packageBonus = 0;
            for (int index = 0; index < SalePackageItem.RequestIdCapacity; index++)
            {
                int requestId = package.GetRequestId(index);
                if (requestId == 0 ||
                    matchedRequestIds.Contains(requestId) ||
                    !TryFindPendingDelivery(requestId, out _, out LobbyRequest packedRequest))
                {
                    continue;
                }

                matchedRequestIds.Add(requestId);
                packageBonus += packedRequest.Reward;
            }

            return packageBonus;
        }

        ItemDefinition definition = item.Definition;
        if (definition == null)
        {
            return 0;
        }

        for (int index = 0; index < RequestCapacity; index++)
        {
            LobbyRequest request = Requests[index];
            if (!IsPendingRequest(request) ||
                matchedRequestIds.Contains(request.RequestId) ||
                !IsFoundForRequest(item.FoundExpedition, request) ||
                !MatchesDefinition(request, definition))
            {
                continue;
            }

            // 아이템 하나는 의뢰 하나만 완료합니다.
            matchedRequestIds.Add(request.RequestId);
            return request.Reward;
        }

        return 0;
    }

    /// <summary>
    /// 아이템 정의가 의뢰의 목표 아이템인지 확인합니다.
    /// </summary>
    public bool MatchesDefinition(in LobbyRequest request, ItemDefinition definition)
    {
        return definition != null &&
               TryGetTargetItem(request, out ValuableItemDefinition targetItem) &&
               targetItem == definition;
    }

    // ---- State Authority 쓰기 ----

    /// <summary>
    /// InGameManager가 InGame에 들어오면 호출합니다. 납품 완료한 의뢰와 0일 남은 채 납품하지 못한 의뢰를 지워 칸을 비우고, 이번 탐험의 수집 체크를 켭니다.
    /// 기간이 남은 의뢰는 그대로 남습니다. trunk는 함께 셀 InGame 차 트렁크입니다. State Authority에서만 동작하며 두 번 불러도 결과가 같습니다.
    /// </summary>
    public void BeginExpedition(VehicleTrunk trunk)
    {
        if (!IsReady || !HasStateAuthority)
        {
            return;
        }

        RemoveDeliveredRequests();

        // 0일 의뢰는 떠나기 전 로비가 마지막 납품 기회였으므로, 탐험 중 미션 창·의뢰 아이템 배치·나침반에 남지 않게 출발할 때 지웁니다.
        RemoveLastDayRequests();
        isCollectionTracking = true;
        trackedTrunk = trunk;
        nextCollectionCheck = TickTimer.None;
    }

    /// <summary>
    /// 수집 체크를 끕니다. 로비에 들어오거나 InGame을 떠날 때 호출하며, 꺼져 있는 동안은 수집 여부를 마지막 상태로 유지합니다.
    /// State Authority에서만 동작합니다.
    /// </summary>
    public void EndExpedition()
    {
        if (!IsReady || !HasStateAuthority)
        {
            return;
        }

        isCollectionTracking = false;
        trackedTrunk = null;
        nextCollectionCheck = TickTimer.None;
    }

    /// <summary>
    /// 판매가 확정된 뒤 requestIds의 의뢰를 납품 완료로 바꾸고 보수 합계를 공동 자금에 더한 뒤 그 합계를 반환합니다.
    /// 이미 납품했거나 없는 의뢰 ID는 건너뜁니다. State Authority에서만 동작합니다.
    /// </summary>
    public int DeliverRequests(IReadOnlyList<int> requestIds)
    {
        if (!IsReady || !HasStateAuthority || requestIds == null || requestIds.Count == 0)
        {
            return 0;
        }

        bool changed = false;
        long totalReward = 0;
        foreach (int requestId in requestIds)
        {
            if (!TryFindPendingDelivery(requestId, out int index, out LobbyRequest request))
            {
                continue;
            }

            changed = true;
            totalReward += request.Reward;
            request.IsDelivered = true;
            Requests.Set(index, request);
            Debug.Log($"[LobbyRequest] 의뢰 {requestId} 납품, 보수 {request.Reward}");
        }

        if (!changed)
        {
            return 0;
        }

        MarkChanged();
        int reward = (int)Math.Min(int.MaxValue, totalReward);
        if (reward > 0 && (lobbyState == null || !lobbyState.TryAddFunds(reward)))
        {
            Debug.LogWarning($"[LobbyRequest] 보수 {reward}을 공동 자금에 더하지 못했습니다.", this);
            return 0;
        }

        return reward;
    }

    /// <summary>
    /// 로비 진입 시 탐험 번호를 올리고 의뢰를 추가합니다. 추가 수 = min(카탈로그 최소~최대 사이 무작위 수, 빈 칸 수, 뽑을 수 있는 아이템 수)입니다.
    /// 그래서 올라와 있는 의뢰는 RequestCapacity개를 넘지 않습니다. 이미 올라와 있는 의뢰나 이번에 뽑은 의뢰와 같은 아이템은 제외합니다.
    /// </summary>
    private void StartLobbyVisit()
    {
        Expedition++;
        MarkChanged();

        // 보통은 탐험을 떠날 때 지워지지만, InGame을 거치지 않고 로비를 다시 불러온 경우에도 납품 완료한 의뢰가 칸을 차지하지 않게 합니다.
        RemoveDeliveredRequests();

        // 기간이 끝난 의뢰를 먼저 지워야 그 빈 칸에 이번 로비의 새 의뢰가 들어갑니다.
        AgeRequests();
        if (catalog == null)
        {
            return;
        }

        int activeCount = 0;
        usedItems.Clear();
        for (int index = 0; index < RequestCapacity; index++)
        {
            LobbyRequest request = Requests[index];
            if (!request.IsActive)
            {
                continue;
            }

            activeCount++;
            if (TryGetTargetItem(request, out ValuableItemDefinition activeTarget))
            {
                usedItems.Add(activeTarget);
            }
        }

        int createCount = Mathf.Min(
            catalog.RollRequestsPerLobbyVisit(),
            RequestCapacity - activeCount);
        int createdCount = 0;
        while (createdCount < createCount &&
               TryPickEntry(out int entryIndex, out ValuableItemDefinition item) &&
               TryPostRequest(entryIndex, catalog.RollReward(item), catalog.RollDays()))
        {
            usedItems.Add(item);
            createdCount++;
        }

        Debug.Log($"[LobbyRequest] 탐험 {Expedition} 로비에서 의뢰 {createdCount}개를 추가했습니다(전체 {activeCount + createdCount}/{RequestCapacity}).");
        if (createdCount < createCount)
        {
            Debug.LogWarning("[LobbyRequest] 새 의뢰를 다 올리지 못했습니다. 카탈로그에 이미 의뢰 중이 아닌 대상 아이템이 남아 있는지 확인하세요.", this);
        }
    }

    // 아직 의뢰 중이 아닌 아이템 중에서 가중치에 따라 하나를 뽑습니다.
    private bool TryPickEntry(out int entryIndex, out ValuableItemDefinition item)
    {
        entryIndex = -1;
        item = null;
        float totalWeight = 0f;
        for (int index = 0; index < catalog.EntryCount; index++)
        {
            if (catalog.TryGetItem(index, out ValuableItemDefinition candidate) && !usedItems.Contains(candidate))
            {
                totalWeight += catalog.GetWeight(index);
            }
        }

        if (totalWeight <= 0f)
        {
            return false;
        }

        float roll = UnityEngine.Random.Range(0f, totalWeight);
        for (int index = 0; index < catalog.EntryCount; index++)
        {
            float weight = catalog.GetWeight(index);
            if (weight <= 0f ||
                !catalog.TryGetItem(index, out ValuableItemDefinition candidate) ||
                usedItems.Contains(candidate))
            {
                continue;
            }

            entryIndex = index;
            item = candidate;
            roll -= weight;
            if (roll < 0f)
            {
                break;
            }
        }

        return item != null;
    }

    /// <summary>
    /// 납품 완료한 의뢰를 지워 새 의뢰가 들어올 칸을 비웁니다. State Authority에서만 부릅니다.
    /// </summary>
    private void RemoveDeliveredRequests()
    {
        bool changed = false;
        for (int index = 0; index < RequestCapacity; index++)
        {
            LobbyRequest request = Requests[index];
            if (request.IsActive && request.IsDelivered)
            {
                Requests.Set(index, default);
                changed = true;
            }
        }

        if (changed)
        {
            MarkChanged();
        }
    }

    /// <summary>
    /// 저택에 다녀와 로비에 들어올 때 남아 있던(납품하지 않은) 의뢰의 기간을 하루씩 줄입니다. State Authority에서만 부릅니다.
    /// 0일 의뢰는 출발할 때(BeginExpedition) 지우므로 보통은 남아 있지 않지만, InGame을 거치지 않고 로비를 다시 불러온 경우를 위해 여기서도 지웁니다.
    /// </summary>
    private void AgeRequests()
    {
        RemoveLastDayRequests();
        bool changed = false;
        for (int index = 0; index < RequestCapacity; index++)
        {
            LobbyRequest request = Requests[index];
            if (!IsPendingRequest(request))
            {
                continue;
            }

            request.DaysLeft--;
            Requests.Set(index, request);
            changed = true;
        }

        if (changed)
        {
            MarkChanged();
        }
    }

    /// <summary>
    /// 0일 남은 채 납품하지 못한 의뢰를 지웁니다. 지운 칸에는 다음 로비에서 새 의뢰가 들어옵니다. State Authority에서만 부릅니다.
    /// </summary>
    private void RemoveLastDayRequests()
    {
        int expiredCount = 0;
        for (int index = 0; index < RequestCapacity; index++)
        {
            LobbyRequest request = Requests[index];
            if (IsPendingRequest(request) && request.DaysLeft <= 0)
            {
                Requests.Set(index, default);
                expiredCount++;
            }
        }

        if (expiredCount > 0)
        {
            MarkChanged();
            Debug.Log($"[LobbyRequest] 기간이 끝난 의뢰 {expiredCount}개를 지웠습니다.");
        }
    }

    /// <summary>
    /// 이번 탐험부터 아이템을 인정하는 의뢰를 빈 칸에 올립니다. daysLeft는 의뢰가 사라지기까지 남은 일수입니다. 빈 칸이 없으면 false를 반환합니다.
    /// </summary>
    private bool TryPostRequest(int entryIndex, int reward, int daysLeft)
    {
        if (entryIndex < 0 || entryIndex > short.MaxValue)
        {
            return false;
        }

        for (int index = 0; index < RequestCapacity; index++)
        {
            if (Requests[index].IsActive)
            {
                continue;
            }

            LastRequestId++;
            Requests.Set(index, new LobbyRequest
            {
                RequestId = LastRequestId,
                EntryIndex = (short)entryIndex,
                Expedition = Expedition,
                Reward = Mathf.Max(1, reward),
                DaysLeft = Mathf.Max(0, daysLeft)
            });
            MarkChanged();
            return true;
        }

        return false;
    }

    // 살아 있는 플레이어의 손(1~3번)·장착 가방과 차 트렁크에 납품하지 않은 의뢰의 아이템이 있는지 확인해 수집 여부를 갱신합니다.
    private void UpdateCollected()
    {
        if (trackedTrunk != null)
        {
            trackedTrunk.CollectItems(trunkItems);
        }
        else
        {
            trunkItems.Clear();
        }

        bool changed = false;
        for (int index = 0; index < RequestCapacity; index++)
        {
            LobbyRequest request = Requests[index];
            if (!IsPendingRequest(request))
            {
                continue;
            }

            bool collected = IsHeld(request);
            if (request.IsCollected == collected)
            {
                continue;
            }

            request.IsCollected = collected;
            Requests.Set(index, request);
            changed = true;
        }

        if (changed)
        {
            MarkChanged();
        }
    }

    private bool IsHeld(in LobbyRequest request)
    {
        foreach (NetworkObject trunkItem in trunkItems)
        {
            if (ContainsRequestItem(trunkItem, request))
            {
                return true;
            }
        }

        foreach (PlayerRef player in Runner.ActivePlayers)
        {
            NetworkObject playerObject = Runner.GetPlayerObject(player);

            // 죽은 플레이어가 들고 있던 아이템은 세지 않아 체크가 풀립니다.
            if (playerObject == null ||
                (playerObject.TryGetComponent(out PlayerStatus status) && status.IsDead))
            {
                continue;
            }

            if (playerObject.TryGetComponent(out PlayerInventory inventory))
            {
                for (int slot = 0; slot < PlayerInventory.CarrySlotCount; slot++)
                {
                    if (ContainsRequestItem(inventory.GetCarryItem(slot), request))
                    {
                        return true;
                    }
                }
            }

            if (playerObject.TryGetComponent(out PlayerBackpack backpack) &&
                backpack.TryGetStorage(out BackpackStorage storage))
            {
                for (int slot = 0; slot < BackpackStorage.Capacity; slot++)
                {
                    if (ContainsRequestItem(storage.GetItem(slot), request))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    // 아이템이 의뢰의 목표 아이템이고 의뢰가 올라온 뒤의 탐험에서 얻은 것인지 확인합니다.
    private bool ContainsRequestItem(NetworkObject itemObject, in LobbyRequest request)
    {
        return itemObject != null &&
               itemObject.IsValid &&
               itemObject.TryGetComponent(out InventoryItem item) &&
               IsFoundForRequest(item.FoundExpedition, request) &&
               MatchesDefinition(request, item.Definition);
    }

    private bool TryFindPendingDelivery(int requestId, out int index, out LobbyRequest request)
    {
        return TryFindRequest(requestId, out index, out request) &&
               IsPendingRequest(request);
    }

    private bool TryFindRequest(int requestId, out int index, out LobbyRequest request)
    {
        if (requestId != 0)
        {
            for (index = 0; index < RequestCapacity; index++)
            {
                request = Requests[index];
                if (request.IsActive && request.RequestId == requestId)
                {
                    return true;
                }
            }
        }

        index = -1;
        request = default;
        return false;
    }

    private void MarkChanged()
    {
        Revision++;
    }
}
