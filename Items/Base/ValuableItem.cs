using Fusion;
using UnityEngine;

/// <summary>
/// 판매나 목표 수집에 사용할 수집품 아이템의 베이스입니다.
/// 값어치를 관리합니다.
/// </summary>
[DisallowMultipleComponent]
public class ValuableItem : InventoryItem, IRewardableItem, IValuableItem
{
    private ValuableItemDefinition ValuableDefinition =>
        Definition as ValuableItemDefinition;

    public int Value => ValuableDefinition != null
        ? ValuableDefinition.Value
        : 0;

    protected override void OnLocationChanged(
        ItemLocation previousLocation,
        ItemLocation nextLocation,
        NetworkObject previousContainer,
        NetworkObject nextContainer,
        Vector3 previousWorldPosition)
    {
        if (previousLocation == ItemLocation.World &&
            nextLocation == ItemLocation.Carry &&
            nextContainer != null)
        {
            ValuableItemEvents.PublishCollected(
                this,
                nextContainer,
                previousWorldPosition);
        }
    }
}
