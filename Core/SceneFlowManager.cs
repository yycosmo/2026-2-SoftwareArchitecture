using System;
using System.Collections;
using System.Threading.Tasks;
using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;

public enum SceneId
{
    Bootstrap = 0,
    MainMenu = 1,
    Lobby = 2,
    InGame = 3
}

public sealed class SceneFlowManager : MonoBehaviour, ISceneFlowService
{
    [Tooltip("씬 전환 중 화면을 덮는 페이드 오버레이입니다.")]
    [SerializeField] private SceneTransitionFader transitionFader;

    private int networkLoadGeneration;
    private ISessionCoordinator sessionService;
    private RunnerCallbackHub subscribedCallbacks;
    // Host가 바꾼 씬을 따라가는 Client의 페이드아웃입니다. null이면 Runner 주도 로드가 진행 중이 아닙니다.
    private Task runnerDrivenFadeOut;
    // 현재 세션의 Runner가 씬 로드를 시작했는지입니다. true면 세션이 끝날 때 메인 메뉴로 돌아갑니다.
    private bool hasSessionSceneLoad;
    // Runner 씬 로드가 시작될 때 새로 만들고, 그 씬의 로컬 플레이어가 연결되면 완료합니다. 검은 화면은 완료된 뒤에 걷힙니다.
    private TaskCompletionSource<bool> sceneReady;

    public bool IsLoading { get; private set; }

    public event Action<SceneId> SceneLoadStarted;
    public event Action<SceneId> SceneLoadCompleted;

    public void LoadMainMenu()
    {
        LoadScene(SceneId.MainMenu);
    }

    public void LoadLobby()
    {
        LoadScene(SceneId.Lobby);
    }

    public void LoadInGame()
    {
        LoadScene(SceneId.InGame);
    }

    public void Initialize(ISessionCoordinator activeSessionService)
    {
        sessionService = activeSessionService;
        // Client는 Host가 바꾼 씬을 Runner 콜백으로만 알 수 있어 런타임이 바뀔 때마다 허브를 다시 구독합니다.
        sessionService.CurrentRuntimeChanged += HandleCurrentRuntimeChanged;
        sessionService.SessionEnded += HandleSessionEnded;
        sessionService.HostMigrationStarted += HandleHostMigrationStarted;
        sessionService.HostMigrationFinished += HandleHostMigrationFinished;
        HandleCurrentRuntimeChanged(sessionService.CurrentRuntime);
    }

    /// <summary>
    /// [호스트 승계] 기존 Runner가 꺼지며 월드가 잠시 사라졌다가 새 Host 기준으로 다시 나타나는 순간을 검은 화면으로 가립니다.
    /// </summary>
    private void HandleHostMigrationStarted()
    {
        if (!IsLoading)
        {
            _ = transitionFader.FadeOutAsync();
        }
    }

    /// <summary>
    /// [호스트 승계] 승계가 끝나면 화면을 다시 걷습니다. 실패했다면 세션 종료 흐름(메인 메뉴 로드)이 화면을 이어서 처리하고,
    /// 승계 중 씬을 다시 불러왔다면 씬 로드 흐름이 걷습니다.
    /// </summary>
    private void HandleHostMigrationFinished(bool isMigrated)
    {
        if (isMigrated && !IsLoading)
        {
            _ = transitionFader.FadeInAsync();
        }
    }

    private void OnDisable()
    {
        if (sessionService != null)
        {
            sessionService.CurrentRuntimeChanged -= HandleCurrentRuntimeChanged;
            sessionService.SessionEnded -= HandleSessionEnded;
            sessionService.HostMigrationStarted -= HandleHostMigrationStarted;
            sessionService.HostMigrationFinished -= HandleHostMigrationFinished;
        }

        HandleCurrentRuntimeChanged(null);
    }

