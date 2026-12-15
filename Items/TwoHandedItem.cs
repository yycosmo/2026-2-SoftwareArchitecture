using UnityEngine;

/// <summary>
/// 붙어 있는 인벤토리 아이템을 양손 아이템으로 표시합니다.
/// 들었을 때의 위치와 손잡이 지점은 TwoHandCarryPose의 값을 그대로 씁니다.
/// </summary>
[RequireComponent(typeof(InventoryItem))]
public sealed class TwoHandedItem : TwoHandCarryPose, ITwoHandedItem
{
}
