using Fusion;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 아이템이 현재 존재하는 컨테이너 종류를 나타냅니다.
/// </summary>
public enum ItemLocation : byte
{
    World,
    Carry,
    Backpack,
    Equipped
}

/// <summary>
/// 모든 네트워크 아이템이 공유하는 위치, 컨테이너, 무게와 표시 상태를 관리합니다.
/// 구체적인 공격, 사용, 보상 기능은 능력 인터페이스로 제공합니다.
/// </summary>
[RequireComponent(typeof(NetworkObject), typeof(InventoryItemVisual), typeof(InventoryItemDropper))]
public abstract class InventoryItem : NetworkBehaviour, IInventoryItemState
{
    [Header("아이템 정의")]
    [Tooltip("이 아이템 종류가 공유하는 식별자, 표시 정보와 정적 스탯입니다.")]
    [SerializeField] private ItemDefinition definition;

    [Tooltip("줍기, 낙하 충돌 연출에 사용할 연출 프리팹입니다. 처음 연출을 재생할 때 이 아이템의 자식으로 생성합니다. 비워 두면 프리팹 안에 넣어 둔 연출과 플레이어의 기본 연출만 사용합니다.")]
    [SerializeField] private FeedbackPlayer feedbackPrefab;

    [Header("한 손 들기")]
    [Tooltip("손잡이 없이 손바닥을 위로 펴서 올려 드는 물건입니다. 끄면 주먹으로 쥡니다.")]
    [SerializeField] private bool carryOnPalm;

    [Tooltip("손 소켓에서 이 아이템 원점까지의 오프셋입니다. 들었을 때 아이템이 향하는 방향 기준입니다. 쥐는 물건은 0이면 원점을 주먹 안에 쥐고, 손바닥에 올리는 물건은 바닥이 손바닥 표면에 닿게 둡니다.")]
    [SerializeField] private Vector3 carryOffset;

    [Tooltip("들었을 때 아이템이 향하는 방향에서 더 돌리는 각도입니다. 아이템 원점을 축으로 돌아 위의 오프셋 위치는 그대로입니다.")]
    [SerializeField] private Vector3 carryEulerAngles;

    [Networked] public ItemLocation Location { get; private set; }
    [Networked] public NetworkObject ContainerObject { get; private set; }

    // 내려놓은 아이템이 부딪힐 때마다 증가하며, 각 클라이언트가 변화를 보고 연출을 재생합니다.
    [Networked] private int WorldImpactSequence { get; set; }

    /// <summary>
    /// 플레이어가 집거나 밀 수 없게 잠긴 상태입니다. 트럭이 수거하는 동안의 판매 상자처럼 처리 중인 아이템에 씁니다.
    /// </summary>
    [Networked] public NetworkBool IsPickupLocked { get; private set; }

    /// <summary>
    /// 플레이어가 떨구거나 던져 바닥에 놓인 상태입니다. 누구든 다시 집으면 풀립니다. 집사가 주울 물건을 고를 때 씁니다.
    /// </summary>
    [Networked] public NetworkBool IsDroppedByPlayer { get; private set; }

    /// <summary>
    /// [의뢰] 이 아이템을 얻은 탐험 번호(LobbyRequestBoard.CurrentExpedition)입니다. 저택에서 나올 때 찍히고 씬을 옮겨도 유지됩니다.
    /// 0이면 탐험에서 얻지 않은 아이템(상점 구매 등)입니다. 의뢰는 그 의뢰의 탐험에서 얻은 아이템만 인정합니다.
    /// </summary>
    [Networked] public int FoundExpedition { get; private set; }

    private bool isNetworkReady;
    private WorldItemPhysics worldItemPhysics;
    protected InventoryItemVisual visual;
    private InventoryItemDropper dropper;

    // 아이템 프리팹 안에 직접 넣은 연출과, 연출 프리팹으로 만든 인스턴스입니다.
    private FeedbackPlayer[] ownFeedbackPlayers = System.Array.Empty<FeedbackPlayer>();
    private FeedbackPlayer feedbackInstance;

