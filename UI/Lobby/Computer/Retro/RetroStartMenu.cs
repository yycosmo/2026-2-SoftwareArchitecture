using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터] 작업 표시줄 시작 버튼으로 여는 시작 메뉴입니다.
/// 항목 버튼은 연결된 창을 열고, "Add Funds"는 공동 자금을 더하며, "시스템 종료"는 컴퓨터 사용을 끝냅니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class RetroStartMenu : MonoBehaviour, IPointerDownHandler
{
    [Serializable]
    private sealed class Entry
    {
        [Tooltip("[로비 컴퓨터] 시작 메뉴에 표시할 항목 버튼입니다.")]
        public Button button;

        [Tooltip("[로비 컴퓨터] 항목을 누르면 RetroDesktop.OpenWindow로 열 창입니다.")]
        public RetroWindow window;
    }

    [Tooltip("[로비 컴퓨터] 창을 여는 시작 메뉴 항목들입니다.")]
    [SerializeField] private Entry[] entries;

    [Tooltip("[로비 컴퓨터] 누르면 RetroDesktop.RequestExit로 컴퓨터에서 나가는 시스템 종료 버튼입니다.")]
    [SerializeField] private Button shutdownButton;

    [Tooltip("[로비 컴퓨터] 누를 때마다 공동 자금을 카탈로그 금액(LobbySessionCatalog.AddFundsAmount)만큼 더하는 버튼입니다. 연달아 누를 수 있게 메뉴를 닫지 않습니다.")]
    [SerializeField] private Button addFundsButton;

    private RetroDesktop desktop;
    // 항목마다 만든 클릭 처리기입니다. OnEnable/OnDisable에서 같은 인스턴스로 등록·해제합니다.
    private UnityAction[] entryHandlers = Array.Empty<UnityAction>();

    public bool IsOpen => gameObject.activeSelf;

    /// <summary>
    /// RetroDesktop이 Awake에서 호출합니다. 항목 클릭 처리기를 만들고 메뉴를 닫힌 상태로 시작합니다.
    /// </summary>
    public void Initialize(RetroDesktop owner)
    {
        desktop = owner;
        int count = entries != null ? entries.Length : 0;
        entryHandlers = new UnityAction[count];
        for (int i = 0; i < count; i++)
        {
            RetroWindow window = entries[i] != null ? entries[i].window : null;
            entryHandlers[i] = () => desktop?.OpenWindow(window);
        }

        gameObject.SetActive(false);
    }

    private void OnEnable()
    {
        for (int i = 0; i < entryHandlers.Length; i++)
        {
            Button button = entries[i] != null ? entries[i].button : null;
            if (button != null)
            {
                button.onClick.AddListener(entryHandlers[i]);
            }
        }

        if (shutdownButton != null)
        {
            shutdownButton.onClick.AddListener(HandleShutdownClicked);
        }

        if (addFundsButton != null)
        {
            addFundsButton.onClick.AddListener(HandleAddFundsClicked);
        }
    }

    private void OnDisable()
    {
        for (int i = 0; i < entryHandlers.Length; i++)
        {
            Button button = entries[i] != null ? entries[i].button : null;
            if (button != null)
            {
                button.onClick.RemoveListener(entryHandlers[i]);
            }
        }

        if (shutdownButton != null)
        {
            shutdownButton.onClick.RemoveListener(HandleShutdownClicked);
        }

        if (addFundsButton != null)
        {
            addFundsButton.onClick.RemoveListener(HandleAddFundsClicked);
        }
    }

    public void Open()
    {
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
    }

    public void Close()
    {
        gameObject.SetActive(false);
    }

    // 메뉴의 빈 곳을 눌러도 바탕화면 클릭으로 올라가 메뉴가 닫히지 않게 여기서 멈춥니다.
    public void OnPointerDown(PointerEventData eventData)
    {
    }

    private void HandleShutdownClicked()
    {
        Close();
        desktop?.RequestExit();
    }

    private void HandleAddFundsClicked()
    {
        desktop?.Services?.Commands?.RequestAddFunds();
    }
}
