using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터] 로비 모니터에 붙는 상호작용 대상입니다.
/// 플레이어가 상호작용하면 ILobbyComputerHost(LobbyComputerUI)에 사용을 요청하고,
/// 사용하는 동안 모니터 화면 Canvas의 클릭 판정을 켜서 바탕화면(RetroDesktop)을 마우스로 조작하게 합니다.
/// 화면 내용은 각 클라이언트의 로컬 UI이므로 네트워크 상태를 갖지 않습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class LobbyComputerTerminal : EnvironmentInteractableBehaviour
{
    [Header("줌인")]
    [Tooltip("[로비 컴퓨터] 상호작용하면 PlayerCamera.BeginFocus가 카메라를 옮겨 놓을 모니터 앞 시점입니다. 이 Transform의 앞(+Z)이 화면을 향해야 합니다.")]
    [SerializeField] private Transform focusViewPoint;

    [Tooltip("[로비 컴퓨터] PlayerCamera가 1인칭 시점과 모니터 앞 시점 사이를 오가는 시간(초)입니다. LobbyComputerUI가 줌인·줌아웃에 씁니다.")]
    [Min(0f)]
    [SerializeField] private float focusBlendSeconds = 0.45f;

    [Header("모니터 화면")]
    [Tooltip("[로비 컴퓨터] 모니터 화면 면에 붙은 World Space Canvas입니다. 사용 중에 LobbyComputerTerminal이 로컬 플레이어 카메라를 클릭 판정 카메라로 연결합니다.")]
    [SerializeField] private Canvas screenCanvas;

    [Tooltip("[로비 컴퓨터] 모니터 화면 Canvas의 클릭 판정기입니다. 사용하지 않는 동안에는 LobbyComputerTerminal이 꺼서 다른 UI 클릭을 가로채지 않게 합니다.")]
    [SerializeField] private GraphicRaycaster screenRaycaster;

    [Tooltip("[로비 컴퓨터] 모니터 화면에 그려지는 레트로 바탕화면입니다. LobbyComputerTerminal이 사용 시작·종료와 ESC(뒤로 가기)를 전달합니다.")]
    [SerializeField] private RetroDesktop desktop;

    private ILobbyComputerHost host;

    public Transform FocusViewPoint => focusViewPoint;
    public float FocusBlendSeconds => focusBlendSeconds;
    public bool IsInUse { get; private set; }

    protected override bool HasRequiredActions => host != null;
    protected override string MissingActionsWarning =>
        "[LobbyComputer] 컴퓨터 UI(LobbyComputerUI)가 연결되지 않아 모니터 상호작용을 비활성화합니다.";

    protected override void Awake()
    {
        base.Awake();
        if (focusViewPoint == null || screenCanvas == null || screenRaycaster == null || desktop == null)
        {
            Debug.LogWarning(
                $"{nameof(LobbyComputerTerminal)}: 줌 시점, 화면 Canvas, 클릭 판정기 또는 바탕화면이 연결되지 않았습니다.",
                this);
        }

        // 사용 전에는 화면만 보이고 클릭은 받지 않습니다.
        SetScreenInteractive(false, null);
    }

    /// <summary>
    /// LobbyManager가 씬 설치 단계에서 사용 요청을 받을 컴퓨터 UI를 연결합니다. null이면 상호작용을 끕니다.
    /// </summary>
    public void Initialize(ILobbyComputerHost computerHost)
    {
        host = computerHost;
        if (host == null)
        {
            ValidateRequiredActions();
        }
    }

    /// <summary>
    /// LobbyComputerUI가 줌인을 시작할 때 호출합니다. 로컬 카메라로 화면 클릭을 받고 바탕화면 세션을 시작합니다.
    /// </summary>
    public void BeginUse(Camera eventCamera, ILobbyComputerServices services)
    {
        IsInUse = true;
        SetScreenInteractive(true, eventCamera);
        if (desktop != null)
        {
            desktop.BeginSession(services);
        }
    }

    /// <summary>
    /// LobbyComputerUI가 줌아웃할 때 호출합니다. 바탕화면 세션을 끝내고 화면 클릭을 막습니다.
    /// </summary>
    public void EndUse()
    {
        if (!IsInUse)
        {
            return;
        }

        IsInUse = false;
        if (desktop != null)
        {
            desktop.EndSession();
        }

        SetScreenInteractive(false, null);
    }

    /// <summary>
    /// [로비 시작 안내] 바탕화면의 ReadMe.txt 창을 엽니다. LobbyComputerUI가 로비 첫 입장 때 BeginUse 직후에 호출합니다.
    /// </summary>
    public void OpenReadMe()
    {
        if (desktop != null)
        {
            desktop.OpenReadMe();
        }
    }

    /// <summary>
    /// ESC(뒤로 가기)를 바탕화면에 먼저 전달합니다. 닫을 대화상자·메뉴·창이 있으면 그것만 닫고 true를 반환합니다.
    /// </summary>
    public bool TryHandleBack()
    {
        return desktop != null && desktop.TryHandleBack();
    }

    protected override bool CanInteract(IEnvironmentInteractor interactor)
    {
        // 상호작용 안내는 로컬 플레이어 기준이므로 다른 사람이 쓰는 중이어도 내가 켤 수 있으면 표시합니다.
        return focusViewPoint != null &&
               interactor != null &&
               interactor.HasInputAuthority &&
               host.CanUseComputer;
    }

    protected override EnvironmentInteractionInfo GetInteractionInfo(
        IEnvironmentInteractor interactor)
    {
        return CreateInteractionInfo(EnvironmentInteractionMode.Press, "Use");
    }

    protected override void ExecuteInteraction(
        IEnvironmentInteractor interactor,
        EnvironmentInteractionMode mode)
    {
        host.RequestUse(this);
    }

    private void SetScreenInteractive(bool interactive, Camera eventCamera)
    {
        if (screenCanvas != null)
        {
            // World Space Canvas는 이벤트 카메라가 있어야 마우스 위치로 클릭 판정을 합니다.
            screenCanvas.worldCamera = interactive ? eventCamera : null;
        }

        if (screenRaycaster != null)
        {
            screenRaycaster.enabled = interactive;
        }
    }
}
