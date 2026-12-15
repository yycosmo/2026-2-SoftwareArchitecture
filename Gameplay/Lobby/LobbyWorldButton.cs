using Fusion;
using UnityEngine;

public enum LobbyWorldButtonAction
{
    Buy,
    Sell,
    OpenMapPanel,
    ToggleReady,
    Start,
    // [로비 컴퓨터 발송] SELL: 발송 구역의 포장하지 않은 아이템을 판매 상자로 바꾼 뒤, 상자를 수거해 팔 트럭을 부릅니다. 씬에 직렬화된 값(5)을 유지하려고 이 자리에 둡니다.
    CallShippingTruck,
    // [로비 포장] 포장대 위 아이템을 하나씩 판매 상자로 바꿉니다. 씬에 직렬화된 값을 유지하려고 끝에 추가합니다.
    PackItems
}

public enum LobbyWorldButtonActivationMode
{
    Immediate,
    Hold,
}

[DisallowMultipleComponent]
public sealed class LobbyWorldButton : EnvironmentInteractableBehaviour
{
    private const byte BuyOptionBase = 1;
    private const byte SellOption = 100;
    // [로비 컴퓨터 발송·포장] 발송 구역과 포장대는 씬에 하나씩만 두는 것을 기준으로 고정 ID를 씁니다.
    private const byte CallShippingTruckOption = 101;
    private const byte PackItemsOption = 102;

    [Header("로비 버튼 동작")]
    [Tooltip("이 월드 버튼이 실행할 로비 동작입니다.")]
    [SerializeField] private LobbyWorldButtonAction action;
    [Tooltip("구매 버튼일 때 요청할 로비 상품입니다.")]
    [SerializeField] private LobbyProductId productId;
    [Tooltip("Context 입력을 누르는 즉시 실행할지, 길게 눌러 실행할지 결정합니다.")]
    [SerializeField] private LobbyWorldButtonActivationMode activationMode;
    [Tooltip("[로비 컴퓨터 발송] CallShippingTruck(SELL) 동작일 때 포장하고 트럭이 수거할 발송 구역 영역(ShippingDropZone이 붙은 SalePlateValueZone)입니다. [로비 포장] PackItems 동작일 때는 모을 아이템이 UnpackedValuables인 포장대 영역을 연결합니다. 다른 동작에서는 비워 둡니다.")]
    [SerializeField] private SalePlateValueZone saleZone;
    [Tooltip("[로비 구매] Buy 동작이 확정됐을 때 LobbySessionGateway의 RPC가 재생을 요청할 구매 연출(LobbyPurchaseFeedback)입니다. 다른 동작에서는 비워 둡니다.")]
    [SerializeField] private LobbyPurchaseFeedback purchaseFeedback;
    private ILobbyWorldActions actions;

    internal bool UsesAuthorityPipeline =>
        action == LobbyWorldButtonAction.Buy ||
        action == LobbyWorldButtonAction.Sell ||
        action == LobbyWorldButtonAction.CallShippingTruck ||
        action == LobbyWorldButtonAction.PackItems;
    internal byte AuthorityOptionId => action switch
    {
        LobbyWorldButtonAction.Buy => (byte)(BuyOptionBase + (byte)productId),
        LobbyWorldButtonAction.Sell => SellOption,
        LobbyWorldButtonAction.CallShippingTruck => CallShippingTruckOption,
        LobbyWorldButtonAction.PackItems => PackItemsOption,
        _ => (byte)0
    };
    internal LobbyWorldButtonAction Action => action;
    internal LobbyProductId ProductId => productId;
    internal SalePlateValueZone SaleZone => saleZone;
    internal LobbyPurchaseFeedback PurchaseFeedback => purchaseFeedback;

    /// <summary>
    /// [로비 컴퓨터 발송] SELL을 누른 뒤 포장·트럭 호출·트렁크 판매가 끝날 때까지 true입니다.
    /// 모든 클라이언트가 세션의 LobbySessionState에서 같은 값을 읽습니다. SellPressSound가 누름음을 낼 때도 씁니다.
    /// </summary>
    internal bool IsSellInProgress =>
        actions != null &&
        actions.AuthorityObject != null &&
        actions.AuthorityObject.IsValid &&
        actions.AuthorityObject.TryGetComponent(out LobbySessionState state) &&
        state.IsSellInProgress;

    internal InteractionGesture AuthorityGesture =>
        activationMode == LobbyWorldButtonActivationMode.Hold
            ? InteractionGesture.Hold
            : InteractionGesture.Press;

    protected override bool HasRequiredActions => actions != null;
    protected override string MissingActionsWarning =>
        "[Lobby] 월드 버튼 동작이 연결되지 않아 비활성화합니다.";

    public void Initialize(ILobbyWorldActions actionHandler)
    {
        actions = actionHandler;
        if (actions == null)
        {
            ValidateRequiredActions();
        }
    }

