using System;
using Fusion;
using UnityEngine;

/// <summary>
/// 플레이어가 항상 메고 있는 가방의 수명주기와, 이 플레이어가 열어 둔 가방 창의 네트워크 상태를 관리합니다.
/// 창으로 여는 가방은 자신이 멘 가방일 수도, 다른 플레이어가 멘 가방일 수도 있습니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerInventory), typeof(PlayerStatus))]
public sealed class PlayerBackpack : NetworkBehaviour, IPlayerBackpackView
{
    [Header("시작 가방")]
    [Tooltip("플레이어 생성 시 자동으로 스폰하고 장착할 가방 네트워크 프리팹입니다.")]
    [SerializeField] private NetworkObject startingBackpackPrefab;

    [Header("장착 위치")]
    [Tooltip("가방을 등에 멨을 때 붙는 위치입니다. 여기서의 미세 조정은 가방의 Back Offset이, 손에 들었을 때의 위치는 가방의 Carry Offset이 정합니다.")]
    [SerializeField] private Transform backpackBackPos;

    [Header("가방 창")]
    [Tooltip("다른 플레이어가 멘 가방의 창을 열어 둘 수 있는 최대 거리입니다. 이보다 멀어지면 창이 닫힙니다. 멘 플레이어 위치까지의 거리이며 단위는 m입니다.")]
    [SerializeField, Min(0f)] private float openedBackpackMaxDistance = 4f;

    [Tooltip("가방 창에서 아이템을 창 밖에 놓아 버릴 때 커서가 가리킨 방향으로 던지는 속력입니다. 1kg보다 무거운 아이템은 무게(kg)로 나눈 만큼만 받습니다. 0이면 던지지 않고 그 자리에서 떨어집니다. 단위는 m/s입니다.")]
    [SerializeField, Min(0f)] private float discardTossSpeed = 2f;

    [Networked] public NetworkObject EquippedBackpackObject { get; private set; }

    // 이 플레이어가 창을 열어 둔 가방입니다. 창이 닫혀 있으면 null입니다.
    [Networked] private NetworkObject OpenedBackpackObject { get; set; }

    // Tab으로 자신이 멘 가방을 열기 전에 들고 있던 핫바 칸입니다. 창을 닫으면 이 칸으로 돌아갑니다.
    [Networked] private HotbarSlot SlotBeforeOpen { get; set; }

    // 가방을 든 채 주운 아이템을 가방에 담을 때마다 늘어나며, 각 기기가 변화를 보고 담는 동작을 재생합니다.
    [Networked] public int PutSequence { get; private set; }

    private PlayerInventory inventory;
    private PlayerStatus status;
    private NetworkObject publishedEquippedObject;
    private NetworkObject publishedOpenedObject;
    private bool hasPublishedState;

    public bool IsOpen => OpenedBackpackObject != null;

    /// <summary>
    /// 가방 슬롯을 선택해 가방을 등에서 내려 앞으로 들고 있는지 여부입니다.
    /// </summary>
    public bool IsHeldInFront =>
        inventory != null &&
        inventory.ActiveHotbarSlot == HotbarSlot.Backpack;

    public event Action StateChanged;

