using System.Collections.Generic;

/// <summary>
/// 클리어 보상 합산에 포함된 아이템 하나의 표시용 데이터를 담습니다.
/// </summary>
public readonly struct ClearRewardItemData
{
    public ClearRewardItemData(string itemName, int value)
    {
        ItemName = itemName;
        Value = value;
    }

    /// <summary>
    /// 보상 화면 리스트에 표시할 아이템 이름입니다.
    /// </summary>
    public string ItemName { get; }

    /// <summary>
    /// 보상 합산에 반영된 아이템 값어치입니다.
    /// </summary>
    public int Value { get; }
}

/// <summary>
/// 클리어 보상 합산 결과와 총합 값을 담습니다.
/// </summary>
public sealed class ClearRewardResult
{
    readonly List<ClearRewardItemData> rewardItems = new();

    /// <summary>
    /// 보상 합산에 포함된 아이템 목록입니다.
    /// </summary>
    public IReadOnlyList<ClearRewardItemData> RewardItems => rewardItems;

    /// <summary>
    /// 모든 보상 아이템의 값어치 총합입니다.
    /// </summary>
    public int TotalValue { get; private set; }

    /// <summary>
    /// 보상 결과에 아이템 하나를 추가하고 총합을 갱신합니다.
    /// </summary>
    /// <param name="itemData">보상 합산에 추가할 아이템 데이터입니다.</param>
    public void AddItem(ClearRewardItemData itemData)
    {
        rewardItems.Add(itemData);
        TotalValue += itemData.Value;
    }
}
