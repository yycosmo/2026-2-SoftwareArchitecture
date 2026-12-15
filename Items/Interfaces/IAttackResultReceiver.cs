/// <summary>
/// 공격 판정 결과를 공격에 사용한 아이템에 알리는 계약입니다.
/// PlayerCombat이 아이템별 후처리(예: 내구도 소모)를 알지 않도록 결과만 전달합니다.
/// </summary>
public interface IAttackResultReceiver
{
    /// <summary>
    /// 호스트에서 타격 판정이 끝난 직후 호출됩니다.
    /// </summary>
    /// <param name="appliedHitCount">실제로 피해가 적용된 대상 수입니다. 막힌 피해는 포함하지 않습니다.</param>
    void OnAttackImpactResolved(int appliedHitCount);
}
