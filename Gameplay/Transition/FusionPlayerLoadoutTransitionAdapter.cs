using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// Fusion 플레이어 오브젝트와 인벤토리 구현을 씬 전환 스냅샷 계약에 연결합니다.
/// </summary>
internal sealed class FusionPlayerLoadoutTransitionAdapter :
    IPlayerLoadoutTransitionAdapter
{
    private readonly NetworkRunner runner;
    private readonly PlayerLoadoutSnapshotCapturer capturer;
    private readonly PlayerLoadoutSnapshotRestorer restorer;

    public FusionPlayerLoadoutTransitionAdapter(
        NetworkRunner networkRunner,
        ItemPersistenceCatalog persistenceCatalog)
    {
        runner = networkRunner ??
                 throw new ArgumentNullException(nameof(networkRunner));
        if (persistenceCatalog == null)
        {
            throw new ArgumentNullException(nameof(persistenceCatalog));
        }

        capturer = new PlayerLoadoutSnapshotCapturer(
            runner,
            persistenceCatalog);
        restorer = new PlayerLoadoutSnapshotRestorer(
            runner,
            persistenceCatalog);
    }

    public bool HasSceneAuthority =>
        runner != null &&
        runner.IsRunning &&
        runner.IsSceneAuthority;

    public IEnumerable<SceneTransitionCaptureTarget> CaptureTargets
    {
        get
        {
            if (runner == null || !runner.IsRunning)
            {
                yield break;
            }

            foreach (PlayerRef player in runner.ActivePlayers)
            {
                yield return new SceneTransitionCaptureTarget(
                    ResolveKey(player),
                    runner.GetPlayerObject(player),
                    true,
                    0f,
                    $"Player {player}");
            }

            // [재접속 유예] 끊긴 채 남아 있던 아바타의 소지품도 키로 들고 가, 주인이 다음 씬에서 돌아오면 되돌려 줍니다.
            PlayerRebindService rebindService = runner.GetComponent<PlayerRebindService>();
            if (rebindService == null)
            {
                yield break;
            }

            foreach (PlayerConnectionPresence presence in rebindService.DisconnectedAvatars)
            {
                yield return new SceneTransitionCaptureTarget(
                    presence.Key,
                    presence.Object,
                    false,
                    presence.RemainingGraceSeconds,
                    $"Player {presence.Key} (끊김)");
            }
        }
    }

    public PlayerKey ResolveKey(PlayerRef player)
    {
        PlayerRebindService rebindService =
            runner != null ? runner.GetComponent<PlayerRebindService>() : null;
        if (rebindService != null &&
            rebindService.TryGetPlayerKey(player, out PlayerKey key) &&
            key.IsValid)
        {
            return key;
        }

        // 접속 토큰을 읽지 못해도 연결이 유지되는 씬 전환에서는 PlayerRef가 같으므로 대체 키로 이어 줍니다.
        return PlayerKey.FromPlayerRef(player);
    }

    public bool TryCapturePlayer(
        SceneTransitionCaptureTarget target,
        out SceneTransitionPlayerSnapshot snapshot)
    {
        NetworkObject playerObject = target.PlayerObject;
        if (!capturer.TryCapturePlayerObject(target.Label, playerObject, out snapshot))
        {
            return false;
        }

        VehicleBoardingState vehicle = FindSceneVehicle();
        if (!snapshot.HasDied && vehicle != null)
        {
            snapshot.VehicleSeatIndex = vehicle.GetSeatIndex(playerObject);
        }

        return true;
    }

    public bool TryRestorePlayer(
        PlayerRef player,
        SceneTransitionPlayerSnapshot snapshot)
    {
        // 탑승 시 활성 손전등을 끄므로 로드아웃을 먼저 복원합니다.
        bool didRestore = restorer.TryRestorePlayer(player, snapshot);
        if (snapshot == null || snapshot.VehicleSeatIndex < 0)
        {
            return didRestore;
        }

        VehicleBoardingState vehicle = FindSceneVehicle();
        NetworkObject playerObject = runner.GetPlayerObject(player);
        if (vehicle == null ||
            !vehicle.TryRestoreBoarding(playerObject, snapshot.VehicleSeatIndex))
        {
            Debug.LogWarning(
                $"{nameof(SceneTransitionStateService)}: Player {player}를 {snapshot.VehicleSeatIndex}번 좌석에 복원하지 못해 차 밖에서 시작합니다.");
        }

        return didRestore;
    }

    /// <summary>
    /// 출발이 확정된 차량의 짐칸 아이템을 짐칸 기준 위치와 함께 캡처합니다.
    /// 출발하지 않은 전환(전원 사망 등)에서는 짐칸을 이어받지 않습니다.
    /// </summary>
    public SceneTransitionCargoSnapshot[] CaptureVehicleCargo()
    {
        VehicleBoardingState vehicle = FindSceneVehicle();
        if (vehicle == null ||
            !vehicle.DepartureConfirmed ||
            !vehicle.TryGetComponent(out VehicleTrunk trunk))
        {
            return null;
        }

        List<NetworkObject> items = new();
        trunk.CollectItems(items);
        List<SceneTransitionCargoSnapshot> cargo = new(items.Count);
        Transform trunkTransform = trunk.transform;
        foreach (NetworkObject itemObject in items)
        {
            SceneTransitionItemSnapshot item = capturer.CaptureItem(
                itemObject,
                "Vehicle Trunk");
            if (item == null)
            {
                continue;
            }

            cargo.Add(new SceneTransitionCargoSnapshot
            {
                Item = item,
                LocalPosition = trunkTransform.InverseTransformPoint(
                    itemObject.transform.position),
                LocalRotation = Quaternion.Inverse(trunkTransform.rotation) *
                                itemObject.transform.rotation
            });
        }

        return cargo.Count > 0 ? cargo.ToArray() : null;
    }

    public void RestoreVehicleCargo(SceneTransitionCargoSnapshot[] cargo)
    {
        VehicleBoardingState vehicle = FindSceneVehicle();
        if (vehicle == null ||
            !vehicle.TryGetComponent(out VehicleTrunk trunk))
        {
            Debug.LogError(
                $"{nameof(SceneTransitionStateService)}: 새 씬에 짐칸이 있는 차량이 없어 짐칸 아이템 {cargo.Length}개를 제외합니다.");
            return;
        }

        restorer.RestoreCargo(trunk.transform, cargo);
    }

    /// <summary>
    /// 현재 씬에 배치된 차량입니다. 캡처 시점에는 이전 씬, 복원 시점에는 새 씬의 차량이 하나만 존재합니다.
    /// </summary>
    private static VehicleBoardingState FindSceneVehicle()
    {
        return UnityEngine.Object.FindAnyObjectByType<VehicleBoardingState>();
    }
}

