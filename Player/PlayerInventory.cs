using System;
using Fusion;
using UnityEngine;

/// <summary>
/// 핫바에서 선택할 수 있는 동작을 나타냅니다.
/// 1~3번은 손 슬롯이고 4번은 고정 가방 동작입니다.
/// ForcedCarry는 예전 강제 휴대 상태(현재 줍기로는 쓰지 않음)이며, Unarmed는 아무 슬롯도 들지 않은 상태입니다.
/// </summary>
public enum HotbarSlot : byte
{
    Carry1 = 0,
    Carry2 = 1,
    Carry3 = 2,
    Backpack = 3,
    Unarmed = 4,
    ForcedCarry = 5
}

[RequireComponent(typeof(PlayerStatus), typeof(NetworkHealth))]
public sealed class PlayerInventory : NetworkBehaviour,
    IPlayerInventoryActions,
    IVehiclePassenger
{
    public const int CarrySlotCount = 3;
    public const int HotbarSlotCount = 4;

    [Header("아이템 위치")]
    [Tooltip("일반 아이템을 손에 들 때 맞출 위치입니다.")]
    [SerializeField] private Transform holdPos;
    [Tooltip("무기를 손에 들 때 맞출 위치입니다.")]
    [SerializeField] private Transform weaponHoldPos;
    [Tooltip("손바닥에 올려 드는 아이템을 맞출 손바닥 표면 위치입니다. 위쪽 축이 손바닥 법선, 앞쪽 축이 손가락 방향입니다.")]
    [SerializeField] private Transform palmHoldPos;
    [SerializeField] private GameObject itemDropPos;

    [Networked, Capacity(CarrySlotCount)]
    private NetworkArray<NetworkObject> CarrySlots => default;
    /// <summary>
    /// 예전 강제 휴대 슬롯입니다. 지금은 양손 아이템도 일반 손 슬롯에 들어가므로 줍기로는 채워지지 않습니다.
    /// 씬 전환 스냅샷과 로비 판매 실패 복원 경로가 아직 이 슬롯을 읽고 쓰므로 남겨 둡니다.
    /// </summary>
    [Networked] public NetworkObject ForcedCarryObject { get; private set; }
    [Networked] public HotbarSlot ActiveHotbarSlot { get; private set; }
    // 핫바 번호 키, 사용 키 누름·뗌, 드롭 키 누름을 판정할 이전 틱의 입력 버튼입니다.
    [Networked] private NetworkButtons PreviousButtons { get; set; }

    private readonly NetworkObject[] publishedCarryItems =
        new NetworkObject[CarrySlotCount];
    private NetworkObject publishedForcedCarryObject;
    private HotbarSlot publishedActiveHotbarSlot;
    private bool hasPublishedState;
    private PlayerStatus status;
    private ILifeEventSource lifeEvents;
    private PlayerBackpack backpack;
    private PlayerCombat combat;
    private PlayerLook look;
    private PlayerCarryAim carryAim;
    private Transform firstPersonHand;
    private Transform firstPersonPalm;

    public int ActiveCarrySlotIndex =>
        ActiveHotbarSlot == HotbarSlot.Carry1 ? 0 :
        ActiveHotbarSlot == HotbarSlot.Carry2 ? 1 :
        ActiveHotbarSlot == HotbarSlot.Carry3 ? 2 : -1;
    public NetworkObject OwnerObject => Object;
    public NetworkObject PassengerObject => Object;
    private NetworkObject EquippedBackpackObject =>
        backpack != null ? backpack.EquippedBackpackObject : null;
    private bool IsBackpackOpen => backpack != null && backpack.IsOpen;
    public bool IsUsingTwoHand => TwoHandCarryObject != null;
    /// <summary>
    /// 양손으로 들고 있는 물체입니다. 강제로 든 물체, 손 슬롯의 양손 아이템 순으로 고르고 없으면 null입니다.
    /// </summary>
    public NetworkObject TwoHandCarryObject =>
        ForcedCarryObject != null ? ForcedCarryObject :
        IsHoldingTwoHandedCarryItem ? CarrySlots[ActiveCarrySlotIndex] :
        null;
    /// <summary>
    /// 활성 일반 손 슬롯에 양손 아이템을 들고 있는지 반환합니다.
    /// 이 동안에는 양손 들기 포즈를 쓰고, 핫바 전환과 다른 아이템 줍기가 잠깁니다.
    /// </summary>
    private bool IsHoldingTwoHandedCarryItem =>
        ActiveCarrySlotIndex >= 0 &&
        IsTwoHandedItem(CarrySlots[ActiveCarrySlotIndex]);
    /// <summary>
    /// 선택한 손 슬롯의 아이템이나 4번으로 꺼낸 가방을 오른손에 들고 있어 한 손 들기 포즈를 보여야 하는지 반환합니다.
    /// </summary>
    public bool IsUsingOneHand =>
        !IsUsingTwoHand &&
        (TryGetActiveCarryItem(out _) ||
         ActiveHotbarSlot == HotbarSlot.Backpack && EquippedBackpackObject != null);
    bool IPlayerInventoryView.HasInputAuthority => HasInputAuthority;
    bool IVehiclePassenger.IsAlive => status != null && status.IsAlive;
    bool IVehiclePassenger.IsAttacking => status != null && status.IsAttacking;
    bool IVehiclePassenger.CanMove => status != null && status.CanMove;
    /// <summary>
    /// 플레이어가 자동차 밖에 있고 살아 있어 휴대 아이템을 표시할 수 있는지 반환합니다.
    /// 사망 중에는 손·등 소켓이 달린 캐릭터 모델이 꺼지고 래그돌이 대신 보이므로,
    /// 소지품을 유지한 채 죽는 씬(로비)에서도 아이템이 허공에 남지 않게 숨깁니다.
    /// </summary>
    public bool IsItemPresentationVisible =>
        status == null || (!status.IsBoarded && !status.IsDead);
    // 1인칭 팔 리그의 레이어를 그대로 읽어 손에 든 아이템이 같은 뷰모델 카메라에 그려지게 합니다.
    public int HeldItemLayer =>
        firstPersonHand != null ? firstPersonHand.gameObject.layer : -1;

    /// <summary>
    /// 사망 시 들고 있던 아이템과 가방 내용물을 떨어뜨릴지 여부입니다. 기본값은 true(모두 떨어뜨림)입니다.
    /// 로비처럼 부활이 있는 씬의 LobbyRespawnCoordinator가 State Authority에서 false로 바꿔
    /// 죽어도 소지품을 그대로 지닌 채 되살아나게 합니다.
    /// 세션을 떠날 때의 드롭(DropAllItem 직접 호출)에는 적용하지 않아 아이템이 플레이어와 함께 사라지지 않게 합니다.
    /// </summary>
    public bool DropsItemsOnDeath { get; private set; } = true;

    private void Awake()
    {
        status = GetComponent<PlayerStatus>();
        lifeEvents = GetComponent<ILifeEventSource>();
        if (lifeEvents != null)
        {
            lifeEvents.Died += HandlePlayerDied;
        }
        backpack = GetComponent<PlayerBackpack>();
        combat = GetComponentInChildren<PlayerCombat>();
        look = GetComponent<PlayerLook>();
        carryAim = GetComponent<PlayerCarryAim>();
    }

    private void OnDestroy()
    {
        if (lifeEvents != null)
        {
            lifeEvents.Died -= HandlePlayerDied;
        }
    }

    private void HandlePlayerDied()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        if (DropsItemsOnDeath)
        {
            DropAllItem();
            return;
        }

        // 소지품을 유지하는 씬에서는 아이템을 그대로 두고, 켜 둔 손전등만 꺼서 쓰러진 몸에서 빛이 새지 않게 합니다.
        // 아이템 모습은 IsItemPresentationVisible이 사망 중 숨기고 되살아나면 다시 보입니다.
        if (TryGetActiveCarryItem(out NetworkObject activeItemObject) &&
            activeItemObject.TryGetComponent(out FlashlightItem flashlight))
        {
            flashlight.SetLit(false);
        }
    }

    /// <summary>
    /// State Authority에서 사망 시 아이템 드롭 여부를 설정합니다. 로비 부활처럼 씬별 규칙이 호출합니다.
    /// </summary>
    public void SetDropItemsOnDeath(bool dropItems)
    {
        if (HasStateAuthority)
        {
            DropsItemsOnDeath = dropItems;
        }
    }

    public void SetVehicleBoarded(bool isBoarded) =>
        status?.SetVehicleBoarded(isBoarded);

    public bool ForceDeath() => status != null && status.ForceDeath();

    public bool TryGetCarryPose(
        ItemCarryPose pose,
        out Vector3 position,
        out Quaternion rotation)
    {
        Transform target = GetCarrySocket(pose);
        if (target == null)
        {
            position = transform.position;
            rotation = transform.rotation;
            return false;
        }

        position = target.position;
        // 무기와 손바닥에 올린 물건은 손과 함께 기울어야 하므로 소켓 회전을 그대로 씁니다.
        if (pose != ItemCarryPose.Default)
        {
            rotation = target.rotation;
            return true;
        }

        // 손전등 같은 일반 아이템은 상하 시선까지 따라가도록 시선이 가리키는 곳을 향하게 합니다.
        if (carryAim != null && FollowsLook)
        {
            carryAim.Resolve(target.position, out position, out rotation);
            return true;
        }

        rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        return true;
    }

    /// <summary>
    /// 이 기기에서 아이템을 붙일 손 소켓입니다. 1인칭 화면이면 1인칭 팔의 소켓을, 아니면 전신 손 소켓을 돌려줍니다.
    /// </summary>
    public Transform GetCarrySocket(ItemCarryPose pose) => pose switch
    {
        ItemCarryPose.Palm => firstPersonPalm != null ? firstPersonPalm : palmHoldPos,
        ItemCarryPose.Weapon => firstPersonHand != null ? firstPersonHand : weaponHoldPos,
        _ => firstPersonHand != null ? firstPersonHand : holdPos
    };

    // 탑승이나 사망으로 몸이 시선을 따라 돌지 않는 동안에는 루트 회전을 그대로 씁니다.
    private bool FollowsLook => look != null && look.RenderFollowsBody;

    /// <summary>
    /// 이 기기의 1인칭 화면에서 든 아이템을 붙일 1인칭 오른손 소켓과 손바닥 소켓을 등록합니다.
    /// 다른 기기에서는 등록되지 않으므로 전신 손을 그대로 씁니다. null이면 전신 손으로 돌아갑니다.
    /// </summary>
    public void SetFirstPersonCarry(Transform hand, Transform palm)
    {
        firstPersonHand = hand;
        firstPersonPalm = palm;
    }

    /// <summary>
    /// 든 아이템을 내려놓을 자리를 정할 때 쓰는 시뮬레이션 틱 기준 시선입니다. 드롭은 State Authority에서 판정합니다.
    /// </summary>
    public bool TryGetSimulationView(out Vector3 eyePosition, out Quaternion viewRotation)
    {
        if (look == null)
        {
            eyePosition = transform.position;
            viewRotation = transform.rotation;
            return false;
        }

        eyePosition = look.SimulationViewOrigin;
        viewRotation = look.SimulationViewRotation;
        return true;
    }

    /// <summary>
    /// 시선에 붙어 함께 움직이는 점의 속도입니다. 든 아이템을 놓을 때 물려줄 속도로 씁니다.
    /// </summary>
    public Vector3 GetViewAttachedPointVelocity(Vector3 worldPoint) =>
        look != null ? look.GetViewAttachedPointVelocity(worldPoint) : Vector3.zero;

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            ActiveHotbarSlot = HotbarSlot.Unarmed;
            ForcedCarryObject = null;
            RefreshCarriedWeight();
        }

        PublishStateChangedIfNeeded(true);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        hasPublishedState = false;
        System.Array.Clear(
            publishedCarryItems,
            0,
            publishedCarryItems.Length);
        publishedForcedCarryObject = null;
    }

    public override void FixedUpdateNetwork()
    {
        if (!GetInput(out NetworkInputData input))
        {
            return;
        }

        NetworkButtons pressed = input.buttons.GetPressed(PreviousButtons);
        NetworkButtons released = input.buttons.GetReleased(PreviousButtons);
        PreviousButtons = input.buttons;

        // 아이템 소유 확인은 아이템의 State Authority에서만 정확하므로 칸 보정은 호스트만 합니다.
        if (HasStateAuthority)
        {
            EnsureActiveHotbarSlotHasItem();
        }

        // 핫바 전환과 사용은 손에 든 무기와 공격 중 이동 속도를 정하므로, 입력 권한 클라이언트도 같은 틱에 예측합니다.
        bool canChangeHotbar = !status.IsDead &&
                               !status.IsAttacking &&
                               !status.IsHeld &&
                               !IsBackpackOpen;
        if (canChangeHotbar &&
            TryGetPressedHotbarSlot(pressed, out HotbarSlot requestedSlot))
        {
            ApplyHotbarToggleRequest(requestedSlot);
        }
        else if (canChangeHotbar && input.hotbarScrollSteps != 0)
        {
            // 같은 입력에 번호 키가 있으면 번호 키만 처리하고 휠은 무시합니다.
            ApplyHotbarScrollRequest(input.hotbarScrollSteps);
        }

        if (status.IsDead)
        {
            return;
        }

        // 사용·놓기·드롭은 같은 입력의 핫바 전환 뒤에 처리해, 칸을 바꾸자마자 누른 입력도 바꾼 칸의 아이템에 적용합니다.
        if (pressed.IsSet(PlayerInputButton.UseItem))
        {
            ApplyUseItem();
        }

        // 섬광탄 놓기와 드롭은 아이템 쪽 상태만 바꾸므로 호스트만 처리합니다.
        if (!HasStateAuthority)
        {
            return;
        }

        if (released.IsSet(PlayerInputButton.UseItem))
        {
            ApplyReleaseItem();
        }

        if (pressed.IsSet(PlayerInputButton.DropItem))
        {
            ApplyDropItem();
        }
    }

    /// <summary>
    /// 이번 입력에서 새로 누른 핫바 번호 키(1~4번)를 찾습니다. 여러 개면 번호가 큰 키를 씁니다.
    /// </summary>
    private static bool TryGetPressedHotbarSlot(NetworkButtons pressed, out HotbarSlot slot)
    {
        slot = pressed.IsSet(PlayerInputButton.Slot4) ? HotbarSlot.Backpack :
            pressed.IsSet(PlayerInputButton.Slot3) ? HotbarSlot.Carry3 :
            pressed.IsSet(PlayerInputButton.Slot2) ? HotbarSlot.Carry2 :
            pressed.IsSet(PlayerInputButton.Slot1) ? HotbarSlot.Carry1 :
            HotbarSlot.Unarmed;
        return slot != HotbarSlot.Unarmed;
    }

    public override void Render()
    {
        PublishStateChangedIfNeeded(false);
    }

    public event Action StateChanged;

    private void PublishStateChangedIfNeeded(bool force)
    {
        bool didChange = force || !hasPublishedState;
        for (int index = 0; index < CarrySlotCount; index++)
        {
            NetworkObject carryItem = CarrySlots[index];
            if (publishedCarryItems[index] != carryItem)
            {
                didChange = true;
            }
        }

        if (publishedForcedCarryObject != ForcedCarryObject ||
            publishedActiveHotbarSlot != ActiveHotbarSlot)
        {
            didChange = true;
        }

        if (!didChange)
        {
            return;
        }

        for (int index = 0; index < CarrySlotCount; index++)
        {
            publishedCarryItems[index] = CarrySlots[index];
        }

        publishedForcedCarryObject = ForcedCarryObject;
        publishedActiveHotbarSlot = ActiveHotbarSlot;
        hasPublishedState = true;
        StateChanged?.Invoke();
    }

    public NetworkObject GetCarryItem(int index)
    {
        return IsValidCarrySlot(index) ? CarrySlots[index] : null;
    }

    internal bool TryReplaceCarrySlotFromBackpack(
        int index,
        NetworkObject expectedItem,
        NetworkObject replacementItem)
    {
        if (!HasStateAuthority ||
            !IsValidCarrySlot(index) ||
            CarrySlots[index] != expectedItem)
        {
            return false;
        }

        CarrySlots.Set(index, replacementItem);
        return true;
    }

    /// <summary>
    /// 가방 창에서 휴대 슬롯 두 칸의 아이템을 맞바꿉니다.
    /// 가방이 열려 있는 동안 활성 칸은 가방이므로 손에 든 아이템은 바뀌지 않습니다.
    /// </summary>
    internal void SwapCarrySlots(int firstIndex, int secondIndex)
    {
        if (!HasStateAuthority ||
            !IsValidCarrySlot(firstIndex) ||
            !IsValidCarrySlot(secondIndex))
        {
            return;
        }

        NetworkObject firstItem = CarrySlots[firstIndex];
        CarrySlots.Set(firstIndex, CarrySlots[secondIndex]);
        CarrySlots.Set(secondIndex, firstItem);
    }

    /// <summary>
    /// Tab으로 가방을 열 때 4번을 누른 것처럼 가방 칸을 선택하고, 창을 닫을 때 돌아갈 원래 칸을 돌려줍니다.
    /// 양손 아이템을 들어 칸을 바꿀 수 없거나 가방 칸을 고를 수 없으면 false입니다.
    /// </summary>
    internal bool TrySelectBackpackSlot(out HotbarSlot previousSlot)
    {
        previousSlot = ActiveHotbarSlot;
        if (!HasStateAuthority ||
            ForcedCarryObject != null ||
            IsHoldingTwoHandedCarryItem ||
            !CanSelectHotbarSlot(HotbarSlot.Backpack))
        {
            return false;
        }

        ApplyActiveHotbarSlot(HotbarSlot.Backpack);
        return true;
    }

    /// <summary>
    /// Tab으로 연 가방 창이 닫히면 열기 전에 들고 있던 칸으로 돌아갑니다.
    /// 그사이 양손 아이템처럼 다른 이유로 칸이 바뀌었으면 그대로 둡니다.
    /// </summary>
    internal void RestoreSlotAfterBackpack(HotbarSlot previousSlot)
    {
        if (HasStateAuthority &&
            ActiveHotbarSlot == HotbarSlot.Backpack &&
            (previousSlot == HotbarSlot.Unarmed || CanSelectHotbarSlot(previousSlot)))
        {
            ApplyActiveHotbarSlot(previousSlot);
        }
    }

    internal void HandleBackpackContentsChanged()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        EnsureActiveHotbarSlotHasItem();
        RefreshCarriedWeight();
    }

    public bool TryGetActiveCarryItem(out NetworkObject itemObject)
    {
        if (ActiveHotbarSlot == HotbarSlot.ForcedCarry)
        {
            itemObject = ForcedCarryObject;
            return itemObject != null;
        }

        int slotIndex = ActiveCarrySlotIndex;
        itemObject = GetCarryItem(slotIndex);
        return slotIndex >= 0 && itemObject != null;
    }

    /// <summary>
    /// 현재 선택한 손 슬롯, 강제 휴대 슬롯 또는 장착 가방 오브젝트를 반환합니다.
    /// </summary>
    public bool TryGetActiveHotbarItem(out NetworkObject itemObject)
    {
        if (ActiveHotbarSlot == HotbarSlot.Backpack)
        {
            itemObject = EquippedBackpackObject;
            return itemObject != null;
        }

        return TryGetActiveCarryItem(out itemObject);
    }

    public bool TryGetFirstEmptyCarrySlot(out int slotIndex)
    {
        for (int i = 0; i < CarrySlotCount; i++)
        {
            if (CarrySlots[i] == null)
            {
                slotIndex = i;
                return true;
            }
        }

        slotIndex = -1;
        return false;
    }

    public bool IsActiveCarryItem(NetworkObject itemObject)
    {
        if (ActiveHotbarSlot == HotbarSlot.ForcedCarry)
        {
            return itemObject != null && ForcedCarryObject == itemObject;
        }

        int slotIndex = ActiveCarrySlotIndex;
        return slotIndex >= 0 && itemObject != null && CarrySlots[slotIndex] == itemObject;
    }

    public bool TryAssignSpawnedCarryItem(int carrySlotIndex, NetworkObject itemObject)
    {
        // 양손 아이템도 일반 손 슬롯에 들어가므로 씬 전환·판매 실패 복원에서 그대로 받습니다.
        // 들고 있는 칸 고정은 다음 틱의 EnsureActiveHotbarSlotHasItem 또는 FinalizeRestoredLoadout이 맡습니다.
        if (!HasStateAuthority ||
            !IsValidCarrySlot(carrySlotIndex) ||
            CarrySlots[carrySlotIndex] != null ||
            !TryGetStateAuthorityItem(itemObject, out InventoryItem item) ||
            item is BackpackItem ||
            !item.IsWorldItemReadyAndFree ||
            !item.TryMoveToContainer(ItemLocation.Carry, Object))
        {
            return false;
        }

        CarrySlots.Set(carrySlotIndex, itemObject);
        RefreshCarriedWeight();
        return true;
    }

    /// <summary>
    /// 이전 스냅샷이 없는 새 플레이어에게만 빈 시작 가방을 생성합니다.
    /// </summary>
    public bool InitializeDefaultLoadout()
    {
        if (!HasStateAuthority)
        {
            return false;
        }

        ActiveHotbarSlot = HotbarSlot.Unarmed;
        ForcedCarryObject = null;
        if (backpack == null || !backpack.InitializeDefaultLoadout())
        {
            return false;
        }

        RefreshCarriedWeight();
        return true;
    }

    public bool TryAssignRestoredForcedCarryItem(NetworkObject itemObject)
    {
        if (!HasStateAuthority ||
            ForcedCarryObject != null ||
            !TryGetStateAuthorityItem(itemObject, out InventoryItem item) ||
            item is BackpackItem ||
            !item.IsWorldItemReadyAndFree ||
            !item.TryMoveToContainer(ItemLocation.Carry, Object))
        {
            return false;
        }

        ForcedCarryObject = itemObject;
        return true;
    }

    public void FinalizeRestoredLoadout()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        ApplyActiveHotbarSlot(
            ForcedCarryObject != null
                ? HotbarSlot.ForcedCarry
                : HotbarSlot.Unarmed);
        // 복원된 일반 손 슬롯에 양손 아이템이 있으면 씬 시작부터 그 칸을 들고 있게 합니다.
        TryActivateTwoHandedCarrySlot();
        ResetItemState(ForcedCarryObject);
        RefreshCarriedWeight();
    }

    private static void ResetItemState(NetworkObject itemObject)
    {
        if (itemObject != null &&
            itemObject.TryGetComponent(out IResettableItemState resettableItem))
        {
            resettableItem.ResetItemStateForSceneTransition();
        }
    }

    /// <summary>
    /// 활성 휴대 아이템을 컨테이너에서 분리해 안전하게 디스폰할 수 있는 상태로 만듭니다.
    /// </summary>
    public bool TryDetachActiveCarryItemForDespawn(NetworkObject expectedItem)
    {
        if (!HasStateAuthority || expectedItem == null)
        {
            return false;
        }

        if (ActiveHotbarSlot != HotbarSlot.ForcedCarry)
        {
            int carrySlotIndex = ActiveCarrySlotIndex;
            return carrySlotIndex >= 0 &&
                   TryDetachCarryItemForDespawn(carrySlotIndex, expectedItem);
        }

        if (ForcedCarryObject != expectedItem ||
            !TryGetStateAuthorityItem(expectedItem, out InventoryItem item) ||
            item.Location != ItemLocation.Carry ||
            item.ContainerObject != Object ||
            !item.TryDetachForDespawn(Object))
        {
            return false;
        }

        if (expectedItem.TryGetComponent(out FlashlightItem flashlight))
        {
            flashlight.SetLit(false);
        }

        ForcedCarryObject = null;
        ApplyActiveHotbarSlot(HotbarSlot.Unarmed);
        RefreshCarriedWeight();
        return true;
    }

    public bool TryDetachCarryItemForDespawn(int carrySlotIndex, NetworkObject expectedItem)
    {
        if (!HasStateAuthority ||
            !IsValidCarrySlot(carrySlotIndex) ||
            expectedItem == null ||
            CarrySlots[carrySlotIndex] != expectedItem ||
            !TryGetStateAuthorityItem(expectedItem, out InventoryItem item) ||
            !item.TryDetachForDespawn(Object))
        {
            return false;
        }

        // 판매·내구도 소진으로 칸이 비어도 선택은 그 칸에 그대로 둡니다.
        // 예전에는 맨손 전환이 손전등을 꺼 줬으므로, 판매 실패로 되돌아와도 켜진 채 남지 않게 직접 끕니다.
        if (expectedItem.TryGetComponent(out FlashlightItem flashlight))
        {
            flashlight.SetLit(false);
        }

        CarrySlots.Set(carrySlotIndex, null);
        RefreshCarriedWeight();
        return true;
    }

    /// <summary>
    /// 손 상태와 관계없이 지금 주울 수 있는 종류의 월드 아이템인지 확인합니다.
    /// </summary>
    internal bool IsPickupCandidate(NetworkObject nearbyObject)
    {
        if (status == null ||
            status.IsDead ||
            status.IsAttacking ||
            IsBackpackOpen ||
            nearbyObject == null ||
            !nearbyObject.TryGetComponent(out InventoryItem item) ||
            !item.IsWorldItemReadyAndFree ||
            item.IsPickupLocked)
        {
            return false;
        }

        // 가방은 항상 메고 있으므로 줍지 않습니다.
        return item is not BackpackItem;
    }

    /// <summary>
    /// 지금 주울 수 있는지 반환합니다. 서버 판정(CanExecuteItemInteraction)과 줍기 안내·외곽선이 함께 사용하므로
    /// 빈 자리가 없을 때 Client 화면에도 바로 "Hands Full"이 표시됩니다.
    /// </summary>
    internal bool CanPreviewPickup(NetworkObject nearbyObject)
    {
        // 양손 아이템을 드는 동안에는 내려놓기 전까지 아무것도 주울 수 없습니다.
        // 4번으로 가방을 앞에 든 동안에는 남은 손으로 주울 수 있습니다.
        return ForcedCarryObject == null &&
               !IsHoldingTwoHandedCarryItem &&
               IsPickupCandidate(nearbyObject) &&
               HasRoomToCarry(nearbyObject);
    }

    /// <summary>
    /// 아이템을 들 자리가 남아 있는지 확인합니다.
    /// 일반 아이템과 양손 아이템은 모두 1~3번 일반 손 슬롯을 사용합니다.
    /// 4번으로 가방을 앞에 든 동안에는 가방의 빈 칸도 주울 자리로 칩니다.
    /// </summary>
    private bool HasRoomToCarry(NetworkObject itemObject)
    {
        return TryGetFirstEmptyCarrySlot(out _) ||
               WouldStoreInBackpack(itemObject);
    }

    /// <summary>
    /// 4번으로 가방을 앞에 든 채 주우면 이 아이템이 손 칸이 아닌 가방에 들어가는지 반환합니다.
    /// </summary>
    internal bool WouldStoreInBackpack(NetworkObject itemObject)
    {
        return ActiveHotbarSlot == HotbarSlot.Backpack &&
               backpack != null &&
               backpack.HasRoomFor(itemObject);
    }

    internal bool CanExecuteItemInteraction(
        NetworkObject targetObject,
        byte optionId)
    {
        return HasStateAuthority &&
               status != null &&
               !status.IsDead &&
               !status.IsAttacking &&
               !status.IsHeld &&
               optionId == PlayerItemInteractionAuthority.PickupOptionId &&
               CanPreviewPickup(targetObject);
    }

    internal bool TryExecuteItemInteraction(
        NetworkObject targetObject,
        byte optionId)
    {
        if (!CanExecuteItemInteraction(targetObject, optionId))
        {
            return false;
        }

        EnsureActiveHotbarSlotHasItem();
        return ApplyPickUp(targetObject);
    }

    /// <summary>
    /// 드롭 키 입력으로 지금 선택한 칸의 물건(강제 휴대 물건, 손 칸 아이템)을 내려놓습니다.
    /// 가방은 항상 메고 있으므로 4번으로 앞에 들었을 때는 내려놓지 않습니다.
    /// </summary>
    private void ApplyDropItem()
    {
        if (status.IsAttacking || status.IsHeld)
        {
            return;
        }

        EnsureActiveHotbarSlotHasItem();

        if (ActiveHotbarSlot == HotbarSlot.ForcedCarry)
        {
            DropForcedCarryItem(ForcedCarryObject);
            return;
        }

        int carrySlotIndex = ActiveCarrySlotIndex;
        if (carrySlotIndex >= 0)
        {
            DropCarryItem(carrySlotIndex, CarrySlots[carrySlotIndex]);
        }
    }

    private bool ApplyPickUp(NetworkObject nearbyObject)
    {
        if (!TryGetStateAuthorityItem(nearbyObject, out InventoryItem item) ||
            item is BackpackItem ||
            !item.IsWorldItemReadyAndFree ||
            item.IsPickupLocked)
        {
            return false;
        }

        // 4번으로 가방을 앞에 들고 있으면 손 칸을 거치지 않고 가방에 바로 넣습니다.
        // 가방이 가득 찼거나 가방에 넣을 수 없는 아이템이면 아래에서 손 칸으로 받습니다.
        if (ActiveHotbarSlot == HotbarSlot.Backpack &&
            backpack != null &&
            backpack.TryStoreWorldItem(nearbyObject))
        {
            return true;
        }

        // 양손 아이템도 일반 아이템처럼 빈 일반 손 슬롯(1~3번)에 넣습니다. 슬롯이 다 차면 줍지 않습니다.
        // 빈 칸을 선택해 두었다면 그 칸에 넣어 바로 손에 들고, 아니면 앞쪽의 첫 빈 칸에 넣습니다.
        int activeCarrySlotIndex = ActiveCarrySlotIndex;
        int carrySlotIndex =
            activeCarrySlotIndex >= 0 && CarrySlots[activeCarrySlotIndex] == null
                ? activeCarrySlotIndex
                : -1;
        if ((carrySlotIndex < 0 && !TryGetFirstEmptyCarrySlot(out carrySlotIndex)) ||
            !item.TryMoveToContainer(ItemLocation.Carry, Object))
        {
            return false;
        }

        CarrySlots.Set(carrySlotIndex, nearbyObject);
        // 양손 아이템은 주우면 바로 그 칸을 들고, 내려놓기 전까지 다른 칸으로 바꿀 수 없습니다.
        // 일반 아이템은 이미 다른 것을 들고 있으면 손을 바꾸지 않아 켜 둔 손전등이 꺼지지 않게 합니다.
        if (ActiveHotbarSlot == HotbarSlot.Unarmed || IsTwoHandedItem(nearbyObject))
        {
            ApplyActiveHotbarSlot((HotbarSlot)carrySlotIndex);
        }

        RefreshCarriedWeight();
        return true;
    }

    /// <summary>
    /// 가방 창에서 손 칸의 아이템을 창 밖에 끌어 놓았을 때, 그 칸의 아이템을 커서가 가리킨 쪽으로 던집니다.
    /// </summary>
    /// <param name="viewDirection">시선 기준으로 내려놓을 방향입니다.</param>
    /// <param name="tossSpeed">내려놓는 방향으로 던지는 속력입니다. 0이면 던지지 않습니다.</param>
    internal bool TryDropCarrySlot(
        int carrySlotIndex,
        Vector3 viewDirection,
        float tossSpeed)
    {
        return HasStateAuthority &&
               IsValidCarrySlot(carrySlotIndex) &&
               DropCarryItem(
                   carrySlotIndex,
                   CarrySlots[carrySlotIndex],
                   viewDirection,
                   tossSpeed);
    }

    private bool DropCarryItem(
        int carrySlotIndex,
        NetworkObject carriedObject,
        Vector3? viewDirection = null,
        float tossSpeed = 0f)
    {
        if (!TryGetStateAuthorityItem(carriedObject, out InventoryItem item) ||
            item.Location != ItemLocation.Carry ||
            item.ContainerObject != Object ||
            !item.TryDropFromPlayer(
                Object,
                ItemLocation.Carry,
                viewDirection,
                tossSpeed))
        {
            return false;
        }

        // 내려놓아도 선택은 비게 된 그 칸에 그대로 둡니다. 선택을 바꾸지 않으므로 떨어뜨린 손전등도 켜진 채 남습니다.
        CarrySlots.Set(carrySlotIndex, null);
        RefreshCarriedWeight();
        return true;
    }

    private bool DropForcedCarryItem(NetworkObject carriedObject)
    {
        if (ActiveHotbarSlot != HotbarSlot.ForcedCarry ||
            carriedObject == null ||
            ForcedCarryObject != carriedObject ||
            !TryGetStateAuthorityItem(carriedObject, out InventoryItem item) ||
            item.Location != ItemLocation.Carry ||
            item.ContainerObject != Object ||
            !item.TryDropFromPlayer(Object))
        {
            return false;
        }

        ForcedCarryObject = null;
        ApplyActiveHotbarSlot(HotbarSlot.Unarmed);
        RefreshCarriedWeight();
        return true;
    }

    /// <summary>
    /// 들고 있던 아이템과 가방 내용물을 플레이어 주변에 45도씩 돌며 내려놓습니다. 한 바퀴(8칸)가 막히면 반지름을 1m 늘립니다.
    /// 가방은 항상 메고 있으므로 그대로 둡니다.
    /// 손 소켓은 휴대 아이템의 위치 기준이므로 건드리지 않고 드롭 위치만 계산합니다.
    /// </summary>
    public void DropAllItem()
    {
        const int SlotsPerRing = 8;
        const int MaxRings = 3;
        int slot = -1;
        int ring = 0;

        Vector3 NextDropPosition()
        {
            slot++;
            if (slot == SlotsPerRing)
            {
                slot = 0;
                ring++;
            }

            Quaternion direction =
                Quaternion.Euler(0f, transform.eulerAngles.y + 45f * slot, 0f);
            return itemDropPos.transform.position +
                   direction * Vector3.forward * (1f + ring);
        }

        bool DropNearby(InventoryItem item, NetworkObject container)
        {
            bool dropped;
            do
            {
                dropped = item.TryDropFromPlayerAtPose(
                    Object,
                    item.Location,
                    container,
                    NextDropPosition(),
                    item.transform.rotation);
            } while (!dropped && ring < MaxRings);

            return dropped;
        }

        if (TryGetStateAuthorityItem(ForcedCarryObject, out InventoryItem forcedCarryItem))
        {
            DropNearby(forcedCarryItem, Object);
        }
        ForcedCarryObject = null;

        for (int i = 0; i < CarrySlotCount; i++)
        {
            if (TryGetStateAuthorityItem(CarrySlots[i], out InventoryItem item))
            {
                DropNearby(item, Object);
            }
            CarrySlots.Set(i, null);
        }

        if (backpack != null && backpack.TryGetStorage(out BackpackStorage storage))
        {
            for (int i = 0; i < BackpackStorage.Capacity; i++)
            {
                NetworkObject storedObject = storage.GetItem(i);
                if (TryGetStateAuthorityItem(storedObject, out InventoryItem storedItem) &&
                    DropNearby(storedItem, storage.Object))
                {
                    storage.TryReplaceItem(i, storedObject, null);
                }
            }
        }

        ApplyActiveHotbarSlot(HotbarSlot.Unarmed);
        RefreshCarriedWeight();
    }

    /// <summary>
    /// 몬스터에게 던져질 때처럼 State Authority가 휴대 칸과 양손 들기의 가치품을 전부 떨어뜨리고
    /// 각각 무작위 수평 방향으로 흩뿌립니다. 가방과 가방 속 물건, 가치품이 아닌 도구는 그대로 둡니다.
    /// </summary>
    public void ForceDropValuables(float scatterSpeed)
    {
        if (!HasStateAuthority || status == null || status.IsDead)
        {
            return;
        }

        NetworkObject forcedCarry = ForcedCarryObject;
        if (IsValuable(forcedCarry) && DropForcedCarryItem(forcedCarry))
        {
            Scatter(forcedCarry, scatterSpeed);
        }

        for (int index = 0; index < CarrySlotCount; index++)
        {
            NetworkObject carried = CarrySlots[index];
            if (IsValuable(carried) && DropCarryItem(index, carried))
            {
                Scatter(carried, scatterSpeed);
            }
        }
    }

    private static bool IsValuable(NetworkObject itemObject)
    {
        return itemObject != null && itemObject.TryGetComponent<IValuableItem>(out _);
    }

    private static void Scatter(NetworkObject itemObject, float scatterSpeed)
    {
        if (!itemObject.TryGetComponent(out WorldItemPhysics worldItemPhysics))
        {
            return;
        }

        Vector2 direction = UnityEngine.Random.insideUnitCircle.normalized;
        if (direction.sqrMagnitude <= Mathf.Epsilon)
        {
            direction = Vector2.up;
        }

        worldItemPhysics.Launch(new Vector3(direction.x, 1f, direction.y) * scatterSpeed);
    }

    /// <summary>
    /// 손에 든 아이템의 주 동작을 실행합니다. 호스트와 입력 권한 클라이언트가 같은 틱에 호출하며,
    /// 클라이언트에서는 State Authority를 요구하지 않는 동작(무기 휘두르기)만 실행돼 예측됩니다.
    /// </summary>
    void ApplyUseItem()
    {
        if (status.IsDead || status.IsAttacking || status.IsHeld)
        {
            return;
        }

        if (HasStateAuthority)
        {
            EnsureActiveHotbarSlotHasItem();
        }

        if (!TryGetActiveHotbarItem(out NetworkObject activeItemObject) ||
            !activeItemObject.TryGetComponent(out IPrimaryItemAction primaryAction))
        {
            return;
        }

        // 내구도를 모두 소모한 아이템은 사용할 수 없습니다.
        // 손전등은 고갈 순간 자동으로 꺼지므로 끄는 동작까지 막아도 문제가 없고,
        // 다시 켜려 하면 스위치 딸깍 소리만 나고 불은 켜지지 않습니다.
        if (activeItemObject.TryGetComponent(out ItemDurability durability) &&
            durability.IsDepleted)
        {
            if (HasStateAuthority &&
                activeItemObject.TryGetComponent(out FlashlightFeedbackAdapter flashlightFeedback))
            {
                flashlightFeedback.PlayDeadSwitchFeedback();
            }

            return;
        }

        ItemActionContext context = new(
            Object,
            this,
            combat,
            activeItemObject);
        if (primaryAction.CanExecute(context))
        {
            primaryAction.Execute(context);
        }
    }

    /// <summary>
    /// 사용 키를 떼면 준비자세로 들고 있던 섬광탄을 던지게 합니다. 준비 중이 아니면 아무것도 하지 않습니다.
    /// </summary>
    void ApplyReleaseItem()
    {
        if (TryGetActiveHotbarItem(out NetworkObject activeItemObject) &&
            activeItemObject.TryGetComponent(out FlashbangItem flashbang))
        {
            flashbang.RequestRelease();
        }
    }

    private void ApplyActiveHotbarSlot(
        HotbarSlot slot,
        bool turnOffPreviousFlashlight = true)
    {
        if (ForcedCarryObject != null && slot != HotbarSlot.ForcedCarry)
        {
            return;
        }

        if (ActiveHotbarSlot == slot)
        {
            return;
        }

        int previousCarryIndex = ActiveCarrySlotIndex;
        if (turnOffPreviousFlashlight &&
            previousCarryIndex >= 0 &&
            CarrySlots[previousCarryIndex] != null &&
            CarrySlots[previousCarryIndex].TryGetComponent(out FlashlightItem flashlight))
        {
            flashlight.SetLit(false);
        }
        ActiveHotbarSlot = slot;
        backpack?.EnsureClosedIfUnavailable();
    }

    private void ApplyHotbarToggleRequest(HotbarSlot requestedSlot)
    {
        // 양손 아이템을 드는 동안에는 다른 칸 선택과 같은 칸 재입력(맨손 전환)을 모두 무시합니다.
        if (ForcedCarryObject != null || IsHoldingTwoHandedCarryItem)
        {
            return;
        }

        if (ActiveHotbarSlot == requestedSlot)
        {
            ApplyActiveHotbarSlot(HotbarSlot.Unarmed);
            return;
        }

        if (CanSelectHotbarSlot(requestedSlot))
        {
            ApplyActiveHotbarSlot(requestedSlot);
        }
    }

    /// <summary>
    /// 마우스 휠 입력으로 1~4번 핫바를 원형으로 넘깁니다.
    /// steps가 양수(휠 올림)면 번호가 커지고(4번 다음은 1번), 음수(휠 내림)면 번호가 작아집니다(1번 다음은 4번).
    /// 맨손에서는 휠 올림이 1번부터, 휠 내림이 4번부터 찾습니다. 1~3번은 비어 있어도 선택하고,
    /// 4번은 가방을 멨을 때만 선택하며, 맨손으로는 돌아가지 않습니다.
    /// 양손 아이템을 드는 동안에는 번호 키와 같이 무시합니다.
    /// </summary>
    private void ApplyHotbarScrollRequest(int steps)
    {
        if (steps == 0 || ForcedCarryObject != null || IsHoldingTwoHandedCarryItem)
        {
            return;
        }

        int direction = steps > 0 ? 1 : -1;
        HotbarSlot targetSlot = ActiveHotbarSlot;
        for (int step = 0; step < Mathf.Abs(steps); step++)
        {
            if (!TryFindNextSelectableHotbarSlot(targetSlot, direction, out targetSlot))
            {
                break;
            }
        }

        if (targetSlot != ActiveHotbarSlot)
        {
            ApplyActiveHotbarSlot(targetSlot);
        }
    }

    /// <summary>
    /// current 다음(또는 이전) 칸부터 한 바퀴 돌며 선택할 수 있는 첫 핫바 칸을 찾습니다.
    /// HotbarSlot의 Carry1~Backpack 값(0~3)을 핫바 번호 순서로 씁니다.
    /// 찾지 못하면 current를 그대로 돌려주고 false를 반환합니다.
    /// </summary>
    private bool TryFindNextSelectableHotbarSlot(
        HotbarSlot current,
        int direction,
        out HotbarSlot next)
    {
        // 맨손처럼 번호가 없는 상태는 올릴 때 1번(0) 앞(-1), 내릴 때 4번(3) 뒤(4)에서 출발합니다.
        int currentIndex = IsNumberedHotbarSlot(current)
            ? (int)current
            : direction > 0 ? -1 : HotbarSlotCount;
        for (int offset = 1; offset <= HotbarSlotCount; offset++)
        {
            int index = currentIndex + direction * offset;
            index = (index % HotbarSlotCount + HotbarSlotCount) % HotbarSlotCount;
            HotbarSlot candidate = (HotbarSlot)index;
            if (CanSelectHotbarSlot(candidate))
            {
                next = candidate;
                return true;
            }
        }

        next = current;
        return false;
    }

    /// <summary>
    /// 핫바 칸을 선택(활성화)할 수 있는지 반환합니다.
    /// 1~3번 일반 손 슬롯은 비어 있어도 선택할 수 있고, 4번 가방 칸은 가방을 멨을 때만 선택할 수 있습니다.
    /// 예전 강제 휴대 칸은 그 칸에 물건이 있을 때만 유효합니다.
    /// </summary>
    private bool CanSelectHotbarSlot(HotbarSlot slot)
    {
        if (GetCarrySlotIndex(slot) >= 0)
        {
            return true;
        }

        if (slot == HotbarSlot.ForcedCarry)
        {
            return TryGetOwnedCarryItem(ForcedCarryObject, out _);
        }

        return slot == HotbarSlot.Backpack &&
               backpack != null &&
               backpack.TryGetStorage(out _);
    }

    /// <summary>
    /// 활성 핫바 칸이 유효한지 State Authority에서 매번 바로잡습니다.
    /// 양손 아이템이 있으면 그 칸을 고정하고, 선택할 수 없게 된 칸(가방을 잃은 4번 등)이면 맨손으로 돌립니다.
    /// 1~3번 칸은 비어 있어도 선택을 유지합니다.
    /// </summary>
    private void EnsureActiveHotbarSlotHasItem()
    {
        if (ForcedCarryObject != null)
        {
            if (TryGetOwnedCarryItem(ForcedCarryObject, out _))
            {
                backpack?.EnsureClosedIfUnavailable();

                if (ActiveHotbarSlot != HotbarSlot.ForcedCarry)
                {
                    ApplyActiveHotbarSlot(HotbarSlot.ForcedCarry);
                }

                return;
            }

            ForcedCarryObject = null;
            RefreshCarriedWeight();
        }

        if (TryActivateTwoHandedCarrySlot())
        {
            backpack?.EnsureClosedIfUnavailable();
            return;
        }

        if (ActiveHotbarSlot != HotbarSlot.Unarmed &&
            !CanSelectHotbarSlot(ActiveHotbarSlot))
        {
            ApplyActiveHotbarSlot(HotbarSlot.Unarmed);
        }

        backpack?.EnsureClosedIfUnavailable();
    }

    /// <summary>
    /// 일반 손 슬롯에 양손 아이템이 있으면 그 칸을 활성 슬롯으로 고정합니다.
    /// 양손 아이템은 칸에 넣어 둔 채 다른 아이템으로 바꿀 수 없으므로,
    /// 씬 전환이나 판매 실패 복원으로 다른 칸이 활성화된 경우에도 이 칸으로 되돌립니다.
    /// State Authority에서만 호출하며, 양손 아이템이 없으면 false를 반환합니다.
    /// </summary>
    private bool TryActivateTwoHandedCarrySlot()
    {
        for (int index = 0; index < CarrySlotCount; index++)
        {
            NetworkObject carryItem = CarrySlots[index];
            if (IsTwoHandedItem(carryItem) &&
                TryGetOwnedCarryItem(carryItem, out _))
            {
                ApplyActiveHotbarSlot((HotbarSlot)index);
                return true;
            }
        }

        return false;
    }

    private bool TryGetOwnedCarryItem(NetworkObject itemObject, out InventoryItem item)
    {
        item = null;
        return TryGetStateAuthorityItem(itemObject, out item) &&
               item.Location == ItemLocation.Carry &&
               item.ContainerObject == Object;
    }

    private static bool TryGetStateAuthorityItem(NetworkObject itemObject, out InventoryItem item)
    {
        item = null;
        return itemObject != null &&
               itemObject.TryGetComponent(out item) &&
               item.HasStateAuthority;
    }

    private static bool IsTwoHandedItem(NetworkObject itemObject)
    {
        return itemObject != null &&
               itemObject.TryGetComponent<ITwoHandedItem>(out _);
    }

    private void RefreshCarriedWeight()
    {
        if (!HasStateAuthority || status == null)
        {
            return;
        }

        float totalWeight = 0f;
        for (int i = 0; i < CarrySlotCount; i++)
        {
            totalWeight += GetItemAndContentsWeight(CarrySlots[i]);
        }

        totalWeight += GetItemAndContentsWeight(ForcedCarryObject);
        if (EquippedBackpackObject != null &&
            EquippedBackpackObject.TryGetComponent(out BackpackStorage storage))
        {
            totalWeight += storage.GetContainedWeight();
        }

        status.SetCarriedWeight(totalWeight);
    }

    private static float GetItemAndContentsWeight(NetworkObject itemObject)
    {
        if (itemObject == null || !itemObject.TryGetComponent(out InventoryItem item))
        {
            return 0f;
        }

        float weight = item.Weight;
        if (itemObject.TryGetComponent(out BackpackStorage storage))
        {
            weight += storage.GetContainedWeight();
        }

        return weight;
    }

    private static bool IsValidCarrySlot(int index)
    {
        return index >= 0 && index < CarrySlotCount;
    }

    private static int GetCarrySlotIndex(HotbarSlot slot)
    {
        return slot == HotbarSlot.Carry1 ? 0 :
            slot == HotbarSlot.Carry2 ? 1 :
            slot == HotbarSlot.Carry3 ? 2 : -1;
    }

    private static bool IsNumberedHotbarSlot(HotbarSlot slot)
    {
        return slot == HotbarSlot.Carry1 ||
               slot == HotbarSlot.Carry2 ||
               slot == HotbarSlot.Carry3 ||
               slot == HotbarSlot.Backpack;
    }
}
