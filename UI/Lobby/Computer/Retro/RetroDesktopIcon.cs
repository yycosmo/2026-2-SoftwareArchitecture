using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터] 바탕화면 아이콘입니다. 누르는 순간 선택 표시를 하고, 빠르게 두 번 클릭하면 연결된 창을 엽니다.
/// 더블클릭 판정은 입력 모듈 설정에 기대지 않고 이 컴포넌트가 직접 시간 간격으로 합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class RetroDesktopIcon : MonoBehaviour, IPointerDownHandler, IPointerClickHandler
{
    [Tooltip("[로비 컴퓨터] 더블클릭하면 RetroDesktop이 열 창입니다.")]
    [SerializeField] private RetroWindow targetWindow;

    [Tooltip("[로비 컴퓨터] 아이콘 그림입니다. 선택되면 RetroDesktopIcon이 선택 색을 곱해 파랗게 보이게 합니다.")]
    [SerializeField] private Image iconImage;

    [Tooltip("[로비 컴퓨터] 아이콘 이름 텍스트입니다. 선택되면 RetroDesktopIcon이 글자색을 바꿉니다.")]
    [SerializeField] private TMP_Text label;

    [Tooltip("[로비 컴퓨터] 선택됐을 때 이름 뒤에 켤 파란 배경입니다.")]
    [SerializeField] private Graphic labelHighlight;

    [Tooltip("[로비 컴퓨터] 두 번의 클릭을 더블클릭으로 볼 최대 간격(초)입니다.")]
    [Min(0.05f)]
    [SerializeField] private float doubleClickSeconds = 0.4f;

    [Tooltip("[로비 컴퓨터] 선택됐을 때 아이콘 그림에 곱할 색입니다.")]
    [SerializeField] private Color selectedIconTint = new(0.55f, 0.55f, 1f, 1f);

    [Tooltip("[로비 컴퓨터] 선택되지 않았을 때 이름 글자색입니다.")]
    [SerializeField] private Color normalLabelColor = Color.white;

    [Tooltip("[로비 컴퓨터] 선택됐을 때 이름 글자색입니다.")]
    [SerializeField] private Color selectedLabelColor = Color.white;

    private RetroDesktop desktop;
    // 이전 왼쪽 클릭 시각입니다. 음수면 직전 클릭이 없습니다.
    private float lastClickTime = -1f;

    public void Initialize(RetroDesktop owner)
    {
        desktop = owner;
        SetSelected(false);
    }

    public void SetSelected(bool selected)
    {
        if (iconImage != null)
        {
            iconImage.color = selected ? selectedIconTint : Color.white;
        }

        if (label != null)
        {
            label.color = selected ? selectedLabelColor : normalLabelColor;
        }

        if (labelHighlight != null)
        {
            labelHighlight.enabled = selected;
        }

        if (!selected)
        {
            lastClickTime = -1f;
        }
    }

    // 누르는 순간 이 아이콘을 선택합니다. 이 처리기가 누르기 이벤트를 받아 바탕화면(RetroDesktop.OnPointerDown)으로
    // 올라가지 않으므로, 두 번째 클릭 직전에 선택이 풀리면서 더블클릭 기록이 지워지는 일이 없습니다.
    public void OnPointerDown(PointerEventData eventData)
    {
        desktop?.SelectIcon(this);
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (desktop == null || eventData.button != PointerEventData.InputButton.Left)
        {
            return;
        }

        desktop.SelectIcon(this);
        float now = Time.unscaledTime;
        bool isDoubleClick = lastClickTime >= 0f && now - lastClickTime <= doubleClickSeconds;
        // 세 번째 클릭이 다시 더블클릭으로 잡히지 않도록 실행한 뒤에는 기록을 비웁니다.
        lastClickTime = isDoubleClick ? -1f : now;
        if (isDoubleClick)
        {
            desktop.OpenWindow(targetWindow);
        }
    }
}
