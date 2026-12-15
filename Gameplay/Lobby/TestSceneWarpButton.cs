using Fusion;
using UnityEngine;

/// <summary>
/// TestSceneWarpButton이 실제 네트워크 씬 전환 권한을 요청할 때 사용하는 대상입니다.
/// </summary>
public interface ITestSceneWarpActions
{
    NetworkObject AuthorityObject { get; }
    string TargetSceneName { get; }
}

/// <summary>
/// 로비에서 상호작용하면 지정한 디버그 테스트 씬으로 전환을 요청하는 월드 버튼입니다.
/// 실제 씬 전환은 같은 오브젝트의 TestSceneWarpAuthority가 Host에서 검증한 뒤 실행해
/// Fusion 세션의 모든 참가자에게 동기화됩니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class TestSceneWarpButton : EnvironmentInteractableBehaviour
{
    internal const byte WarpOptionId = 1;

    private ITestSceneWarpActions actions;

    protected override bool HasRequiredActions =>
        actions != null && !string.IsNullOrWhiteSpace(actions.TargetSceneName);
    protected override string MissingActionsWarning =>
        $"[{nameof(TestSceneWarpButton)}] 전환할 테스트 씬 동작이 연결되지 않아 비활성화합니다.";

    public void Initialize(ITestSceneWarpActions actionHandler)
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
        return CreateInteractionInfo(
            EnvironmentInteractionMode.Press,
            $"Warp: {actions.TargetSceneName}");
    }

    protected override void ExecuteInteraction(
        IEnvironmentInteractor interactor,
        EnvironmentInteractionMode mode)
    {
        TryRequestAuthorizedInteraction(
            interactor,
            actions.AuthorityObject,
            InteractionSlot.Context,
            mode,
            WarpOptionId);
    }

    internal InteractionAuthorityRequirements GetAuthorityRequirements()
    {
        return InteractionAuthorityRequirements.Gaze(InteractionCollider);
    }
}
