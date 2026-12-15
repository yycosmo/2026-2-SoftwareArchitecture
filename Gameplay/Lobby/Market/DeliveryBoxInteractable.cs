using UnityEngine;

/// <summary>
/// [로비 컴퓨터 배송] 배송 상자의 Context 입력(누르기)을 열기 요청으로 연결합니다.
/// 클라이언트는 Authority 파이프라인으로 요청하고, State Authority는 시선 판정을 통과한 요청만 LobbyMarketGateway로 넘깁니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(DeliveryBox))]
public sealed class DeliveryBoxInteractable :
    EnvironmentInteractableBehaviour,
    IAuthorizedInteractionHandler
{
    private const byte OpenOption = 1;

    private DeliveryBox box;

    private DeliveryBox Box
    {
        get
        {
            if (box == null)
            {
                box = GetComponent<DeliveryBox>();
            }

            return box;
        }
    }

    protected override bool HasRequiredActions => Box != null;

    protected override string MissingActionsWarning =>
        "[LobbyMarket] 배송 상자에 DeliveryBox가 없어 상호작용을 비활성화합니다.";

    protected override bool CanInteract(IEnvironmentInteractor interactor)
    {
        return Box.IsReady && !Box.IsOpened;
    }

    protected override EnvironmentInteractionInfo GetInteractionInfo(
        IEnvironmentInteractor interactor)
    {
        return CreateInteractionInfo(EnvironmentInteractionMode.Press, "Open");
    }

    protected override void ExecuteInteraction(
        IEnvironmentInteractor interactor,
        EnvironmentInteractionMode mode)
    {
        TryRequestAuthorizedInteraction(
            interactor,
            Box.Object,
            InteractionSlot.Context,
            mode,
            OpenOption);
    }

    public InteractionResult ValidateInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request,
        out InteractionAuthorityRequirements requirements)
    {
        requirements = default;
        if (Box == null ||
            !Box.IsReady ||
            request.TargetObject != Box.Object ||
            request.Slot != InteractionSlot.Context ||
            request.Gesture != InteractionGesture.Press ||
            request.OptionId != OpenOption)
        {
            return InteractionResult.InvalidTarget;
        }

        if (Box.IsOpened)
        {
            return InteractionResult.Unavailable;
        }

        requirements = InteractionAuthorityRequirements.Gaze(InteractionCollider);
        return InteractionResult.Success;
    }

    public InteractionResult ExecuteInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request)
    {
        if (Box == null || !Box.HasStateAuthority)
        {
            return InteractionResult.DomainRejected;
        }

        LobbyMarketGateway market = Box.ResolveMarket();
        if (market == null)
        {
            Debug.LogWarning("[LobbyMarket] 로비 마켓을 찾지 못해 배송 상자를 열 수 없습니다.", this);
            return InteractionResult.Misconfigured;
        }

        return market.TryOpenDeliveryBox(Box);
    }
}
