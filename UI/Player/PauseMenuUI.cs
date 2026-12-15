using UnityEngine;
using UnityEngine.Scripting.APIUpdating;
using UnityEngine.UI;

/// <summary>
/// Pause 입력 모드와 화면 버튼을 관리합니다.
/// </summary>
[MovedFrom(true, sourceClassName: "PauseMenuView")]
[DisallowMultipleComponent]
public sealed class PauseMenuUI : MonoBehaviour
{
    [Header("Pause UI")]
    [Tooltip("ESC 입력으로 표시하거나 숨길 Pause UI 루트입니다.")]
    [SerializeField] private GameObject pauseMenuRoot;

    [Tooltip("게임으로 돌아가며 Pause UI를 닫는 버튼입니다.")]
    [SerializeField] private Button returnToGameButton;

    [Tooltip("현재 세션을 종료하고 메인 메뉴로 이동할 버튼입니다.")]
    [SerializeField] private Button leaveButton;

    [Tooltip("[ESC 설정 창] 누르면 PauseMenuUI가 설정 모달(settingsModal)을 여는 ESC 패널의 Setting 버튼입니다.")]
    [SerializeField] private Button settingsButton;

    [Tooltip("[ESC 설정 창] PauseMenuUI가 Setting 버튼으로 열고 ESC 패널이 닫힐 때 함께 닫는 설정 모달 컨트롤러(SettingsModalUI)입니다. 메인 메뉴와 같은 언어 설정 모달을 띄웁니다.")]
    [SerializeField] private SettingsModalUI settingsModal;

    [Tooltip("Pause UI를 같은 Canvas의 사망·관전 패널보다 앞에 그리고 클릭을 먼저 받도록 지정할 정렬 순서입니다. 씬 전환 오버레이(32767)보다 낮게 유지합니다.")]
    [SerializeField] private int pauseSortingOrder = 100;

    // Pause 루트에 붙여 정렬 순서를 덮어쓰는 중첩 Canvas입니다. 처음 표시할 때 찾거나 추가합니다.
    private Canvas pauseCanvas;

    private ILocalInputEvents inputEvents;
    private IInputModeService inputModes;
    private ISessionCommands sessionCommands;
    private int pauseModeToken;
    private bool isOpen;

    public bool HasRequiredReferences =>
        pauseMenuRoot != null &&
        returnToGameButton != null &&
        leaveButton != null;

    private void Awake()
    {
        SetVisible(false);
    }

    private void OnEnable()
    {
        RegisterButtonListeners();
    }

    private void OnDisable()
    {
        UnregisterButtonListeners();
        Close();
    }

    private void OnDestroy()
    {
        Unbind();
    }

    public void Bind(LocalPlayerContext context)
    {
        Unbind();
        inputEvents = context.InputEvents;
        inputModes = context.InputModes;
        sessionCommands = context.SessionCommands;

        if (inputEvents != null)
        {
            inputEvents.PauseRequested += Toggle;
        }

        if (inputModes != null)
        {
            inputModes.ModeChanged += HandleModeChanged;
        }

        SetVisible(false);
    }

    public void Unbind()
    {
        if (inputEvents != null)
        {
            inputEvents.PauseRequested -= Toggle;
        }

        if (inputModes != null)
        {
            inputModes.ModeChanged -= HandleModeChanged;
        }

        Close();
        inputEvents = null;
        inputModes = null;
        sessionCommands = null;
    }

    private void Toggle()
    {
        // 설정 창이 떠 있으면 ESC는 설정 창만 닫고 ESC 패널은 그대로 둡니다(메인 메뉴 모달과 같은 한 단계 뒤로 가기).
        if (isOpen && IsSettingsOpen)
        {
            settingsModal.Close();
            return;
        }

        if (isOpen)
        {
            Close();
        }
        else
        {
            Open();
        }
    }

    private void Open()
    {
        if (isOpen || inputModes == null || !inputModes.AllowsPauseInput)
        {
            return;
        }

        isOpen = true;
        pauseModeToken = inputModes.PushMode(LocalInputMode.Pause);
        SetVisible(true);
    }

    private void Close()
    {
        if (isOpen)
        {
            inputModes?.PopMode(pauseModeToken);
        }

        isOpen = false;
        pauseModeToken = 0;
        CloseSettings();
        SetVisible(false);
    }

