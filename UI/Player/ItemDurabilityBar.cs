using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 아이템 슬롯의 잔여 내구도 슬라이더를 찾고 표시합니다. 가방 UI와 HUD 핫바가 함께 사용합니다.
/// </summary>
public static class ItemDurabilityBar
{
    // 각 슬롯의 직속 자식 중 잔여 내구도를 표시할 슬라이더 오브젝트 이름입니다.
    private const string ObjectName = "DurabilityBar";

    /// <summary>
    /// 슬롯의 직속 자식에서 내구도 슬라이더를 찾습니다. 표시 전용이므로 입력을 받지 않게 하고,
    /// 슬롯 버튼의 클릭을 가로채지 않도록 슬라이더 그래픽의 레이캐스트를 끕니다.
    /// </summary>
    public static Slider FindInSlot(GameObject slot, string ownerName)
    {
        Transform child = slot.transform.Find(ObjectName);
        if (child == null || !child.TryGetComponent(out Slider durabilityBar))
        {
            Debug.LogWarning(
                $"{ownerName}: '{slot.name}' 슬롯에 '{ObjectName}' 슬라이더가 없어 내구도를 표시하지 않습니다.",
                slot);
            return null;
        }

        durabilityBar.interactable = false;
        // 비활성 상태 색 전환으로 게이지가 회색으로 바뀌지 않게 합니다.
        durabilityBar.transition = Selectable.Transition.None;
        durabilityBar.wholeNumbers = false;
        durabilityBar.minValue = 0f;
        durabilityBar.maxValue = 1f;
        foreach (Graphic graphic in durabilityBar.GetComponentsInChildren<Graphic>(true))
        {
            graphic.raycastTarget = false;
        }

        return durabilityBar;
    }

    /// <summary>
    /// 내구도가 있는 아이템이면 슬라이더를 켜고 잔여 내구도를 표시하고, 아니면 끕니다.
    /// </summary>
    public static void Show(Slider durabilityBar, InventoryItemSnapshot source)
    {
        if (durabilityBar == null)
        {
            return;
        }

        bool showDurability = ShouldShow(source);
        durabilityBar.gameObject.SetActive(showDurability);
        if (showDurability)
        {
            durabilityBar.SetValueWithoutNotify(source.DurabilityRatio);
        }
    }

    /// <summary>
    /// 켜진 손전등처럼 스냅샷 갱신 없이 계속 소모되는 내구도를 다시 읽어 슬라이더에 반영합니다.
    /// </summary>
    public static void Refresh(Slider durabilityBar, InventoryItemSnapshot source)
    {
        if (durabilityBar != null &&
            source.HasDurability &&
            durabilityBar.gameObject.activeInHierarchy)
        {
            durabilityBar.SetValueWithoutNotify(source.DurabilityRatio);
        }
    }

    public static bool ShouldShow(InventoryItemSnapshot source)
    {
        return source.IsValid && source.HasDurability;
    }
}
