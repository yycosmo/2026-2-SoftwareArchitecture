using System;
using Fusion;
using UnityEngine;

/// <summary>
/// Lobby와 InGame 씬 시스템을 현재 SessionRuntime의 생명주기에 맞춰 연결하고 해제합니다.
/// </summary>
public sealed class SessionSceneScope : IDisposable
{
    private readonly MonoBehaviour owner;
    private readonly SessionPlayerSpawnManager spawnManager;
    private readonly LocalPlayerManager localPlayerManager;

    private bool installed;
    private PersistentServices services;
    private ISessionCoordinator sessionService;
    private ISessionRuntime observedRuntime;
    private ISessionRuntime boundRuntime;

    public SessionSceneScope(
        MonoBehaviour owner,
        SessionPlayerSpawnManager spawnManager,
        LocalPlayerManager localPlayerManager)
    {
        this.owner = owner;
        this.spawnManager = spawnManager;
        this.localPlayerManager = localPlayerManager;
    }

    public bool HasRequiredReferences =>
        spawnManager != null &&
        localPlayerManager != null &&
        localPlayerManager.HasRequiredReferences;
    public bool Installed => installed;

    public event Action<ISessionRuntime> RuntimeBound;
    public event Action<ISessionRuntime> RuntimeUnbound;

    public bool Begin(PersistentServices services)
    {
        if (installed)
        {
            return true;
        }

        if (!HasRequiredReferences ||
            services.Session == null ||
            services.SceneFlow == null)
        {
            return false;
        }

        if (services.Session.CurrentRuntime == null &&
            services.Session.State != SessionLifecycleState.Starting)
        {
            return false;
        }

        this.services = services;
        sessionService = services.Session;
        sessionService.CurrentRuntimeChanged += HandleCurrentRuntimeChanged;
        spawnManager.FatalSpawnFailed += HandleFatalSpawnFailed;
        // 씬 Manager가 Begin 전에 먼저 구독해 UI를 연결하므로, 연결이 끝난 뒤에 화면을 걷도록 알립니다.
        localPlayerManager.ContextBound += HandleContextBound;
        installed = true;
        ObserveRuntime(sessionService.CurrentRuntime);
        return true;
    }

    public void Dispose()
    {
        if (sessionService != null)
        {
            sessionService.CurrentRuntimeChanged -=
                HandleCurrentRuntimeChanged;
        }

        if (spawnManager != null)
        {
            spawnManager.FatalSpawnFailed -= HandleFatalSpawnFailed;
        }

        if (localPlayerManager != null)
        {
            localPlayerManager.ContextBound -= HandleContextBound;
        }

        StopObservingRuntime();
        installed = false;
        services = default;
        sessionService = null;
    }

    public void Disable()
    {
        if (spawnManager != null)
        {
            spawnManager.enabled = false;
        }

        if (localPlayerManager != null)
        {
            localPlayerManager.enabled = false;
        }
    }

    private void HandleCurrentRuntimeChanged(ISessionRuntime runtime)
    {
        ObserveRuntime(runtime);
    }

    private void HandleContextBound(LocalPlayerContext context)
    {
        services.SceneFlow.NotifySceneReady();
    }

    private void ObserveRuntime(ISessionRuntime runtime)
    {
        if (observedRuntime == runtime)
        {
            TryBindObservedRuntime();
            return;
        }

        StopObservingRuntime();
        observedRuntime = runtime;
        if (observedRuntime == null)
        {
            return;
        }

        observedRuntime.PhaseChanged += HandleRuntimePhaseChanged;
        TryBindObservedRuntime();
    }

    private void StopObservingRuntime()
    {
        UnbindRuntime();
        if (observedRuntime != null)
        {
            observedRuntime.PhaseChanged -= HandleRuntimePhaseChanged;
        }

        observedRuntime = null;
    }

    private void HandleRuntimePhaseChanged(SessionRuntimePhase phase)
    {
        if (phase == SessionRuntimePhase.Running)
        {
            TryBindObservedRuntime();
            return;
        }

        if (phase == SessionRuntimePhase.Stopping ||
            phase == SessionRuntimePhase.Ended)
        {
            UnbindRuntime();
        }
    }

    private void TryBindObservedRuntime()
    {
        if (!installed ||
            observedRuntime == null ||
            observedRuntime == boundRuntime ||
            observedRuntime.Phase != SessionRuntimePhase.Running ||
            sessionService?.CurrentRuntime != observedRuntime)
        {
            return;
        }

        NetworkRunner runner = observedRuntime.Runner;
        if (runner == null ||
            !runner.IsRunning ||
            observedRuntime.Callbacks == null ||
            observedRuntime.TransitionState == null)
        {
            return;
        }

        boundRuntime = observedRuntime;
        if (spawnManager != null)
        {
            spawnManager.BindSession(
                runner,
                observedRuntime.Callbacks,
                observedRuntime.TransitionState);
        }

        if (localPlayerManager != null)
        {
            localPlayerManager.BindSession(
                services,
                runner,
                observedRuntime.Callbacks);
        }

        try
        {
            RuntimeBound?.Invoke(boundRuntime);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, owner);
        }
    }

    private void UnbindRuntime()
    {
        ISessionRuntime runtime = boundRuntime;
        if (runtime == null)
        {
            return;
        }

        boundRuntime = null;
        try
        {
            RuntimeUnbound?.Invoke(runtime);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, owner);
        }

        if (localPlayerManager != null)
        {
            localPlayerManager.UnbindSession();
        }

        if (spawnManager != null)
        {
            spawnManager.UnbindSession();
        }
    }

    private async void HandleFatalSpawnFailed(
        NetworkRunner failedRunner,
        PlayerRef player,
        string reason)
    {
        Debug.LogError(
            $"{owner.GetType().Name}: 플레이어 {player} 생성 실패로 세션을 종료합니다. {reason}",
            owner);
        if (sessionService?.CurrentRuntime?.Runner == failedRunner)
        {
            await sessionService.LeaveSessionAsync();
        }
    }
}
