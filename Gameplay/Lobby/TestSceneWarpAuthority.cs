using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// TestSceneWarpButton의 상호작용 요청을 State Authority(Host)에서 검증하고
/// Runner.LoadScene으로 실제 네트워크 씬 전환을 실행합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class TestSceneWarpAuthority : NetworkBehaviour,
    ITestSceneWarpActions,
    IAuthorizedInteractionHandler
{
    [Tooltip("이 오브젝트에서 상호작용 감지를 담당하는 컴포넌트입니다.")]
    [SerializeField] private TestSceneWarpButton warpButton;

    [Tooltip("Build Settings에 등록된 전환 대상 테스트 씬 이름입니다.")]
    [SerializeField] private string targetSceneName;

    NetworkObject ITestSceneWarpActions.AuthorityObject => Object;
    string ITestSceneWarpActions.TargetSceneName => targetSceneName;

    private void Awake()
    {
        warpButton ??= GetComponentInChildren<TestSceneWarpButton>(true);
        if (warpButton == null)
        {
            Debug.LogWarning(
                $"{nameof(TestSceneWarpAuthority)}: 연결된 {nameof(TestSceneWarpButton)}을 찾지 못해 비활성화합니다.",
                this);
            enabled = false;
            return;
        }

        warpButton.Initialize(this);
    }

    public InteractionResult ValidateInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request,
        out InteractionAuthorityRequirements requirements)
    {
        requirements = default;
        if (request.TargetObject != Object ||
            request.Slot != InteractionSlot.Context ||
            request.Gesture != InteractionGesture.Press ||
            request.OptionId != TestSceneWarpButton.WarpOptionId ||
            string.IsNullOrWhiteSpace(targetSceneName))
        {
            return InteractionResult.InvalidTarget;
        }

        requirements = warpButton.GetAuthorityRequirements();
        return InteractionResult.Success;
    }

    public InteractionResult ExecuteInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request)
    {
        if (!HasStateAuthority ||
            context.Runner == null ||
            !context.Runner.IsSceneAuthority ||
            context.Runner.IsSceneManagerBusy)
        {
            return InteractionResult.DomainRejected;
        }

        context.Runner.LoadScene(
            targetSceneName,
            LoadSceneMode.Single,
            LocalPhysicsMode.None,
            true);
        return InteractionResult.Success;
    }
}
