using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 메인 메뉴의 스크린 전환과 상단 내비게이션 버튼을 제어합니다.
/// </summary>
public sealed class MainMenuUIController : MonoBehaviour
{
    [Header("스크린")]
    [Tooltip("처음 표시되는 메인 메뉴 스크린입니다.")]
    [SerializeField] private GameObject mainMenuScreen;
    [Tooltip("멀티플레이 Host와 Join 선택을 표시하는 스크린입니다.")]
    [SerializeField] private GameObject multiplayerChoiceScreen;
    [Tooltip("공개 방 목록과 참가 버튼을 표시하는 스크린입니다.")]
    [SerializeField] private GameObject roomJoinScreen;
    [Tooltip("공개 또는 비공개 Host 방식을 설정하는 스크린입니다.")]
    [SerializeField] private GameObject hostRoomSettingsScreen;
    [Tooltip("메인 메뉴를 제외한 스크린에서 표시할 상단 내비게이션 바입니다.")]
    [SerializeField] private GameObject topNavigationBar;

    [Header("메인 메뉴 버튼")]
    [Tooltip("멀티플레이 Host와 Join 선택 스크린으로 이동하는 버튼입니다.")]
    [SerializeField] private Button multiPlayButton;
    [Tooltip("[설정 창] 누르면 MainMenuUIController가 설정 모달(settingsModal)을 여는 메인 메뉴 SETTINGS 버튼입니다.")]
    [SerializeField] private Button mainSettingsButton;
    [Tooltip("게임을 종료하는 버튼입니다.")]
    [SerializeField] private Button quitButton;

    [Header("멀티플레이 선택 버튼")]
    [Tooltip("공개 또는 비공개 Host 설정 스크린으로 이동하는 버튼입니다.")]
    [SerializeField] private Button hostButton;
    [Tooltip("공개 방 목록 스크린으로 이동하는 버튼입니다.")]
    [SerializeField] private Button joinButton;

    [Header("상단 내비게이션")]
    [Tooltip("현재 스크린에서 이전 단계로 돌아가는 버튼입니다.")]
    [SerializeField] private Button backButton;
    [Tooltip("현재 스크린에서 메인 메뉴로 돌아가는 버튼입니다.")]
    [SerializeField] private Button homeButton;
    [Tooltip("[설정 창] 누르면 MainMenuUIController가 설정 모달(settingsModal)을 여는 상단 바 설정 버튼입니다.")]
    [SerializeField] private Button topSettingsButton;

    [Header("설정 창")]
    [Tooltip("[설정 창] MainMenuUIController.OpenSettings가 여는 설정 모달 컨트롤러(SettingsModalUI)입니다. 메인 메뉴 SETTINGS 버튼과 상단 바 설정 버튼이 함께 씁니다.")]
    [SerializeField] private SettingsModalUI settingsModal;

    [Header("하위 컨트롤러")]
    [Tooltip("공개 또는 비공개 방 생성을 담당하는 컨트롤러입니다.")]
    [SerializeField] private RoomCreateUIController roomCreateController;
    [Tooltip("공개 방 목록 조회와 참가를 담당하는 컨트롤러입니다.")]
    [SerializeField] private PublicRoomListUIController publicRoomListController;

    private GameObject currentScreen;

    private void Awake()
    {
        // 세션 씬은 커서를 숨긴 채 떠나므로(InputModeController) 메인 메뉴에 들어올 때 커서를 풀고 보입니다.
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        ResetToStartupState();
    }

    private void OnEnable()
    {
        AddButtonListener(multiPlayButton, OpenMultiplayerChoice);
        AddButtonListener(hostButton, OpenHostSettings);
        AddButtonListener(joinButton, OpenRoomJoinSection);
        AddButtonListener(backButton, HandleBack);
        AddButtonListener(homeButton, GoHome);
        AddButtonListener(mainSettingsButton, OpenSettings);
        AddButtonListener(topSettingsButton, OpenSettings);
        AddButtonListener(quitButton, QuitGame);
    }

    private void OnDisable()
    {
        RemoveButtonListener(multiPlayButton, OpenMultiplayerChoice);
        RemoveButtonListener(hostButton, OpenHostSettings);
        RemoveButtonListener(joinButton, OpenRoomJoinSection);
        RemoveButtonListener(backButton, HandleBack);
        RemoveButtonListener(homeButton, GoHome);
        RemoveButtonListener(mainSettingsButton, OpenSettings);
        RemoveButtonListener(topSettingsButton, OpenSettings);
        RemoveButtonListener(quitButton, QuitGame);
    }

