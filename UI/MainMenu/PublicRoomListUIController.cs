using System.Collections.Generic;
using Fusion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Fusion 공개 세션 목록을 받아 RoomList Content에 방 목록 프리팹을 생성합니다.
/// </summary>
public sealed class PublicRoomListUIController : MonoBehaviour
{
    [Tooltip("방 목록 항목이 위에서부터 생성될 ScrollRect의 Content 영역입니다.")]
    [SerializeField] private RectTransform contentRoot;
    [Tooltip("공개 방 하나의 이름, 인원, 자물쇠를 표시하는 UI 프리팹입니다.")]
    [SerializeField] private PublicRoomListItemUI roomListItemPrefab;
    [Tooltip("Fusion 공개 세션 목록을 다시 불러오는 버튼입니다.")]
    [SerializeField] private Button reloadButton;
    [Tooltip("선택한 공개 방의 비밀번호 입력 화면을 여는 버튼입니다.")]
    [SerializeField] private Button joinPublicRoomButton;
    [Tooltip("공개 방 참가 전에 비밀번호를 입력하는 패널입니다.")]
    [SerializeField] private GameObject enterPasswordPanel;
    [Tooltip("공개 방 비밀번호 입력 패널을 닫는 버튼입니다.")]
    [SerializeField] private Button cancelPasswordButton;
    [Tooltip("비밀번호 입력 패널 하단의 취소 버튼입니다. 닫기 아이콘과 같이 패널을 닫습니다.")]
    [SerializeField] private Button cancelPasswordFooterButton;
    [Tooltip("선택한 공개 방에 전달할 비밀번호를 입력하는 입력창입니다.")]
    [SerializeField] private TMP_InputField joinPasswordInput;
    [Tooltip("입력한 비밀번호로 선택한 공개 방 참가를 요청하는 버튼입니다.")]
    [SerializeField] private Button passwordEnterButton;
    [Tooltip("세션 시작 때 확정 소리와 확대·암전을 내고, 실패하면 되돌리는 연출입니다. Join 버튼·비밀번호 확인·더블 클릭 모두 실제 참가를 시작할 때 씁니다.")]
    [SerializeField] private MainMenuStartTransition startTransition;
    private ISessionCoordinator sessionService;
    private ILobbyEntryService lobbyEntryService;

    private readonly List<PublicRoomListItemUI> spawnedItems = new List<PublicRoomListItemUI>();

    public string SelectedRoomName { get; private set; } = string.Empty;
    public bool SelectedRoomHasPassword { get; private set; }

    private bool isRoomListOpen;
    private int roomListRequestGeneration;

    private void Awake()
    {
        ResetToClosedState();
    }

    public void Bind(
        ISessionCoordinator activeSessionService,
        ILobbyEntryService activeLobbyEntryService)
    {
        if (sessionService == activeSessionService &&
            lobbyEntryService == activeLobbyEntryService)
        {
            return;
        }

        CloseRoomList();
        sessionService = activeSessionService;
        lobbyEntryService = activeLobbyEntryService;
    }

    public void Unbind()
    {
        CloseRoomList();
        sessionService = null;
        lobbyEntryService = null;
    }

    private void OnEnable()
    {
        if (reloadButton != null)
        {
            reloadButton.onClick.AddListener(ReloadRooms);
        }

        if (joinPublicRoomButton != null)
        {
            joinPublicRoomButton.onClick.AddListener(HandleJoinPublicRoom);
        }

        if (passwordEnterButton != null)
        {
            passwordEnterButton.onClick.AddListener(SubmitPassword);
        }

        if (cancelPasswordButton != null)
        {
            cancelPasswordButton.onClick.AddListener(CloseEnterPasswordPanel);
        }

        if (cancelPasswordFooterButton != null)
        {
            cancelPasswordFooterButton.onClick.AddListener(CloseEnterPasswordPanel);
        }
    }

    private void OnDisable()
    {
        if (reloadButton != null)
        {
            reloadButton.onClick.RemoveListener(ReloadRooms);
        }

        if (joinPublicRoomButton != null)
        {
            joinPublicRoomButton.onClick.RemoveListener(HandleJoinPublicRoom);
        }

        if (passwordEnterButton != null)
        {
            passwordEnterButton.onClick.RemoveListener(SubmitPassword);
        }

        if (cancelPasswordButton != null)
        {
            cancelPasswordButton.onClick.RemoveListener(CloseEnterPasswordPanel);
        }

        if (cancelPasswordFooterButton != null)
        {
            cancelPasswordFooterButton.onClick.RemoveListener(CloseEnterPasswordPanel);
        }

        CloseRoomList();
    }

    /// <summary>
    /// 공개 방 목록 스크린에 진입할 때 선택 상태를 초기화하고 최신 목록을 요청합니다.
    /// </summary>
    public void OpenRoomList()
    {
        if (isRoomListOpen)
        {
            ReloadRooms();
            return;
        }

        isRoomListOpen = true;

        if (sessionService != null)
        {
            sessionService.PublicSessionsUpdated += RebuildRoomList;
        }

        if (enterPasswordPanel != null)
        {
            enterPasswordPanel.SetActive(false);
        }

        ClearSelectedRoom();
        ClearRoomList();
        ReloadRooms();
    }

