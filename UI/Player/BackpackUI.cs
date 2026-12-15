using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Scripting.APIUpdating;
using UnityEngine.UI;

/// <summary>
/// 가방 창을 표시하고, 슬롯 사이로 아이템을 끌어 놓으면 이동을, 가방 칸을 클릭하면 손으로 꺼내기를,
/// 아이템을 창 밖에 놓으면 커서가 가리키는 쪽 바닥에 떨어뜨리기를 요청합니다.
/// 슬롯의 드래그·클릭 이벤트는 공통 부모인 이 오브젝트까지 올라오므로 여기서 한 번에 처리합니다.
/// </summary>
[MovedFrom(true, sourceClassName: "BackpackView")]
public sealed class BackpackUI :
    MonoBehaviour,
    IBeginDragHandler,
    IDragHandler,
    IEndDragHandler,
    IPointerClickHandler
{
    private const int InventorySlotCount = PlayerInventory.CarrySlotCount;
    private const int BackpackSlotCount = BackpackStorage.Capacity;
    // 슬롯 인덱스는 가방 칸(0~5) 다음에 휴대 칸(6~8)이 이어지는 통합 인덱스입니다.
    private const int TotalSlotCount = BackpackSlotCount + InventorySlotCount;
    // 끌고 있는 아이템이 원래 있던 칸의 아이콘 투명도입니다.
    private const float DragSourceIconAlpha = 0.4f;

    public GameObject backpackUI;
    public GameObject[] slots;
    [Tooltip("슬롯 배경 스프라이트입니다. 0은 기본, 1은 아이템을 놓을 칸 강조입니다.")]
    public Sprite[] inventorySlotImages;

    // [가방 닫기 버튼] 비활성. 복원하려면 이 표시가 붙은 주석을 모두 풀고, 프리팹에서 closeButton을 다시 연결합니다.
    // [Tooltip("가방 UI 중앙에서 가방을 닫는 버튼입니다.")]
    // [SerializeField] private Button closeButton;

    [Tooltip("아이템을 끄는 동안 커서를 따라다니는 아이콘입니다. 레이캐스트를 받지 않아야 합니다.")]
    [SerializeField] private Image dragIcon;

    [Tooltip("끌던 아이템을 다른 칸에 놓을 때 이 기기에서만 재생하는 소리입니다.")]
    [SerializeField] private AudioClip dropSound;

    [Tooltip("가방 창을 열고 닫을 때의 연출입니다. 이 오브젝트에 붙인 BackpackUITransition을 연결합니다.")]
    [SerializeField] private BackpackUITransition transition;

    private InventoryItemSlotIcon[] slotPreviews;
    private Image[] slotImages;
    private Slider[] slotDurabilityBars;
    // 내구도는 스냅샷 갱신 없이 계속 변하므로, 가방이 열려 있는 동안 매 프레임 다시 읽을 슬롯별 원본입니다.
    private InventoryItemSnapshot[] slotDurabilitySources;
    private IBackpackReadModel backpackReadModel;
    private IBackpackCommands commands;
    private ILocalCameraPort cameraPort;
    private BackpackSnapshot snapshot;
    // 끌기 시작한 칸과 포인터 아래에서 강조 중인 놓을 칸입니다. 없으면 -1입니다.
    private int dragSourceSlot = -1;
    private int dragHoverSlot = -1;
    private bool isInitialized;

    public bool HasRequiredReferences =>
        backpackUI != null &&
        HasRequiredSlots() &&
        // [가방 닫기 버튼] closeButton != null &&
        dragIcon != null &&
        transition != null &&
        transition.HasRequiredReferences;

    private void Awake()
    {
        InitializeSlots();
        SetVisible(false, true);
    }

    // [가방 닫기 버튼]
    // private void OnEnable()
    // {
    //     if (closeButton != null)
    //     {
    //         closeButton.onClick.AddListener(HandleCloseButtonClicked);
    //     }
    // }

    private void OnDisable()
    {
        // [가방 닫기 버튼]
        // if (closeButton != null)
        // {
        //     closeButton.onClick.RemoveListener(HandleCloseButtonClicked);
        // }

        ClearVisuals();
    }

    private void OnDestroy()
    {
        Unbind();
    }

    private void Update()
    {
        if (snapshot.IsOpen && isInitialized)
        {
            RefreshDurabilityBars();
        }
    }

    public void Bind(LocalPlayerContext context)
    {
        Unbind();
        backpackReadModel = context.BackpackReadModel;
        commands = context.BackpackCommands;
        cameraPort = context.Camera;

        if (backpackReadModel != null)
        {
            backpackReadModel.BackpackSnapshotChanged += HandleSnapshotChanged;
            snapshot = backpackReadModel.BackpackSnapshot;
        }

        ApplySnapshot(true);
    }

    public void Unbind()
    {
        if (backpackReadModel != null)
        {
            backpackReadModel.BackpackSnapshotChanged -= HandleSnapshotChanged;
        }

        backpackReadModel = null;
        commands = null;
        cameraPort = null;
        snapshot = default;
        ClearVisuals();
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (!snapshot.IsOpen ||
            !isInitialized ||
            dragIcon == null ||
            eventData.button != PointerEventData.InputButton.Left)
        {
            return;
        }

        int slotIndex = FindSlotIndex(eventData.pointerPressRaycast.gameObject);
        InventoryItemSnapshot source = GetSlotSource(slotIndex);
        if (!source.IsValid)
        {
            return;
        }

        dragSourceSlot = slotIndex;
        SetSlotIconAlpha(dragSourceSlot, DragSourceIconAlpha);
        dragIcon.sprite = source.UIIcon;
        dragIcon.gameObject.SetActive(true);
        MoveDragIcon(eventData);
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (dragSourceSlot < 0)
        {
            return;
        }

        MoveDragIcon(eventData);
        int hoverSlot = FindSlotIndex(eventData.pointerCurrentRaycast.gameObject);
        SetDragHoverSlot(hoverSlot != dragSourceSlot ? hoverSlot : -1);
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        int fromSlot = dragSourceSlot;
        CancelDrag();
        if (fromSlot < 0 || !snapshot.IsOpen || commands == null)
        {
            return;
        }

        int toSlot = FindSlotIndex(eventData.pointerCurrentRaycast.gameObject);
        bool fromBackpack = fromSlot < BackpackSlotCount;
        if (toSlot < 0)
        {
            // 아이템을 가방 창 밖에 놓으면 커서가 가리키는 쪽 바닥에 떨어뜨립니다. 창 안의 칸 사이 빈 곳에 놓으면 취소입니다.
            if (!IsInsideWindow(eventData) &&
                TryGetViewDirection(eventData.position, out Vector3 viewDirection))
            {
                UISoundPlayback.Play(dropSound);
                if (fromBackpack)
                {
                    commands.RequestDropFromBackpack(fromSlot, viewDirection);
                }
                else
                {
                    commands.RequestDropFromCarry(
                        fromSlot - BackpackSlotCount,
                        viewDirection);
                }
            }

            return;
        }

        if (toSlot == fromSlot)
        {
            return;
        }

        UISoundPlayback.Play(dropSound);
        bool toBackpack = toSlot < BackpackSlotCount;
        if (fromBackpack && toBackpack)
        {
            commands.RequestBackpackSlotSwap(fromSlot, toSlot);
        }
        else if (!fromBackpack && !toBackpack)
        {
            commands.RequestCarrySlotSwap(
                fromSlot - BackpackSlotCount,
                toSlot - BackpackSlotCount);
        }
        else
        {
            int backpackSlot = fromBackpack ? fromSlot : toSlot;
            int carrySlot = fromBackpack ? toSlot : fromSlot;
            commands.RequestBackpackSwap(
                backpackSlot,
                carrySlot - BackpackSlotCount);
        }
    }

    /// <summary>
    /// 가방 칸의 아이템을 클릭하면 손 칸의 첫 빈 칸으로 꺼냅니다. 빈 칸이 없으면 아무 일도 하지 않습니다.
    /// </summary>
    public void OnPointerClick(PointerEventData eventData)
    {
        // 드래그를 끝내며 뗀 것도 클릭으로 들어오므로 걸러 냅니다.
        if (eventData.dragging ||
            eventData.button != PointerEventData.InputButton.Left ||
            !snapshot.IsOpen ||
            !isInitialized ||
            commands == null)
        {
            return;
        }

        int slotIndex = FindSlotIndex(eventData.pointerPressRaycast.gameObject);
        if (slotIndex < 0 ||
            slotIndex >= BackpackSlotCount ||
            !GetSlotSource(slotIndex).IsValid)
        {
            return;
        }

        InventoryItemSnapshot[] carryItems = snapshot.CarryItems;
        for (int carrySlot = 0; carrySlot < carryItems.Length; carrySlot++)
        {
            if (!carryItems[carrySlot].IsValid)
            {
                UISoundPlayback.Play(dropSound);
                commands.RequestBackpackSwap(slotIndex, carrySlot);
                return;
            }
        }
    }

    private void HandleSnapshotChanged(BackpackSnapshot nextSnapshot)
    {
        snapshot = nextSnapshot;
        ApplySnapshot(false);
    }

    private void InitializeSlots()
    {
        if (!HasRequiredSlots())
        {
            Debug.LogError(
                $"가방 UI 슬롯이 {TotalSlotCount}개 연결되어야 합니다.",
                this);
            return;
        }

        slotPreviews = new InventoryItemSlotIcon[TotalSlotCount];
        slotImages = new Image[TotalSlotCount];
        slotDurabilityBars = new Slider[TotalSlotCount];
        slotDurabilitySources = new InventoryItemSnapshot[TotalSlotCount];
        for (int i = 0; i < TotalSlotCount; i++)
        {
            if (!slots[i].TryGetComponent(out slotPreviews[i]))
            {
                Debug.LogError(
                    $"{nameof(BackpackUI)}: '{slots[i].name}' 슬롯에 {nameof(InventoryItemSlotIcon)}이 없습니다.",
                    slots[i]);
            }

            slotImages[i] = slots[i].GetComponent<Image>();
            slotDurabilityBars[i] =
                ItemDurabilityBar.FindInSlot(slots[i], nameof(BackpackUI));
        }

        ClearSlotInfos();
        isInitialized = true;
    }

    private bool HasRequiredSlots()
    {
        if (slots == null || slots.Length < TotalSlotCount)
        {
            return false;
        }

        for (int i = 0; i < TotalSlotCount; i++)
        {
            if (slots[i] == null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 레이캐스트에 맞은 오브젝트가 속한 슬롯의 통합 인덱스를 찾습니다. 슬롯 밖이면 -1입니다.
    /// </summary>
    private int FindSlotIndex(GameObject target)
    {
        if (target == null)
        {
            return -1;
        }

        for (int i = 0; i < TotalSlotCount; i++)
        {
            if (target.transform.IsChildOf(slots[i].transform))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 포인터가 가방 창을 이루는 구역(가방 칸 구역, 손 칸 구역) 안에 있는지 반환합니다.
    /// 손 칸 사이 틈처럼 그래픽이 없는 곳은 레이캐스트에 잡히지 않으므로 구역의 사각형으로 판정합니다.
    /// </summary>
    private bool IsInsideWindow(PointerEventData eventData)
    {
        foreach (Transform child in backpackUI.transform)
        {
            // 커서를 따라다니는 아이콘은 창의 구역이 아닙니다.
            if (child is RectTransform section &&
                section != dragIcon.rectTransform &&
                section.gameObject.activeInHierarchy &&
                RectTransformUtility.RectangleContainsScreenPoint(
                    section,
                    eventData.position,
                    eventData.pressEventCamera))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 화면의 한 점이 가리키는 방향을 화면 카메라 기준 방향으로 구합니다.
    /// 버릴 자리는 서버가 자기 시선으로 정하므로, 월드 방향이 아니라 시선에 상대적인 방향을 보냅니다.
    /// </summary>
    private bool TryGetViewDirection(Vector2 screenPosition, out Vector3 viewDirection)
    {
        Camera viewCamera = cameraPort?.RenderCamera;
        if (viewCamera == null)
        {
            viewDirection = Vector3.forward;
            return false;
        }

        viewDirection = viewCamera.transform.InverseTransformDirection(
            viewCamera.ScreenPointToRay(screenPosition).direction);
        return true;
    }

    private InventoryItemSnapshot GetSlotSource(int slotIndex)
    {
        bool isBackpackSlot = slotIndex < BackpackSlotCount;
        InventoryItemSnapshot[] items = isBackpackSlot
            ? snapshot.BackpackItems
            : snapshot.CarryItems;
        int itemIndex = isBackpackSlot
            ? slotIndex
            : slotIndex - BackpackSlotCount;
        return items != null && itemIndex >= 0 && itemIndex < items.Length
            ? items[itemIndex]
            : default;
    }

    private void ApplySnapshot(bool immediate)
    {
        SetVisible(snapshot.IsOpen, immediate);
        if (!snapshot.IsOpen || !isInitialized)
        {
            CancelDrag();
            return;
        }

        for (int i = 0; i < TotalSlotCount; i++)
        {
            SetSlotPreview(i, GetSlotSource(i));
        }
    }

    private void SetSlotPreview(int slotIndex, InventoryItemSnapshot source)
    {
        if (slotPreviews != null && slotPreviews[slotIndex] != null)
        {
            slotPreviews[slotIndex].SetSource(source);
        }

        SetSlotInfo(slotIndex, source);
    }

    /// <summary>
    /// 내구도가 있는 아이템이면 잔여 내구도 슬라이더를 표시하고, 아니면 숨깁니다.
    /// </summary>
    private void SetSlotInfo(int slotIndex, InventoryItemSnapshot source)
    {
        if (slotDurabilitySources != null &&
            slotIndex >= 0 &&
            slotIndex < slotDurabilitySources.Length)
        {
            slotDurabilitySources[slotIndex] =
                ItemDurabilityBar.ShouldShow(source) ? source : default;
        }

        ItemDurabilityBar.Show(GetSlotElement(slotDurabilityBars, slotIndex), source);
    }

    /// <summary>
    /// 가방이 열려 있는 동안 켜진 손전등처럼 계속 소모되는 내구도를 슬라이더에 반영합니다.
    /// </summary>
    private void RefreshDurabilityBars()
    {
        if (slotDurabilityBars == null || slotDurabilitySources == null)
        {
            return;
        }

        for (int i = 0; i < slotDurabilityBars.Length; i++)
        {
            ItemDurabilityBar.Refresh(slotDurabilityBars[i], slotDurabilitySources[i]);
        }
    }

    private static T GetSlotElement<T>(T[] elements, int slotIndex)
        where T : Component
    {
        return elements != null && slotIndex >= 0 && slotIndex < elements.Length
            ? elements[slotIndex]
            : null;
    }

    private void ClearSlotInfos()
    {
        if (slotDurabilityBars == null)
        {
            return;
        }

        for (int i = 0; i < slotDurabilityBars.Length; i++)
        {
            SetSlotInfo(i, default);
        }
    }

    private void ClearVisuals()
    {
        CancelDrag();
        ClearPreviews();
        ClearSlotInfos();
        SetVisible(false, true);
    }

    private void ClearPreviews()
    {
        if (slotPreviews == null)
        {
            return;
        }

        for (int i = 0; i < slotPreviews.Length; i++)
        {
            if (slotPreviews[i] != null)
            {
                slotPreviews[i].Clear();
            }
        }
    }

    private void MoveDragIcon(PointerEventData eventData)
    {
        RectTransform iconTransform = dragIcon.rectTransform;
        if (RectTransformUtility.ScreenPointToWorldPointInRectangle(
                iconTransform,
                eventData.position,
                eventData.pressEventCamera,
                out Vector3 worldPosition))
        {
            iconTransform.position = worldPosition;
        }
    }

    /// <summary>
    /// 끌던 아이콘과 강조를 원래대로 돌립니다. 드래그 중이 아니면 아무것도 바꾸지 않습니다.
    /// </summary>
    private void CancelDrag()
    {
        SetDragHoverSlot(-1);
        SetSlotIconAlpha(dragSourceSlot, 1f);
        dragSourceSlot = -1;
        if (dragIcon != null)
        {
            dragIcon.gameObject.SetActive(false);
        }
    }

    private void SetDragHoverSlot(int slotIndex)
    {
        if (dragHoverSlot == slotIndex)
        {
            return;
        }

        SetSlotHighlight(dragHoverSlot, false);
        dragHoverSlot = slotIndex;
        SetSlotHighlight(dragHoverSlot, true);
    }

    private void SetSlotHighlight(int slotIndex, bool highlighted)
    {
        Image slotImage = GetSlotElement(slotImages, slotIndex);
        if (slotImage != null)
        {
            slotImage.sprite = inventorySlotImages[highlighted ? 1 : 0];
        }
    }

    private void SetSlotIconAlpha(int slotIndex, float alpha)
    {
        InventoryItemSlotIcon slotPreview = GetSlotElement(slotPreviews, slotIndex);
        if (slotPreview != null)
        {
            slotPreview.SetAlpha(alpha);
        }
    }

    // [가방 닫기 버튼]
    // private void HandleCloseButtonClicked()
    // {
    //     commands?.RequestCloseBackpack();
    // }

    /// <summary>
    /// 가방 창을 보이거나 숨깁니다. immediate가 false이면 열기·닫기 연출을 재생합니다.
    /// </summary>
    private void SetVisible(bool visible, bool immediate)
    {
        if (transition != null)
        {
            transition.SetOpen(visible, immediate);
        }
        else if (backpackUI != null)
        {
            backpackUI.SetActive(visible);
        }
    }
}
