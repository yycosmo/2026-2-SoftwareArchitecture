using UnityEngine;

/// <summary>
/// 잠긴 문을 여는 데 소모되는 열쇠입니다. 범용이라 어느 잠긴 문이든 엽니다.
/// 수집품(ValuableItem)이므로 쓰지 않고 가져오면 값어치로 판매할 수 있습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class KeyItem : ValuableItem
{
}
