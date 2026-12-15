using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터] 시작 메뉴 Spawn Item 창에서 요청한 아이템을 State Authority에서 첫 배송 지점 둘레의 무작위 자리 위에서 떨어뜨립니다.
/// 요청은 LobbySessionCatalog.SpawnableItems 인덱스로 줄에 쌓이고, 같은 자리에 한꺼번에 떨어져 겹쳐 튀지 않도록 DropIntervalSeconds마다 하나씩 떨어뜨립니다.
/// 배송 지점이 없는 씬(인게임)에서는 줄을 남겨 두었다가 로비로 돌아오면 이어서 떨어뜨립니다. LobbyMarketGateway가 소유합니다.
/// </summary>
public sealed class LobbyItemSpawnService
{
    // 아이템을 하나씩 떨어뜨리는 간격(초)입니다. 트럭 없이 배송 상자를 떨어뜨리는 간격과 같습니다.
    private const float DropIntervalSeconds = 0.15f;

    // 배송 지점 위에서 떨어뜨리는 높이(m)입니다.
    private const float DropHeight = 1f;

    private readonly NetworkRunner runner;
    private readonly LobbySessionCatalog catalog;
    private readonly Queue<int> pendingItems = new();
    private int nextDropTick;

    public LobbyItemSpawnService(NetworkRunner runner, LobbySessionCatalog catalog)
    {
        this.runner = runner;
        this.catalog = catalog;
    }

    /// <summary>
    /// 아이템 하나를 떨어뜨릴 줄에 넣습니다. 클라이언트가 보낸 인덱스이므로 목록에 없거나 프리팹이 없으면 무시합니다.
    /// </summary>
    public void Enqueue(int itemIndex)
    {
        if (TryGetPrefab(itemIndex, out _))
        {
            pendingItems.Enqueue(itemIndex);
        }
    }

    /// <summary>
    /// 목록의 모든 아이템을 순서대로 떨어뜨릴 줄에 넣습니다.
    /// </summary>
    public void EnqueueAll()
    {
        for (int itemIndex = 0; itemIndex < catalog.SpawnableItems.Count; itemIndex++)
        {
            Enqueue(itemIndex);
        }
    }

    /// <summary>
    /// 떨어뜨릴 차례가 되면 줄의 맨 앞 아이템을 첫 배송 지점 위에 만듭니다. 배송 지점이 없으면 아무것도 하지 않습니다.
    /// </summary>
    public void Tick(IReadOnlyList<DeliveryDropPoint> dropPoints)
    {
        int now = runner.Tick;
        if (pendingItems.Count == 0 ||
            dropPoints == null ||
            dropPoints.Count == 0 ||
            dropPoints[0] == null ||
            now < nextDropTick)
        {
            return;
        }

        nextDropTick = now + Mathf.CeilToInt(DropIntervalSeconds / runner.DeltaTime);
        TryGetPrefab(pendingItems.Dequeue(), out NetworkObject prefab);
        Vector3 position = dropPoints[0].GetRandomLandingPoint() + Vector3.up * DropHeight;
        Quaternion rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        LobbyDeliveryService.SpawnWorldItem(runner, prefab, position, rotation);
    }

    private bool TryGetPrefab(int itemIndex, out NetworkObject prefab)
    {
        IReadOnlyList<ItemDefinition> items = catalog.SpawnableItems;
        prefab = itemIndex >= 0 && itemIndex < items.Count && items[itemIndex] != null
            ? items[itemIndex].Prefab
            : null;
        return prefab != null;
    }
}