    protected override EnvironmentInteractionInfo GetInteractionInfo(
        IEnvironmentInteractor interactor)
    {
        EnvironmentInteractionMode mode = activationMode == LobbyWorldButtonActivationMode.Hold
            ? EnvironmentInteractionMode.Hold
            : EnvironmentInteractionMode.Press;

        // [로비 컴퓨터 발송] SELL을 누를 수 없으면 잠긴 문처럼 키 없이 이유를 띄웁니다.
        if (action == LobbyWorldButtonAction.CallShippingTruck)
        {
            string blockedReason = IsSellInProgress
                ? "The truck has already left."
                : saleZone.TotalValue > 0
                    ? null
                    : "There is nothing to sell.";
            if (blockedReason != null)
            {
                return CreateInteractionInfo(mode, blockedReason, isActionable: false);
            }
        }

        string verb = action switch
        {
            LobbyWorldButtonAction.Buy => "Buy",
            LobbyWorldButtonAction.Sell => "Sell",
            LobbyWorldButtonAction.CallShippingTruck => "Sell",
            LobbyWorldButtonAction.PackItems => "Pack",
            LobbyWorldButtonAction.OpenMapPanel => "Open Map",
            LobbyWorldButtonAction.ToggleReady => "Ready",
            LobbyWorldButtonAction.Start => "Start",
            _ => "Interact"
        };
        // [로비 컴퓨터 발송] SELL을 누른 사람에게는 곧바로 불가 사유로 바뀌는 안내 대신, 시선을 돌렸다 다시 볼 때 보여 줍니다.
        return CreateInteractionInfo(
            mode,
            verb,
            hidesPromptAfterPress: action == LobbyWorldButtonAction.CallShippingTruck);
    }

    protected override void ExecuteInteraction(
        IEnvironmentInteractor interactor,
        EnvironmentInteractionMode mode)
    {
        if (UsesAuthorityPipeline)
        {
            if (actions.AuthorityObject != null)
            {
                TryRequestAuthorizedInteraction(
                    interactor,
                    actions.AuthorityObject,
                    InteractionSlot.Context,
                    mode,
                    AuthorityOptionId);
            }

            return;
        }

        switch (action)
        {
            case LobbyWorldButtonAction.OpenMapPanel:
                actions.RequestOpenMapPanel();
                break;
            case LobbyWorldButtonAction.ToggleReady:
                Debug.LogWarning("[Lobby] Ready 버튼은 자동차 탑승으로 대체되었습니다.", this);
                break;
            case LobbyWorldButtonAction.Start:
                Debug.LogWarning("[Lobby] Start 버튼은 자동차 운전석 출발로 대체되었습니다.", this);
                break;
        }
    }

    protected override bool CanInteract(IEnvironmentInteractor interactor)
    {
        if (UsesAuthorityPipeline && actions.AuthorityObject == null)
        {
            return false;
        }

        return action switch
        {
            // 1~3번 일반 손 슬롯이 모두 차 있으면 구매 안내를 띄우지 않습니다.
            // 최종 판정은 State Authority의 LobbyShopService.TryBuy가 NoEmptyCarrySlot으로 다시 합니다.
            LobbyWorldButtonAction.Buy => HasEmptyCarrySlot(interactor),
            // [로비 컴퓨터 발송] 누를 수 없을 때도 GetInteractionInfo가 이유를 띄우도록 항상 안내합니다.
            LobbyWorldButtonAction.CallShippingTruck => saleZone != null,
            // [로비 컴퓨터 포장] 등록 아이템 합계가 있고 포장·판매 중이 아닐 때만 포장 안내를 띄웁니다.
            LobbyWorldButtonAction.PackItems =>
                saleZone != null &&
                saleZone.TotalValue > 0 &&
                !saleZone.IsSaleInProgress,
            _ => true
        };
    }

    /// <summary>
    /// [로비 구매] 상호작용하는 플레이어의 1~3번 일반 손 슬롯 중 빈 칸이 있는지 확인합니다.
    /// 손 슬롯은 네트워크로 동기화되므로 Client도 State Authority와 같은 기준으로 미리 판단할 수 있습니다.
    /// </summary>
    private static bool HasEmptyCarrySlot(IEnvironmentInteractor interactor)
    {
        NetworkObject playerObject = interactor.PlayerObject;

        // 아직 스폰되지 않은 플레이어의 Networked 슬롯은 읽을 수 없으므로 구매 안내를 띄우지 않습니다.
        return playerObject != null &&
               playerObject.IsValid &&
               playerObject.TryGetComponent(out PlayerInventory inventory) &&
               inventory.TryGetFirstEmptyCarrySlot(out _);
    }

    internal bool MatchesAuthorityOption(byte optionId)
    {
        return UsesAuthorityPipeline && AuthorityOptionId == optionId;
    }

    internal InteractionAuthorityRequirements GetAuthorityRequirements()
    {
        return InteractionAuthorityRequirements.Gaze(InteractionCollider);
    }
}
