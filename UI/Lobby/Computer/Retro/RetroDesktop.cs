using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// [로비 컴퓨터] 모니터 화면에 그리는 옛날 윈도우풍 바탕화면입니다.
/// 아이콘 선택·더블클릭 실행, 창 열기·최소화·닫기·앞으로 가져오기, 시작 메뉴, 메시지 상자를 관리합니다.
/// LobbyComputerTerminal이 사용 시작·종료(BeginSession/EndSession)와 ESC(TryHandleBack)를 전달하고,
/// 사이트 페이지는 Services와 ServicesChanged로 로비 세션·로컬 플레이어 정보를 읽습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class RetroDesktop : MonoBehaviour, IPointerDownHandler
{
    [Tooltip("[로비 컴퓨터] 창들이 놓이는 부모 영역입니다. RetroWindow 드래그는 이 영역 안으로 제한되고, 앞뒤 순서는 이 부모 안의 형제 순서로 정합니다.")]
    [SerializeField] private RectTransform windowLayer;

    [Tooltip("[로비 컴퓨터] 열린 창 버튼, 시계, 공동 자금을 표시할 작업 표시줄입니다.")]
    [SerializeField] private RetroTaskbar taskbar;

    [Tooltip("[로비 컴퓨터] 시작 버튼으로 여닫는 시작 메뉴입니다.")]
    [SerializeField] private RetroStartMenu startMenu;

    [Tooltip("[로비 컴퓨터] 결제·판매 결과와 오류를 띄울 메시지 상자입니다.")]
    [SerializeField] private RetroMessageBox messageBox;

    [Tooltip("[로비 컴퓨터] 바탕화면에 미리 만들어 둔 창(구매 사이트, 의뢰 사이트 등)입니다. 처음에는 모두 닫혀 있습니다.")]
    [SerializeField] private RetroWindow[] windows;

    [Tooltip("[로비 시작 안내] 세션마다 로비에 처음 들어왔을 때 LobbyComputerUI가 열어 두는 ReadMe.txt 메모장 창(HelpWindow)입니다. 위 창 목록에 있는 창이어야 합니다.")]
    [SerializeField] private RetroWindow readMeWindow;

    [Tooltip("[로비 컴퓨터] 바탕화면 아이콘입니다. 더블클릭하면 각 아이콘에 연결된 창을 엽니다.")]
    [SerializeField] private RetroDesktopIcon[] icons;

    [Header("효과음")]
    [Tooltip("[로비 컴퓨터 효과음] RetroDesktop이 요청 거부 메시지 상자(오류·경고 아이콘: 잔액 부족, 장바구니 가득 참 등)를 띄울 때 UISoundPlayback으로 재생하는 클립입니다.")]
    [SerializeField] private AudioClip rejectedMessageClip;

    [Tooltip("[로비 컴퓨터 효과음] RetroDesktop이 창(사이트, ReadMe 등)을 X 버튼이나 ESC로 닫을 때 UISoundPlayback으로 재생하는 클립입니다.")]
    [SerializeField] private AudioClip closeWindowClip;

    // 작업 표시줄에 버튼이 있는 창(최소화 포함)을 연 순서대로 담습니다.
    private readonly List<RetroWindow> openWindows = new();
    private RetroWindow focusedWindow;
    private RetroDesktopIcon selectedIcon;
    private ILobbyComputerServices services;

    /// <summary>
    /// 지금 컴퓨터를 사용 중인 로컬 플레이어의 연결 정보입니다. 사용 중이 아니면 null입니다.
    /// </summary>
    public ILobbyComputerServices Services => services;

    public IReadOnlyList<RetroWindow> OpenWindows => openWindows;
    public RetroWindow FocusedWindow => focusedWindow;
    public RectTransform WindowLayer => windowLayer;

    /// <summary>
    /// 사용 시작·종료 또는 로비 세션·로컬 플레이어 연결이 바뀌면 발생합니다. 사이트 페이지가 다시 그릴 때 씁니다.
    /// </summary>
    public event Action ServicesChanged;

    private void Awake()
    {
        if (windows != null)
        {
            foreach (RetroWindow window in windows)
            {
                if (window != null)
                {
                    window.Initialize(this);
                }
            }
        }

        if (icons != null)
        {
            foreach (RetroDesktopIcon icon in icons)
            {
                if (icon != null)
                {
                    icon.Initialize(this);
                }
            }
        }

        if (startMenu != null)
        {
            startMenu.Initialize(this);
        }

        if (taskbar != null)
        {
            taskbar.Initialize(this);
        }

        if (messageBox != null)
        {
            messageBox.Close();
        }
    }

    private void OnDestroy()
    {
        EndSession();
    }

    /// <summary>
    /// 로컬 플레이어가 이 모니터를 쓰기 시작할 때 LobbyComputerTerminal이 호출합니다.
    /// </summary>
    public void BeginSession(ILobbyComputerServices computerServices)
    {
        EndSession();
        services = computerServices;
        if (services != null)
        {
            services.ServicesChanged += HandleServicesChanged;
        }

        ServicesChanged?.Invoke();
    }

    /// <summary>
    /// 로컬 플레이어가 컴퓨터에서 나갈 때 호출합니다. 열린 창은 실제 PC처럼 그대로 두고 메뉴와 대화상자만 닫습니다.
    /// </summary>
    public void EndSession()
    {
        if (services == null)
        {
            return;
        }

        services.ServicesChanged -= HandleServicesChanged;
        services = null;
        CloseTransientUI();
        SelectIcon(null);
        ServicesChanged?.Invoke();
    }

    /// <summary>
    /// ESC(뒤로 가기)를 처리합니다. 메시지 상자 → 시작 메뉴 → 맨 앞 창 순서로 하나만 닫고 true를 반환합니다.
    /// 닫을 것이 없으면 false를 반환해 LobbyComputerUI가 컴퓨터에서 나가게 합니다.
    /// </summary>
    public bool TryHandleBack()
    {
        if (messageBox != null && messageBox.IsOpen)
        {
            messageBox.Close();
            return true;
        }

        if (startMenu != null && startMenu.IsOpen)
        {
            startMenu.Close();
            return true;
        }

        if (focusedWindow != null && focusedWindow.IsOpen && !focusedWindow.IsMinimized)
        {
            CloseWindow(focusedWindow);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 창을 열거나 최소화를 풀고 맨 앞으로 가져옵니다.
    /// </summary>
    public void OpenWindow(RetroWindow window)
    {
        if (window == null)
        {
            return;
        }

        if (!openWindows.Contains(window))
        {
            openWindows.Add(window);
        }

        window.Show();
        if (startMenu != null)
        {
            startMenu.Close();
        }

        FocusWindow(window);
    }

    /// <summary>
    /// [로비 시작 안내] ReadMe.txt 메모장 창을 열어 맨 앞으로 가져옵니다.
    /// </summary>
    public void OpenReadMe()
    {
        if (readMeWindow == null)
        {
            Debug.LogWarning(
                $"{nameof(RetroDesktop)}: ReadMe 창(readMeWindow)이 연결되지 않아 시작 안내를 열지 못했습니다.",
                this);
            return;
        }

        OpenWindow(readMeWindow);
    }

    /// <summary>
    /// 창을 맨 앞으로 가져오고 제목 표시줄을 활성 색으로 바꿉니다. null이면 모든 창을 비활성 색으로 둡니다.
    /// </summary>
    public void FocusWindow(RetroWindow window)
    {
        if (window != null && (!window.IsOpen || window.IsMinimized))
        {
            window = null;
        }

        focusedWindow = window;
        if (window != null)
        {
            window.transform.SetAsLastSibling();
        }

        foreach (RetroWindow openWindow in openWindows)
        {
            openWindow.SetActiveAppearance(openWindow == focusedWindow);
        }

        RefreshTaskbar();
    }

    public void MinimizeWindow(RetroWindow window)
    {
        if (window == null || !window.IsOpen)
        {
            return;
        }

        window.Minimize();
        if (focusedWindow == window)
        {
            FocusTopmostVisibleWindow();
            return;
        }

        RefreshTaskbar();
    }

    public void CloseWindow(RetroWindow window)
    {
        if (window == null)
        {
            return;
        }

        window.Close();
        UISoundPlayback.Play(closeWindowClip);
        openWindows.Remove(window);
        if (focusedWindow == window)
        {
            FocusTopmostVisibleWindow();
            return;
        }

        RefreshTaskbar();
    }

    /// <summary>
    /// 작업 표시줄 버튼을 눌렀을 때의 동작입니다. 최소화된 창은 복원, 맨 앞 창은 최소화, 나머지는 앞으로 가져옵니다.
    /// </summary>
    public void ToggleFromTaskbar(RetroWindow window)
    {
        if (window == null)
        {
            return;
        }

        if (window.IsMinimized)
        {
            window.Show();
            FocusWindow(window);
        }
        else if (focusedWindow == window)
        {
            MinimizeWindow(window);
        }
        else
        {
            FocusWindow(window);
        }
    }

    public void SelectIcon(RetroDesktopIcon icon)
    {
        if (selectedIcon == icon)
        {
            return;
        }

        if (selectedIcon != null)
        {
            selectedIcon.SetSelected(false);
        }

        selectedIcon = icon;
        if (selectedIcon != null)
        {
            selectedIcon.SetSelected(true);
        }
    }

    public void ToggleStartMenu()
    {
        if (startMenu == null)
        {
            return;
        }

        if (startMenu.IsOpen)
        {
            startMenu.Close();
            return;
        }

        startMenu.Open();
    }

    /// <summary>
    /// 결제·판매 결과나 오류를 메시지 상자로 띄웁니다. 메시지 상자가 없으면 로그만 남깁니다.
    /// </summary>
    public void ShowMessage(string title, string message, RetroMessageIcon icon)
    {
        if (messageBox == null)
        {
            Debug.Log($"[LobbyComputer] {title}: {message}", this);
            return;
        }

        messageBox.Show(title, message, icon);

        // 오류·경고 상자는 요청이 거부됐다는 뜻이므로 거부 소리를 냅니다. 안내(Info) 상자는 각 사이트가 따로 소리를 정합니다.
        // 메시지 상자는 이 기기에서 컴퓨터를 쓰는 본인에게만 뜨므로 소리도 본인에게만 들립니다.
        if (icon != RetroMessageIcon.Info)
        {
            UISoundPlayback.Play(rejectedMessageClip);
        }
    }

    /// <summary>
    /// 시작 메뉴의 시스템 종료처럼 바탕화면에서 컴퓨터 사용을 끝낼 때 호출합니다.
    /// </summary>
    public void RequestExit()
    {
        services?.RequestExit();
    }

    // 빈 바탕화면이나 작업 표시줄 빈 곳을 누르면 아이콘 선택과 시작 메뉴를 해제합니다.
    // 창·아이콘 버튼·시작 메뉴처럼 자체 처리기가 있는 곳의 클릭은 여기까지 올라오지 않습니다.
    public void OnPointerDown(PointerEventData eventData)
    {
        SelectIcon(null);
        if (startMenu != null)
        {
            startMenu.Close();
        }
    }

    private void HandleServicesChanged()
    {
        ServicesChanged?.Invoke();
    }

    private void CloseTransientUI()
    {
        if (startMenu != null)
        {
            startMenu.Close();
        }

        if (messageBox != null)
        {
            messageBox.Close();
        }
    }

    // 창 레이어의 형제 순서상 가장 앞에 있는 보이는 창으로 포커스를 옮깁니다.
    private void FocusTopmostVisibleWindow()
    {
        RetroWindow topmost = null;
        if (windowLayer != null)
        {
            for (int i = windowLayer.childCount - 1; i >= 0; i--)
            {
                if (windowLayer.GetChild(i).TryGetComponent(out RetroWindow candidate) &&
                    candidate.IsOpen &&
                    !candidate.IsMinimized)
                {
                    topmost = candidate;
                    break;
                }
            }
        }

        FocusWindow(topmost);
    }

    private void RefreshTaskbar()
    {
        if (taskbar != null)
        {
            taskbar.Refresh();
        }
    }
}