    private void HandleCurrentRuntimeChanged(ISessionRuntime runtime)
    {
        if (subscribedCallbacks != null)
        {
            subscribedCallbacks.SceneLoadStarted -= HandleRunnerSceneLoadStarted;
            subscribedCallbacks.SceneLoadCompleted -= HandleRunnerSceneLoadCompleted;
        }

        // 끝난 세션의 페이드와 준비 대기가 다음 세션 첫 로드에서 페이드인을 한 번 더 부르지 않게 비웁니다.
        runnerDrivenFadeOut = null;
        sceneReady = null;

        // [호스트 승계] 승계로 Runner만 바뀐 것은 같은 세션이 이어지는 것이므로, 이미 네트워크 씬에 들어와 있다는 기록을 지우지 않습니다.
        // 지우면 승계 뒤 세션이 끝났을 때 메인 메뉴로 돌아가지 못합니다.
        if (runtime != null &&
            sessionService.State != SessionLifecycleState.Migrating)
        {
            hasSessionSceneLoad = false;
        }

        subscribedCallbacks = runtime?.Callbacks;
        if (subscribedCallbacks != null)
        {
            subscribedCallbacks.SceneLoadStarted += HandleRunnerSceneLoadStarted;
            subscribedCallbacks.SceneLoadCompleted += HandleRunnerSceneLoadCompleted;
        }
    }

    private void HandleRunnerSceneLoadStarted(NetworkRunner runner)
    {
        hasSessionSceneLoad = true;
        sceneReady = new TaskCompletionSource<bool>();

        // 내가 시작한 로드(Host·Single)는 이미 페이드 중이므로, Host를 따라가는 Client만 여기서 화면을 덮습니다.
        if (IsLoading)
        {
            return;
        }

        runnerDrivenFadeOut = transitionFader.FadeOutAsync();
    }

    public void FadeOutForHostSceneLoad()
    {
        // 이미 Runner 로드가 시작됐거나 먼저 덮는 중이면 그 페이드를 그대로 씁니다.
        if (IsLoading || runnerDrivenFadeOut != null)
        {
            return;
        }

        runnerDrivenFadeOut = transitionFader.FadeOutAsync();
    }

    public void FadeOutForSessionStart()
    {
        // 씬 로드가 이미 화면을 덮는 중이면 그 페이드가 로드 완료 뒤 화면을 걷으므로 건드리지 않습니다.
        if (IsLoading || runnerDrivenFadeOut != null)
        {
            return;
        }

        _ = transitionFader.FadeOutAsync();
    }

    public void FadeInAfterSessionStartFailed()
    {
        if (IsLoading || runnerDrivenFadeOut != null)
        {
            return;
        }

        _ = transitionFader.FadeInAsync();
    }

    public void NotifySceneReady()
    {
        // 부활 등으로 로컬 플레이어가 다시 연결될 때도 불리지만, 이미 완료됐으면 아무 일도 하지 않습니다.
        sceneReady?.TrySetResult(true);
    }

    private async void HandleRunnerSceneLoadCompleted(NetworkRunner runner)
    {
        Task fadeOut = runnerDrivenFadeOut;
        if (fadeOut == null)
        {
            return;
        }

        runnerDrivenFadeOut = null;
        // 로드가 페이드아웃보다 먼저 끝나도 검정까지 간 뒤에 걷습니다.
        await fadeOut;
        await FadeInWhenSceneReadyAsync();
    }

    /// <summary>
    /// 지금 진행 중인 씬의 로컬 플레이어가 연결될 때까지 기다린 뒤 검은 화면을 걷습니다.
    /// 기다리는 사이 다음 씬 로드가 시작되거나 세션이 바뀌면 이 대기는 끝나지 않고, 그쪽 흐름이 화면을 걷습니다.
    /// </summary>
    private async Task FadeInWhenSceneReadyAsync()
    {
        Task ready = sceneReady?.Task;
        if (ready != null)
        {
            await ready;
        }

        if (this == null)
        {
            return;
        }

        await transitionFader.FadeInAsync();
    }

