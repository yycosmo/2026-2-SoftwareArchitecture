using UnityEngine;

/// <summary>
/// 공격력과 타격 판정 기능을 제공하는 아이템의 계약을 정의합니다.
/// </summary>
public interface IAttackItem
{
    /// <summary>
    /// 아이템이 공격할 때 적용하는 공격력을 반환합니다.
    /// </summary>
    float AttackPower { get; }

    /// <summary>
    /// 다음 공격까지 필요한 최소 간격을 초 단위로 반환합니다.
    /// </summary>
    float AttackInterval { get; }

    /// <summary>
    /// 지금 들고 있는 자세의 히트박스를 월드 캡슐로 돌려줍니다. 히트박스가 없으면 false입니다.
    /// </summary>
    bool TryGetHitCapsule(out Vector3 start, out Vector3 end, out float radius);
}
