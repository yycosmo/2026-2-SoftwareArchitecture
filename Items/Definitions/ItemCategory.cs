using UnityEngine;

/// <summary>
/// 아이템 분류입니다. 책·보석처럼 여러 바리에이션(정의 에셋)이 있는 아이템을 하나로 묶을 때 씁니다.
/// 정의 에셋에는 숫자로 저장되므로 기존 값의 번호는 바꾸거나 지우지 말고, 새 분류는 끝에 새 번호로 추가합니다.
/// 쓰지 않게 된 분류의 번호도 다른 분류에 다시 쓰지 않습니다.
/// </summary>
public enum ItemCategory : byte
{
    [InspectorName("기본")]
    Default = 0,

    [InspectorName("책")]
    Book = 1,

    [InspectorName("보석")]
    Gem = 2,

    [InspectorName("화장품")]
    Cosmetics = 3,

    [InspectorName("와인")]
    WineBottle = 4,

    [InspectorName("양념병")]
    SpiceJar = 5,

    [InspectorName("식기")]
    Cutlery = 6,

    // 지금은 쓰는 아이템이 없습니다. 번호를 다시 쓰지 않도록 남겨 둡니다.
    [InspectorName("조각상")]
    Statue = 7
}
