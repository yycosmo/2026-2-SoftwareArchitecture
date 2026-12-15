using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 공개 또는 비공개 Host 방 설정과 세션 생성을 제어합니다.
/// </summary>
public sealed class RoomCreateUIController : MonoBehaviour
{
    private enum RoomVisibility
    {
        Public,
        Private
    }

    private const string EmptyRoomNameMessage = "방 이름을 입력해 주세요.";
    private const string CreatingRoomMessage = "방 생성 중입니다.";

    [Header("내비게이션")]
    [Tooltip("방 생성 스크린 전환을 담당하는 메인 메뉴 내비게이션 컨트롤러입니다.")]
    [SerializeField] private MainMenuUIController navigationController;

    [Header("Host 방 설정 UI")]
    [Tooltip("공개 또는 비공개 Host 방식을 설정하는 스크린입니다.")]
    [SerializeField] private GameObject hostRoomSettingsScreen;
    [Tooltip("선택한 공개 또는 비공개 설정으로 Host 세션을 생성하는 버튼입니다.")]
    [SerializeField] private Button createHostRoomButton;
    [Tooltip("공개 Host 생성을 선택하는 옵션 버튼입니다.")]
    [SerializeField] private Button publicRoomOptionButton;
    [Tooltip("비공개 Host 생성을 선택하는 옵션 버튼입니다.")]
    [SerializeField] private Button privateRoomOptionButton;
    [Tooltip("선택된 방 공개 옵션 버튼에 표시할 이미지입니다.")]
    [SerializeField] private Sprite activeOptionSprite;
    [Tooltip("선택되지 않은 방 공개 옵션 버튼에 표시할 이미지입니다.")]
    [SerializeField] private Sprite inactiveOptionSprite;
    [Tooltip("공개 방일 때만 표시할 방 이름과 비밀번호 입력 영역입니다.")]
    [SerializeField] private GameObject publicRoomInputLayout;
    [Tooltip("공개 방 이름을 입력하는 입력창입니다.")]
    [SerializeField] private TMP_InputField roomNameInput;
    [Tooltip("공개 방 입장에 사용할 선택 비밀번호 입력창입니다.")]
    [SerializeField] private TMP_InputField roomPasswordInput;

    [Header("시작 연출")]
    [Tooltip("세션 시작 때 확정 소리와 확대·암전을 내고, 실패하면 되돌리는 연출입니다.")]
    [SerializeField] private MainMenuStartTransition startTransition;

    private ILobbyEntryService lobbyEntryService;

    private RoomVisibility selectedVisibility = RoomVisibility.Public;

    private void Awake()
    {
        SetRoomVisibility(RoomVisibility.Public);
    }

    public void Bind(ILobbyEntryService activeLobbyEntryService)
    {
        lobbyEntryService = activeLobbyEntryService;
    }

    public void Unbind()
    {
        lobbyEntryService = null;
    }

    private void OnEnable()
    {
        if (createHostRoomButton != null)
        {
            createHostRoomButton.onClick.AddListener(CreateHostRoom);
        }

        if (publicRoomOptionButton != null)
        {
            publicRoomOptionButton.onClick.AddListener(SelectPublicRoom);
        }

        if (privateRoomOptionButton != null)
        {
            privateRoomOptionButton.onClick.AddListener(SelectPrivateRoom);
        }
    }

    private void OnDisable()
    {
        if (createHostRoomButton != null)
        {
            createHostRoomButton.onClick.RemoveListener(CreateHostRoom);
        }

        if (publicRoomOptionButton != null)
        {
            publicRoomOptionButton.onClick.RemoveListener(SelectPublicRoom);
        }

        if (privateRoomOptionButton != null)
        {
            privateRoomOptionButton.onClick.RemoveListener(SelectPrivateRoom);
        }
    }

    /// <summary>
    /// 공개 또는 비공개 Host 설정 스크린을 표시합니다.
    /// </summary>
    public void OpenHostRoomSettings()
    {
        navigationController?.ShowHostRoomSettingsScreen();
        SetButtonsInteractable(hostRoomSettingsScreen, true);
        SetRoomVisibility(RoomVisibility.Public);
        roomNameInput?.Select();
    }

