using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// [로비 포장] 포장대에서 아이템 하나가 바뀐 판매 상자입니다.
/// 그 아이템의 가치·무게를 PackedValue·PackedWeight로 복제하고, 발송 구역(SalePlateItemFilter.SalePackagesOnly)에 놓이면 이 가치로 팔립니다.
/// 일반 수집품처럼 판매 가치(IRewardableItem)와 수집품 표시(IValuableItem)를 가집니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class SalePackageItem : InventoryItem, IRewardableItem, IValuableItem
{
    /// <summary>
    /// 포장한 아이템 가치의 합계입니다. State Authority가 생성 직전에 정합니다.
    /// </summary>
    [Networked] public int PackedValue { get; private set; }

    /// <summary>
    /// 포장한 아이템 무게의 합계입니다. 상자의 휴대 무게와 물리 질량으로 씁니다.
    /// </summary>
    [Networked] public float PackedWeight { get; private set; }

    // 생성 전에는 Networked 값을 읽을 수 없으므로 정의 무게로 봅니다.
    public override float Weight => Object != null && Object.IsValid
        ? Mathf.Max(0f, PackedWeight)
        : base.Weight;

    /// <summary>
    /// 포장한 아이템 수입니다. 씬 전환 스냅샷에 함께 저장합니다.
    /// </summary>
    [Networked] public int PackedItemCount { get; private set; }

    /// <summary>
    /// [의뢰] 판매 상자 하나에 기록할 수 있는 의뢰 ID 수입니다. Networked 배열 크기라 컴파일 시점에 고정됩니다.
    /// </summary>
    public const int RequestIdCapacity = 20;

    // [의뢰] 포장할 때 의뢰 아이템이 들어 있던 의뢰 ID입니다. 빈 칸은 0이며, 상자를 발송하면 LobbyRequestBoard가 이 의뢰들을 완료합니다.
    [Networked, Capacity(RequestIdCapacity)]
    private NetworkArray<int> RequestIds => default;

    // 생성 전이나 Despawn 뒤에는 Networked 값을 읽을 수 없으므로 0으로 봅니다.
    public int Value => Object != null && Object.IsValid
        ? Mathf.Max(0, PackedValue)
        : 0;

    /// <summary>
    /// [의뢰] 기록한 의뢰 ID를 읽습니다. 빈 칸이거나 상자가 유효하지 않으면 0입니다.
    /// </summary>
    public int GetRequestId(int index)
    {
        return Object != null &&
               Object.IsValid &&
               index >= 0 &&
               index < RequestIdCapacity
            ? RequestIds[index]
            : 0;
    }

    /// <summary>
    /// LobbyPackingService가 Spawn의 생성 전 콜백에서 호출해 포장 가치·무게와 완료할 의뢰 ID를 기록합니다.
    /// </summary>
    internal void InitializePackage(
        int packedValue,
        float packedWeight,
        int packedItemCount,
        IReadOnlyList<int> requestIds = null)
    {
        if (!HasStateAuthority)
        {
            return;
        }

        PackedValue = Mathf.Max(0, packedValue);
        PackedWeight = Mathf.Max(0f, packedWeight);
        PackedItemCount = Mathf.Max(0, packedItemCount);
        for (int index = 0; index < RequestIdCapacity; index++)
        {
            RequestIds.Set(index, requestIds != null && index < requestIds.Count ? requestIds[index] : 0);
        }
    }

    /// <summary>
    /// 씬 전환 스냅샷에서 다시 생성한 판매 상자의 가치·무게와 의뢰 ID를 되돌립니다.
    /// 생성(Spawned) 뒤에 무게가 바뀌므로 물리 질량도 다시 맞춥니다.
    /// </summary>
    internal void RestoreForSceneTransition(
        int packedValue,
        float packedWeight,
        int packedItemCount,
        IReadOnlyList<int> requestIds)
    {
        InitializePackage(packedValue, packedWeight, packedItemCount, requestIds);
        if (TryGetComponent(out WorldItemPhysics worldItemPhysics))
        {
            worldItemPhysics.RefreshMass();
        }
    }
}
