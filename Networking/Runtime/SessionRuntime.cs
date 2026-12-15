using System;
using System.Threading.Tasks;
using Fusion;
using UnityEngine;

/// <summary>
/// 하나의 게임 세션에서 함께 생성되고 종료되는 Runner 구성요소와 준비 상태를 묶습니다.
/// </summary>
public sealed class SessionRuntime : ISessionRuntime
{
    private readonly SessionRunnerContext runnerContext;

    internal SessionRuntime(
        NetworkRunner runner,
        RunnerCallbackHub callbacks,
        SessionRunnerContext context,
        LobbyPlayerRoster playerRoster,
        SceneTransitionStateService transitionState,
        SessionRuntimeConfig config)
    {
        Runner = runner;
        Callbacks = callbacks;
        runnerContext = context;
        PlayerRoster = playerRoster;
        TransitionState = transitionState;
        Config = config;
        Phase = SessionRuntimePhase.Connecting;

        Callbacks.ConnectedToServer += HandleConnectedToServer;
        runnerContext.LobbySessionChanged += HandleLobbySessionChanged;
    }

    public SessionRuntimePhase Phase { get; private set; }
    public NetworkRunner Runner { get; }
    public RunnerCallbackHub Callbacks { get; }
    public LobbyPlayerRoster PlayerRoster { get; }
    public ISceneTransitionStateService TransitionState { get; }
    public LobbySessionRuntime LobbySession => runnerContext != null
        ? runnerContext.LobbySession
        : default;

    /// <summary>
    /// 이 Runner를 시작할 때 사용한 접속 설정입니다. 세션이 예기치 않게 끝난 이유를 정할 때 씁니다.
    /// </summary>
    internal SessionRuntimeConfig Config { get; }

    public event Action<SessionRuntimePhase> PhaseChanged;
    public event Action<LobbySessionRuntime> LobbySessionChanged;

    // [로비 시작 안내] 이 세션에서 로비 첫 입장 안내(컴퓨터 ReadMe)를 이미 띄웠는지입니다. 세션이 새로 시작되면 새 인스턴스라 false부터 시작합니다.
    private bool hasClaimedLobbyIntro;

    public bool TryClaimLobbyIntro()
    {
        if (hasClaimedLobbyIntro)
        {
            return false;
        }

        hasClaimedLobbyIntro = true;
        return true;
    }

    internal void MarkRunning()
    {
        if (Phase == SessionRuntimePhase.Connecting)
        {
            SetPhase(SessionRuntimePhase.Running);
        }
    }

    internal void MarkStopping()
    {
        if (Phase == SessionRuntimePhase.Connecting ||
            Phase == SessionRuntimePhase.Running)
        {
            SetPhase(SessionRuntimePhase.Stopping);
        }
    }

    internal bool End()
    {
        if (Phase == SessionRuntimePhase.Ended)
        {
            return false;
        }

        SetPhase(SessionRuntimePhase.Ended);
        if (Callbacks != null)
        {
            Callbacks.ConnectedToServer -= HandleConnectedToServer;
        }
        if (runnerContext != null)
        {
            runnerContext.LobbySessionChanged -= HandleLobbySessionChanged;
        }
        return true;
    }

    /// <summary>
    /// 로비 세션 상태가 준비되거나 이 Runtime이 끝날 때까지 기다립니다.
    /// 따로 시간 제한을 두지 않습니다. Host와의 연결이 끊기면 Fusion이 Runner를 종료하고, 그 종료가 Phase를 바꿔 false로 끝납니다.
    /// </summary>
    internal async Task<bool> WaitForLobbyReadyAsync()
    {
        if (LobbySession.IsReady)
        {
            return true;
        }

        if (Phase == SessionRuntimePhase.Stopping ||
            Phase == SessionRuntimePhase.Ended)
        {
            return false;
        }

        TaskCompletionSource<bool> completion = new();

        void HandleLobbyChanged(LobbySessionRuntime lobbySession)
        {
            if (lobbySession.IsReady)
            {
                completion.TrySetResult(true);
            }
        }

        void HandlePhaseChanged(SessionRuntimePhase phase)
        {
            if (phase == SessionRuntimePhase.Stopping ||
                phase == SessionRuntimePhase.Ended)
            {
                completion.TrySetResult(false);
            }
        }

        LobbySessionChanged += HandleLobbyChanged;
        PhaseChanged += HandlePhaseChanged;
        try
        {
            if (LobbySession.IsReady)
            {
                return true;
            }

            return await completion.Task;
        }
        finally
        {
            LobbySessionChanged -= HandleLobbyChanged;
            PhaseChanged -= HandlePhaseChanged;
        }
    }

    private void HandleConnectedToServer(NetworkRunner runner)
    {
        if (runner == Runner)
        {
            MarkRunning();
        }
    }

    private void HandleLobbySessionChanged(LobbySessionRuntime lobbySession)
    {
        try
        {
            LobbySessionChanged?.Invoke(lobbySession);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, Runner);
        }
    }

    private void SetPhase(SessionRuntimePhase phase)
    {
        if (Phase == phase)
        {
            return;
        }

        Phase = phase;
        try
        {
            PhaseChanged?.Invoke(Phase);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, Runner);
        }
    }
}
