using System;
using Fusion;
using UnityEngine;

/// <summary>
/// 로비 Command를 Fusion RPC로 State Authority에 전달하고 결과를 요청자에게 반환합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject), typeof(LobbySessionState))]
public sealed class LobbySessionGateway : NetworkBehaviour,
    ILobbySessionCommands,
    IAuthorizedInteractionHandler
{
    [Tooltip("초기 상태와 로비 상점 상품을 정의한 카탈로그입니다.")]
    [SerializeField] private LobbySessionCatalog catalog;

    private LobbySessionState state;
    private LobbyShopService shopService;
    private LobbyMapSelectionService mapSelectionService;
    // [로비 컴퓨터] 같은 오브젝트의 LobbyMarketGateway입니다. 발송 구역 트럭 호출 버튼 요청을 넘깁니다. 없으면 null입니다.
    private LobbyMarketGateway marketGateway;
    // [로비 컴퓨터 포장] 같은 오브젝트의 LobbyMarketGateway가 있을 때만 만듭니다. 포장대 버튼도 월드 버튼이라 이 Gateway가 처리합니다.
    private LobbyPackingService packingService;
    private SessionRunnerContext runnerContext;
    private LobbyWorldButton[] worldButtons;

    public event Action<LobbyCommandResult> CommandCompleted;

    /// <summary>
    /// [로비 컴퓨터] 구매 사이트와 LobbyMarketGateway가 상품 목록을 읽을 카탈로그입니다.
    /// </summary>
    internal LobbySessionCatalog Catalog => catalog;

    public override void Spawned()
    {
        state = GetComponent<LobbySessionState>();
        runnerContext = Runner != null
            ? Runner.GetComponent<SessionRunnerContext>()
            : null;
        if (state == null || runnerContext == null || catalog == null)
        {
            Debug.LogError(
                $"{nameof(LobbySessionGateway)}: 상태, Runner Context 또는 카탈로그가 없습니다.",
                this);
            return;
        }

        // [의뢰] 의뢰 컴포넌트는 선택 사항입니다. 없으면 의뢰 없이 판매만 합니다.
        LobbyRequestBoard requestBoard = GetComponent<LobbyRequestBoard>();
        shopService = new LobbyShopService(Runner, state, catalog, requestBoard);
        mapSelectionService = new LobbyMapSelectionService(Runner, state);

        // [로비 컴퓨터] 마켓 컴포넌트는 선택 사항입니다. 없으면 컴퓨터 사이트, 포장대, 발송 구역 없이 기존 로비 기능만 동작합니다.
        marketGateway = GetComponent<LobbyMarketGateway>();
        LobbyMarketState marketState = GetComponent<LobbyMarketState>();
        packingService = marketGateway != null && marketState != null
            ? new LobbyPackingService(Runner, marketState, marketGateway.Settings, requestBoard)
            : null;
        if (HasStateAuthority)
        {
            state.TryInitialize(
                catalog.InitialPartyFunds,
                catalog.InitialMap);
        }

        runnerContext.RegisterLobbySession(
            new LobbySessionRuntime(
                state,
                this,
                catalog,
                marketGateway,
                requestBoard));
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        if (runnerContext != null)
        {
            runnerContext.UnregisterLobbySession(this);
        }

        runnerContext = null;
        shopService = null;
        mapSelectionService = null;
        marketGateway = null;
        packingService = null;
        state = null;
    }

    public bool TryValidateConfiguration(out string errorMessage)
    {
        if (catalog == null)
        {
            errorMessage = "LobbySessionCatalog이 연결되지 않았습니다.";
            return false;
        }

        return catalog.TryValidateCatalog(out errorMessage);
    }

    public void RequestSelectMap(LobbyMapId mapId)
    {
        if (!CanSendRequest())
        {
            PublishLocalResult(
                LobbyCommandType.SelectMap,
                default,
                LobbyCommandResultCode.InvalidSession);
            return;
        }

        RPC_RequestSelectMap(mapId);
    }

    /// <summary>
    /// [로비 컴퓨터] 시작 메뉴의 Add Funds 항목이 호출합니다. State Authority가 카탈로그 금액만큼 공동 자금을 더합니다.
    /// </summary>
    public void RequestAddFunds()
    {
        if (CanSendRequest())
        {
            RPC_RequestAddFunds();
        }
    }

    internal void ConfigureWorldButtons(LobbyWorldButton[] buttons)
    {
        worldButtons = buttons;
    }

    public InteractionResult ValidateInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request,
        out InteractionAuthorityRequirements requirements)
    {
        requirements = default;
        if (!HasStateAuthority ||
            request.TargetObject != Object ||
            request.Slot != InteractionSlot.Context ||
            !TryGetWorldButton(request.OptionId, out LobbyWorldButton button) ||
            request.Gesture != button.AuthorityGesture)
        {
            return InteractionResult.Unavailable;
        }

        requirements = button.GetAuthorityRequirements();
        return InteractionResult.Success;
    }

    public InteractionResult ExecuteInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request)
    {
        if (!HasStateAuthority ||
            shopService == null ||
            !TryGetWorldButton(request.OptionId, out LobbyWorldButton button))
        {
            return InteractionResult.DomainRejected;
        }

        PlayerRef requester = context.ActorObject.InputAuthority;
        LobbyCommandResultCode result;
        LobbyCommandType commandType;
        LobbyProductId productId = default;
        switch (button.Action)
        {
            case LobbyWorldButtonAction.Buy:
                commandType = LobbyCommandType.Buy;
                productId = button.ProductId;
                result = shopService.TryBuy(requester, productId);
                if (result == LobbyCommandResultCode.Success)
                {
                    // 구매가 확정된 버튼에서 모든 클라이언트가 구매 연출(구매음)을 재생합니다.
                    RPC_NotifyPurchaseCompleted(button.AuthorityOptionId);
                }

                break;

            case LobbyWorldButtonAction.Sell:
                commandType = LobbyCommandType.Sell;
                result = shopService.TrySell(requester);
                break;

            case LobbyWorldButtonAction.CallShippingTruck:
                // [로비 컴퓨터 발송] SELL: 발송 구역에 포장하지 않은 아이템이 있으면 먼저 판매 상자로 바꾸고, 다 바뀌면 FixedUpdateNetwork에서 트럭을 부릅니다.
                // 포장할 아이템이 없으면 바로 트럭을 부릅니다. 판매 연출과 확정은 트럭이 멈춘 뒤 LobbyMarketGateway가 진행합니다.
                // 트럭이 오는 중이거나 판매 중이면 포장도 시작하지 않습니다. 포장 도중 트럭이 도착해 포장 중인 아이템까지 팔리지 않게 합니다.
                commandType = LobbyCommandType.CallShippingTruck;
                if (marketGateway != null && marketGateway.IsShippingInProgress(button.SaleZone))
                {
                    result = LobbyCommandResultCode.SaleInProgress;
                    break;
                }

                result = TryBeginPacking(requester, button);
                if (result == LobbyCommandResultCode.Success)
                {
                    return InteractionResult.Success;
                }

                if (result == LobbyCommandResultCode.NothingToPack)
                {
                    result = marketGateway != null
                        ? marketGateway.TryRequestShippingPickup(requester, button.SaleZone)
                        : LobbyCommandResultCode.NotStateAuthority;
                }

                break;

            case LobbyWorldButtonAction.PackItems:
                commandType = LobbyCommandType.Pack;
                result = TryBeginPacking(requester, button);
                if (result == LobbyCommandResultCode.Success)
                {
                    return InteractionResult.Success;
                }

                break;

            default:
                return InteractionResult.Unavailable;
        }

        ReportResult(
            requester,
            commandType,
            productId,
            result);
        return InteractionResult.Success;
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        TickPacking();

        // [로비 컴퓨터 발송] 포장이 끝나 트럭을 부르는 것까지 같은 Tick에 처리한 뒤 써서 SELL 진행 상태가 중간에 끊기지 않게 합니다.
        state.SetSellInProgress(IsSellInProgress());
    }

    // [로비 포장] 차례가 된 아이템을 하나씩 판매 상자로 바꾸고, 다 끝나면 영역의 진행 상태를 풉니다.
    private void TickPacking()
    {
        if (packingService == null ||
            !packingService.Tick(out LobbyPlateSaleResult packResult))
        {
            return;
        }

        RPC_NotifyPackingCompleted(packResult.OptionId);

        // [로비 컴퓨터 발송] SELL로 시작한 포장이면 상자로 바뀐 발송 구역으로 이어서 트럭을 부릅니다.
        if (TryGetWorldButton(packResult.OptionId, out LobbyWorldButton button) &&
            button.Action == LobbyWorldButtonAction.CallShippingTruck)
        {
            LobbyCommandResultCode pickupResult = marketGateway != null
                ? marketGateway.TryRequestShippingPickup(packResult.Requester, button.SaleZone)
                : LobbyCommandResultCode.NotStateAuthority;
            ReportResult(
                packResult.Requester,
                LobbyCommandType.CallShippingTruck,
                default,
                pickupResult);
            return;
        }

        ReportResult(
            packResult.Requester,
            LobbyCommandType.Pack,
            default,
            packResult.ResultCode);
    }

    // [로비 컴퓨터 발송] SELL로 시작한 포장 중이거나, 트럭이 발송 구역으로 오는 중이거나, 트렁크로 판매 중이면 true입니다.
    private bool IsSellInProgress()
    {
        if (packingService == null || marketGateway == null || worldButtons == null)
        {
            return false;
        }

        foreach (LobbyWorldButton button in worldButtons)
        {
            if (button != null &&
                button.isActiveAndEnabled &&
                button.Action == LobbyWorldButtonAction.CallShippingTruck)
            {
                return packingService.IsPacking(button.AuthorityOptionId) ||
                       marketGateway.IsShippingInProgress(button.SaleZone);
            }
        }

        return false;
    }

    // [로비 포장] 버튼에 연결된 영역의 포장하지 않은 아이템을 판매 상자로 바꾸기 시작하고, 모든 클라이언트가 아이템을 차례로 떨게 합니다.
    // 결과 보고는 마지막 아이템이 상자로 바뀌는 FixedUpdateNetwork에서 합니다.
    private LobbyCommandResultCode TryBeginPacking(PlayerRef requester, LobbyWorldButton button)
    {
        LobbyCommandResultCode result = packingService != null
            ? packingService.TryBegin(requester, button.SaleZone, button.AuthorityOptionId)
            : LobbyCommandResultCode.NotStateAuthority;
        if (result == LobbyCommandResultCode.Success)
        {
            RPC_NotifyPackingStarted(button.AuthorityOptionId);
        }

        return result;
    }

    private bool TryGetWorldButton(
        byte optionId,
        out LobbyWorldButton matchedButton)
    {
        matchedButton = null;
        if (worldButtons == null)
        {
            return false;
        }

        foreach (LobbyWorldButton button in worldButtons)
        {
            if (button != null &&
                button.isActiveAndEnabled &&
                button.MatchesAuthorityOption(optionId))
            {
                matchedButton = button;
                return true;
            }
        }

        return false;
    }

    [Rpc(
        RpcSources.All,
        RpcTargets.StateAuthority,
        HostMode = RpcHostMode.SourceIsHostPlayer)]
    private void RPC_RequestAddFunds()
    {
        if (state != null && catalog != null)
        {
            state.TryAddFunds(catalog.AddFundsAmount);
        }
    }

    [Rpc(
        RpcSources.All,
        RpcTargets.StateAuthority,
        HostMode = RpcHostMode.SourceIsHostPlayer)]
    private void RPC_RequestSelectMap(
        LobbyMapId mapId,
        RpcInfo info = default)
    {
        LobbyCommandResultCode result = mapSelectionService != null
            ? mapSelectionService.TrySelect(info.Source, mapId)
            : LobbyCommandResultCode.NotStateAuthority;
        ReportResult(
            info.Source,
            LobbyCommandType.SelectMap,
            default,
            result);
    }

    /// <summary>
    /// 포장이 시작됐음을 모든 클라이언트의 포장대·SELL 발송 구역 영역에 알려 아이템이 차례로 떨리는 연출을 재생하게 합니다.
    /// </summary>
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_NotifyPackingStarted(byte optionId)
    {
        if (TryGetWorldButton(optionId, out LobbyWorldButton button) &&
            button.SaleZone != null)
        {
            button.SaleZone.NotifyPackingStarted();
        }
    }

    /// <summary>
    /// 포장이 끝났음을 모든 클라이언트의 포장대·SELL 발송 구역 영역에 알려 진행 상태를 풉니다.
    /// </summary>
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_NotifyPackingCompleted(byte optionId)
    {
        if (TryGetWorldButton(optionId, out LobbyWorldButton button) &&
            button.SaleZone != null)
        {
            button.SaleZone.NotifyPackingCompleted();
        }
    }

    /// <summary>
    /// 구매가 확정됐음을 모든 클라이언트의 해당 구매 버튼에 알려 구매 연출을 재생하게 합니다.
    /// 연출 내용은 버튼에 연결된 LobbyPurchaseFeedback이 정의합니다.
    /// </summary>
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_NotifyPurchaseCompleted(byte optionId)
    {
        if (TryGetWorldButton(optionId, out LobbyWorldButton button) &&
            button.PurchaseFeedback != null)
        {
            button.PurchaseFeedback.PlayPurchaseCompleted();
        }
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ReportResult(
        [RpcTarget] PlayerRef targetPlayer,
        LobbyCommandType commandType,
        LobbyProductId productId,
        LobbyCommandResultCode resultCode,
        int currentFunds)
    {
        PublishResult(
            new LobbyCommandResult(
                commandType,
                productId,
                resultCode,
                currentFunds));
    }

    private bool CanSendRequest()
    {
        return Runner != null &&
               Runner.IsRunning &&
               Object != null &&
               Object.IsValid &&
               Runner.LocalPlayer.IsRealPlayer;
    }

    private void ReportResult(
        PlayerRef requester,
        LobbyCommandType commandType,
        LobbyProductId productId,
        LobbyCommandResultCode resultCode)
    {
        int currentFunds = state != null ? state.PartyFunds : 0;
        LobbyCommandResult result = new(
            commandType,
            productId,
            resultCode,
            currentFunds);
        LogResult(result);

        if (!requester.IsRealPlayer)
        {
            return;
        }

        if (requester == Runner.LocalPlayer)
        {
            CommandCompleted?.Invoke(result);
            return;
        }

        RPC_ReportResult(
            requester,
            commandType,
            productId,
            resultCode,
            currentFunds);
    }

    private void PublishLocalResult(
        LobbyCommandType commandType,
        LobbyProductId productId,
        LobbyCommandResultCode resultCode)
    {
        PublishResult(
            new LobbyCommandResult(
                commandType,
                productId,
                resultCode,
                state != null ? state.PartyFunds : 0));
    }

    private void PublishResult(LobbyCommandResult result)
    {
        LogResult(result);
        CommandCompleted?.Invoke(result);
    }

    private static void LogResult(LobbyCommandResult result)
    {
        string actionName = result.CommandType switch
        {
            LobbyCommandType.Buy => $"{result.ProductId} 구매",
            LobbyCommandType.Sell => "아이템 판매",
            LobbyCommandType.CallShippingTruck => "발송 트럭 호출",
            LobbyCommandType.SelectMap => "지도 선택",
            LobbyCommandType.Pack => "포장대 포장",
            _ => "로비 기능"
        };

        if (result.ResultCode == LobbyCommandResultCode.Success)
        {
            Debug.Log(
                $"[Lobby] {actionName} 성공 / 공동 자금: {result.CurrentFunds}");
            return;
        }

        string reason = result.ResultCode switch
        {
            LobbyCommandResultCode.InvalidSession => "실행 중인 세션 없음",
            LobbyCommandResultCode.InvalidPlayer => "플레이어 또는 인벤토리 확인 실패",
            LobbyCommandResultCode.InvalidProduct => "지원하지 않는 상품",
            LobbyCommandResultCode.InsufficientFunds => "공동 자금 부족",
            LobbyCommandResultCode.NoEmptyCarrySlot => "빈 일반 손 슬롯 없음",
            LobbyCommandResultCode.MissingPurchasePrefab => "구매 프리팹 누락 또는 구성 오류",
            LobbyCommandResultCode.PurchaseSpawnFailed => "네트워크 생성 또는 슬롯 지급 실패",
            LobbyCommandResultCode.EmptyActiveSlot => "활성 손 슬롯이 비어 있음",
            LobbyCommandResultCode.UnsellableItem => "보상 가치가 없는 판매 불가 아이템",
            LobbyCommandResultCode.SaleDespawnFailed => "판매 아이템 회수 실패",
            LobbyCommandResultCode.NotStateAuthority => "State Authority 필요",
            LobbyCommandResultCode.InvalidMap => "지원하지 않는 목적지",
            LobbyCommandResultCode.EmptySalePlate => "발송 구역에 판매 상자 없음",
            LobbyCommandResultCode.SaleInProgress => "트럭이 이미 발송 구역으로 오는 중",
            // [로비 컴퓨터] 새 결과 코드는 사이트와 같은 문구를 씁니다.
            _ => LobbyMarketMessages.GetFailureReason(result.ResultCode)
        };
        Debug.LogWarning(
            $"[Lobby] {actionName} 실패: {reason} / 공동 자금: {result.CurrentFunds}");
    }
}
