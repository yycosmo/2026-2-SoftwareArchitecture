using Fusion;
using UnityEngine;

/// <summary>
/// [나침반] 납품하지 않은 의뢰 아이템 중 가장 가까운 것을 바늘로 가리키는 도구 아이템입니다. 로비 상점에서 삽니다.
/// 줍기·들기·내려놓기·씬 전환 이월은 InventoryItem 공통 기능을 그대로 쓰고, 사용(좌클릭) 기능과 고유 네트워크 상태는 없습니다.
/// 바늘 연출은 같은 프리팹의 CompassNeedle이 각 기기에서 계산하고, 대상 검색은 RequestItemLocator가 맡습니다.
/// 프리팹·정의·상점 등록은 Tools/Items/Build Compass(CompassItemBuilder)가 만듭니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject), typeof(CompassNeedle))]
public sealed class CompassItem : InventoryItem
{
}
