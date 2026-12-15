using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터] 바탕화면 아래 작업 표시줄입니다.
/// 시작 버튼, 열린 창 버튼(RetroTaskbarButton), 시계, 공동 자금을 표시합니다.
/// 공동 자금은 시계 왼쪽의 잔액 패널(금화 아이콘 + 'Balance' 라벨 + 큰 금액)에 표시합니다.
/// 창 버튼 목록은 RetroDesktop이 창 상태를 바꿀 때 Refresh로 다시 맞춥니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class RetroTaskbar : MonoBehaviour
{
    [Tooltip("[로비 컴퓨터] 누르면 RetroDesktop.ToggleStartMenu로 시작 메뉴를 여닫는 버튼입니다.")]
    [SerializeField] private Button startButton;

    [Tooltip("[로비 컴퓨터] 열린 창 버튼을 늘어놓을 부모입니다.")]
    [SerializeField] private RectTransform taskButtonContainer;

    [Tooltip("[로비 컴퓨터] 열린 창 버튼을 복제할 원본입니다. 비활성 상태로 둡니다.")]
    [SerializeField] private RetroTaskbarButton taskButtonTemplate;

    [Tooltip("[로비 컴퓨터] RetroTaskbar가 실제 시각을 표시할 텍스트입니다. 영어는 '3:25 PM', 한국어는 '오후 3:25' 형식입니다.")]
    [SerializeField] private TMP_Text clockText;

    [Tooltip("[로비 컴퓨터] 공동 자금(LobbySessionState.PartyFunds)을 표시할 텍스트입니다. 비워 두면 표시하지 않습니다.")]
    [SerializeField] private TMP_Text fundsText;

    [Tooltip("[로비 컴퓨터] 공동 자금 표시 형식입니다. {0} 자리에 금액이 들어갑니다.")]
    [SerializeField] private string fundsFormat = "{0:N0}";

    [Tooltip("[잔액] 잔액 패널에서 금액 옆에 붙는 라벨입니다. RetroTaskbar가 현재 언어의 'Balance' 문구(한국어 '잔액')로 다시 씁니다. 비워 두면 바꾸지 않습니다.")]
    [SerializeField] private TMP_Text balanceLabel;

    private readonly List<RetroTaskbarButton> taskButtons = new();
    private RetroDesktop desktop;
    private LobbySessionState fundsState;
    private int displayedMinute = -1;

    public void Initialize(RetroDesktop owner)
    {
        if (desktop != null)
        {
            desktop.ServicesChanged -= HandleServicesChanged;
        }

        desktop = owner;
        if (taskButtonTemplate != null)
        {
            taskButtonTemplate.gameObject.SetActive(false);
        }

        if (desktop != null)
        {
            desktop.ServicesChanged += HandleServicesChanged;
        }

        HandleServicesChanged();
        Refresh();
    }

    private void OnEnable()
    {
        if (startButton != null)
        {
            startButton.onClick.AddListener(HandleStartClicked);
        }

        GameText.AddLanguageChangedListener(HandleLanguageChanged);
        displayedMinute = -1;
        RefreshBalanceLabel();
        Refresh();
    }

    private void OnDisable()
    {
        if (startButton != null)
        {
            startButton.onClick.RemoveListener(HandleStartClicked);
        }

        GameText.RemoveLanguageChangedListener(HandleLanguageChanged);
    }

    private void HandleLanguageChanged(string language)
    {
        // 창 버튼 이름, 시계의 오전·오후, 잔액 라벨은 GameText로 써 넣은 글자라 현재 언어로 다시 씁니다.
        displayedMinute = -1;
        RefreshBalanceLabel();
        Refresh();
    }

    private void RefreshBalanceLabel()
    {
        if (balanceLabel != null)
        {
            balanceLabel.text = GameText.Get("Balance");
        }
    }

    private void OnDestroy()
    {
        if (desktop != null)
        {
            desktop.ServicesChanged -= HandleServicesChanged;
        }

        BindFundsState(null);
    }

    private void Update()
    {
        UpdateClock();
    }

    /// <summary>
    /// 열린 창 목록에 맞춰 창 버튼을 만들거나 숨기고, 맨 앞 창 버튼을 눌린 모양으로 표시합니다.
    /// </summary>
    public void Refresh()
    {
        if (desktop == null || taskButtonTemplate == null || taskButtonContainer == null)
        {
            return;
        }

        IReadOnlyList<RetroWindow> openWindows = desktop.OpenWindows;
        for (int i = 0; i < openWindows.Count; i++)
        {
            RetroTaskbarButton button = GetOrCreateButton(i);
            RetroWindow window = openWindows[i];
            button.gameObject.SetActive(true);
            button.Bind(window, desktop.ToggleFromTaskbar);
            button.SetPressed(window == desktop.FocusedWindow && !window.IsMinimized);
        }

        // 닫힌 창의 버튼은 지우지 않고 숨겨 다음에 다시 씁니다.
        for (int i = openWindows.Count; i < taskButtons.Count; i++)
        {
            taskButtons[i].gameObject.SetActive(false);
        }
    }

    private RetroTaskbarButton GetOrCreateButton(int index)
    {
        while (taskButtons.Count <= index)
        {
            RetroTaskbarButton created = Instantiate(taskButtonTemplate, taskButtonContainer);
            created.name = $"TaskButton_{taskButtons.Count}";
            taskButtons.Add(created);
        }

        return taskButtons[index];
    }

    private void HandleStartClicked()
    {
        desktop?.ToggleStartMenu();
    }

    private void HandleServicesChanged()
    {
        // 사용 중이 아닐 때는 마지막으로 연결된 자금 표시를 그대로 둡니다.
        ILobbyComputerServices services = desktop != null ? desktop.Services : null;
        if (services != null)
        {
            BindFundsState(services.LobbyState);
        }
    }

    private void BindFundsState(LobbySessionState state)
    {
        if (fundsState == state)
        {
            return;
        }

        if (fundsState != null)
        {
            fundsState.StateChanged -= HandleFundsStateChanged;
        }

        fundsState = state;
        if (fundsState != null)
        {
            fundsState.StateChanged += HandleFundsStateChanged;
        }

        HandleFundsStateChanged();
    }

    private void HandleFundsStateChanged()
    {
        if (fundsText == null)
        {
            return;
        }

        // Despawn된 상태 객체의 Networked 값을 읽지 않도록 IsInitialized를 먼저 확인합니다.
        bool canRead = fundsState != null && fundsState.Object != null && fundsState.Object.IsValid && fundsState.IsInitialized;
        fundsText.text = canRead
            ? string.Format(fundsFormat, fundsState.PartyFunds)
            : string.Empty;
    }

    // 분이 바뀔 때만 시계 문자열을 새로 만듭니다. 문화권 설정에 기대지 않고 AM/PM을 직접 붙이며,
    // 오전·오후 글자와 순서({0} 시, {1} 분, {2} 오전·오후)는 GameText 번역 표의 현재 언어 형식을 따릅니다.
    private void UpdateClock()
    {
        if (clockText == null)
        {
            return;
        }

        System.DateTime now = System.DateTime.Now;
        int minuteStamp = now.Hour * 60 + now.Minute;
        if (minuteStamp == displayedMinute)
        {
            return;
        }

        displayedMinute = minuteStamp;
        int hour12 = now.Hour % 12 == 0 ? 12 : now.Hour % 12;
        string meridiem = GameText.Get(now.Hour < 12 ? "AM" : "PM");
        clockText.text = GameText.Format("{0}:{1:00} {2}", hour12, now.Minute, meridiem);
    }
}
