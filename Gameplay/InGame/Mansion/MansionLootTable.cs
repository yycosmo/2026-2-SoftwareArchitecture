using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 저택에서 나오는 귀중품의 공용 풀과 한 판에 놓을 개수입니다.
/// InGame 씬의 MansionItemSpawner가 참조하며, 저택 전체의 아이템 자리에 가중치로 뽑은 귀중품을 놓되 한 방에는 방당 최대 개수까지만 놓습니다.
/// 잠긴 방은 값어치가 최소값 이상인 귀중품으로 먼저 가득 채워, 열쇠로 열면 일반 방보다 좋은 귀중품이 나옵니다.
/// </summary>
[CreateAssetMenu(
    fileName = "MansionLootTable",
    menuName = "Game/InGame/Mansion Loot Table")]
public sealed class MansionLootTable : ScriptableObject
{
    [Serializable]
    public sealed class Entry
    {
        [Tooltip("저택에서 나올 수 있는 귀중품입니다.")]
        public ValuableItemDefinition item;

        [Tooltip("뽑힐 가중치입니다. 클수록 자주 나오고, 0이면 나오지 않습니다.")]
        [Min(0f)]
        public float weight = 1f;
    }

    [Tooltip("저택 어디서나 나올 수 있는 귀중품과 각각이 뽑힐 가중치입니다.")]
    [SerializeField] private Entry[] entries = Array.Empty<Entry>();

    [Tooltip("한 판에 놓을 일반 귀중품 총수의 최소값입니다. 판마다 최소~최대 사이에서 무작위로 정합니다. 의뢰 아이템과 열쇠는 이 수와 별도로 놓습니다.")]
    [Min(0)]
    [SerializeField] private int minItemCount = 26;

    [Tooltip("한 판에 놓을 일반 귀중품 총수의 최대값입니다. 최소값보다 작으면 최소값에 맞춥니다.")]
    [Min(0)]
    [SerializeField] private int maxItemCount = 34;

    [Tooltip("한 방에 놓을 수 있는 아이템 수의 최대값입니다. 이만큼 찬 방에는 일반 귀중품을 더 놓지 않습니다. 의뢰 아이템·열쇠와 방 프리팹에 든 아이템은 이 수에 막히지 않지만 개수에는 포함합니다.")]
    [Min(1)]
    [SerializeField] private int maxItemsPerRoom = 4;

    [Tooltip("잠긴 방에 놓을 귀중품 값어치의 최소값입니다. 잠긴 방은 이 값 이상인 귀중품으로만 방당 최대 개수까지 먼저 채우고, 그 수는 한 판 총수에 포함합니다.")]
    [Min(0)]
    [SerializeField] private int lockedRoomMinValue = 15;

    public IReadOnlyList<Entry> Entries => entries;
    public int MaxItemsPerRoom => maxItemsPerRoom;
    public int LockedRoomMinValue => lockedRoomMinValue;

    /// <summary>
    /// 이번 판에 놓을 일반 귀중품 수를 최소~최대 사이에서 뽑습니다.
    /// </summary>
    public int RollItemCount()
    {
        return UnityEngine.Random.Range(minItemCount, maxItemCount + 1);
    }

    private void OnValidate()
    {
        maxItemCount = Mathf.Max(minItemCount, maxItemCount);
    }
}
