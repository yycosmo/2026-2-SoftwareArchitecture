using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 메인 메뉴 버튼의 포인터 호버 시각 효과를 제어합니다.
/// </summary>
[RequireComponent(typeof(Button))]
public sealed class MenuButtonHoverView : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [Tooltip("호버 시 버튼 문구 앞에 표시되는 선택 표시 텍스트입니다.")]
    [SerializeField] private TMP_Text prefixText;
    [Tooltip("버튼 문구를 표시하는 텍스트입니다.")]
    [SerializeField] private TMP_Text labelText;
    [Tooltip("평상시 버튼 문구 색상입니다.")]
    [SerializeField] private Color normalColor = Color.white;
    [Tooltip("호버 시 선택 표시와 버튼 문구 색상입니다.")]
    [SerializeField] private Color hoverColor = Color.red;

    private Button button;

    private void Awake()
    {
        button = GetComponent<Button>();
        SetHovered(false);
    }

    private void OnDisable()
    {
        SetHovered(false);
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (button != null && button.IsInteractable())
        {
            SetHovered(true);
        }
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        // 싱글 플레이처럼 누른 뒤 잠긴 버튼은, 씬 전환 암전 오버레이가 포인터를 가져가도 선택 표시를 유지합니다.
        if (button != null && !button.IsInteractable())
        {
            return;
        }

        SetHovered(false);
    }

    private void SetHovered(bool isHovered)
    {
        if (prefixText != null)
        {
            prefixText.color = hoverColor;
            prefixText.gameObject.SetActive(isHovered);
        }

        if (labelText != null)
        {
            labelText.color = isHovered ? hoverColor : normalColor;
        }
    }
}
