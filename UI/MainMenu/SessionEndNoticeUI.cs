using Kamgam.LocalizationForSettings;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 세션이 예기치 않게 끝나 메인 메뉴로 돌아왔을 때 그 이유를 한 번 안내합니다.
/// [재접속] 연결이 끊긴 Client라면 자동 재참가 진행 상황을 보여 주고, 자동 재시도가 모두 실패하면 "다시 참가" 버튼을 켭니다.
/// 안내 문구는 messageLocalizer(LocalizeTMPro)에 번역 키를 넣어 현재 언어로 보여 줍니다.
/// </summary>
public sealed class SessionEndNoticeUI : MonoBehaviour
{
    // 번역 키(Term)이자 영어 원문입니다. 한국어 문구는 GameLocalizationProvider 번역 표에서 이 키로 찾습니다.
    private const string HostLeftMessage = "The host has left the room.";
    private const string ConnectionLostMessage = "Connection to the room was lost.";
    private const string ReconnectingMessage = "Reconnecting to the room...";
    private const string ReconnectFailedMessage = "Could not reconnect to the room.";

    [Tooltip("안내가 있을 때만 켜는 모달입니다.")]
    [SerializeField] private GameObject noticeModal;
    [Tooltip("세션이 끝난 이유를 표시하는 문구입니다.")]
    [SerializeField] private TMP_Text messageText;
    [Tooltip("[세션 종료 안내] SessionEndNoticeUI가 종료 이유에 맞는 번역 키(Term)를 넣어 현재 언어 문구로 바꾸는 LocalizeTMPro(Settings Generator)입니다. messageText와 같은 오브젝트에 있습니다. 비우면 영어 문구를 그대로 씁니다.")]
    [SerializeField] private LocalizeTMPro messageLocalizer;
    [Tooltip("안내를 닫는 버튼입니다. 재접속을 기다리는 중에 누르면 재접속을 포기합니다.")]
    [SerializeField] private Button confirmButton;
    [Tooltip("[재접속] 자동 재접속이 모두 실패했을 때만 켜지는 '다시 참가' 버튼입니다. 비워 두면 수동 재참가 없이 안내만 합니다.")]
    [SerializeField] private Button rejoinButton;

    private ISessionReconnectService reconnectService;
    private SessionEndNotice endNotice;

    private void OnEnable()
    {
        confirmButton.onClick.AddListener(Close);
        if (rejoinButton != null)
        {
            rejoinButton.onClick.AddListener(RequestRejoin);
        }
    }

    private void OnDisable()
    {
        confirmButton.onClick.RemoveListener(Close);
        if (rejoinButton != null)
        {
            rejoinButton.onClick.RemoveListener(RequestRejoin);
        }
    }

    private void OnDestroy()
    {
        if (reconnectService != null)
        {
            reconnectService.StatusChanged -= HandleReconnectStatusChanged;
            reconnectService = null;
        }
    }

    /// <summary>
    /// 남아 있는 종료 이유를 꺼내 안내를 표시합니다. 재접속이 진행 중이면 그 상태를 먼저 보여 주고, 둘 다 없으면 모달을 숨깁니다.
    /// </summary>
    public void Bind(ISessionCoordinator session, ISessionReconnectService reconnect)
    {
        endNotice = session.ConsumeEndNotice();
        if (reconnectService != null)
        {
            reconnectService.StatusChanged -= HandleReconnectStatusChanged;
        }

        reconnectService = reconnect;
        if (reconnectService != null)
        {
            reconnectService.StatusChanged += HandleReconnectStatusChanged;
        }

        Refresh();
    }

    private void HandleReconnectStatusChanged(SessionReconnectStatus status)
    {
        Refresh();
    }

    /// <summary>
    /// 재접속 상태가 있으면 그 안내를, 없으면 세션 종료 이유를 보여 줍니다.
    /// </summary>
    private void Refresh()
    {
        SessionReconnectStatus status = reconnectService != null
            ? reconnectService.Status
            : SessionReconnectStatus.None;

        if (rejoinButton != null)
        {
            rejoinButton.gameObject.SetActive(status == SessionReconnectStatus.Failed);
        }

        if (status != SessionReconnectStatus.None)
        {
            noticeModal.SetActive(true);
            ShowMessage(status == SessionReconnectStatus.Failed
                ? ReconnectFailedMessage
                : ReconnectingMessage);
            return;
        }

        noticeModal.SetActive(endNotice != SessionEndNotice.None);
        if (endNotice != SessionEndNotice.None)
        {
            ShowMessage(endNotice == SessionEndNotice.HostLeft
                ? HostLeftMessage
                : ConnectionLostMessage);
        }
    }

    private void ShowMessage(string term)
    {
        if (messageLocalizer == null || !LocalizationProvider.IsUsable(messageLocalizer.LocalizationProvider))
        {
            messageText.text = term;
            return;
        }

        // Term을 바꿔 두면 안내가 떠 있는 동안 언어가 바뀌어도 LocalizeTMPro가 이 키로 다시 번역합니다.
        messageLocalizer.Term = term;
        messageLocalizer.Localize();
    }

    private void RequestRejoin()
    {
        reconnectService?.RequestManualRejoin();
    }

    /// <summary>
    /// 안내를 닫습니다. 재접속을 기다리거나 실패한 상태였다면 재접속을 포기합니다.
    /// </summary>
    private void Close()
    {
        endNotice = SessionEndNotice.None;
        if (reconnectService != null &&
            reconnectService.Status != SessionReconnectStatus.None &&
            reconnectService.Status != SessionReconnectStatus.Connecting)
        {
            reconnectService.Dismiss();
        }

        noticeModal.SetActive(false);
    }
}