    /// <summary>
    /// 멀티플레이 Host와 Join 선택 스크린을 표시합니다.
    /// </summary>
    public void OpenMultiplayerChoice()
    {
        ShowMultiplayerChoice();
    }

    /// <summary>
    /// 멀티플레이 Host와 Join 선택 스크린을 표시합니다.
    /// </summary>
    public void ShowMultiplayerChoice()
    {
        ShowScreen(multiplayerChoiceScreen);
    }

    /// <summary>
    /// 공개 방 목록 스크린을 표시하고 목록 갱신을 시작합니다.
    /// </summary>
    public void OpenRoomJoinSection()
    {
        ShowScreen(roomJoinScreen);
        publicRoomListController?.OpenRoomList();
    }

    /// <summary>
    /// 공개 또는 비공개 Host 설정 스크린을 표시합니다.
    /// </summary>
    public void ShowHostRoomSettingsScreen()
    {
        ShowScreen(hostRoomSettingsScreen);
    }

    /// <summary>
    /// 현재 스크린에서 이전 단계로 돌아갑니다.
    /// </summary>
    public void HandleBack()
    {
        if (currentScreen == hostRoomSettingsScreen || currentScreen == roomJoinScreen)
        {
            ShowMultiplayerChoice();

            EventSystem.current.SetSelectedGameObject(null);
            return;
        }

        if (currentScreen == multiplayerChoiceScreen)
        {
            GoHome();
        }
    }

    /// <summary>
    /// 메인 메뉴 스크린으로 돌아갑니다.
    /// </summary>
    public void GoHome()
    {
        ShowScreen(mainMenuScreen);
    }

    /// <summary>
    /// 씬에 저장된 UI 활성 상태와 관계없이 메인 메뉴의 런타임 시작 상태를 설정합니다.
    /// </summary>
    public void ResetToStartupState()
    {
        SetActiveIfNotNull(mainMenuScreen, true);
        SetActiveIfNotNull(multiplayerChoiceScreen, false);
        SetActiveIfNotNull(roomJoinScreen, false);
        SetActiveIfNotNull(hostRoomSettingsScreen, false);
        SetActiveIfNotNull(topNavigationBar, false);

        currentScreen = mainMenuScreen;
    }

    /// <summary>
    /// 설정 버튼 입력을 처리합니다. 지금 보이는 스크린은 그대로 두고 그 위에 설정 모달(언어 선택)을 띄웁니다.
    /// </summary>
    public void OpenSettings()
    {
        if (settingsModal == null)
        {
            Debug.LogWarning($"{nameof(MainMenuUIController)}: 설정 모달(SettingsModalUI)이 연결되지 않았습니다.", this);
            EventSystem.current.SetSelectedGameObject(null);
            return;
        }

        settingsModal.Open();
    }

    /// <summary>
    /// 게임을 종료합니다. 에디터에서는 플레이 모드를 종료합니다.
    /// </summary>
    public void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void OpenHostSettings()
    {
        if (roomCreateController != null)
        {
            roomCreateController.OpenHostRoomSettings();
            return;
        }

        ShowHostRoomSettingsScreen();
    }

    private void ShowScreen(GameObject targetScreen)
    {
        if (currentScreen == roomJoinScreen && targetScreen != roomJoinScreen)
        {
            publicRoomListController?.CloseRoomList();
        }

        SetActiveIfNotNull(mainMenuScreen, targetScreen == mainMenuScreen);
        SetActiveIfNotNull(multiplayerChoiceScreen, targetScreen == multiplayerChoiceScreen);
        SetActiveIfNotNull(roomJoinScreen, targetScreen == roomJoinScreen);
        SetActiveIfNotNull(hostRoomSettingsScreen, targetScreen == hostRoomSettingsScreen);

        bool shouldShowTopNavigation = targetScreen != null && targetScreen != mainMenuScreen;
        SetActiveIfNotNull(topNavigationBar, shouldShowTopNavigation);

        currentScreen = targetScreen;
    }

    private static void SetActiveIfNotNull(GameObject target, bool isActive)
    {
        if (target != null)
        {
            target.SetActive(isActive);
        }
    }

    private static void AddButtonListener(Button button, UnityEngine.Events.UnityAction action)
    {
        if (button != null)
        {
            button.onClick.AddListener(action);
        }
    }

    private static void RemoveButtonListener(Button button, UnityEngine.Events.UnityAction action)
    {
        if (button != null)
        {
            button.onClick.RemoveListener(action);
        }
    }
}