    // Render()에서 위치와 충돌 순번이 이전 프레임과 달라졌을 때만 연출을 재생하기 위한 캐시입니다.
    private bool hasPresentedState;
    private ItemLocation presentedLocation;
    private int presentedWorldImpactSequence;

    public ItemDefinition Definition => definition;
    public virtual float Weight => definition != null ? definition.Weight : 1f;
    public NetworkObject ItemObject => Object;
    public string PersistenceId => definition != null
        ? definition.Id
        : string.Empty;
    public string DisplayName => definition != null &&
                                 !string.IsNullOrWhiteSpace(definition.DisplayName)
        ? definition.DisplayName
        : name;
    public Vector3 WorldPosition =>
        worldItemPhysics != null
            ? worldItemPhysics.Position
            : transform.position;
    public Quaternion WorldRotation =>
        worldItemPhysics != null
            ? worldItemPhysics.Rotation
            : transform.rotation;
    public bool IsNetworkReady => isNetworkReady;
    public bool IsWorldItemReadyAndFree =>
        isNetworkReady &&
        Location == ItemLocation.World &&
        ContainerObject == null;

    public override void Spawned()
    {
        worldItemPhysics = GetComponent<WorldItemPhysics>();
        visual = GetComponent<InventoryItemVisual>();
        dropper = GetComponent<InventoryItemDropper>();
        ownFeedbackPlayers = GetComponentsInChildren<FeedbackPlayer>();
        hasPresentedState = false;

        worldItemPhysics?.Initialize(this);
        isNetworkReady = true;

        // [호스트 승계] 판매 도중 잠근 판매 상자는 승계 뒤 그 판매가 이어지지 않습니다(판매 진행은 이전 Host 메모리에만 있음).
        // 잠긴 채로 두면 영영 집을 수 없으므로 복원 스폰 때 잠금을 풉니다. 마신 음료·던진 섬광탄의 잠금은 그대로 둡니다.
        if (HasStateAuthority && Object.IsResume && IsPickupLocked && this is SalePackageItem)
        {
            IsPickupLocked = false;
        }

        if (HasStateAuthority && Location == ItemLocation.World)
        {
            worldItemPhysics?.TryActivateInitialWorld();
        }
        else if (Location != ItemLocation.World)
        {
            worldItemPhysics?.SetContainerPhysics();
        }

        if (!Object.HasStateAuthority && Object.IsInSimulation)
        {
            Runner.SetIsSimulated(Object, false);
        }

        visual.ApplyLocationVisual(Location, ContainerObject, worldItemPhysics);
        dropper.Initialize(worldItemPhysics);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        // 디스폰된 뒤 파괴되기 전까지 남아 있는 동안 줍기 후보 검사 등이 네트워크 상태를 읽지 않게 합니다.
        isNetworkReady = false;
    }

    public override void FixedUpdateNetwork()
    {
        worldItemPhysics?.FixedUpdateNetwork();
    }

    /// <summary>
    /// 복제된 위치와 충돌 순번의 변화를 보고 줍기, 낙하 충돌 연출을 재생합니다.
    /// 연출 내용은 네트워크로 보내지 않고 각 클라이언트가 직접 재생합니다.
    /// </summary>
    public override void Render()
    {
        ItemLocation previousLocation = presentedLocation;
        int previousWorldImpactSequence = presentedWorldImpactSequence;
        bool hadPresentedState = hasPresentedState;

        presentedLocation = Location;
        presentedWorldImpactSequence = WorldImpactSequence;
        hasPresentedState = true;

        // 스폰과 같은 프레임에 끝난 복원이나 지급, 늦게 접속한 시점의 상태는 연출 없이 받아들입니다.
        if (!hadPresentedState)
        {
            return;
        }

        // 가방을 든 채 주워 가방에 바로 담은 경우(Backpack)도 줍기입니다.
        if (previousLocation == ItemLocation.World &&
            presentedLocation != ItemLocation.World)
        {
            PlayGrabFeedback();
        }

        if (previousWorldImpactSequence != presentedWorldImpactSequence &&
            presentedLocation == ItemLocation.World)
        {
            PlayLandFeedback();
        }
    }

