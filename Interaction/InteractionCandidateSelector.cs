/// <summary>
/// 상호작용 후보의 우선순위 비교와 선택 고정 규칙을 제공합니다.
/// </summary>
internal static class InteractionCandidateSelector
{
    public const float SelectionStickiness = 0.1f;

    public static bool IsBetter(
        int candidatePriority,
        float candidateScore,
        int currentPriority,
        float currentScore)
    {
        return candidatePriority > currentPriority ||
               (candidatePriority == currentPriority &&
                candidateScore < currentScore);
    }

    public static bool ShouldKeepCurrent(
        float currentScore,
        float bestScore)
    {
        return currentScore <= bestScore + SelectionStickiness;
    }
}
