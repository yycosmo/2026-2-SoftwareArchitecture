using Fusion;
using UnityEngine;

/// <summary>
/// Collider를 사용하는 환경 상호작용 대상의 공통 탐색과 실행 절차를 제공합니다.
/// </summary>
[DisallowMultipleComponent]
public abstract class EnvironmentInteractableBehaviour :
    MonoBehaviour,
    IEnvironmentInteractable
{
    private const string DefaultVerb = "Interact";

    [Tooltip("시선 판정에 쓸 Collider입니다. 중첩 프리팹 안의 자식 Collider를 그대로 지정합니다.")]
    [SerializeField] private Collider interactionCollider;

    [Tooltip("여러 환경 상호작용 대상이 겹칠 때 사용할 선택 우선순위입니다.")]
    [SerializeField] private int interactionPriority;

    private bool didWarnMissingActions;

    public Collider InteractionCollider => interactionCollider;

    protected int InteractionPriority => interactionPriority;
    protected abstract bool HasRequiredActions { get; }
    protected abstract string MissingActionsWarning { get; }

    protected virtual void Awake()
    {
        if (interactionCollider == null)
        {
            Debug.LogWarning(
                $"{GetType().Name}: 상호작용 Collider가 연결되지 않아 시선 판정을 할 수 없습니다.",
                this);
        }
    }

    protected virtual void Start()
    {
        ValidateRequiredActions();
    }

    public bool TryGetInteraction(
        IEnvironmentInteractor interactor,
        out EnvironmentInteractionInfo info)
    {
        info = default;
        if (interactor == null ||
            !isActiveAndEnabled ||
            !HasRequiredActions ||
            !CanInteract(interactor))
        {
            return false;
        }

        info = GetInteractionInfo(interactor);
        return info.Modes != EnvironmentInteractionMode.None;
    }

    public void Interact(
        IEnvironmentInteractor interactor,
        EnvironmentInteractionMode mode)
    {
        if ((mode != EnvironmentInteractionMode.Press &&
             mode != EnvironmentInteractionMode.Hold) ||
            !TryGetInteraction(interactor, out EnvironmentInteractionInfo info) ||
            !info.IsActionable ||
            (mode == EnvironmentInteractionMode.Press && !info.IsPressActionable) ||
            (info.Modes & mode) != mode)
        {
            return;
        }

        ExecuteInteraction(interactor, mode);
    }

    protected virtual bool CanInteract(IEnvironmentInteractor interactor)
    {
        return true;
    }

    protected EnvironmentInteractionInfo CreateInteractionInfo(
        EnvironmentInteractionMode modes,
        string verb = null,
        int priorityBonus = 0,
        bool isActionable = true,
        string holdVerb = null,
        bool isPressActionable = true,
        bool hidesPromptAfterPress = false)
    {
        return new EnvironmentInteractionInfo(
            modes,
            interactionPriority + priorityBonus,
            string.IsNullOrWhiteSpace(verb)
                ? DefaultVerb
                : verb,
            isActionable,
            holdVerb,
            isPressActionable,
            hidesPromptAfterPress);
    }

    protected bool TryRequestAuthorizedInteraction(
        IEnvironmentInteractor interactor,
        NetworkObject targetObject,
        InteractionSlot slot,
        EnvironmentInteractionMode mode,
        byte optionId)
    {
        if (interactor == null ||
            !interactor.HasInputAuthority ||
            targetObject == null ||
            interactor is not IInteractionAuthorityRequester requester)
        {
            return false;
        }

        InteractionGesture gesture;
        switch (mode)
        {
            case EnvironmentInteractionMode.Press:
                gesture = InteractionGesture.Press;
                break;
            case EnvironmentInteractionMode.Hold:
                gesture = InteractionGesture.Hold;
                break;
            default:
                return false;
        }

        requester.RequestInteraction(
            targetObject,
            slot,
            gesture,
            optionId);
        return true;
    }

    protected bool ValidateRequiredActions()
    {
        if (HasRequiredActions)
        {
            return true;
        }

        if (!didWarnMissingActions)
        {
            didWarnMissingActions = true;
            Debug.LogWarning(MissingActionsWarning, this);
        }

        enabled = false;
        return false;
    }

    protected abstract EnvironmentInteractionInfo GetInteractionInfo(
        IEnvironmentInteractor interactor);

    protected abstract void ExecuteInteraction(
        IEnvironmentInteractor interactor,
        EnvironmentInteractionMode mode);

}