internal sealed class PlayerLoadoutSnapshotCapturer
{
    private readonly NetworkRunner runner;
    private readonly ItemPersistenceCatalog catalog;

    public PlayerLoadoutSnapshotCapturer(
        NetworkRunner networkRunner,
        ItemPersistenceCatalog persistenceCatalog)
    {
        runner = networkRunner;
        catalog = persistenceCatalog;
    }

    /// <summary>
    /// 이미 알고 있는 플레이어 오브젝트에서 로드아웃을 캡처합니다.
    /// </summary>
    public bool TryCapturePlayerObject(
        string playerLabel,
        NetworkObject playerObject,
        out SceneTransitionPlayerSnapshot snapshot)
    {
        snapshot = null;
        if (playerObject == null ||
            !playerObject.IsValid ||
            !playerObject.TryGetComponent(out PlayerInventory inventory) ||
            !playerObject.TryGetComponent(out PlayerBackpack backpack))
        {
            return false;
        }

        snapshot = new SceneTransitionPlayerSnapshot
        {
            CarrySlots = new SceneTransitionItemSnapshot[
                PlayerInventory.CarrySlotCount],
            ForcedCarry = CaptureItem(
                inventory.ForcedCarryObject,
                $"{playerLabel} ForcedCarry"),
            EquippedBackpack = CaptureItem(
                backpack.EquippedBackpackObject,
                $"{playerLabel} Equipped"),
            HasDied = playerObject.TryGetComponent(out PlayerStatus status) &&
                      status.IsDead,
            AppearanceIndex =
                playerObject.TryGetComponent(out PlayerAppearance appearance) &&
                appearance.HasAppearance
                    ? appearance.AppearanceIndex
                    : -1
        };

        for (int index = 0;
             index < PlayerInventory.CarrySlotCount;
             index++)
        {
            snapshot.CarrySlots[index] = CaptureItem(
                inventory.GetCarryItem(index),
                $"{playerLabel} Carry[{index}]");
        }

        return true;
    }

