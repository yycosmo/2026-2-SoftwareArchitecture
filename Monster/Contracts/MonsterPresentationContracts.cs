/// <summary>
/// 몬스터의 구체 상태 머신을 노출하지 않고 표현 계층에 필요한 상태만 전달합니다.
/// </summary>
public readonly struct MonsterPresentationState
{
    public MonsterPresentationState(
        bool isChasing,
        bool isHitReacting,
        int hitReactionSequence)
    {
        IsChasing = isChasing;
        IsHitReacting = isHitReacting;
        HitReactionSequence = hitReactionSequence;
    }

    public bool IsChasing { get; }
    public bool IsHitReacting { get; }
    public int HitReactionSequence { get; }
}

public interface IMonsterPresentationStateSource
{
    MonsterPresentationState PresentationState { get; }
}
