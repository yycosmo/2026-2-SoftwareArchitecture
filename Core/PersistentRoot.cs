using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

[DisallowMultipleComponent]
public sealed class PersistentRoot : MonoBehaviour
{
    private static PersistentRoot activeRoot;

    [Tooltip("씬 전환을 담당하는 서비스입니다.")]
    [SerializeField] private SceneFlowManager sceneFlowManager;
    [Tooltip("Fusion Runner와 세션 생명주기를 담당하는 서비스입니다.")]
    [SerializeField] private SessionCoordinator sessionCoordinator;
    [Tooltip("현재 Runner의 플레이어를 추적하는 서비스입니다.")]
    [SerializeField] private PlayerRegistry playerRegistry;

    private PersistentServices services;
    // [재접속] 끊긴 Client의 자동·수동 재참가를 맡는 서비스입니다. 이 루트가 사라질 때 구독을 정리합니다.
    private SessionReconnectService reconnectService;
    private bool initialized;

    private void Awake()
    {
        if (activeRoot != null && activeRoot != this)
        {
            Destroy(gameObject);
            return;
        }

        activeRoot = this;
        DontDestroyOnLoad(gameObject);

        sceneFlowManager ??= GetComponent<SceneFlowManager>();
        sessionCoordinator ??= GetComponent<SessionCoordinator>();
        playerRegistry ??= GetComponent<PlayerRegistry>();
        if (sceneFlowManager == null ||
            sessionCoordinator == null ||
            playerRegistry == null)
        {
            Debug.LogError(
                $"{nameof(PersistentRoot)}: 영구 서비스 연결이 완전하지 않습니다.",
                this);
            enabled = false;
            return;
        }

        if (!sessionCoordinator.ValidateConfiguration(
                out string configurationError))
        {
            Debug.LogError(
                $"{nameof(PersistentRoot)}: 영구 서비스 초기화 검증에 실패했습니다.\n{configurationError}",
                this);
            enabled = false;
            return;
        }

        LobbyEntryService lobbyEntryService = new(
            sessionCoordinator.ConnectionService,
            sessionCoordinator,
            sceneFlowManager);
        sessionCoordinator.Initialize(transform, playerRegistry);
        sceneFlowManager.Initialize(sessionCoordinator);

        // SceneFlowManager보다 늦게 SessionEnded를 구독해야, 세션이 끝나면 메인 메뉴 로드가 먼저 시작되고 재참가는 그 뒤를 기다립니다.
        reconnectService = new SessionReconnectService(
            sessionCoordinator,
            sceneFlowManager,
            lobbyEntryService);
        services = new PersistentServices(
            sessionCoordinator,
            sceneFlowManager,
            playerRegistry,
            lobbyEntryService,
            reconnectService);
        SceneManager.sceneLoaded += HandleSceneLoaded;
        initialized = true;
    }

    private void OnDestroy()
    {
        if (activeRoot != this)
        {
            return;
        }

        SceneManager.sceneLoaded -= HandleSceneLoaded;
        reconnectService?.Dispose();
        reconnectService = null;
        activeRoot = null;
    }

    public void StartApplication()
    {
        if (!initialized)
        {
            Debug.LogError(
                $"{nameof(PersistentRoot)}: 초기화되지 않아 애플리케이션을 시작할 수 없습니다.",
                this);
            return;
        }

#if UNITY_EDITOR
        string testSceneName = UnityEditor.SessionState.GetString(EditorTestSceneKey, string.Empty);
        if (!string.IsNullOrEmpty(testSceneName))
        {
            UnityEditor.SessionState.EraseString(EditorTestSceneKey);
            StartTestSceneAsync(testSceneName);
            return;
        }
#endif

        sceneFlowManager.LoadMainMenu();
    }

#if UNITY_EDITOR
    /// <summary>
    /// 에디터에서 테스트 씬을 연 채 Play했을 때 TestScenePlayModeStarter가 그 씬 이름을 남기는 키입니다.
    /// </summary>
    public const string EditorTestSceneKey = "AlphaProject.TestScenePlay";

    /// <summary>
    /// 메인메뉴를 건너뛰고 싱글 세션으로 로비에 들어간 뒤, 로비의 테스트 씬 워프 버튼과 같은 방식으로 테스트 씬을 불러옵니다.
    /// </summary>
    private async void StartTestSceneAsync(string sceneName)
    {
        SessionStartResult result = await services.LobbyEntry.StartSingleAsync();
        if (!result.IsSuccess)
        {
            Debug.LogError(
                $"{nameof(PersistentRoot)}: 테스트 씬 '{sceneName}'을 열 세션을 시작하지 못했습니다. {result.ErrorMessage}",
                this);
            sceneFlowManager.LoadMainMenu();
            return;
        }

        Fusion.NetworkRunner runner = services.Session.CurrentRuntime?.Runner;
        while (runner != null &&
               runner.IsRunning &&
               (runner.IsSceneManagerBusy || sceneFlowManager.IsLoading))
        {
            await System.Threading.Tasks.Task.Yield();
        }

        if (runner == null || !runner.IsRunning)
        {
            return;
        }

        runner.LoadScene(sceneName, LoadSceneMode.Single, LocalPhysicsMode.None, true);
    }
#endif

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        List<ISceneInstaller> installers = new();
        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            foreach (MonoBehaviour behaviour in rootObject.GetComponents<MonoBehaviour>())
            {
                if (behaviour is ISceneInstaller installer)
                {
                    installers.Add(installer);
                }
            }
        }

        if (installers.Count == 0)
        {
            return;
        }

        if (installers.Count != 1)
        {
            Debug.LogError(
                $"{nameof(PersistentRoot)}: {scene.name} 씬에는 {nameof(ISceneInstaller)}가 하나만 있어야 합니다.",
                this);
            return;
        }

        installers[0].Install(services);
    }
}