    protected virtual void LateUpdate()
    {
        if (!isNetworkReady)
        {
            return;
        }

        visual.ApplyLocationVisual(Location, ContainerObject, worldItemPhysics);
    }

    /// <summary>
    /// 현재 컨테이너 연결을 따라 이 아이템을 소유한 플레이어를 찾습니다.
    /// </summary>
    public bool TryGetOwningPlayer(out IPlayerInventoryView owner)
    {
        owner = null;
        if (ContainerObject == null)
        {
            return false;
        }

        if (Location == ItemLocation.Carry || Location == ItemLocation.Equipped)
        {
            return ContainerObject.TryGetComponent(out owner);
        }

        if (Location == ItemLocation.Backpack &&
            ContainerObject.TryGetComponent(out IPlayerOwnable storage))
        {
            return storage.TryGetOwningPlayer(out owner);
        }

        return false;
    }

    /// <summary>
    /// 손에 들고 이어 가는 동작(섬광탄 준비자세, 음료 마시기)을 계속할 수 있으면 들고 있는 플레이어의 인벤토리를 돌려줍니다.
    /// 다른 칸으로 바꿨거나, 가방을 열었거나, 붙잡혔거나, 죽어서 손에서 떨어졌으면 false입니다.
    /// </summary>
    protected bool TryGetUsingHolder(out PlayerInventory inventory)
    {
        inventory = null;
        if (Location != ItemLocation.Carry ||
            ContainerObject == null ||
            !ContainerObject.TryGetComponent(out inventory) ||
            !inventory.IsActiveCarryItem(Object))
        {
            return false;
        }

        if (ContainerObject.TryGetComponent(out PlayerStatus status) &&
            (status.IsDead || status.IsHeld))
        {
            return false;
        }

        return !ContainerObject.TryGetComponent(out PlayerBackpack backpack) || !backpack.IsOpen;
    }

    internal bool TryMoveToContainer(ItemLocation targetLocation, NetworkObject targetContainer)
    {
        if (!HasStateAuthority ||
            targetLocation == ItemLocation.World ||
            targetContainer == null ||
            !CanMoveToContainer(targetLocation, targetContainer))
        {
            return false;
        }

        ApplyLocation(targetLocation, targetContainer, transform.position);
        return true;
    }

    /// <summary>
    /// State Authority에서 플레이어가 집거나 밀 수 없게 잠그거나 풉니다.
    /// </summary>
    internal void SetPickupLocked(bool locked)
    {
        if (HasStateAuthority)
        {
            IsPickupLocked = locked;
        }
    }

    /// <summary>
    /// [의뢰] State Authority에서 이 아이템을 얻은 탐험 번호를 기록합니다. 저택 스폰과 씬 전환 복원에서 호출합니다.
    /// </summary>
    internal void MarkFoundIn(int expedition)
    {
        if (HasStateAuthority)
        {
            FoundExpedition = expedition;
        }
    }

    protected virtual bool CanMoveToContainer(
        ItemLocation targetLocation,
        NetworkObject targetContainer)
    {
        return true;
    }

    /// <param name="viewDirection">시선 기준으로 내려놓을 방향입니다. null이면 시선 정면입니다.</param>
    /// <param name="tossSpeed">내려놓는 방향으로 던지는 속력입니다. 0이면 던지지 않습니다.</param>
    internal bool TryDropFromPlayer(
        NetworkObject playerObject,
        ItemLocation expectedLocation = ItemLocation.Carry,
        Vector3? viewDirection = null,
        float tossSpeed = 0f)
        => TryDropFromPlayerInternal(
            playerObject,
            expectedLocation,
            playerObject,
            false,
            default,
            default,
            viewDirection,
            tossSpeed);

