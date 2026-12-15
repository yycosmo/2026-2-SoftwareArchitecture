using System;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터] 로컬 플레이어의 컴퓨터 사용 세션을 관리합니다.
/// 모니터(LobbyComputerTerminal)에서 사용 요청이 오면 입력 모드를 Computer로 바꾸고 카메라를 모니터 앞으로 줌인한 뒤
/// 바탕화면 세션을 시작합니다. ESC, 시작 메뉴의 시스템 종료, 사망·탑승, 로컬 플레이어 해제 시 역순으로 되돌립니다.
/// 바탕화면과 사이트 페이지에는 ILobbyComputerServices로 로비 세션·로컬 플레이어 연결 정보를 제공합니다.
/// 실행 순서: LobbyManager.Install → ConfigureTerminals, ContextBound → BindLocalPlayer, 로비 세션 준비 → BindSession.
/// </summary>
/// <remarks>
/// 일반 플레이 UI(PlayerUIVisibilityController의 playerUI) 아래에 두지 않습니다. 사망 시 그 UI가 꺼지면 이 컴포넌트도 꺼집니다.
/// </remarks>
[DisallowMultipleComponent]
public sealed class LobbyComputerUI : MonoBehaviour,
    ILobbyComputerHost,
    ILobbyComputerServices
{
    private LobbyComputerTerminal[] terminals;
    private IInputModeService inputModes;
    private ILocalCameraPort cameraPort;
    private ILocalInputEvents inputEvents;
    private IPlayerStatusReadModel statusReadModel;
    private bool hasLocalPlayer;
    private LobbySessionRuntime sessionRuntime;

    // 지금 줌인해 사용 중인 모니터입니다. null이면 사용 중이 아닙니다.
    private LobbyComputerTerminal activeTerminal;
    private int modeToken;

    public LobbySessionState LobbyState =>
        sessionRuntime.IsReady ? sessionRuntime.State : null;

    public LobbySessionCatalog Catalog =>
        sessionRuntime.IsReady ? sessionRuntime.Catalog : null;

    public ILobbyMarketCommands Market =>
        sessionRuntime.IsReady ? sessionRuntime.Market : null;

    public LobbyRequestBoard Requests =>
        sessionRuntime.IsReady ? sessionRuntime.Requests : null;

    public ILobbySessionCommands Commands =>
        sessionRuntime.IsReady ? sessionRuntime.Commands : null;

    public bool IsInUse => activeTerminal != null;

    public bool CanUseComputer =>
        hasLocalPlayer &&
        activeTerminal == null &&
        cameraPort != null &&
        inputModes != null &&
        inputModes.AllowsGameplayInput &&
        !IsLocalPlayerUnavailable();

    public event Action ServicesChanged;

    private void OnDisable()
    {
        // 씬 정리나 오브젝트 비활성화로 꺼질 때 입력 모드와 카메라가 컴퓨터 상태로 남지 않게 합니다.
        Close();
    }

    private void OnDestroy()
    {
        Unbind();
    }

    /// <summary>
    /// LobbyManager가 씬에서 찾은 모니터들을 연결합니다. 각 모니터의 사용 요청이 이 컴포넌트로 옵니다.
    /// </summary>
    public void ConfigureTerminals(LobbyComputerTerminal[] sceneTerminals)
    {
        terminals = sceneTerminals;
        if (terminals == null)
        {
            return;
        }

        foreach (LobbyComputerTerminal terminal in terminals)
        {
            if (terminal != null)
            {
                terminal.Initialize(this);
            }
        }
    }

    /// <summary>
    /// 로컬 플레이어가 준비되면 입력 모드, 카메라, 입력 이벤트와 생존 상태를 연결합니다.
    /// </summary>
    public void BindLocalPlayer(LocalPlayerContext context)
    {
        UnbindLocalPlayer();
        inputModes = context.InputModes;
        cameraPort = context.Camera;
        inputEvents = context.InputEvents;
        statusReadModel = context.StatusReadModel;

        // ESC는 Computer 모드에서 Pause 대신 MenuBackRequested로 들어옵니다.
        if (inputEvents != null)
        {
            inputEvents.MenuBackRequested += HandleMenuBackRequested;
        }

        if (statusReadModel != null)
        {
            statusReadModel.StatusSnapshotChanged += HandleStatusChanged;
        }

        if (inputModes != null)
        {
            inputModes.ModeChanged += HandleModeChanged;
        }

        hasLocalPlayer = true;
        ServicesChanged?.Invoke();
    }

    /// <summary>
    /// 로컬 플레이어 연결을 해제합니다. 사용 중이면 먼저 컴퓨터에서 나갑니다.
    /// </summary>
    public void UnbindLocalPlayer()
    {
        Close();
        if (inputEvents != null)
        {
            inputEvents.MenuBackRequested -= HandleMenuBackRequested;
        }

        if (statusReadModel != null)
        {
            statusReadModel.StatusSnapshotChanged -= HandleStatusChanged;
        }

        if (inputModes != null)
        {
            inputModes.ModeChanged -= HandleModeChanged;
        }

        bool hadLocalPlayer = hasLocalPlayer;
        inputModes = null;
        cameraPort = null;
        inputEvents = null;
        statusReadModel = null;
        hasLocalPlayer = false;
        if (hadLocalPlayer)
        {
            ServicesChanged?.Invoke();
        }
    }

    /// <summary>
    /// 로비 세션(공동 자금, 카탈로그, 마켓)이 준비되거나 끝날 때 LobbyManager가 호출합니다.
    /// </summary>
    public void BindSession(LobbySessionRuntime runtime)
    {
        sessionRuntime = runtime;
        ServicesChanged?.Invoke();
    }

    /// <summary>
    /// 씬 정리 시 모든 연결을 해제합니다.
    /// </summary>
    public void Unbind()
    {
        UnbindLocalPlayer();
        sessionRuntime = default;
        terminals = null;
    }

    public void RequestUse(LobbyComputerTerminal terminal)
    {
        if (terminal != null)
        {
            TryBeginUse(terminal, terminal.FocusBlendSeconds);
        }
    }

    /// <summary>
    /// [로비 시작 안내] 첫 모니터를 줌인 연출 없이 바로 쓰는 상태로 들어가고 ReadMe.txt 창을 엽니다.
    /// LobbyManager가 세션마다 로비 첫 입장에서 로컬 플레이어와 세션이 모두 연결된 직후 한 번 호출합니다.
    /// 연결과 같은 호출 안에서 들어가야 커서가 게임플레이 잠금을 거치지 않고 바로 보입니다. 사망·탑승 등으로 쓸 수 없으면 조용히 넘어갑니다.
    /// </summary>
    public void BeginStartupReadMe()
    {
        LobbyComputerTerminal terminal = FindStartupTerminal();
        if (terminal != null && TryBeginUse(terminal, 0f))
        {
            terminal.OpenReadMe();
        }
    }

    // 입력 모드를 Computer로 바꾸고 blendSeconds 동안 모니터 앞으로 줌인한 뒤 바탕화면 세션을 시작합니다. 0이면 바로 모니터 앞입니다.
    private bool TryBeginUse(LobbyComputerTerminal terminal, float blendSeconds)
    {
        if (terminal == null ||
            terminal.FocusViewPoint == null ||
            !CanUseComputer)
        {
            return false;
        }

        modeToken = inputModes.PushMode(LocalInputMode.Computer);
        if (!cameraPort.BeginFocus(terminal.FocusViewPoint, blendSeconds))
        {
            // 1인칭 로컬 시점이 아니면(관전·탑승 등) 줌인할 수 없으므로 입력 모드도 되돌립니다.
            ReleaseInputMode();
            Debug.LogWarning(
                "[LobbyComputer] 1인칭 시점이 아니어서 컴퓨터 화면으로 줌인하지 못했습니다.",
                terminal);
            return false;
        }

        activeTerminal = terminal;
        terminal.BeginUse(cameraPort.RenderCamera, this);
        return true;
    }

    // 시작 안내에 쓸 모니터입니다. 로비에는 모니터가 하나라 줌 시점이 있는 첫 모니터를 씁니다.
    private LobbyComputerTerminal FindStartupTerminal()
    {
        if (terminals == null)
        {
            return null;
        }

        foreach (LobbyComputerTerminal terminal in terminals)
        {
            if (terminal != null && terminal.FocusViewPoint != null)
            {
                return terminal;
            }
        }

        return null;
    }

    public void RequestExit()
    {
        Close();
    }

    private void Close()
    {
        LobbyComputerTerminal terminal = activeTerminal;
        // 입력 모드를 되돌릴 때 발생하는 ModeChanged가 다시 Close를 부르지 않도록 먼저 비웁니다.
        activeTerminal = null;
        if (terminal != null)
        {
            terminal.EndUse();
            cameraPort?.EndFocus(terminal.FocusBlendSeconds);
        }

        ReleaseInputMode();
    }

    private void HandleMenuBackRequested()
    {
        if (activeTerminal == null)
        {
            return;
        }

        // 바탕화면에 닫을 대화상자·시작 메뉴·창이 있으면 그것부터 닫고, 없으면 컴퓨터에서 나갑니다.
        if (activeTerminal.TryHandleBack())
        {
            return;
        }

        Close();
    }

    private void HandleStatusChanged(PlayerStatusSnapshot snapshot)
    {
        // 사망하면 데스캠이, 탑승하면 차량 시점이 카메라를 넘겨받으므로 컴퓨터 사용을 끝냅니다.
        if (activeTerminal != null &&
            (snapshot.IsDead || snapshot.IsBoarded))
        {
            Close();
        }
    }

    private void HandleModeChanged(LocalInputMode mode)
    {
        // 다른 시스템이 입력 모드를 초기화했으면(ResetModes 등) 컴퓨터 상태도 함께 정리합니다.
        if (activeTerminal != null && mode != LocalInputMode.Computer)
        {
            Close();
        }
    }

    private bool IsLocalPlayerUnavailable()
    {
        if (statusReadModel == null)
        {
            return false;
        }

        PlayerStatusSnapshot snapshot = statusReadModel.StatusSnapshot;
        return snapshot.IsDead || snapshot.IsBoarded;
    }

    private void ReleaseInputMode()
    {
        if (modeToken == 0)
        {
            return;
        }

        int token = modeToken;
        modeToken = 0;
        inputModes?.PopMode(token);
    }
}