    private void Awake()
    {
        inventory = GetComponent<PlayerInventory>();
        status = GetComponent<PlayerStatus>();
    }

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            OpenedBackpackObject = null;
        }

        PublishStateIfChanged(true);
    }

    public override void FixedUpdateNetwork()
    {
        if (HasStateAuthority && IsOpen &&
            (status == null || status.IsDead || status.IsBoarded || !CanKeepOpen()))
        {
            Close();
        }
    }

    public override void Render()
    {
        PublishStateIfChanged(false);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        hasPublishedState = false;
        publishedEquippedObject = null;
        publishedOpenedObject = null;
    }

    public bool TryGetStorage(out BackpackStorage storage)
    {
        storage = null;
        return EquippedBackpackObject != null &&
               EquippedBackpackObject.TryGetComponent(out storage) &&
               EquippedBackpackObject.TryGetComponent(out BackpackItem item) &&
               item.Location == ItemLocation.Equipped &&
               item.ContainerObject == Object;
    }

    /// <summary>
    /// 이 플레이어가 창을 열어 둔 가방의 저장소입니다. 창이 닫혀 있으면 false입니다.
    /// </summary>
    public bool TryGetOpenedStorage(out BackpackStorage storage)
    {
        storage = null;
        NetworkObject openedObject = OpenedBackpackObject;
        return openedObject != null &&
               openedObject.TryGetComponent(out storage);
    }

    /// <summary>
    /// 4번으로 가방을 든 채 줍는 아이템을 넣을 자리가 자신이 멘 가방에 있는지 반환합니다.
    /// </summary>
    internal bool HasRoomFor(NetworkObject itemObject)
    {
        return BackpackStorage.CanHold(itemObject) &&
               TryGetStorage(out BackpackStorage storage) &&
               storage.TryGetFirstEmptySlot(out _);
    }

    public bool TryGetEquippedPose(
        out Vector3 position,
        out Quaternion rotation)
    {
        if (backpackBackPos == null)
        {
            position = transform.position;
            rotation = transform.rotation;
            return false;
        }

        position = backpackBackPos.position;
        rotation = backpackBackPos.rotation;
        return true;
    }

    /// <summary>
    /// 다른 플레이어가 멘 가방의 창을 엽니다. 시선 검증을 마친 E 상호작용에서 호출합니다.
    /// </summary>
    internal bool TryOpenBackpack(NetworkObject backpackObject)
    {
        if (!CanOpen() ||
            backpackObject == null ||
            backpackObject == EquippedBackpackObject ||
            !IsWithinOpenRange(backpackObject))
        {
            return false;
        }

        OpenedBackpackObject = backpackObject;
        return true;
    }

    /// <summary>
    /// Tab으로 자신이 멘 가방을 4번 칸처럼 앞에 들고 창을 엽니다. 자신이 멘 가방은 이 방법으로만 엽니다.
    /// 창을 닫으면 열기 전에 들고 있던 칸으로 돌아갑니다.
    /// </summary>
    public void RequestOpen()
    {
        if (!HasInputAuthority || IsOpen)
        {
            return;
        }

        if (HasStateAuthority)
        {
            OpenEquipped();
        }
        else
        {
            RPC_Open();
        }
    }

    public void RequestClose()
    {
        if (!HasInputAuthority || !IsOpen)
        {
            return;
        }

        if (HasStateAuthority)
        {
            Close();
        }
        else
        {
            RPC_Close();
        }
    }

    public void RequestSwap(int backpackSlotIndex, int carrySlotIndex)
    {
        if (!HasInputAuthority ||
            !IsValidBackpackSlot(backpackSlotIndex) ||
            !IsValidCarrySlot(carrySlotIndex) ||
            !TryGetOpenedStorage(out BackpackStorage storage))
        {
            return;
        }

        NetworkId seenItem = GetItemId(storage.GetItem(backpackSlotIndex));
        if (HasStateAuthority)
        {
            ApplySwap(backpackSlotIndex, carrySlotIndex, seenItem);
        }
        else
        {
            RPC_Swap(backpackSlotIndex, carrySlotIndex, seenItem);
        }
    }

    /// <summary>
    /// 가방 안 두 칸의 아이템을 맞바꿉니다. 한쪽이 비어 있으면 그 칸으로 옮깁니다.
    /// </summary>
    public void RequestSwapBackpackSlots(int firstSlotIndex, int secondSlotIndex)
    {
        if (!HasInputAuthority ||
            firstSlotIndex == secondSlotIndex ||
            !IsValidBackpackSlot(firstSlotIndex) ||
            !IsValidBackpackSlot(secondSlotIndex) ||
            !TryGetOpenedStorage(out BackpackStorage storage))
        {
            return;
        }

        NetworkId seenFirstItem = GetItemId(storage.GetItem(firstSlotIndex));
        NetworkId seenSecondItem = GetItemId(storage.GetItem(secondSlotIndex));
        if (HasStateAuthority)
        {
            ApplySwapBackpackSlots(
                firstSlotIndex,
                secondSlotIndex,
                seenFirstItem,
                seenSecondItem);
        }
        else
        {
            RPC_SwapBackpackSlots(
                firstSlotIndex,
                secondSlotIndex,
                seenFirstItem,
                seenSecondItem);
        }
    }

    /// <summary>
    /// 휴대 슬롯 두 칸의 아이템을 맞바꿉니다. 한쪽이 비어 있으면 그 칸으로 옮깁니다.
    /// </summary>
    public void RequestSwapCarrySlots(int firstSlotIndex, int secondSlotIndex)
    {
        if (!HasInputAuthority ||
            firstSlotIndex == secondSlotIndex ||
            !IsValidCarrySlot(firstSlotIndex) ||
            !IsValidCarrySlot(secondSlotIndex))
        {
            return;
        }

        if (HasStateAuthority)
        {
            ApplySwapCarrySlots(firstSlotIndex, secondSlotIndex);
        }
        else
        {
            RPC_SwapCarrySlots(firstSlotIndex, secondSlotIndex);
        }
    }

    /// <summary>
    /// 창을 열어 둔 가방의 한 칸에 든 아이템을 가방 밖 바닥에 떨어뜨립니다.
    /// </summary>
    /// <param name="viewDirection">시선 기준으로 떨어뜨릴 방향입니다. 가방 창에서 커서가 가리킨 쪽입니다.</param>
    public void RequestDropFromOpenedBackpack(
        int backpackSlotIndex,
        Vector3 viewDirection)
    {
        if (!HasInputAuthority ||
            !IsValidBackpackSlot(backpackSlotIndex) ||
            !TryGetOpenedStorage(out BackpackStorage storage))
        {
            return;
        }

        NetworkId seenItem = GetItemId(storage.GetItem(backpackSlotIndex));
        if (HasStateAuthority)
        {
            ApplyDropFromOpenedBackpack(
                backpackSlotIndex,
                seenItem,
                viewDirection);
        }
        else
        {
            RPC_DropFromOpenedBackpack(
                backpackSlotIndex,
                seenItem,
                viewDirection);
        }
    }

    /// <summary>
    /// 가방 창이 열려 있는 동안 손 칸 한 칸에 든 아이템을 바닥에 떨어뜨립니다.
    /// </summary>
    /// <param name="viewDirection">시선 기준으로 떨어뜨릴 방향입니다. 가방 창에서 커서가 가리킨 쪽입니다.</param>
    public void RequestDropCarrySlot(int carrySlotIndex, Vector3 viewDirection)
    {
        if (!HasInputAuthority || !IsValidCarrySlot(carrySlotIndex))
        {
            return;
        }

        if (HasStateAuthority)
        {
            ApplyDropCarrySlot(carrySlotIndex, viewDirection);
        }
        else
        {
            RPC_DropCarrySlot(carrySlotIndex, viewDirection);
        }
    }

    public bool InitializeDefaultLoadout()
    {
        if (!HasStateAuthority)
        {
            return false;
        }

        OpenedBackpackObject = null;
        SpawnAndEquipStartingBackpack();
        return EquippedBackpackObject != null;
    }

    public bool TryAssignRestoredBackpack(NetworkObject backpackObject)
    {
        if (!HasStateAuthority || EquippedBackpackObject != null ||
            !TryGetAuthorityItem(backpackObject, out InventoryItem item) ||
            item is not BackpackItem ||
            !backpackObject.TryGetComponent<BackpackStorage>(out _) ||
            !item.IsWorldItemReadyAndFree ||
            !item.TryMoveToContainer(ItemLocation.Equipped, Object))
        {
            return false;
        }

        EquippedBackpackObject = backpackObject;
        return true;
    }

    public void FinalizeRestoredLoadout()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        OpenedBackpackObject = null;
    }

    public void GiveNewBackpack()
    {
        if (HasStateAuthority)
        {
            SpawnAndEquipStartingBackpack();
        }
    }

    /// <summary>
    /// 4번으로 가방을 든 채 주운 월드 아이템을 손 칸을 거치지 않고 자신이 멘 가방에 넣습니다.
    /// </summary>
    internal bool TryStoreWorldItem(NetworkObject itemObject)
    {
        if (!HasStateAuthority ||
            !TryGetStorage(out BackpackStorage storage) ||
            !BackpackTransferTransaction.StoreWorldItem(storage, itemObject))
        {
            return false;
        }

        PutSequence++;
        return true;
    }

    /// <summary>
    /// 세션을 떠나 사라지는 플레이어의 가방을 함께 없앱니다. 내용물은 먼저 PlayerInventory.DropAllItem이 바닥에 내려놓습니다.
    /// </summary>
    internal void DespawnEquippedBackpack()
    {
        if (!HasStateAuthority || EquippedBackpackObject == null)
        {
            return;
        }

        Close();
        Runner.Despawn(EquippedBackpackObject);
        EquippedBackpackObject = null;
    }

    /// <summary>
    /// 몬스터에게 붙잡힐 때처럼 State Authority가 열린 가방을 바로 닫습니다.
    /// </summary>
    internal void ForceClose()
    {
        if (HasStateAuthority)
        {
            Close();
        }
    }

    internal void EnsureClosedIfUnavailable()
    {
        if (HasStateAuthority && IsOpen && !CanKeepOpen())
        {
            Close();
        }
    }

    private bool CanOpen()
    {
        return HasStateAuthority &&
               !IsOpen &&
               status != null &&
               !status.IsDead &&
               !status.IsAttacking &&
               !status.IsHeld &&
               !status.IsBoarded &&
               inventory != null &&
               inventory.ForcedCarryObject == null;
    }

    private void OpenEquipped()
    {
        if (CanOpen() &&
            TryGetStorage(out _) &&
            inventory.TrySelectBackpackSlot(out HotbarSlot previousSlot))
        {
            SlotBeforeOpen = previousSlot;
            OpenedBackpackObject = EquippedBackpackObject;
        }
    }

    /// <summary>
    /// 창을 열어 둔 가방을 계속 쓸 수 있는 상태인지 반환합니다.
    /// 자신이 멘 가방은 4번으로 앞에 들고 있는 동안, 다른 플레이어가 멘 가방은 열어 둘 수 있는 거리 안에 있는 동안 열어 둘 수 있습니다.
    /// </summary>
    private bool CanKeepOpen()
    {
        NetworkObject openedObject = OpenedBackpackObject;
        if (openedObject == null ||
            inventory == null ||
            inventory.ForcedCarryObject != null)
        {
            return false;
        }

        if (openedObject == EquippedBackpackObject)
        {
            return inventory.ActiveHotbarSlot == HotbarSlot.Backpack &&
                   TryGetStorage(out _);
        }

        return IsWithinOpenRange(openedObject);
    }

    private bool IsWithinOpenRange(NetworkObject backpackObject)
    {
        return backpackObject.TryGetComponent(out BackpackInteractable interactable) &&
               interactable.IsAccessibleTo(Object) &&
               (interactable.AccessPosition - transform.position).sqrMagnitude <=
               openedBackpackMaxDistance * openedBackpackMaxDistance;
    }

    private void Close()
    {
        bool wasEquippedBackpack = OpenedBackpackObject != null &&
                                   OpenedBackpackObject == EquippedBackpackObject;
        OpenedBackpackObject = null;
        if (wasEquippedBackpack)
        {
            inventory.RestoreSlotAfterBackpack(SlotBeforeOpen);
        }
    }

    // 여럿이 같은 가방 창을 함께 열 수 있으므로, 요청을 보낸 뒤 다른 플레이어가 그 칸을 먼저 바꿨으면 무시합니다.
    private void ApplySwap(
        int backpackSlotIndex,
        int carrySlotIndex,
        NetworkId seenItem)
    {
        if (TryGetOpenedStorage(out BackpackStorage storage) &&
            GetItemId(storage.GetItem(backpackSlotIndex)) == seenItem)
        {
            BackpackTransferTransaction.Execute(
                inventory,
                storage,
                backpackSlotIndex,
                carrySlotIndex);
        }
    }

    private void ApplySwapBackpackSlots(
        int firstSlotIndex,
        int secondSlotIndex,
        NetworkId seenFirstItem,
        NetworkId seenSecondItem)
    {
        if (TryGetOpenedStorage(out BackpackStorage storage) &&
            GetItemId(storage.GetItem(firstSlotIndex)) == seenFirstItem &&
            GetItemId(storage.GetItem(secondSlotIndex)) == seenSecondItem)
        {
            storage.SwapItems(firstSlotIndex, secondSlotIndex);
        }
    }

    private void ApplySwapCarrySlots(int firstSlotIndex, int secondSlotIndex)
    {
        if (IsOpen && inventory != null)
        {
            inventory.SwapCarrySlots(firstSlotIndex, secondSlotIndex);
        }
    }

    private void ApplyDropFromOpenedBackpack(
        int backpackSlotIndex,
        NetworkId seenItem,
        Vector3 viewDirection)
    {
        if (TryGetOpenedStorage(out BackpackStorage storage) &&
            storage.GetItem(backpackSlotIndex) != null &&
            GetItemId(storage.GetItem(backpackSlotIndex)) == seenItem)
        {
            BackpackTransferTransaction.DropToWorld(
                storage,
                backpackSlotIndex,
                Object,
                viewDirection,
                discardTossSpeed);
        }
    }

    private void ApplyDropCarrySlot(int carrySlotIndex, Vector3 viewDirection)
    {
        if (IsOpen && inventory != null)
        {
            inventory.TryDropCarrySlot(
                carrySlotIndex,
                viewDirection,
                discardTossSpeed);
        }
    }

    private void SpawnAndEquipStartingBackpack()
    {
        if (startingBackpackPrefab == null || EquippedBackpackObject != null)
        {
            return;
        }

        Vector3 position = backpackBackPos != null
            ? backpackBackPos.position
            : transform.position;
        Quaternion rotation = backpackBackPos != null
            ? backpackBackPos.rotation
            : transform.rotation;
        NetworkObject spawned = Runner.Spawn(
            startingBackpackPrefab,
            position,
            rotation,
            Object.InputAuthority);
        if (spawned == null ||
            !spawned.TryGetComponent(out BackpackItem item) ||
            !spawned.TryGetComponent<BackpackStorage>(out _) ||
            !item.TryMoveToContainer(ItemLocation.Equipped, Object))
        {
            if (spawned != null)
            {
                Runner.Despawn(spawned);
            }

            return;
        }

        EquippedBackpackObject = spawned;
        inventory?.HandleBackpackContentsChanged();
    }

    private void PublishStateIfChanged(bool force)
    {
        NetworkObject openedObject = OpenedBackpackObject;
        if (!force && hasPublishedState &&
            publishedEquippedObject == EquippedBackpackObject &&
            publishedOpenedObject == openedObject)
        {
            return;
        }

        publishedEquippedObject = EquippedBackpackObject;
        publishedOpenedObject = openedObject;
        hasPublishedState = true;
        StateChanged?.Invoke();
    }

    private static bool IsValidBackpackSlot(int index)
    {
        return index >= 0 && index < BackpackStorage.Capacity;
    }

    private static bool IsValidCarrySlot(int index)
    {
        return index >= 0 && index < PlayerInventory.CarrySlotCount;
    }

    private static NetworkId GetItemId(NetworkObject itemObject)
    {
        return itemObject != null ? itemObject.Id : default;
    }

    private static bool TryGetAuthorityItem(
        NetworkObject itemObject,
        out InventoryItem item)
    {
        item = null;
        return itemObject != null &&
               itemObject.TryGetComponent(out item) &&
               item.HasStateAuthority;
    }

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    private void RPC_Swap(
        int backpackSlotIndex,
        int carrySlotIndex,
        NetworkId seenItem)
        => ApplySwap(backpackSlotIndex, carrySlotIndex, seenItem);

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    private void RPC_SwapBackpackSlots(
        int firstSlotIndex,
        int secondSlotIndex,
        NetworkId seenFirstItem,
        NetworkId seenSecondItem)
        => ApplySwapBackpackSlots(
            firstSlotIndex,
            secondSlotIndex,
            seenFirstItem,
            seenSecondItem);

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    private void RPC_SwapCarrySlots(int firstSlotIndex, int secondSlotIndex)
        => ApplySwapCarrySlots(firstSlotIndex, secondSlotIndex);

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    private void RPC_DropFromOpenedBackpack(
        int backpackSlotIndex,
        NetworkId seenItem,
        Vector3 viewDirection)
        => ApplyDropFromOpenedBackpack(
            backpackSlotIndex,
            seenItem,
            viewDirection);

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    private void RPC_DropCarrySlot(int carrySlotIndex, Vector3 viewDirection)
        => ApplyDropCarrySlot(carrySlotIndex, viewDirection);

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    private void RPC_Open() => OpenEquipped();

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    private void RPC_Close() => Close();
}
