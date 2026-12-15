using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// 생성된 방의 가구에 귀중품과 열쇠를 스폰합니다. Host의 MansionGenerator가 방을 다 놓은 뒤에 부릅니다.
/// 저택 전체의 아이템 자리(ItemSpawnSpot)를 겹치지 않게 골라, 공용 풀에서 가중치로 뽑은 귀중품을 놓습니다.
/// 자리가 많은 방에 몰리지 않게, 아이템이 방당 최대 개수만큼 찬 방에는 일반 귀중품을 더 놓지 않습니다.
/// 납품하지 않은 의뢰가 요구하는 아이템은 가장 먼저 놓아 매 판 반드시 맵에 있게 하고,
/// 일반 귀중품으로는 다시 놓지 않아 의뢰 하나에 저택 전체에서 하나만 있게 합니다.
/// 잠긴 방은 다른 방보다 먼저 값어치가 최소값 이상인 귀중품으로 방당 최대 개수까지 채웁니다.
/// 아이템은 크기가 맞는 서랍·수납 칸 안에 놓고, 들어갈 칸이 없는 큰 아이템만 가구 위의 열린 자리에 놓습니다.
/// [의뢰] 저택에서 나온 아이템(놓은 아이템과 방 프리팹에 든 아이템)에는 이번 탐험 번호를 찍어, 이번 탐험에서 얻은 것만 의뢰로 인정되게 합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class MansionItemSpawner : MonoBehaviour
{
    // 아이템이 자리의 벽에 닿지 않게 두는 여유와, 자리 바닥에서 띄우는 높이입니다.
    private const float FitMargin = 0.02f;
    private const float SurfaceGap = 0.01f;

    [Tooltip("저택에서 나오는 귀중품의 공용 풀과 한 판에 놓을 개수입니다.")]
    [SerializeField] private MansionLootTable lootTable;
    [Tooltip("잠긴 방이 있을 때 그 방 밖의 서랍·수납 칸에 스폰할 열쇠 프리팹입니다.")]
    [SerializeField] private NetworkObject keyPrefab;

    private readonly Dictionary<NetworkObject, Bounds> measuredBounds = new();

    /// <summary>
    /// 의뢰 아이템을 놓으려면 이번 판에 반드시 있어야 하는 방 종류를 고릅니다.
    /// 그 아이템이 들어갈 자리가 있는 방 가운데 하나를 고르고, 전용 몬스터 방처럼 어차피 놓이는 방에 자리가 있으면 방을 더 고르지 않습니다.
    /// </summary>
    public List<int> FindRequestRooms(NetworkRunner runner, IReadOnlyList<MansionRoom> roomPrefabs)
    {
        List<int> result = new();
        foreach (ValuableItemDefinition requestItem in GetRequestItems(LobbyRequestBoard.Resolve(runner)))
        {
            List<int> candidates = new();
            bool isCovered = false;
            for (int i = 0; i < roomPrefabs.Count && !isCovered; i++)
            {
                if (!CanHold(roomPrefabs[i], requestItem))
                {
                    continue;
                }

                isCovered = roomPrefabs[i].IsRequired || result.Contains(i);
                candidates.Add(i);
            }

            if (!isCovered && candidates.Count > 0)
            {
                result.Add(candidates[Random.Range(0, candidates.Count)]);
            }
        }

        return result;
    }

    /// <summary>
    /// 잠글 수 있는 방 종류를 고릅니다. 잠긴 방에 놓을 귀중품이 들어가는 자리가 방당 최대 개수 이상인 방이어야
    /// 자리마다 들어갈 귀중품이 남아 잠긴 방을 항상 가득 채울 수 있습니다.
    /// </summary>
    public List<int> FindLockableRooms(IReadOnlyList<MansionRoom> roomPrefabs)
    {
        List<Bounds> rewards = new();
        foreach (MansionLootTable.Entry entry in lootTable.Entries)
        {
            if (entry.item != null && entry.weight > 0f && entry.item.Value >= lootTable.LockedRoomMinValue)
            {
                rewards.Add(Measure(entry.item.Prefab));
            }
        }

        List<int> result = new();
        for (int i = 0; i < roomPrefabs.Count; i++)
        {
            int spotCount = 0;
            foreach (ItemSpawnSpot spot in roomPrefabs[i].GetComponentsInChildren<ItemSpawnSpot>(true))
            {
                if (rewards.Exists(bounds => Fits(bounds, spot, out _)))
                {
                    spotCount++;
                }
            }

            if (spotCount >= lootTable.MaxItemsPerRoom)
            {
                result.Add(i);
            }
        }

        return result;
    }

    /// <summary>
    /// 의뢰 아이템, 열쇠, 잠긴 방 귀중품, 일반 귀중품 순으로 스폰합니다. lockedRoom은 잠긴 방의 번호이고 없으면 음수입니다.
    /// </summary>
    public void Spawn(NetworkRunner runner, IReadOnlyList<MansionRoom> rooms, int lockedRoom)
    {
        // [의뢰] 이번 탐험 번호입니다. 로비 세션이 없으면 0이라 어떤 의뢰에도 인정되지 않습니다.
        LobbyRequestBoard board = LobbyRequestBoard.Resolve(runner);
        int expedition = board != null ? board.CurrentExpedition : 0;

        // 방 프리팹에 처음부터 들어 있는 아이템(와인 저장고의 와인잔 등)도 이번 탐험에서 얻은 것으로 찍고, 그 방의 아이템 수로 셉니다.
        int[] roomItemCounts = new int[rooms.Count];
        for (int room = 0; room < rooms.Count; room++)
        {
            InventoryItem[] roomItems = rooms[room].GetComponentsInChildren<InventoryItem>(true);
            foreach (InventoryItem roomItem in roomItems)
            {
                roomItem.MarkFoundIn(expedition);
            }

            roomItemCounts[room] = roomItems.Length;
        }

        // 저택 전체의 빈 자리입니다. 섞어 두어 앞에서부터 찾아도 아이템이 방마다 퍼집니다.
        List<(int Room, ItemSpawnSpot Spot)> freeSpots = new();
        for (int room = 0; room < rooms.Count; room++)
        {
            foreach (ItemSpawnSpot spot in rooms[room].GetComponentsInChildren<ItemSpawnSpot>(true))
            {
                freeSpots.Add((room, spot));
            }
        }

        Shuffle(freeSpots);

        // 서랍·수납 칸 안의 자리를 먼저 찾고, 들어갈 칸이 없으면 가구 위의 열린 자리에 놓습니다.
        // allowsRoom이 허락하지 않는 방과 아이템이 roomLimit개 이상인 방의 자리는 건너뜁니다.
        bool TryPlace(NetworkObject prefab, System.Predicate<int> allowsRoom, int roomLimit)
        {
            Bounds bounds = Measure(prefab);
            Vector3 bottomCenter = bounds.center + Vector3.down * bounds.extents.y;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < freeSpots.Count; i++)
                {
                    (int room, ItemSpawnSpot spot) = freeSpots[i];
                    if (!allowsRoom(room) ||
                        roomItemCounts[room] >= roomLimit ||
                        spot.IsOpen != (pass == 1) ||
                        !Fits(bounds, spot, out bool isTurned))
                    {
                        continue;
                    }

                    Quaternion rotation = spot.transform.rotation *
                                          Quaternion.Euler(0f, isTurned ? 90f : 0f, 0f);
                    Vector3 position = spot.transform.position +
                                       Vector3.up * SurfaceGap -
                                       rotation * bottomCenter;
                    // 방을 꾸미며 자리에 다른 소품을 올려 두었으면 그 자리는 건너뜁니다.
                    if (Physics.CheckBox(
                            position + rotation * bounds.center,
                            bounds.extents,
                            rotation,
                            Physics.AllLayers,
                            QueryTriggerInteraction.Ignore))
                    {
                        continue;
                    }

                    runner.Spawn(
                        prefab,
                        position,
                        rotation,
                        onBeforeSpawned: (_, spawned) =>
                        {
                            if (spawned.TryGetComponent(out InventoryItem spawnedItem))
                            {
                                spawnedItem.MarkFoundIn(expedition);
                            }
                        });
                    freeSpots.RemoveAt(i);
                    roomItemCounts[room]++;
                    return true;
                }
            }

            return false;
        }

        // 큰 아이템은 들어갈 자리가 적으므로 의뢰 아이템은 큰 것부터 놓습니다.
        // 놓은 의뢰 아이템은 아래 일반 귀중품으로는 다시 놓지 않아 저택에 의뢰 수만큼만 있게 합니다.
        List<ValuableItemDefinition> requestItems = GetRequestItems(board);
        requestItems.Sort((left, right) =>
            Measure(right.Prefab).size.magnitude.CompareTo(Measure(left.Prefab).size.magnitude));
        int requestItemCount = 0;
        foreach (ValuableItemDefinition requestItem in requestItems)
        {
            if (TryPlace(requestItem.Prefab, _ => true, int.MaxValue))
            {
                requestItemCount++;
            }
            else
            {
                Debug.LogWarning(
                    $"{nameof(MansionItemSpawner)}: 의뢰 '{requestItem.DisplayName}'의 아이템을 놓을 자리가 맵에 없습니다.",
                    this);
            }
        }

        bool isKeyPlaced = lockedRoom >= 0 && TryPlace(keyPrefab, room => room != lockedRoom, int.MaxValue);

        // 일반 귀중품은 풀에서 가중치로 하나씩 뽑아 count개까지, 방당 최대 개수까지만 놓고 놓은 수를 돌려줍니다.
        // 들어갈 자리가 없던 아이템은 자리가 줄어들기만 하므로 다시 뽑지 않습니다.
        int PlaceLoot(List<MansionLootTable.Entry> pool, System.Predicate<int> allowsRoom, int count)
        {
            int placed = 0;
            while (placed < count && pool.Count > 0)
            {
                int pick = PickByWeight(pool);
                if (TryPlace(pool[pick].item.Prefab, allowsRoom, lootTable.MaxItemsPerRoom))
                {
                    placed++;
                }
                else
                {
                    pool.RemoveAt(pick);
                }
            }

            return placed;
        }

        List<MansionLootTable.Entry> candidates = new();
        foreach (MansionLootTable.Entry entry in lootTable.Entries)
        {
            if (entry.item != null && entry.weight > 0f && !requestItems.Contains(entry.item))
            {
                candidates.Add(entry);
            }
        }

        // 잠긴 방은 값어치가 최소값 이상인 귀중품으로 먼저 가득 채워, 열쇠로 열면 일반 방보다 좋은 귀중품이 나오게 합니다.
        // 잠긴 방에 못 들어간 귀중품도 다른 방에는 들어갈 수 있으므로 후보를 따로 복사해 씁니다.
        int lockedTargetCount = lockedRoom >= 0 ? lootTable.MaxItemsPerRoom - roomItemCounts[lockedRoom] : 0;
        int lockedItemCount = PlaceLoot(
            candidates.FindAll(entry => entry.item.Value >= lootTable.LockedRoomMinValue),
            room => room == lockedRoom,
            lockedTargetCount);

        // 잠긴 방에 놓은 수도 한 판 총수에 포함합니다. 잠긴 방은 이미 가득 차 나머지는 다른 방에 놓입니다.
        int targetCount = lootTable.RollItemCount();
        int itemCount = lockedItemCount + PlaceLoot(candidates, _ => true, targetCount - lockedItemCount);

        Debug.Log(
            $"{nameof(MansionItemSpawner)}: 탐험 {expedition}, 귀중품 {itemCount}/{targetCount}개, 의뢰 아이템 {requestItemCount}/{requestItems.Count}개, " +
            $"열쇠 {(lockedRoom < 0 ? "없음(잠긴 방 없음)" : isKeyPlaced ? "스폰" : "놓을 자리 없음")}, " +
            $"잠긴 방 귀중품 {lockedItemCount}/{lockedTargetCount}개",
            this);
    }

    // 납품하지 않은 의뢰가 요구하는 아이템 목록입니다. 로비 세션이 없으면 비어 있습니다.
    private static List<ValuableItemDefinition> GetRequestItems(LobbyRequestBoard board)
    {
        List<ValuableItemDefinition> items = new();
        if (board == null)
        {
            return items;
        }

        for (int i = 0; i < LobbyRequestBoard.RequestCapacity; i++)
        {
            if (board.TryGetRequest(i, out LobbyRequest request) &&
                board.IsPendingRequest(request) &&
                board.TryGetTargetItem(request, out ValuableItemDefinition target) &&
                target.Prefab != null)
            {
                items.Add(target);
            }
        }

        return items;
    }

    /// <summary>
    /// 방 종류의 아이템 자리 가운데 주어진 아이템이 들어가는 자리가 있는지 확인합니다.
    /// </summary>
    private bool CanHold(MansionRoom roomPrefab, ValuableItemDefinition item)
    {
        Bounds bounds = Measure(item.Prefab);
        foreach (ItemSpawnSpot spot in roomPrefab.GetComponentsInChildren<ItemSpawnSpot>(true))
        {
            if (Fits(bounds, spot, out _))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 아이템 프리팹의 모든 메시를 감싸는 상자를 프리팹 루트 기준으로 구합니다.
    /// </summary>
    private Bounds Measure(NetworkObject prefab)
    {
        if (measuredBounds.TryGetValue(prefab, out Bounds bounds))
        {
            return bounds;
        }

        Transform root = prefab.transform;
        Matrix4x4 worldToRoot = Matrix4x4.TRS(root.position, root.rotation, Vector3.one).inverse;
        bool hasPoint = false;
        foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            Bounds mesh = filter.sharedMesh.bounds;
            Matrix4x4 meshToRoot = worldToRoot * filter.transform.localToWorldMatrix;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = meshToRoot.MultiplyPoint3x4(mesh.center + Vector3.Scale(
                    mesh.extents,
                    new Vector3(
                        (corner & 1) == 0 ? -1f : 1f,
                        (corner & 2) == 0 ? -1f : 1f,
                        (corner & 4) == 0 ? -1f : 1f)));
                if (hasPoint)
                {
                    bounds.Encapsulate(point);
                }
                else
                {
                    bounds = new Bounds(point, Vector3.zero);
                    hasPoint = true;
                }
            }
        }

        measuredBounds.Add(prefab, bounds);
        return bounds;
    }

    /// <summary>
    /// 아이템이 자리의 공간에 들어가는지 확인합니다. 그대로는 안 들어가도 90도 돌리면 들어가면 isTurned가 true입니다.
    /// </summary>
    private static bool Fits(Bounds bounds, ItemSpawnSpot spot, out bool isTurned)
    {
        Vector3 item = bounds.size + Vector3.one * FitMargin;
        Vector3 space = spot.Size;
        isTurned = false;
        if (item.y > space.y)
        {
            return false;
        }

        if (item.x <= space.x && item.z <= space.z)
        {
            return true;
        }

        isTurned = true;
        return item.z <= space.x && item.x <= space.z;
    }

    /// <summary>
    /// 가중치에 비례해 항목 하나의 번호를 뽑습니다.
    /// </summary>
    private static int PickByWeight(List<MansionLootTable.Entry> entries)
    {
        float total = 0f;
        foreach (MansionLootTable.Entry entry in entries)
        {
            total += entry.weight;
        }

        float pick = Random.value * total;
        for (int i = 0; i < entries.Count; i++)
        {
            pick -= entries[i].weight;
            if (pick < 0f)
            {
                return i;
            }
        }

        return entries.Count - 1;
    }

    private static void Shuffle<T>(List<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
