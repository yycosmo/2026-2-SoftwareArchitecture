using System;
using System.Collections.Generic;
using Fusion;

public interface IClearRewardResultSource
{
    ClearRewardResult LastRewardResult { get; }
    event Action<ClearRewardResult> ClearCompleted;
}

/// <summary>
/// 확정된 탈출 탑승자와 짐칸 아이템으로 클리어 보상을 계산하고 결과를 발행합니다.
/// </summary>
public sealed class InGameRewardService : IClearRewardResultSource
{
    public ClearRewardResult LastRewardResult { get; private set; }
    public event Action<ClearRewardResult> ClearCompleted;

    public void Calculate(
        IReadOnlyList<PlayerInventory> boardedInventories,
        IReadOnlyList<NetworkObject> trunkItems)
    {
        LastRewardResult = ClearRewardCalculator.Calculate(
            boardedInventories,
            trunkItems);
        ClearCompleted?.Invoke(LastRewardResult);
    }
}