    /// <summary>
    /// 공개 방 목록 스크린을 벗어날 때 선택 상태와 목록 조회 연결을 정리합니다.
    /// </summary>
    public void CloseRoomList()
    {
        bool wasRoomListOpen = isRoomListOpen;

        isRoomListOpen = false;
        roomListRequestGeneration++;

        if (wasRoomListOpen && sessionService != null)
        {
            sessionService.PublicSessionsUpdated -= RebuildRoomList;
            _ = sessionService.StopPublicRoomBrowserAsync();
        }

        ResetToClosedState();
    }

    private void ResetToClosedState()
    {
        if (enterPasswordPanel != null)
        {
            enterPasswordPanel.SetActive(false);
        }

        ClearSelectedRoom();
        ClearRoomList();
    }

    /// <summary>
    /// Reload 버튼 또는 목록 패널 활성화 시 최신 공개 세션 목록을 요청합니다.
    /// </summary>
    public async void ReloadRooms()
    {
        if (!isRoomListOpen || sessionService == null || contentRoot == null || roomListItemPrefab == null)
        {
            return;
        }

        int requestGeneration = ++roomListRequestGeneration;
        if (reloadButton != null)
        {
            reloadButton.interactable = false;
        }

        bool didStartBrowser = await sessionService.RefreshPublicSessionsAsync();

        if (this == null ||
            !isRoomListOpen ||
            requestGeneration != roomListRequestGeneration)
        {
            return;
        }

        if (reloadButton != null)
        {
            reloadButton.interactable = true;
        }

        if (!didStartBrowser)
        {
            Debug.LogWarning($"{nameof(PublicRoomListUIController)}: 공개 방 목록을 불러오지 못했습니다.", this);
        }
    }