    private void Leave()
    {
        sessionCommands?.ExitToMainMenu();
    }

    // 설정 모달이 연결돼 있고 지금 떠 있는지 확인합니다.
    private bool IsSettingsOpen => settingsModal != null && settingsModal.IsOpen;

    /// <summary>
    /// ESC 패널의 Setting 버튼에서 호출되어 메인 메뉴와 같은 설정 모달을 ESC 패널 위에 띄웁니다.
    /// 언어 버튼은 모달 안의 Settings Generator 리졸버가 language 설정을 바꾸므로 여기서는 열기만 합니다.
    /// </summary>
    private void OpenSettings()
    {
        if (!isOpen)
        {
            return;
        }

        if (settingsModal == null)
        {
            Debug.LogWarning($"{nameof(PauseMenuUI)}: 설정 모달(SettingsModalUI)이 연결되지 않았습니다.", this);
            return;
        }

        settingsModal.Open();
    }

    // ESC 패널이 닫히는 모든 경로(돌아가기, ESC, 보상·게임오버 전환, 비활성화)에서 설정 모달도 함께 닫습니다.
    // 닫힐 때 모달 안의 리졸버가 꺼지며 SettingsProvider의 AutoSaveOnClose가 바꾼 언어를 저장합니다.
    private void CloseSettings()
    {
        if (IsSettingsOpen)
        {
            settingsModal.Close();
        }
    }

    private void HandleModeChanged(LocalInputMode mode)
    {
        if (!isOpen ||
            (mode != LocalInputMode.Reward && mode != LocalInputMode.GameOver))
        {
            return;
        }

        isOpen = false;
        pauseModeToken = 0;
        CloseSettings();
        SetVisible(false);
    }

    private void RegisterButtonListeners()
    {
        if (settingsButton != null)
        {
            settingsButton.onClick.RemoveListener(OpenSettings);
            settingsButton.onClick.AddListener(OpenSettings);
        }

        if (returnToGameButton != null)
        {
            returnToGameButton.onClick.RemoveListener(Close);
            returnToGameButton.onClick.AddListener(Close);
        }

        if (leaveButton != null)
        {
            leaveButton.onClick.RemoveListener(Leave);
            leaveButton.onClick.AddListener(Leave);
        }
    }

    private void UnregisterButtonListeners()
    {
        if (settingsButton != null)
        {
            settingsButton.onClick.RemoveListener(OpenSettings);
        }

        if (returnToGameButton != null)
        {
            returnToGameButton.onClick.RemoveListener(Close);
        }

        if (leaveButton != null)
        {
            leaveButton.onClick.RemoveListener(Leave);
        }
    }

    private void SetVisible(bool visible)
    {
        if (pauseMenuRoot == null)
        {
            return;
        }

        pauseMenuRoot.SetActive(visible);
        if (visible)
        {
            BringToFront();
        }
    }

    /// <summary>
    /// Pause UI를 같은 Canvas의 다른 패널보다 앞에 그리고 클릭도 먼저 받게 합니다.
    /// 사망 후 표시되는 관전 패널(SpectatorUI)은 같은 Canvas에서 Pause UI보다 뒤 형제라 위에 그려지고 클릭을 가로채므로,
    /// Pause 루트에 중첩 Canvas를 붙여 형제 순서와 관계없이 정렬 순서로 앞에 오게 합니다.
    /// </summary>
    private void BringToFront()
    {
        if (pauseCanvas == null)
        {
            if (!pauseMenuRoot.TryGetComponent(out pauseCanvas))
            {
                pauseCanvas = pauseMenuRoot.AddComponent<Canvas>();
            }

            // 중첩 Canvas 아래 Graphic은 부모 Canvas의 GraphicRaycaster가 검사하지 않으므로
            // 버튼 클릭을 받으려면 같은 오브젝트에 GraphicRaycaster가 따로 있어야 합니다.
            if (!pauseMenuRoot.TryGetComponent(out GraphicRaycaster _))
            {
                pauseMenuRoot.AddComponent<GraphicRaycaster>();
            }
        }

        // 비활성 상태에서 지정한 overrideSorting은 다시 켜질 때 유지되지 않을 수 있어
        // 루트를 켠 직후마다 다시 지정합니다.
        pauseCanvas.overrideSorting = true;
        pauseCanvas.sortingOrder = pauseSortingOrder;
    }
}