    /// <summary>
    /// DropAll처럼 별도로 탐색한 월드 Pose에서 아이템 드롭을 시도합니다.
    /// </summary>
    /// <param name="expectedContainer">지금 아이템이 든 컨테이너입니다. 손 칸은 플레이어, 가방 칸은 가방입니다.</param>
    internal bool TryDropFromPlayerAtPose(
        NetworkObject playerObject,
        ItemLocation expectedLocation,
        NetworkObject expectedContainer,
        Vector3 requestedDropPosition,
        Quaternion requestedDropRotation)
        => TryDropFromPlayerInternal(
            playerObject,
            expectedLocation,
            expectedContainer,
            true,
            requestedDropPosition,
            requestedDropRotation,
            null,
            0f);

    /// <summary>
    /// 가방 칸에 든 아이템처럼 플레이어가 직접 들고 있지 않은 아이템을, 그 플레이어의 시선 기준 방향으로 팔 거리만큼 떨어진 곳에서 그 방향으로 던집니다.
    /// </summary>
    /// <param name="viewDirection">시선 기준으로 내려놓을 방향입니다.</param>
    /// <param name="tossSpeed">내려놓는 방향으로 던지는 속력입니다. 0이면 던지지 않습니다.</param>
    internal bool TryDropFromContainer(
        NetworkObject playerObject,
        ItemLocation expectedLocation,
        NetworkObject expectedContainer,
        Vector3 viewDirection,
        float tossSpeed)
        => TryDropFromPlayerInternal(
            playerObject,
            expectedLocation,
            expectedContainer,
            false,
            default,
            default,
            viewDirection,
            tossSpeed);

    private bool TryDropFromPlayerInternal(
        NetworkObject playerObject,
        ItemLocation expectedLocation,
        NetworkObject expectedContainer,
        bool useRequestedDropPose,
        Vector3 requestedDropPosition,
        Quaternion requestedDropRotation,
        Vector3? viewDirection,
        float tossSpeed)
    {
        if (!HasStateAuthority ||
            playerObject == null ||
            Location != expectedLocation ||
            ContainerObject != expectedContainer ||
            !dropper.TryFindDropPose(
                playerObject,
                useRequestedDropPose,
                requestedDropPosition,
                requestedDropRotation,
                viewDirection,
                tossSpeed,
                out Vector3 dropPosition,
                out Quaternion dropRotation,
                out Vector3 recoveryPosition,
                out Vector3 dropVelocity,
                out Vector3 dropAngularVelocity))
        {
            return false;
        }

        if (!TryPlaceInWorldInternal(
                expectedLocation,
                expectedContainer,
                dropPosition,
                dropRotation,
                recoveryPosition,
                true))
        {
            return false;
        }

        // 물리를 켠 뒤라야 속도가 남습니다.
        worldItemPhysics?.Launch(dropVelocity, dropAngularVelocity);
        IsDroppedByPlayer = true;
        return true;
    }

    internal bool TryPlaceInWorld(
        ItemLocation expectedLocation,
        NetworkObject expectedContainer,
        Vector3 worldPosition,
        Quaternion worldRotation)
    {
        return TryPlaceInWorldInternal(
            expectedLocation,
            expectedContainer,
            worldPosition,
            worldRotation,
            worldPosition,
            true);
    }

    private bool TryPlaceInWorldInternal(
        ItemLocation expectedLocation,
        NetworkObject expectedContainer,
        Vector3 worldPosition,
        Quaternion worldRotation,
        Vector3 recoveryPosition,
        bool activatePhysics)
    {
        if (!HasStateAuthority ||
            Location != expectedLocation ||
            ContainerObject != expectedContainer)
        {
            return false;
        }

        ItemLocation previousLocation = Location;
        NetworkObject previousContainer = ContainerObject;
        Vector3 previousWorldPosition = transform.position;

        if (activatePhysics)
        {
            worldItemPhysics?.ActivateWorld(
                worldPosition,
                worldRotation,
                recoveryPosition);
        }
        else
        {
            transform.SetPositionAndRotation(
                worldPosition,
                worldRotation);
            worldItemPhysics?.SetContainerPhysics();
        }

        Location = ItemLocation.World;
        ContainerObject = null;
        visual.ApplyLocationVisual(Location, ContainerObject, worldItemPhysics);
        OnLocationChanged(
            previousLocation,
            ItemLocation.World,
            previousContainer,
            null,
            previousWorldPosition);
        return true;
    }