    /// <summary>
    /// 세션이 끝나면 어느 씬에 있든, 씬을 전환하는 중이든 메인 메뉴로 돌아갑니다.
    /// Runner가 씬 로드를 시작하기 전에 끝난 시작 실패는 메인 메뉴에 그대로 있으므로 참가 UI가 안내합니다.
    /// </summary>
    private async void HandleSessionEnded()
    {
        if (!hasSessionSceneLoad)
        {
            return;
        }

        hasSessionSceneLoad = false;
        // 진행 중인 로드가 있으면 LoadScene이 무시되므로 끝난 뒤에 메인 메뉴를 불러옵니다.
        // Fusion은 Runner가 종료돼도 이미 시작한 씬 로드를 취소하지 않으므로, 그 씬이 뜬 뒤 메인 메뉴가 덮습니다.
        while (IsLoading)
        {
            await Task.Yield();
        }

        if (this == null)
        {
            return;
        }

        LoadMainMenu();
    }

    public Task<bool> LoadNetworkInGameAsync()
    {
        // Fusion의 씬 권한을 가진 Host가 InGame을 로드하면 같은 세션의 참가자에게 전환이 동기화됩니다.
        return LoadNetworkSceneAsync(
            sessionService?.CurrentRuntime,
            SceneId.InGame);
    }

    /// <summary>
    /// Runner의 시작 직후 내부 씬 매니저 준비가 끝날 때까지 기다린 뒤 로비 씬 흐름을 처리합니다.
    /// 씬 권한이 있는 Single과 Host는 로비를 직접 로드합니다.
    /// Client는 Host의 씬을 따라가며, 참가 단계에서 이미 그 씬과 로비 상태를 받았으므로 따로 로드하지 않습니다.
    /// </summary>
    public async Task<bool> LoadNetworkLobbyWhenReadyAsync()
    {
        ISessionRuntime runtime = sessionService?.CurrentRuntime;
        NetworkRunner runner = runtime?.Runner;
        if (runtime == null ||
            runtime.Phase != SessionRuntimePhase.Running ||
            runner == null ||
            IsLoading)
        {
            return false;
        }

        // StartGame 완료 직후에도 Fusion 씬 매니저가 잠시 Busy일 수 있어 실제 전환 가능 상태를 기다립니다.
        // 세션이 끝나면 Runtime이 바뀌거나 Running이 아니게 되어 대기를 멈춥니다.
        while (runner != null &&
               sessionService?.CurrentRuntime == runtime &&
               runtime.Phase == SessionRuntimePhase.Running &&
               (!runner.IsRunning || runner.IsSceneManagerBusy))
        {
            await Task.Yield();
        }

        if (runner == null ||
            IsLoading ||
            runtime.Phase != SessionRuntimePhase.Running ||
            sessionService?.CurrentRuntime != runtime)
        {
            return false;
        }

        if (!runner.IsSceneAuthority)
        {
            return true;
        }

        return await LoadNetworkSceneAsync(
            runtime,
            SceneId.Lobby);
    }

    public void LoadScene(SceneId sceneId)
    {
        if (IsLoading)
        {
            return;
        }

        StartCoroutine(LoadSceneRoutine(sceneId));
    }