    public SceneTransitionItemSnapshot CaptureItem(
        NetworkObject itemObject,
        string location)
    {
        if (itemObject == null)
        {
            return null;
        }

        if (!itemObject.TryGetComponent(out InventoryItem item) ||
            string.IsNullOrWhiteSpace(item.PersistenceId) ||
            !catalog.TryGetPrefab(item.PersistenceId, out _))
        {
            Debug.LogError(
                $"{nameof(SceneTransitionStateService)}: '{itemObject.name}'의 영속 ID를 찾지 못해 {location} 항목을 제외합니다.",
                itemObject);
            return null;
        }

        // [의뢰] 의뢰가 그 탐험에서 얻은 아이템만 인정하므로, 다시 생성해도 얻은 탐험 번호가 이어지게 저장합니다.
        SceneTransitionItemSnapshot snapshot = new()
        {
            PersistenceId = item.PersistenceId,
            FoundExpedition = item.FoundExpedition
        };

        // 새 씬에서 아이템을 다시 생성해도 소모한 내구도가 최대치로 돌아가지 않도록 저장합니다.
        if (itemObject.TryGetComponent(out ItemDurability durability) &&
            durability.HasDurability)
        {
            snapshot.Durability = durability.Current;
        }

        // [로비 컴퓨터 포장] 판매 상자는 상자마다 가치·무게가 달라 정의만으로 되살릴 수 없으므로 함께 저장합니다.
        if (item is SalePackageItem salePackage)
        {
            snapshot.PackedValue = salePackage.PackedValue;
            snapshot.PackedWeight = salePackage.PackedWeight;
            snapshot.PackedItemCount = salePackage.PackedItemCount;

            // [의뢰] 상자를 발송했을 때 의뢰가 완료되도록 포장할 때 기록한 의뢰 ID도 저장합니다.
            snapshot.RequestIds = new int[SalePackageItem.RequestIdCapacity];
            for (int index = 0; index < SalePackageItem.RequestIdCapacity; index++)
            {
                snapshot.RequestIds[index] = salePackage.GetRequestId(index);
            }
        }

        if (!itemObject.TryGetComponent(out BackpackStorage storage))
        {
            return snapshot;
        }

        snapshot.StorageSlots =
            new SceneTransitionItemSnapshot[BackpackStorage.Capacity];
        for (int index = 0;
             index < BackpackStorage.Capacity;
             index++)
        {
            snapshot.StorageSlots[index] = CaptureItem(
                storage.GetItem(index),
                $"{location} Backpack[{index}]");
        }

        return snapshot;
    }
}

internal sealed class PlayerLoadoutSnapshotRestorer
{
    private readonly NetworkRunner runner;
    private readonly TransitionItemFactory itemFactory;

    public PlayerLoadoutSnapshotRestorer(
        NetworkRunner networkRunner,
        ItemPersistenceCatalog persistenceCatalog)
    {
        runner = networkRunner;
        itemFactory = new TransitionItemFactory(
            networkRunner,
            persistenceCatalog);
    }

    public bool TryRestorePlayer(
        PlayerRef player,
        SceneTransitionPlayerSnapshot snapshot)
    {
        if (snapshot == null)
        {
            return false;
        }

        NetworkObject playerObject = runner.GetPlayerObject(player);
        if (playerObject == null ||
            !playerObject.TryGetComponent(out PlayerInventory inventory) ||
            !playerObject.TryGetComponent(out PlayerBackpack backpack))
        {
            return false;
        }

        RestoreBackpack(player, backpack, snapshot);
        RestoreCarrySlots(player, inventory, snapshot.CarrySlots);
        RestoreForcedCarry(player, inventory, snapshot.ForcedCarry);
        backpack.FinalizeRestoredLoadout();
        inventory.FinalizeRestoredLoadout();
        return true;
    }

