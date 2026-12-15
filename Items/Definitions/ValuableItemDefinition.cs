using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 판매와 탈출 보상에 포함되는 수집품의 값어치를 정의합니다.
/// 오르골(MusicBoxItemDefinition)처럼 사용 기능이 있는 수집품은 이 정의를 상속해 판매·의뢰·배치에 그대로 쓰입니다.
/// </summary>
[CreateAssetMenu(
    fileName = "ValuableItemDefinition",
    menuName = "Game/Items/Valuable Item Definition")]
public class ValuableItemDefinition : ItemDefinition
{
    [Header("수집품 설정")]
    [Tooltip("탈출 또는 판매 성공 시 지급할 값어치입니다.")]
    [SerializeField, Min(0)] private int value = 10;

    public int Value => value;

    protected override void ValidateSpecific(
        InventoryItem item,
        List<string> errors)
    {
        if (item != null && !(item is ValuableItem))
        {
            errors.Add("프리팹의 아이템 타입이 ValuableItem이 아닙니다.");
        }

        if (value < 0)
        {
            errors.Add("값어치는 0 이상이어야 합니다.");
        }
    }

    protected override void OnValidate()
    {
        base.OnValidate();
        value = Mathf.Max(0, value);
    }
}