    /// <summary>
    /// 공개 세션만 이름순으로 정렬하여 프리팹 목록을 다시 생성합니다.
    /// </summary>
    private void RebuildRoomList(IReadOnlyList<SessionInfo> sessions)
    {
        string previouslySelectedRoomName = SelectedRoomName;
        ClearRoomList();

        List<SessionInfo> visibleSessions = new List<SessionInfo>();
        foreach (SessionInfo session in sessions)
        {
            if (session != null && session.IsValid && session.IsVisible)
            {
                visibleSessions.Add(session);
            }
        }

        visibleSessions.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));

        foreach (SessionInfo session in visibleSessions)
        {
            bool hasPassword = SessionInfoUtility.HasPassword(session);
            PublicRoomListItemUI item = Instantiate(roomListItemPrefab, contentRoot);
            item.Bind(
                session.Name,
                session.PlayerCount,
                session.MaxPlayers,
                hasPassword,
                () => SelectRoom(session.Name, hasPassword),
                () => JoinRoomFromList(session.Name, hasPassword));

            spawnedItems.Add(item);

            if (session.Name == previouslySelectedRoomName)
            {
                SelectedRoomHasPassword = hasPassword;
            }
        }

        bool selectedRoomStillExists = visibleSessions.Exists(
            session => session.Name == previouslySelectedRoomName);

        if (!selectedRoomStillExists)
        {
            ClearSelectedRoom();
        }
    }

    /// <summary>
    /// 클릭한 목록 항목의 방 이름을 참가 대상으로 저장하고 참가 버튼을 활성화합니다.
    /// </summary>
    private void SelectRoom(string roomName, bool hasPassword)
    {
        SelectedRoomName = roomName;
        SelectedRoomHasPassword = hasPassword;

        if (joinPublicRoomButton != null)
        {
            joinPublicRoomButton.interactable = true;
        }
    }

    /// <summary>
    /// 목록 항목을 더블 클릭하면 그 방을 선택하고 Join 버튼과 같은 참가 흐름을 실행합니다.
    /// </summary>
    private void JoinRoomFromList(string roomName, bool hasPassword)
    {
        // 참가 요청 중(Join 버튼 비활성)이거나 비밀번호 입력 중이면 무시합니다.
        if ((joinPublicRoomButton != null && !joinPublicRoomButton.interactable) ||
            (enterPasswordPanel != null && enterPasswordPanel.activeSelf))
        {
            return;
        }

        SelectRoom(roomName, hasPassword);
        HandleJoinPublicRoom();
    }

    /// <summary>
    /// 선택한 방에 비밀번호가 있으면 입력 패널을 열고, 없으면 즉시 참가를 요청합니다.
    /// </summary>
    private void HandleJoinPublicRoom()
    {
        if (string.IsNullOrWhiteSpace(SelectedRoomName))
        {
            return;
        }

        if (SelectedRoomHasPassword)
        {
            OpenEnterPasswordPanel();
            return;
        }

        JoinSelectedPublicRoom(string.Empty);
    }

    /// <summary>
    /// 선택된 공개 방이 있을 때 비밀번호 입력 패널을 표시합니다.
    /// </summary>
    private void OpenEnterPasswordPanel()
    {
        if (string.IsNullOrWhiteSpace(SelectedRoomName) || enterPasswordPanel == null)
        {
            return;
        }

        enterPasswordPanel.SetActive(true);
        SetJoinControlsInteractable(true);

        if (joinPasswordInput != null)
        {
            joinPasswordInput.text = string.Empty;
            joinPasswordInput.Select();
        }
    }

    /// <summary>
    /// 공개 방 비밀번호 입력 패널을 닫습니다.
    /// </summary>
    private void CloseEnterPasswordPanel()
    {
        if (enterPasswordPanel != null)
        {
            enterPasswordPanel.SetActive(false);
        }
    }

    /// <summary>
    /// 입력한 비밀번호로 선택된 공개 방 참가를 요청하고 성공하면 로비 씬으로 이동합니다.
    /// </summary>
    private void SubmitPassword()
    {
        string password = joinPasswordInput != null ? joinPasswordInput.text : string.Empty;
        JoinSelectedPublicRoom(password);
    }

    /// <summary>
    /// 전달받은 비밀번호로 선택된 공개 방 참가를 요청하고 성공하면 로비 씬으로 이동합니다.
    /// </summary>
    private async void JoinSelectedPublicRoom(string password)
    {
        if (string.IsNullOrWhiteSpace(SelectedRoomName)
            || sessionService == null
            || lobbyEntryService == null
            || sessionService.State != SessionLifecycleState.Idle)
        {
            return;
        }

        LogJoinMessage("공개 방 참가 중입니다.");
        SetJoinControlsInteractable(false);

        if (joinPublicRoomButton != null)
        {
            joinPublicRoomButton.interactable = false;
        }

        startTransition.Play();
        SessionStartResult result = await lobbyEntryService.JoinPublicAsync(
            SelectedRoomName,
            password);

        if (this == null)
        {
            return;
        }

        if (!result.IsSuccess)
        {
            // Host는 거절 이유를 보내지 않으므로, 비밀번호가 걸린 방의 거절만 비밀번호 불일치로 안내합니다.
            bool wasPasswordRefused = SelectedRoomHasPassword
                && (result.FailureReason == ShutdownReason.ConnectionRefused
                    || result.FailureReason == ShutdownReason.DisconnectedByPluginLogic);
            string failureMessage = wasPasswordRefused
                ? "비밀번호가 일치하지 않습니다."
                : "공개 방에 참가하지 못했습니다.";

            LogJoinMessage(failureMessage, UnityEngine.LogType.Warning);
            startTransition.Cancel();
            SetJoinControlsInteractable(true);

            if (joinPublicRoomButton != null)
            {
                joinPublicRoomButton.interactable = true;
            }

            return;
        }

        LogJoinMessage("공개 방에 참가했습니다.");
    }

    /// <summary>
    /// 목록을 새로 표시하기 전에 이전 방 선택 상태와 참가 버튼을 초기화합니다.
    /// </summary>
    private void ClearSelectedRoom()
    {
        SelectedRoomName = string.Empty;
        SelectedRoomHasPassword = false;

        if (joinPublicRoomButton != null)
        {
            joinPublicRoomButton.interactable = false;
        }
    }

    /// <summary>
    /// 참가 요청 상태에 따라 비밀번호 입력과 Enter 버튼을 함께 활성화하거나 비활성화합니다.
    /// </summary>
    private void SetJoinControlsInteractable(bool interactable)
    {
        if (joinPasswordInput != null)
        {
            joinPasswordInput.interactable = interactable;
        }

        if (passwordEnterButton != null)
        {
            passwordEnterButton.interactable = interactable;
        }
    }

    private void LogJoinMessage(string message, UnityEngine.LogType logType = UnityEngine.LogType.Log)
    {
        if (string.IsNullOrEmpty(message))
        {
            return;
        }

        string formattedMessage = $"{nameof(PublicRoomListUIController)}: {message}";
        switch (logType)
        {
            case UnityEngine.LogType.Warning:
                Debug.LogWarning(formattedMessage, this);
                break;
            case UnityEngine.LogType.Error:
            case UnityEngine.LogType.Assert:
            case UnityEngine.LogType.Exception:
                Debug.LogError(formattedMessage, this);
                break;
            default:
                Debug.Log(formattedMessage, this);
                break;
        }
    }

    /// <summary>
    /// 이전 목록 갱신에서 생성한 프리팹 인스턴스를 제거합니다.
    /// </summary>
    private void ClearRoomList()
    {
        foreach (PublicRoomListItemUI item in spawnedItems)
        {
            if (item != null)
            {
                item.gameObject.SetActive(false);
                Destroy(item.gameObject);
            }
        }

        spawnedItems.Clear();
    }
}
