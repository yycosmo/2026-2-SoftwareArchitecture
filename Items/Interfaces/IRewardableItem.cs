/// <summary>
/// 탈출 보상 계산에 포함할 수 있는 아이템의 보상 가치를 정의합니다.
/// </summary>
public interface IRewardableItem
{
    /// <summary>
    /// 아이템이 제공하는 보상 가치를 반환합니다.
    /// </summary>
    int Value { get; }
}
