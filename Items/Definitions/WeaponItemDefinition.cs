using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 공격 가능한 아이템이 공유하는 전투 수치를 정의합니다.
/// </summary>
[CreateAssetMenu(
    fileName = "WeaponItemDefinition",
    menuName = "Game/Items/Weapon Item Definition")]
public sealed class WeaponItemDefinition : ItemDefinition
{
    [Header("무기 스탯")]
    [Tooltip("공격 한 번이 대상에게 주는 기본 피해량입니다.")]
    [SerializeField, Min(0f)] private float attackPower = 10f;

    [Tooltip("1초 동안 수행할 수 있는 공격 횟수입니다.")]
    [SerializeField, Min(0.01f)] private float attackSpeed = 1f;

    [Tooltip("공격이 대상 하나에 피해를 줄 때마다 소모하는 내구도입니다. 최대 내구도가 0이면 사용하지 않습니다.")]
    [SerializeField, Min(0f)] private float durabilityCostPerHit = 1f;

    public float AttackPower => attackPower;
    public float DurabilityCostPerHit => durabilityCostPerHit;
    public float AttackSpeed => attackSpeed;
    public float AttackInterval => 1f / attackSpeed;

    protected override void ValidateSpecific(
        InventoryItem item,
        List<string> errors)
    {
        if (item != null && !(item is WeaponItem))
        {
            errors.Add("프리팹의 아이템 타입이 WeaponItem이 아닙니다.");
        }

        if (attackPower < 0f)
        {
            errors.Add("공격력은 0 이상이어야 합니다.");
        }

        if (attackSpeed < 0.01f)
        {
            errors.Add("공격속도는 0.01 이상이어야 합니다.");
        }
    }

    protected override void OnValidate()
    {
        base.OnValidate();
        attackPower = Mathf.Max(0f, attackPower);
        attackSpeed = Mathf.Max(0.01f, attackSpeed);
        durabilityCostPerHit = Mathf.Max(0f, durabilityCostPerHit);
    }
}
