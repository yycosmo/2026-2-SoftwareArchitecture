using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 인벤토리 슬롯에 아이템 아이콘을 표시합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class InventoryItemSlotIcon : MonoBehaviour
{
    [Tooltip("아이템 아이콘을 표시할 이미지입니다.")]
    [SerializeField] private Image iconImage;

    /// <summary>
    /// 슬롯에 표시할 아이템을 설정합니다. 아이템이나 아이콘이 없으면 이미지를 숨깁니다.
    /// </summary>
    public void SetSource(InventoryItemSnapshot source)
    {
        // 씬 해제 때는 자식 오브젝트의 이미지가 이 컴포넌트보다 먼저 파괴될 수 있습니다.
        if (iconImage == null)
        {
            return;
        }

        Sprite icon = source.IsValid ? source.UIIcon : null;
        iconImage.sprite = icon;
        iconImage.enabled = icon != null;
    }

    /// <summary>
    /// 아이콘 색은 그대로 두고 투명도만 바꿉니다.
    /// </summary>
    public void SetAlpha(float alpha)
    {
        if (iconImage == null)
        {
            return;
        }

        Color color = iconImage.color;
        color.a = alpha;
        iconImage.color = color;
    }

    /// <summary>
    /// 표시 중인 아이콘을 비웁니다.
    /// </summary>
    public void Clear()
    {
        SetSource(default);
    }
}
