using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// [설정 창] 설정 모달(메인 메뉴 Canvas/Modals/SettingsModal, GamePlayUI의 PauseMenuUI/SettingsModal)을 열고 닫습니다.
/// 메인 메뉴는 MainMenuUIController.OpenSettings가 SETTINGS 버튼과 상단 바 설정 버튼에서,
/// 로비·인게임은 PauseMenuUI가 ESC 패널의 Setting 버튼에서 Open을 부릅니다.
/// 모달 안의 언어 버튼은 Settings Generator(Kamgam)의 리졸버가 language 설정을 바꾸므로, 이 컴포넌트는 표시 여부만 다룹니다.
/// 모달을 닫으면 그 안의 리졸버가 모두 꺼지고, SettingsProvider의 AutoSaveOnClose가 설정을 저장합니다.
/// 항상 켜져 있는 오브젝트(메인 메뉴 Canvas, GamePlayUI의 PauseMenuUI)에 붙여 Awake에서 모달을 닫힌 상태로 맞춥니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class SettingsModalUI : MonoBehaviour
{
    [Tooltip("[설정 창] SettingsModalUI가 켜고 끄는 설정 모달 루트(Canvas/Modals/SettingsModal)입니다.")]
    [SerializeField] private GameObject modalRoot;

    [Tooltip("[설정 창] 누르면 SettingsModalUI가 모달을 닫는 버튼(설정 패널 오른쪽 위 X)입니다.")]
    [SerializeField] private Button closeButton;

    [Header("다른 패널 위에 그리기")]
    [Tooltip("[ESC 설정 창] 켜면 SettingsModalUI가 모달을 열 때마다 모달 루트에 중첩 Canvas를 붙여 sortingOrder로 앞에 그리고 클릭도 먼저 받게 합니다. 정렬 순서를 따로 쓰는 ESC 패널(PauseMenuUI, 100) 위에 띄울 때 켭니다. 메인 메뉴는 끕니다.")]
    [SerializeField] private bool drawOnTop;

    [Tooltip("[ESC 설정 창] drawOnTop을 켰을 때 SettingsModalUI가 모달 Canvas에 지정하는 정렬 순서입니다. PauseMenuUI의 pauseSortingOrder보다 크고 씬 전환 오버레이(32767)보다 작게 둡니다.")]
    [SerializeField] private int sortingOrder = 110;

    // drawOnTop일 때 모달 루트에 붙여 정렬 순서를 덮어쓰는 중첩 Canvas입니다. 처음 열 때 찾거나 추가합니다.
    private Canvas modalCanvas;

    /// <summary>
    /// 설정 모달이 지금 열려 있는지 알려줍니다.
    /// </summary>
    public bool IsOpen => modalRoot != null && modalRoot.activeSelf;

    private void Awake()
    {
        // 씬에 저장된 활성 상태와 관계없이 메인 메뉴는 설정 창이 닫힌 채로 시작합니다.
        if (modalRoot != null)
        {
            modalRoot.SetActive(false);
        }
    }

    private void OnEnable()
    {
        if (closeButton != null)
        {
            closeButton.onClick.AddListener(Close);
        }
    }

    private void OnDisable()
    {
        if (closeButton != null)
        {
            closeButton.onClick.RemoveListener(Close);
        }
    }

    /// <summary>
    /// 지금 화면 위에 설정 모달을 띄웁니다.
    /// </summary>
    public void Open()
    {
        if (modalRoot == null)
        {
            Debug.LogWarning($"{nameof(SettingsModalUI)}: 설정 모달 루트가 연결되지 않았습니다.", this);
            return;
        }

        modalRoot.SetActive(true);
        if (drawOnTop)
        {
            BringToFront();
        }

        ClearSelection();
    }

    /// <summary>
    /// 설정 모달을 닫습니다.
    /// </summary>
    public void Close()
    {
        if (modalRoot == null)
        {
            return;
        }

        modalRoot.SetActive(false);
        ClearSelection();
    }

    /// <summary>
    /// 모달을 같은 Canvas의 다른 패널(정렬 순서 100인 ESC 패널 등)보다 앞에 그리고 클릭도 먼저 받게 합니다.
    /// PauseMenuUI.BringToFront와 같은 방식으로 모달 루트에 중첩 Canvas와 GraphicRaycaster를 붙입니다.
    /// </summary>
    private void BringToFront()
    {
        if (modalCanvas == null)
        {
            if (!modalRoot.TryGetComponent(out modalCanvas))
            {
                modalCanvas = modalRoot.AddComponent<Canvas>();
            }

            // 중첩 Canvas 아래 버튼은 부모 Canvas의 GraphicRaycaster가 검사하지 않으므로 같은 오브젝트에 따로 붙입니다.
            if (!modalRoot.TryGetComponent(out GraphicRaycaster _))
            {
                modalRoot.AddComponent<GraphicRaycaster>();
            }
        }

        // 비활성 상태에서 지정한 overrideSorting은 다시 켜질 때 유지되지 않을 수 있어 루트를 켠 직후마다 다시 지정합니다.
        modalCanvas.overrideSorting = true;
        modalCanvas.sortingOrder = sortingOrder;
    }

    private static void ClearSelection()
    {
        // 누른 버튼의 선택 강조가 남지 않도록 MainMenuUIController와 같이 선택을 비웁니다.
        if (EventSystem.current != null)
        {
            EventSystem.current.SetSelectedGameObject(null);
        }
    }
}
