using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터] 포장대가 만드는 판매 상자의 정의입니다.
/// 가치는 상자마다 다르므로(포장한 아이템 합계) 정의에는 두지 않고 SalePackageItem이 복제합니다.
/// </summary>
[CreateAssetMenu(
    fileName = "SalePackageItemDefinition",
    menuName = "Game/Items/Sale Package Item Definition")]
public sealed class SalePackageItemDefinition : ItemDefinition
{
    protected override void ValidateSpecific(
        InventoryItem item,
        List<string> errors)
    {
        if (item != null && item is not SalePackageItem)
        {
            errors.Add("프리팹의 아이템 타입이 SalePackageItem이 아닙니다.");
        }
    }
}
