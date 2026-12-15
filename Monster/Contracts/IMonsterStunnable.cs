/// <summary>
/// [몬스터 기절] 섬광탄처럼 범위 효과가 몬스터를 일정 시간 멈추게 할 때 쓰는 계약입니다.
/// MonsterAIBase가 구현하므로 해골·집사·기사 모두 받을 수 있고, 몬스터 콜라이더에서 GetComponentInParent로 찾습니다.
/// 플레이어에는 없으므로 같은 Character 레이어를 겹침 검사해도 몬스터만 골라낼 수 있습니다.
/// </summary>
public interface IMonsterStunnable
{
    /// <summary>
    /// 몬스터를 seconds초 동안 기절시킵니다. State Authority(호스트)에서만 적용되며,
    /// 죽었거나 잠든(Dormant) 몬스터처럼 기절할 수 없는 상태면 false를 돌려줍니다.
    /// 이미 기절 중이면 남은 시간과 새 시간 중 긴 쪽을 씁니다.
    /// </summary>
    bool TryApplyStun(float seconds);
}
