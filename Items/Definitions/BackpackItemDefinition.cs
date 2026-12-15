using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 장착 가능한 가방을 정의합니다. 적재량은 칸 수(BackpackStorage.Capacity)로만 제한하고, 무게는 휴대 무게로 이동을 늦춥니다.
/// </summary>
[CreateAssetMenu(
    fileName = "BackpackItemDefinition",
    menuName = "Game/Items/Backpack Item Definition")]
public sealed class BackpackItemDefinition : ItemDefinition
{
    protected override void ValidateSpecific(
        InventoryItem item,
        List<string> errors)
    {
        if (item != null && !(item is BackpackItem))
        {
            errors.Add("프리팹의 아이템 타입이 BackpackItem이 아닙니다.");
        }
    }
}
