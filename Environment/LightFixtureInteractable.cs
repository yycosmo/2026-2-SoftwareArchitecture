using UnityEngine;

/// <summary>
/// 플레이어의 환경 상호작용을 조명 기구 켜기·끄기에 연결합니다.
/// </summary>
[RequireComponent(typeof(LightFixtureController))]
public sealed class LightFixtureInteractable : EnvironmentInteractableBehaviour,
    IAuthorizedInteractionHandler
{
    private const byte TurnOnOption = 1;
    private const byte TurnOffOption = 2;

    private LightFixtureController fixtureController;

    private LightFixtureController Controller
    {
        get
        {
            fixtureController ??= GetComponent<LightFixtureController>();
            return fixtureController;
        }
    }

    protected override bool HasRequiredActions => Controller != null;
    protected override string MissingActionsWarning =>
        "조명 기구 동작이 연결되지 않아 상호작용을 비활성화합니다.";

    // 켜진 기구는 끌 수 있고, 꺼진 기구는 영구 소등이 아닐 때만 다시 켤 수 있습니다.
    protected override bool CanInteract(IEnvironmentInteractor interactor)
    {
        return Controller != null &&
               (Controller.IsLit || !Controller.IsPermanentlyExtinguished) &&
               base.CanInteract(interactor);
    }

    protected override EnvironmentInteractionInfo GetInteractionInfo(
        IEnvironmentInteractor interactor)
    {
        return CreateInteractionInfo(
            EnvironmentInteractionMode.Press,
            Controller.IsLit ? "Extinguish" : "Light");
    }

    protected override void ExecuteInteraction(
        IEnvironmentInteractor interactor,
        EnvironmentInteractionMode mode)
    {
        if (Controller == null || Controller.Object == null)
        {
            return;
        }

        bool shouldTurnOn = !Controller.IsLit;
        TryRequestAuthorizedInteraction(
            interactor,
            Controller.Object,
            InteractionSlot.Context,
            mode,
            shouldTurnOn ? TurnOnOption : TurnOffOption);
    }

    public InteractionResult ValidateInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request,
        out InteractionAuthorityRequirements requirements)
    {
        requirements = default;
        if (Controller == null ||
            Controller.Object == null ||
            request.TargetObject != Controller.Object ||
            request.Slot != InteractionSlot.Context ||
            request.Gesture != InteractionGesture.Press ||
            (request.OptionId != TurnOnOption &&
             request.OptionId != TurnOffOption))
        {
            return InteractionResult.InvalidTarget;
        }

        bool shouldTurnOn = request.OptionId == TurnOnOption;
        bool isLit = Controller.IsLit;
        if (shouldTurnOn == isLit ||
            (shouldTurnOn && Controller.IsPermanentlyExtinguished))
        {
            return InteractionResult.Unavailable;
        }

        requirements =
            InteractionAuthorityRequirements.Gaze(InteractionCollider);
        return InteractionResult.Success;
    }

    public InteractionResult ExecuteInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request)
    {
        if (Controller == null || !Controller.HasStateAuthority)
        {
            return InteractionResult.DomainRejected;
        }

        Controller.SetLit(request.OptionId == TurnOnOption);
        return InteractionResult.Success;
    }
}
