using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// [음료] 마시는 시간, 다 마신 뒤 PlayerStatus에 거는 강화(지속 시간, 이동 속도 배율, 달리기 스태미나 소모 배율),
/// 빈 캔을 던지는 속력과 사라지기까지 시간을 정의합니다. DrinkItem이 이 값을 씁니다.
/// </summary>
[CreateAssetMenu(
    fileName = "DrinkItemDefinition",
    menuName = "Game/Items/Drink Item Definition")]
public sealed class DrinkItemDefinition : ItemDefinition
{
    [Header("마시기")]
    [Tooltip("[음료] 좌클릭 뒤 DrinkItem이 다 마시고 강화를 걸기까지의 시간(초)입니다. 이 동안 달리지 못하고, 손에서 놓으면 취소됩니다.")]
    [SerializeField, Min(0f)] private float drinkSeconds = 1.5f;

    [Header("강화")]
    [Tooltip("[음료] 다 마신 뒤 강화가 유지되는 시간(초)입니다. 강화 중에 또 마시면 남은 시간을 이 값으로 다시 채웁니다.")]
    [SerializeField, Min(0f)] private float boostSeconds = 30f;

    [Tooltip("[음료] 강화 중 PlayerStatus.GetSpeed가 걷기·달리기·앉아 걷기 속도에 곱하는 배율입니다. 휴대 무게 감속은 그대로 적용됩니다.")]
    [SerializeField, Min(0f)] private float speedMultiplier = 1.25f;

    [Tooltip("[음료] 강화 중 달리기 스태미나 소모량에 곱하는 배율입니다. 0.5면 절반만 닳습니다. 점프 비용에는 적용하지 않습니다.")]
    [SerializeField, Min(0f)] private float staminaDrainMultiplier = 0.5f;

    [Header("빈 캔")]
    [Tooltip("[음료] 다 마신 순간 DrinkItem이 빈 캔을 시선 앞쪽으로 던지는 속력(m/s)입니다. 0이면 던지지 않고 그 자리에 떨어뜨립니다.")]
    [SerializeField, Min(0f)] private float emptyTossSpeed = 2f;

    [Tooltip("[음료] 바닥에 떨어진 빈 캔을 DrinkItem이 없애기까지 기다리는 시간(초)입니다. 그동안 아무도 줍거나 밀지 못합니다.")]
    [SerializeField, Min(0f)] private float emptyDespawnSeconds = 10f;

    public float DrinkSeconds => drinkSeconds;
    public float EmptyTossSpeed => emptyTossSpeed;
    public float EmptyDespawnSeconds => emptyDespawnSeconds;
    public float BoostSeconds => boostSeconds;
    public float SpeedMultiplier => speedMultiplier;
    public float StaminaDrainMultiplier => staminaDrainMultiplier;

    protected override void ValidateSpecific(
        InventoryItem item,
        List<string> errors)
    {
        if (item != null && !(item is DrinkItem))
        {
            errors.Add("프리팹의 아이템 타입이 DrinkItem이 아닙니다.");
        }
    }
}
