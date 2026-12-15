using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터] 바탕화면 위 옛날 윈도우풍 창입니다.
/// 제목 표시줄을 끌어 옮기고(바탕화면 창 영역 안으로 제한), 최소화·닫기 버튼과 클릭 시 앞으로 가져오기를 처리합니다.
/// 열기·닫기·포커스 판단은 RetroDesktop이 하고, 이 컴포넌트는 표시 상태와 입력만 다룹니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class RetroWindow : MonoBehaviour,
    IPointerDownHandler,
    IBeginDragHandler,
    IDragHandler,
    IEndDragHandler
{
    [Header("표시")]
    [Tooltip("[로비 컴퓨터] 제목 표시줄과 작업 표시줄 버튼에 표시할 창 이름입니다. 영어로 적으면 RetroWindow가 GameText 번역 표에서 현재 언어 이름으로 바꿔 표시합니다.")]
    [SerializeField] private string windowTitle = "Window";

    [Tooltip("[로비 컴퓨터] 제목 표시줄과 작업 표시줄 버튼에 표시할 작은 아이콘입니다.")]
    [SerializeField] private Sprite windowIcon;

    [Header("구성 요소")]
    [Tooltip("[로비 컴퓨터] 끌어서 창을 옮길 수 있는 제목 표시줄 영역입니다.")]
    [SerializeField] private RectTransform titleBar;

    [Tooltip("[로비 컴퓨터] 활성·비활성에 따라 RetroWindow가 색을 바꿀 제목 표시줄 배경입니다.")]
    [SerializeField] private Graphic titleBarBackground;

    [Tooltip("[로비 컴퓨터] 창 이름을 쓸 제목 텍스트입니다.")]
    [SerializeField] private TMP_Text titleText;

    [Tooltip("[로비 컴퓨터] 창 아이콘을 표시할 제목 표시줄 이미지입니다.")]
    [SerializeField] private Image titleIcon;

    [Tooltip("[로비 컴퓨터] 누르면 RetroDesktop.CloseWindow로 창을 닫는 버튼입니다.")]
    [SerializeField] private Button closeButton;

    [Tooltip("[로비 컴퓨터] 누르면 RetroDesktop.MinimizeWindow로 창을 작업 표시줄로 내리는 버튼입니다.")]
    [SerializeField] private Button minimizeButton;

    [Header("색")]
    [Tooltip("[로비 컴퓨터] 맨 앞 창의 제목 표시줄 색입니다.")]
    [SerializeField] private Color activeTitleColor = new(0f, 0f, 0.5f, 1f);

    [Tooltip("[로비 컴퓨터] 뒤에 있는 창의 제목 표시줄 색입니다.")]
    [SerializeField] private Color inactiveTitleColor = new(0.5f, 0.5f, 0.5f, 1f);

    [Tooltip("[로비 컴퓨터] 맨 앞 창의 제목 글자색입니다.")]
    [SerializeField] private Color activeTitleTextColor = Color.white;

    [Tooltip("[로비 컴퓨터] 뒤에 있는 창의 제목 글자색입니다.")]
    [SerializeField] private Color inactiveTitleTextColor = new(0.75f, 0.75f, 0.75f, 1f);

    private RetroDesktop desktop;
    private RectTransform rectTransform;
    private bool isDragging;
    // 드래그를 시작한 지점에서 창 위치까지의 거리입니다. 창이 마우스를 따라 같은 간격으로 움직이게 합니다.
    private Vector2 dragOffset;

    // 제목 표시줄과 작업 표시줄 버튼(RetroTaskbarButton)이 같은 이름을 쓰도록 현재 언어로 바꾼 창 이름을 돌려줍니다.
    public string Title => GameText.Get(windowTitle);
    public Sprite Icon => windowIcon;
    public bool IsOpen { get; private set; }
    public bool IsMinimized { get; private set; }

    /// <summary>
    /// RetroDesktop이 Awake에서 호출합니다. 아이콘을 적용하고 창을 닫힌 상태로 시작합니다.
    /// 제목은 창이 켜질 때와 언어가 바뀔 때 현재 언어로 씁니다.
    /// </summary>
    public void Initialize(RetroDesktop owner)
    {
        desktop = owner;
        rectTransform = transform as RectTransform;
        if (titleIcon != null)
        {
            titleIcon.sprite = windowIcon;
            titleIcon.enabled = windowIcon != null;
        }

        IsOpen = false;
        IsMinimized = false;
        gameObject.SetActive(false);
    }

    private void OnEnable()
    {
        if (closeButton != null)
        {
            closeButton.onClick.AddListener(HandleCloseClicked);
        }

        if (minimizeButton != null)
        {
            minimizeButton.onClick.AddListener(HandleMinimizeClicked);
        }

        // 창이 닫혀 있는 동안 바뀐 언어도 반영되도록 켜질 때마다 제목을 쓰고, 이후 변경은 알림으로 받습니다.
        GameText.AddLanguageChangedListener(HandleLanguageChanged);
        ApplyTitle();
    }

    private void OnDisable()
    {
        if (closeButton != null)
        {
            closeButton.onClick.RemoveListener(HandleCloseClicked);
        }

        if (minimizeButton != null)
        {
            minimizeButton.onClick.RemoveListener(HandleMinimizeClicked);
        }

        GameText.RemoveLanguageChangedListener(HandleLanguageChanged);
        isDragging = false;
    }

    private void HandleLanguageChanged(string language)
    {
        ApplyTitle();
    }

    private void ApplyTitle()
    {
        if (titleText != null)
        {
            titleText.text = Title;
        }
    }

    /// <summary>
    /// 창을 열거나 최소화를 풀어 화면에 보입니다. 포커스는 RetroDesktop이 정합니다.
    /// </summary>
    public void Show()
    {
        IsOpen = true;
        IsMinimized = false;
        gameObject.SetActive(true);
    }

    /// <summary>
    /// 창을 작업 표시줄로 내립니다. 열린 상태와 내용은 유지합니다.
    /// </summary>
    public void Minimize()
    {
        IsMinimized = true;
        gameObject.SetActive(false);
    }

    /// <summary>
    /// 창을 닫습니다. 다시 열면 닫기 전 내용 그대로 보입니다.
    /// </summary>
    public void Close()
    {
        IsOpen = false;
        IsMinimized = false;
        gameObject.SetActive(false);
    }

    public void SetActiveAppearance(bool isActive)
    {
        if (titleBarBackground != null)
        {
            titleBarBackground.color = isActive ? activeTitleColor : inactiveTitleColor;
        }

        if (titleText != null)
        {
            titleText.color = isActive ? activeTitleTextColor : inactiveTitleTextColor;
        }
    }

    // 창 안 아무 곳이나 누르면 맨 앞으로 가져옵니다. 버튼처럼 자체 처리기가 있는 곳은 각 버튼 동작만 실행됩니다.
    public void OnPointerDown(PointerEventData eventData)
    {
        desktop?.FocusWindow(this);
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        isDragging = false;
        RectTransform parent = rectTransform != null ? rectTransform.parent as RectTransform : null;
        // 제목 표시줄에서 시작한 드래그만 창 이동으로 씁니다. 창 내용의 드래그는 무시합니다.
        if (parent == null ||
            titleBar == null ||
            eventData.button != PointerEventData.InputButton.Left ||
            !RectTransformUtility.RectangleContainsScreenPoint(
                titleBar,
                eventData.pressPosition,
                eventData.pressEventCamera) ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                parent,
                eventData.position,
                eventData.pressEventCamera,
                out Vector2 pointerLocal))
        {
            return;
        }

        dragOffset = (Vector2)rectTransform.localPosition - pointerLocal;
        isDragging = true;
        desktop?.FocusWindow(this);
    }

    public void OnDrag(PointerEventData eventData)
    {
        RectTransform parent = rectTransform != null ? rectTransform.parent as RectTransform : null;
        if (!isDragging ||
            parent == null ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                parent,
                eventData.position,
                eventData.pressEventCamera,
                out Vector2 pointerLocal))
        {
            return;
        }

        rectTransform.localPosition = ClampInsideParent(parent, pointerLocal + dragOffset);
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        isDragging = false;
    }

    // 창 전체가 부모(창 레이어) 안에 남도록 위치를 제한합니다. 창이 부모보다 크면 왼쪽 위에 맞춥니다.
    private Vector3 ClampInsideParent(RectTransform parent, Vector2 desiredLocal)
    {
        Rect bounds = parent.rect;
        Vector2 size = rectTransform.rect.size;
        Vector2 pivot = rectTransform.pivot;
        float minX = bounds.xMin + size.x * pivot.x;
        float maxX = bounds.xMax - size.x * (1f - pivot.x);
        float minY = bounds.yMin + size.y * pivot.y;
        float maxY = bounds.yMax - size.y * (1f - pivot.y);
        float x = maxX >= minX ? Mathf.Clamp(desiredLocal.x, minX, maxX) : minX;
        float y = maxY >= minY ? Mathf.Clamp(desiredLocal.y, minY, maxY) : maxY;
        return new Vector3(x, y, rectTransform.localPosition.z);
    }

    private void HandleCloseClicked()
    {
        desktop?.CloseWindow(this);
    }

    private void HandleMinimizeClicked()
    {
        desktop?.MinimizeWindow(this);
    }
}