    /// <summary>
    /// State Authority가 월드에 놓인 이 아이템이 부딪혔음을 기록합니다.
    /// </summary>
    internal void ReportWorldImpact()
    {
        if (!HasStateAuthority || Location != ItemLocation.World)
        {
            return;
        }

        WorldImpactSequence++;
    }

    internal bool TryDetachForDespawn(NetworkObject expectedContainer)
    {
        return TryPlaceInWorldInternal(
            Location,
            expectedContainer,
            transform.position,
            transform.rotation,
            transform.position,
            false);
    }

    private void ApplyLocation(ItemLocation targetLocation, NetworkObject targetContainer, Vector3 previousWorldPosition)
    {
        ItemLocation previousLocation = Location;
        NetworkObject previousContainer = ContainerObject;

        worldItemPhysics?.SetContainerPhysics();
        Location = targetLocation;
        ContainerObject = targetContainer;
        IsDroppedByPlayer = false;
        visual.ApplyLocationVisual(Location, ContainerObject, worldItemPhysics);
        OnLocationChanged(
            previousLocation,
            targetLocation,
            previousContainer,
            targetContainer,
            previousWorldPosition);
    }

    public virtual void CorrectCarryTransform(IPlayerInventoryView inventory)
    {
        if (visual.TryCorrectTwoHandedCarryTransform(inventory))
        {
            return;
        }

        if (inventory == null ||
            !inventory.TryGetCarryPose(
                CarryPose,
                out Vector3 position,
                out Quaternion rotation))
        {
            return;
        }

        Quaternion carryRotation = rotation * CarryFacing;
        transform.SetPositionAndRotation(
            position + carryRotation * carryOffset,
            carryRotation * Quaternion.Euler(carryEulerAngles));
    }

    /// <summary>
    /// 한 손으로 들 때의 손 자세입니다. 플레이어 손 포즈와 아이템을 놓을 손 소켓을 함께 정합니다.
    /// </summary>
    public virtual ItemCarryPose CarryPose => carryOnPalm ? ItemCarryPose.Palm : ItemCarryPose.Default;

    /// <summary>
    /// 한 손으로 들 때 손 회전에 더하는 회전입니다. 아이콘 굽기처럼 모델 +Z에 정의의 아이콘 Y 회전을 더한 면을 앞면으로 보고,
    /// 그 면이 든 사람을 향하게 돌립니다.
    /// </summary>
    public virtual Quaternion CarryFacing => Quaternion.Euler(
        0f,
        180f + (definition != null ? definition.InventoryPreviewEulerAngles.y : 0f),
        0f);

    protected virtual bool IsVisibleWhenEquipped => false;

    public virtual void CorrectEquippedTransform(IPlayerInventoryView inventory)
    {
    }

    protected virtual void OnLocationChanged(
        ItemLocation previousLocation,
        ItemLocation currentLocation,
        NetworkObject previousContainer,
        NetworkObject currentContainer,
        Vector3 previousWorldPosition)
    {
    }