    /// <summary>
    /// 공개/비공개 선택 상태에 맞춰 Host 세션을 생성합니다.
    /// </summary>
    public void CreateHostRoom()
    {
        if (selectedVisibility == RoomVisibility.Private)
        {
            CreatePrivateRoom();
            return;
        }

        CreatePublicRoom();
    }

    private async void CreatePrivateRoom()
    {
        if (!CanStartSession())
        {
            return;
        }

        SetButtonsInteractable(hostRoomSettingsScreen, false);
        startTransition.Play();
        SessionStartResult result =
            await lobbyEntryService.CreatePrivateAsync();

        if (this == null)
        {
            return;
        }

        if (!result.IsSuccess)
        {
            Debug.LogError($"{nameof(RoomCreateUIController)}: {result.ErrorMessage}", this);
            startTransition.Cancel();
            SetButtonsInteractable(hostRoomSettingsScreen, true);
            return;
        }
    }

    private async void CreatePublicRoom()
    {
        string roomName = roomNameInput != null ? roomNameInput.text.Trim() : string.Empty;
        if (string.IsNullOrWhiteSpace(roomName))
        {
            LogHostRoomMessage(EmptyRoomNameMessage, LogType.Warning);
            return;
        }

        if (!CanStartSession())
        {
            return;
        }

        string password = roomPasswordInput != null ? roomPasswordInput.text : string.Empty;
        LogHostRoomMessage(CreatingRoomMessage);
        SetButtonsInteractable(hostRoomSettingsScreen, false);
        startTransition.Play();

        SessionStartResult result =
            await lobbyEntryService.CreatePublicAsync(roomName, password);

        if (this == null)
        {
            return;
        }

        if (!result.IsSuccess)
        {
            LogHostRoomMessage($"방 생성에 실패했습니다. {result.ErrorMessage}", LogType.Error);
            startTransition.Cancel();
            SetButtonsInteractable(hostRoomSettingsScreen, true);
            return;
        }
    }

    private bool CanStartSession()
    {
        if (lobbyEntryService == null)
        {
            Debug.LogError(
                $"{nameof(RoomCreateUIController)}: 로비 진입 서비스가 없습니다.",
                this);
            return false;
        }

        return true;
    }

    private void LogHostRoomMessage(string message, LogType logType = LogType.Log)
    {
        if (string.IsNullOrEmpty(message))
        {
            return;
        }

        string formattedMessage = $"{nameof(RoomCreateUIController)}: {message}";
        switch (logType)
        {
            case LogType.Warning:
                Debug.LogWarning(formattedMessage, this);
                break;
            case LogType.Error:
            case LogType.Assert:
            case LogType.Exception:
                Debug.LogError(formattedMessage, this);
                break;
            default:
                Debug.Log(formattedMessage, this);
                break;
        }
    }

    private void SelectPublicRoom()
    {
        SetRoomVisibility(RoomVisibility.Public);
    }

    private void SelectPrivateRoom()
    {
        SetRoomVisibility(RoomVisibility.Private);
    }

    private void SetRoomVisibility(RoomVisibility visibility)
    {
        selectedVisibility = visibility;
        bool isPublic = selectedVisibility == RoomVisibility.Public;
        SetOptionButtonVisual(publicRoomOptionButton, isPublic);
        SetOptionButtonVisual(privateRoomOptionButton, !isPublic);
        SetPublicRoomInputVisible(isPublic);
    }

    private void SetOptionButtonVisual(Button optionButton, bool isSelected)
    {
        if (optionButton == null)
        {
            return;
        }

        if (optionButton.image != null)
        {
            optionButton.image.sprite = isSelected ? activeOptionSprite : inactiveOptionSprite;
        }

        //TMP_Text optionLabel = optionButton.GetComponentInChildren<TMP_Text>(true);
        //if (optionLabel != null)
        //{
        //    optionLabel.color = isSelected ? Color.white : Color.black;
        //}
    }

    private void SetPublicRoomInputVisible(bool isVisible)
    {
        if (publicRoomInputLayout != null)
        {
            publicRoomInputLayout.SetActive(isVisible);
        }

        if (isVisible)
        {
            roomNameInput?.Select();
        }
    }

    private static void SetButtonsInteractable(GameObject root, bool interactable)
    {
        if (root == null)
        {
            return;
        }

        foreach (Button button in root.GetComponentsInChildren<Button>(true))
        {
            button.interactable = interactable;
        }
    }
}