    /// <summary>
    /// 메고 있던 가방과 내용물을 복원합니다. 가방은 항상 메고 있어야 하므로,
    /// 스냅샷에 가방이 없거나 복원에 실패하면 새 빈 가방을 줍니다.
    /// </summary>
    private void RestoreBackpack(
        PlayerRef player,
        PlayerBackpack backpackDomain,
        SceneTransitionPlayerSnapshot snapshot)
    {
        string location = $"Player {player} Equipped";
        NetworkObject backpack = itemFactory.SpawnItem(
            snapshot.EquippedBackpack,
            player,
            location);
        if (backpack != null &&
            backpackDomain.TryAssignRestoredBackpack(backpack))
        {
            RestoreStorageContents(
                snapshot.EquippedBackpack,
                backpack.GetComponent<BackpackStorage>(),
                player,
                location);
            return;
        }

        if (backpack != null)
        {
            itemFactory.DiscardSpawnedItem(backpack, location);
        }

        LogSkippedStorageContents(snapshot.EquippedBackpack, location);
        backpackDomain.GiveNewBackpack();
    }

    private void RestoreCarrySlots(
        PlayerRef player,
        PlayerInventory inventory,
        SceneTransitionItemSnapshot[] carrySlots)
    {
        if (carrySlots == null)
        {
            return;
        }

        for (int index = 0;
             index < Mathf.Min(
                 carrySlots.Length,
                 PlayerInventory.CarrySlotCount);
             index++)
        {
            string location = $"Player {player} Carry[{index}]";
            NetworkObject carryItem = itemFactory.SpawnItem(
                carrySlots[index],
                player,
                location);
            if (carryItem != null &&
                !inventory.TryAssignSpawnedCarryItem(index, carryItem))
            {
                itemFactory.DiscardSpawnedItem(carryItem, location);
            }
        }
    }

    private void RestoreForcedCarry(
        PlayerRef player,
        PlayerInventory inventory,
        SceneTransitionItemSnapshot forcedCarry)
    {
        string location = $"Player {player} ForcedCarry";
        NetworkObject forcedItem = itemFactory.SpawnItem(
            forcedCarry,
            player,
            location);
        if (forcedItem != null &&
            !inventory.TryAssignRestoredForcedCarryItem(forcedItem))
        {
            itemFactory.DiscardSpawnedItem(forcedItem, location);
        }
    }

    /// <summary>
    /// 짐칸 아이템을 새 씬 짐칸의 같은 위치에 월드 아이템으로 생성합니다.
    /// 겹친 자리는 아이템의 초기 배치 규칙이 위로 들어 올려 풀어 줍니다.
    /// </summary>
    public void RestoreCargo(
        Transform trunk,
        SceneTransitionCargoSnapshot[] cargo)
    {
        for (int index = 0; index < cargo.Length; index++)
        {
            SceneTransitionCargoSnapshot entry = cargo[index];
            string location = $"Vehicle Trunk[{index}]";
            NetworkObject itemObject = itemFactory.SpawnItem(
                entry.Item,
                PlayerRef.None,
                location,
                trunk.TransformPoint(entry.LocalPosition),
                trunk.rotation * entry.LocalRotation);
            if (itemObject != null &&
                itemObject.TryGetComponent(out BackpackStorage storage))
            {
                RestoreStorageContents(
                    entry.Item,
                    storage,
                    PlayerRef.None,
                    location);
            }
        }
    }

    private void RestoreStorageContents(
        SceneTransitionItemSnapshot snapshot,
        BackpackStorage backpack,
        PlayerRef inputAuthority,
        string location)
    {
        if (snapshot?.StorageSlots == null)
        {
            return;
        }

        for (int index = 0;
             index < Mathf.Min(
                 snapshot.StorageSlots.Length,
                 BackpackStorage.Capacity);
             index++)
        {
            string itemLocation = $"{location} Backpack[{index}]";
            NetworkObject child = itemFactory.SpawnItem(
                snapshot.StorageSlots[index],
                inputAuthority,
                itemLocation);
            if (child != null &&
                !backpack.TryAssignRestoredItem(index, child))
            {
                itemFactory.DiscardSpawnedItem(child, itemLocation);
            }
        }
    }