    /// <summary>
    /// 아이템에 줍기 연출이 있으면 그것을, 없으면 주운 플레이어의 기본 줍기 연출을 재생합니다.
    /// </summary>
    private void PlayGrabFeedback()
    {
        if (TryGetItemFeedback(FeedbackCueId.ItemGrab, out FeedbackPlayer itemFeedback))
        {
            itemFeedback.Play(FeedbackCueId.ItemGrab);
            return;
        }

        // 가방에 바로 담은 아이템은 컨테이너가 가방이므로, 그 가방을 멘 플레이어를 찾아 재생합니다.
        if (TryGetOwningPlayer(out IPlayerInventoryView owner) &&
            owner.OwnerObject != null &&
            owner.OwnerObject.TryGetComponent(out FeedbackPlayer holderFeedback))
        {
            holderFeedback.Play(FeedbackCueId.ItemGrab);
        }
    }

    /// <summary>
    /// 낙하 충돌 연출은 아이템에 연결된 경우에만 재생합니다.
    /// 월드에 놓인 아이템에는 기본 연출을 대신 재생할 소지자가 없습니다.
    /// </summary>
    private void PlayLandFeedback()
    {
        if (TryGetItemFeedback(FeedbackCueId.ItemLand, out FeedbackPlayer itemFeedback))
        {
            itemFeedback.Play(FeedbackCueId.ItemLand);
        }
    }

    /// <summary>
    /// 파생 아이템의 고유 연출(섬광탄 던지기·폭발 등)을 이 클라이언트에서만 지정한 월드 위치에 재생합니다.
    /// 줍기·낙하와 같은 순서(아이템 프리팹 안 → feedbackPrefab)로 연출을 찾고, Cue가 연결되지 않았으면 조용히 건너뜁니다.
    /// 네트워크로 보내지 않으므로 각 클라이언트의 Render에서 복제된 상태 변화를 보고 호출합니다.
    /// </summary>
    protected bool PlayItemFeedback(FeedbackCueId cueId, Vector3 position)
    {
        return TryGetItemFeedback(cueId, out FeedbackPlayer itemFeedback) &&
               itemFeedback.Play(cueId, position);
    }

    /// <summary>
    /// PlayItemFeedback으로 재생 중인 파생 아이템의 고유 연출을 이 클라이언트에서 멈춥니다. 반복하는 연출을 끝낼 때 씁니다.
    /// </summary>
    protected bool StopItemFeedback(FeedbackCueId cueId)
    {
        return TryGetItemFeedback(cueId, out FeedbackPlayer itemFeedback) &&
               itemFeedback.Stop(cueId);
    }

    /// <summary>
    /// 해당 Cue를 재생할 연출을 아이템 프리팹 안, 연출 프리팹 순서로 찾습니다.
    /// </summary>
    private bool TryGetItemFeedback(FeedbackCueId cueId, out FeedbackPlayer itemFeedback)
    {
        foreach (FeedbackPlayer ownFeedback in ownFeedbackPlayers)
        {
            if (ownFeedback != null && ownFeedback.HasCue(cueId))
            {
                itemFeedback = ownFeedback;
                return true;
            }
        }

        itemFeedback = GetOrCreateFeedbackInstance();
        return itemFeedback != null && itemFeedback.HasCue(cueId);
    }

    /// <summary>
    /// 연출 프리팹을 처음 필요한 시점에 이 아이템의 자식으로 생성합니다.
    /// 한 번도 연출을 재생하지 않은 아이템에는 아무것도 만들지 않습니다.
    /// </summary>
    private FeedbackPlayer GetOrCreateFeedbackInstance()
    {
        if (feedbackInstance == null && feedbackPrefab != null)
        {
            feedbackInstance = Instantiate(feedbackPrefab, transform);
        }

        return feedbackInstance;
    }

    public Sprite GetItemIcon()
    {
        return definition.InventoryIcon;
    }

    protected virtual void OnValidate()
    {
        dropper ??= GetComponent<InventoryItemDropper>();
        dropper?.CheckOnValidate();
        worldItemPhysics ??= GetComponent<WorldItemPhysics>();

        if (feedbackPrefab != null &&
            feedbackPrefab.TryGetComponent<NetworkObject>(out _))
        {
            Debug.LogWarning(
                $"{name}: 연출 프리팹에는 NetworkObject를 넣을 수 없습니다.",
                this);
        }
    }
}
