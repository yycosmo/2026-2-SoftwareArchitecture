using UnityEngine;

/// <summary>
/// Context 입력을 길게 누른 플레이어의 전환 요청을 권한 측에서 검증합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Collider), typeof(AreaTeleporter))]
public sealed class HoldTransitionActivator :
    EnvironmentInteractableBehaviour,
    IAuthorizedInteractionHandler
{
    private const byte EnterAreaOption = 1;

    private AreaTeleporter teleporter;

    protected override bool HasRequiredActions =>
        teleporter != null && teleporter.TransitionObject != null;
    protected override string MissingActionsWarning =>
        "영역 전환 동작이 연결되지 않아 상호작용을 비활성화합니다.";

    protected override void Awake()
    {
        base.Awake();
        teleporter = GetComponent<AreaTeleporter>();
    }

    protected override EnvironmentInteractionInfo GetInteractionInfo(
        IEnvironmentInteractor interactor)
    {
        return CreateInteractionInfo(
            EnvironmentInteractionMode.Hold,
            "Enter");
    }

    protected override void ExecuteInteraction(
        IEnvironmentInteractor interactor,
        EnvironmentInteractionMode mode)
    {
        if (teleporter == null ||
            teleporter.TransitionObject == null)
        {
            return;
        }

        TryRequestAuthorizedInteraction(
            interactor,
            teleporter.TransitionObject,
            InteractionSlot.Context,
            mode,
            EnterAreaOption);
    }

    public InteractionResult ValidateInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request,
        out InteractionAuthorityRequirements requirements)
    {
        requirements = default;
        if (teleporter == null ||
            teleporter.TransitionObject == null ||
            request.TargetObject != teleporter.TransitionObject ||
            request.Slot != InteractionSlot.Context ||
            request.Gesture != InteractionGesture.Hold ||
            request.OptionId != EnterAreaOption ||
            context.ActorObject == null ||
            !context.ActorObject.TryGetComponent(
                out PlayerAreaTransitionController _))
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
        if (teleporter == null ||
            context.ActorObject == null ||
            !context.ActorObject.TryGetComponent(
                out PlayerAreaTransitionController player))
        {
            return InteractionResult.DomainRejected;
        }

        return teleporter.TryTeleport(player)
            ? InteractionResult.Success
            : InteractionResult.DomainRejected;
    }
}