    private async Task<bool> LoadNetworkSceneAsync(
        ISessionRuntime runtime,
        SceneId sceneId)
    {
        NetworkRunner runner = runtime?.Runner;
        ISceneTransitionStateService transitionStateService =
            runtime?.TransitionState;
        // 씬 권한이 없는 참가자가 네트워크 씬 정보를 변경하지 못하도록 요청 주체를 검증합니다.
        if (runtime == null ||
            runtime.Phase != SessionRuntimePhase.Running ||
            runner == null ||
            !runner.IsRunning ||
            !runner.IsSceneAuthority ||
            sessionService?.CurrentRuntime != runtime)
        {
            return false;
        }

        if (IsLoading || runner.IsSceneManagerBusy)
        {
            return false;
        }

        if (transitionStateService == null ||
            !transitionStateService.CaptureCurrentState(
                out int captureGeneration))
        {
            return false;
        }

        int loadGeneration = ++networkLoadGeneration;
        IsLoading = true;
        NotifySceneLoadStarted(sceneId);
        // 이전 씬이 완전히 덮인 뒤에 네트워크 씬 교체를 시작합니다.
        await transitionFader.FadeOutAsync();

        try
        {
            // Single 모드로 로비를 교체하고 Runner가 변경된 씬 정보를 모든 참가자에게 전달하게 합니다.
            NetworkSceneAsyncOp operation = runner.LoadScene(
                GetSceneName(sceneId),
                LoadSceneMode.Single,
                LocalPhysicsMode.None,
                true);
            TaskCompletionSource<bool> completion = new();
            operation.AddOnCompleted(completedOperation =>
                completion.TrySetResult(
                    CompleteNetworkSceneLoad(
                        sceneId,
                        completedOperation,
                        transitionStateService,
                        captureGeneration,
                        loadGeneration)));

            // 로드 완료는 Fusion의 씬 작업이 알려 주므로 따로 시간 제한을 두지 않고, 그 전에 세션이 끝난 경우만 중단합니다.
            while (!completion.Task.IsCompleted)
            {
                if (runner == null ||
                    !runner.IsRunning ||
                    sessionService?.CurrentRuntime != runtime ||
                    loadGeneration != networkLoadGeneration)
                {
                    if (loadGeneration == networkLoadGeneration)
                    {
                        networkLoadGeneration++;
                        IsLoading = false;
                        transitionStateService?.DiscardCapture(
                            captureGeneration);
                        Debug.LogWarning(
                            $"{nameof(SceneFlowManager)}: Runner가 종료되어 {sceneId} 네트워크 씬 로드를 중단했습니다.",
                            this);
                        _ = transitionFader.FadeInAsync();
                    }

                    return false;
                }

                await Task.Yield();
            }

            return await completion.Task;
        }
        catch (Exception exception)
        {
            if (loadGeneration == networkLoadGeneration)
            {
                networkLoadGeneration++;
                transitionStateService.DiscardCapture(captureGeneration);
                IsLoading = false;
                _ = transitionFader.FadeInAsync();
            }
            Debug.LogException(exception, this);
            return false;
        }
    }

    private bool CompleteNetworkSceneLoad(
        SceneId sceneId,
        NetworkSceneAsyncOp operation,
        ISceneTransitionStateService transitionStateService,
        int captureGeneration,
        int loadGeneration)
    {
        if (loadGeneration != networkLoadGeneration)
        {
            return false;
        }

        IsLoading = false;

        if (operation.Error != null)
        {
            transitionStateService?.DiscardCapture(captureGeneration);
            Debug.LogException(operation.Error, this);
            _ = transitionFader.FadeInAsync();
            return false;
        }

        // 네트워크 씬 로드가 끝난 뒤에도 기존 완료 이벤트 흐름을 동일하게 유지합니다.
        NotifySceneLoadCompleted(sceneId);
        _ = FadeInWhenSceneReadyAsync();
        return true;
    }

    private IEnumerator LoadSceneRoutine(SceneId sceneId)
    {
        IsLoading = true;
        NotifySceneLoadStarted(sceneId);

        // 이전 씬이 완전히 덮인 뒤에 로드를 시작합니다.
        Task fadeOut = transitionFader.FadeOutAsync();
        yield return new WaitUntil(() => fadeOut.IsCompleted);

        AsyncOperation operation = SceneManager.LoadSceneAsync(GetSceneName(sceneId));

        if (operation == null)
        {
            IsLoading = false;
            Debug.LogError($"{nameof(SceneFlowManager)}: {sceneId} 씬 로드 작업을 시작하지 못했습니다.", this);
            _ = transitionFader.FadeInAsync();
            yield break;
        }

        while (!operation.isDone)
        {
            yield return null;
        }

        IsLoading = false;
        NotifySceneLoadCompleted(sceneId);
        _ = transitionFader.FadeInAsync();
    }

    private void NotifySceneLoadStarted(SceneId sceneId)
    {
        try
        {
            SceneLoadStarted?.Invoke(sceneId);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    private void NotifySceneLoadCompleted(SceneId sceneId)
    {
        try
        {
            SceneLoadCompleted?.Invoke(sceneId);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    private static string GetSceneName(SceneId sceneId)
    {
        switch (sceneId)
        {
            case SceneId.Bootstrap:
                return "Bootstrap";
            case SceneId.MainMenu:
                return "MainMenu";
            case SceneId.Lobby:
                return "Lobby";
            case SceneId.InGame:
                return "InGame";
            default:
                throw new ArgumentOutOfRangeException(nameof(sceneId), sceneId, null);
        }
    }
}