    private static void LogSkippedStorageContents(
        SceneTransitionItemSnapshot snapshot,
        string location)
    {
        if (snapshot?.StorageSlots == null)
        {
            return;
        }

        for (int index = 0;
             index < snapshot.StorageSlots.Length;
             index++)
        {
            SceneTransitionItemSnapshot child =
                snapshot.StorageSlots[index];
            if (child != null)
            {
                Debug.LogError(
                    $"{nameof(SceneTransitionStateService)}: 상위 가방 복원 실패로 '{child.PersistenceId}' {location} Backpack[{index}] 항목을 제외합니다.");
            }
        }
    }
}

internal sealed class TransitionItemFactory
{
    private readonly NetworkRunner runner;
    private readonly ItemPersistenceCatalog catalog;

    public TransitionItemFactory(
        NetworkRunner networkRunner,
        ItemPersistenceCatalog persistenceCatalog)
    {
        runner = networkRunner;
        catalog = persistenceCatalog;
    }

    public NetworkObject SpawnItem(
        SceneTransitionItemSnapshot snapshot,
        PlayerRef inputAuthority,
        string location)
        => SpawnItem(
            snapshot,
            inputAuthority,
            location,
            Vector3.zero,
            Quaternion.identity);

    public NetworkObject SpawnItem(
        SceneTransitionItemSnapshot snapshot,
        PlayerRef inputAuthority,
        string location,
        Vector3 position,
        Quaternion rotation)
    {
        if (snapshot == null)
        {
            return null;
        }

        if (!catalog.TryGetPrefab(
                snapshot.PersistenceId,
                out NetworkObject prefab))
        {
            Debug.LogError(
                $"{nameof(SceneTransitionStateService)}: '{snapshot.PersistenceId}' 프리팹을 찾지 못해 {location} 항목을 제외합니다.");
            return null;
        }

        NetworkObject itemObject = null;
        try
        {
            itemObject = runner.Spawn(
                prefab,
                position,
                rotation,
                inputAuthority);
            if (itemObject == null ||
                !itemObject.TryGetComponent(out InventoryItem item))
            {
                Debug.LogError(
                    $"{nameof(SceneTransitionStateService)}: '{snapshot.PersistenceId}' 생성에 실패해 {location} 항목을 제외합니다.");
                if (itemObject != null)
                {
                    runner.Despawn(itemObject);
                }
                return null;
            }

            if (itemObject.TryGetComponent(
                    out IResettableItemState resettableItem))
            {
                resettableItem.ResetItemStateForSceneTransition();
            }

            // [의뢰] 아이템을 얻은 탐험 번호를 되돌립니다.
            item.MarkFoundIn(snapshot.FoundExpedition);

            // Spawned에서 최대치로 초기화된 내구도를 저장된 값으로 되돌립니다.
            if (snapshot.Durability >= 0f &&
                itemObject.TryGetComponent(out ItemDurability durability))
            {
                durability.RestoreForSceneTransition(snapshot.Durability);
            }

            // [로비 컴퓨터 포장] 새로 생성한 판매 상자에 저장해 둔 포장 가치를 되돌립니다.
            if (snapshot.PackedValue >= 0 &&
                itemObject.TryGetComponent(out SalePackageItem salePackage))
            {
                salePackage.RestoreForSceneTransition(
                    snapshot.PackedValue,
                    snapshot.PackedWeight,
                    snapshot.PackedItemCount,
                    snapshot.RequestIds);
            }

            return itemObject;
        }
        catch (Exception exception)
        {
            if (itemObject != null)
            {
                runner.Despawn(itemObject);
            }
            Debug.LogError(
                $"{nameof(SceneTransitionStateService)}: '{snapshot.PersistenceId}' 생성 중 {location} 항목을 제외합니다.");
            Debug.LogException(exception);
            return null;
        }
    }

    public void DiscardSpawnedItem(
        NetworkObject itemObject,
        string location)
    {
        Debug.LogError(
            $"{nameof(SceneTransitionStateService)}: 컨테이너 연결에 실패해 {location} 항목을 제외합니다.");
        if (itemObject != null)
        {
            runner.Despawn(itemObject);
        }
    }
}
