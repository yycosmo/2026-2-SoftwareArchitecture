using TMPro;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;
using UnityEngine.UI;

[MovedFrom(true, sourceClassName: "PlayerHUDView")]
public sealed class PlayerHUDUI : MonoBehaviour
{
    private const int DisplayedHotbarSlotCount = 4;
    private const float DefaultCarrySlotScale = 1f;
    private const float HighlightedCarrySlotScale = 1.2f;
    // 각 핫바 슬롯에서 슬롯 번호를 표시하는 텍스트 오브젝트 이름입니다.
    private const string SlotNumberTextName = "SlotText";
    // 내구도 슬라이더는 1~3번 일반 손 슬롯에만 있습니다. 양손 아이템도 이 칸에 들어가므로 같은 슬라이더를 씁니다.
    private const int DurabilityBarCount = PlayerInventory.CarrySlotCount;

    public Slider hpBar;
    public Slider staminaBar;

    [Tooltip("체력이 줄면 앞 체력바를 따라 늦게 줄어드는 잔상 바입니다.")]
    [SerializeField] private Image backHpBar;
    [Tooltip("잔상 바가 1초에 줄어드는 체력바 비율입니다.")]
    [Min(0f)]
    [SerializeField] private float chipSpeed = 0.5f;
    [Tooltip("체력이 줄어든 뒤 잔상 바가 줄어들기 시작할 때까지 기다리는 시간(초)입니다. 그 사이 다시 맞으면 처음부터 다시 기다립니다.")]
    [Min(0f)]
    [SerializeField] private float chipDelay = 0.6f;
    private float chipTimer;
    private float currentHpValue = -1;

    [Header("인벤토리 슬롯")]
    public Image[] slots;
    [Tooltip("인벤토리 슬롯의 활성/비활성 상태 이미지입니다.")]
    public Sprite[] slotImages;
    [Tooltip("활성 슬롯의 번호 텍스트 색입니다. 비활성 슬롯은 프리펩에 지정된 원래 색으로 표시합니다.")]
    [SerializeField] private Color activeSlotNumberColor = new Color32(0x86, 0x00, 0x00, 0xFF);

    // 핫바에는 1~3번 일반 손 슬롯과 4번 가방만 표시합니다. 양손 아이템도 1~3번 칸 중 하나에 들어가 그 칸이 활성으로 표시됩니다.
    // 맨손(Unarmed)은 별도 칸(HandSlot) 없이 1~4번 칸을 모두 비활성으로 둡니다.

    public Sprite[] backpackIcon;
    public Image currentBackpackIcon;
    [Tooltip("가방을 메지 않았을 때 4번 칸에 표시할 점선 테두리 아이콘입니다.")]
    [SerializeField] private Sprite emptyBackpackIcon;

    [Header("체력 경고")]
    // [체력 경고 오버레이] 비활성. 복원하려면 이 표시가 붙은 주석을 모두 풀고, 프리펩에서 다음을 다시 설정합니다.
    // - Feedback_PlayerHealthLow 오브젝트 활성화, Low Health Feedback에 그 Image 연결
    // - Low Health Animators 배열에 Feedback_PlayerHealthLow의 Animator 추가
    // - 비활성 직전 프리펩 값: Low Health Full Ratio 0, Low Health Max Alpha 0.8, Low Health Fade Speed 2
    // [Tooltip("체력이 낮을 때 화면에 겹쳐 표시할 경고 그래픽입니다. 같은 오브젝트의 CanvasGroup 알파로 진하기를 조절하고, 그래픽 자체의 색은 애니메이션에 맡깁니다. 비워 두면 표시하지 않습니다.")]
    // [SerializeField] private Graphic lowHealthFeedback;
    [Tooltip("체력이 낮을 때 반복 재생할 애니메이터들입니다(HP 아이콘). 각 컨트롤러의 기본 상태에 반복 클립을 넣어 둡니다.")]
    [SerializeField] private Animator[] lowHealthAnimators;
    [Tooltip("경고가 나타나기 시작하는 체력 비율입니다. 체력이 이 값 이하가 되면 경고 애니메이션을 반복 재생합니다.")]
    [Range(0f, 1f)]
    [SerializeField] private float lowHealthStartRatio = 0.5f;
    // [체력 경고 오버레이]
    // [Tooltip("경고 알파가 최대 알파에 도달하는 체력 비율입니다. 시작 비율보다 작아야 합니다.")]
    // [Range(0f, 1f)]
    // [SerializeField] private float lowHealthFullRatio = 0.1f;
    // [Tooltip("체력이 최대 비율 이하일 때 경고 그래픽의 알파 값입니다. 경고가 너무 진하면 낮춥니다.")]
    // [Range(0f, 1f)]
    // [SerializeField] private float lowHealthMaxAlpha = 1f;
    // [Tooltip("경고 알파가 1초에 변하는 양입니다. 클수록 체력 변화를 빠르게 따라갑니다.")]
    // [Min(0f)]
    // [SerializeField] private float lowHealthFadeSpeed = 2f;

    [Header("음료 강화")]
    [Tooltip("[음료] 로컬 플레이어의 강화 효과를 화면 전체에 겹쳐 표시하는 컴포넌트입니다. 관전 중 HUD가 다른 플레이어를 보여 줘도 이 효과는 로컬 플레이어를 따라가도록, 로컬 바인딩(Bind) 때만 로컬 상태를 넘깁니다.")]
    [SerializeField] private SpeedBoostFeedbackUI speedBoostFeedbackUI;

    private readonly InventoryItemSlotIcon[] slotPreviews =
        new InventoryItemSlotIcon[PlayerInventory.CarrySlotCount];
    private readonly TMP_Text[] slotNumberTexts = new TMP_Text[DisplayedHotbarSlotCount];
    // 비활성일 때 되돌릴 슬롯별 원래 번호 색입니다.
    private readonly Color[] slotNumberDefaultColors = new Color[DisplayedHotbarSlotCount];
    // [체력 경고 오버레이]
    // // 체력에 따른 경고 진하기를 담당합니다. 그래픽 색의 알파는 깜빡임 애니메이션이 쓰므로 곱해져 표시됩니다.
    // private CanvasGroup lowHealthFeedbackGroup;
    // [가방 연출] 가방 창이 열려 있는 동안 휴대 칸 1~3을 투명하게 숨기는 CanvasGroup입니다. 처음 숨길 때 붙입니다.
    private readonly CanvasGroup[] carrySlotGroups =
        new CanvasGroup[PlayerInventory.CarrySlotCount];
    private readonly Slider[] durabilityBars = new Slider[DurabilityBarCount];
    // 내구도는 스냅샷 갱신 없이 계속 변하므로 매 프레임 다시 읽을 슬롯별 원본입니다.
    private readonly InventoryItemSnapshot[] durabilitySources =
        new InventoryItemSnapshot[DurabilityBarCount];
    private IPlayerStatusReadModel statusReadModel;
    private IInventoryReadModel inventoryReadModel;
    private IBackpackReadModel backpackReadModel;
    private PlayerStatusSnapshot statusSnapshot;
    private PlayerInventorySnapshot inventorySnapshot;
    private BackpackSnapshot backpackSnapshot;
    private PlayerHotbarSlot currentActiveSlot;

    public bool HasRequiredReferences =>
        hpBar != null &&
        staminaBar != null &&
        backHpBar != null &&
        HasRequiredHotbarSlots() &&
        backpackIcon != null &&
        backpackIcon.Length >= 2 &&
        backpackIcon[0] != null &&
        backpackIcon[1] != null &&
        currentBackpackIcon != null &&
        emptyBackpackIcon != null &&
        speedBoostFeedbackUI != null;

    // [체력 경고 오버레이]
    // private void OnValidate()
    // {
    //     lowHealthFullRatio = Mathf.Min(lowHealthFullRatio, lowHealthStartRatio);
    // }

    private void OnEnable()
    {
        InitializeLowHealthFeedback();
        // [체력 경고 오버레이] UpdateLowHealthFeedback(true);
        UpdateLowHealthAnimation();
        if (!HasRequiredHotbarSlots())
        {
            Debug.LogError(
                $"핫바 UI 슬롯이 {DisplayedHotbarSlotCount}개 연결되어야 합니다.",
                this);
            return;
        }

        for (int i = 0; i < DisplayedHotbarSlotCount; i++)
        {
            Image slotImage = GetSlotImage(i);
            if (i < PlayerInventory.CarrySlotCount && slotImage != null)
            {
                InitializeSlotPreview(i, slotImage.gameObject);
            }

            InitializeSlotNumberText(i, slotImage);
            DeemphasizeSlot(i);
        }

        InitializeDurabilityBars();
    }

    private void Update()
    {
        for (int i = 0; i < DurabilityBarCount; i++)
        {
            ItemDurabilityBar.Refresh(durabilityBars[i], durabilitySources[i]);
        }

        // [체력 경고 오버레이] UpdateLowHealthFeedback(false);
        UpdateBackHpBar();
    }

    private void OnDestroy()
    {
        Unbind();
    }

    /// <summary>
    /// 로컬 플레이어에 연결합니다. HUD는 로컬 플레이어를 보여 주고, 화면 전체 음료 효과도 로컬 상태를 따릅니다.
    /// </summary>
    public void Bind(LocalPlayerContext context)
    {
        Unbind();
        speedBoostFeedbackUI.Bind(context.StatusReadModel);
        ShowPlayer(
            context.StatusReadModel,
            context.InventoryReadModel,
            context.BackpackReadModel);
    }

    /// <summary>
    /// [관전 HUD] HUD가 보여 줄 플레이어만 바꿉니다. 관전 중에는 대상 아군을, 관전이 끝나면 로컬 플레이어를 넘깁니다.
    /// 화면 전체 음료 효과는 바꾸지 않습니다.
    /// </summary>
    public void ShowPlayer(
        IPlayerStatusReadModel status,
        IInventoryReadModel inventory,
        IBackpackReadModel backpack)
    {
        UnbindShownPlayer();
        statusReadModel = status;
        inventoryReadModel = inventory;
        backpackReadModel = backpack;

        if (statusReadModel != null)
        {
            statusReadModel.StatusSnapshotChanged += HandleStatusChanged;
            statusSnapshot = statusReadModel.StatusSnapshot;
        }

        if (inventoryReadModel != null)
        {
            inventoryReadModel.InventorySnapshotChanged += HandleInventoryChanged;
            inventorySnapshot = inventoryReadModel.InventorySnapshot;
        }

        if (backpackReadModel != null)
        {
            backpackReadModel.BackpackSnapshotChanged += HandleBackpackChanged;
            backpackSnapshot = backpackReadModel.BackpackSnapshot;
        }

        Refresh();
        // [체력 경고 오버레이]
        // // 이미 체력이 낮은 상태로 바인딩되면 서서히 나타나지 않고 바로 표시합니다.
        // UpdateLowHealthFeedback(true);
        // 다른 플레이어로 바뀌면 이전 플레이어 체력에서 줄어드는 잔상 연출 없이 바로 맞춥니다.
        currentHpValue = hpBar.value;
        backHpBar.fillAmount = currentHpValue;
        chipTimer = 0f;
    }

    public void Unbind()
    {
        UnbindShownPlayer();
        if (speedBoostFeedbackUI != null)
        {
            speedBoostFeedbackUI.Unbind();
        }
    }

    private void UnbindShownPlayer()
    {
        if (statusReadModel != null)
        {
            statusReadModel.StatusSnapshotChanged -= HandleStatusChanged;
        }

        if (inventoryReadModel != null)
        {
            inventoryReadModel.InventorySnapshotChanged -= HandleInventoryChanged;
        }

        if (backpackReadModel != null)
        {
            backpackReadModel.BackpackSnapshotChanged -= HandleBackpackChanged;
        }

        statusReadModel = null;
        inventoryReadModel = null;
        backpackReadModel = null;
        statusSnapshot = default;
        inventorySnapshot = default;
        backpackSnapshot = default;
        Clear();
    }

    private void HandleStatusChanged(PlayerStatusSnapshot snapshot)
    {
        statusSnapshot = snapshot;
        Refresh();
    }

    private void HandleInventoryChanged(PlayerInventorySnapshot snapshot)
    {
        inventorySnapshot = snapshot;
        Refresh();
    }

    private void HandleBackpackChanged(BackpackSnapshot snapshot)
    {
        backpackSnapshot = snapshot;
        Refresh();
    }

    private void Refresh()
    {
        if (hpBar != null)
        {
            hpBar.value = statusSnapshot.HpRatio;
        }

        if (staminaBar != null)
        {
            staminaBar.value = statusSnapshot.StaminaRatio;
        }

        ChangeSlot(inventorySnapshot.ActiveHotbarSlot);
        UpdateAllSlots();
        UpdateLowHealthAnimation();
    }

    /// <summary>
    /// 잔상 바는 체력이 줄면 chipDelay만큼 멈춰 있다가 일정한 속도로 앞 체력바까지 줄어듭니다.
    /// 체력이 회복되면 잔상 없이 바로 맞춥니다.
    /// </summary>
    private void UpdateBackHpBar()
    {
        if (backHpBar == null)
        {
            return;
        }

        if (currentHpValue != hpBar.value)
        {
            currentHpValue = hpBar.value;
            chipTimer = 0f;
        }

        if (backHpBar.fillAmount <= currentHpValue)
        {
            backHpBar.fillAmount = currentHpValue;
            return;
        }

        chipTimer += Time.unscaledDeltaTime;
        if (chipTimer >= chipDelay)
        {
            backHpBar.fillAmount = Mathf.MoveTowards(
                backHpBar.fillAmount,
                currentHpValue,
                chipSpeed * Time.unscaledDeltaTime);
        }
    }

    private void Clear()
    {
        if (hpBar != null)
        {
            hpBar.value = 0f;
        }

        if (staminaBar != null)
        {
            staminaBar.value = 0f;
        }

        ClearItemPreviews();
        UpdateBackpackIcon();
        // [체력 경고 오버레이] UpdateLowHealthFeedback(true);
        UpdateLowHealthAnimation();
    }

    /// <summary>
    /// 경고 애니메이터가 멈출 때 원래 값으로 돌아가게 합니다.
    /// </summary>
    private void InitializeLowHealthFeedback()
    {
        // [체력 경고 오버레이] 경고 그래픽의 진하기를 조절할 CanvasGroup을 준비합니다.
        // if (lowHealthFeedback != null && lowHealthFeedbackGroup == null)
        // {
        //     if (!lowHealthFeedback.TryGetComponent(out lowHealthFeedbackGroup))
        //     {
        //         lowHealthFeedbackGroup =
        //             lowHealthFeedback.gameObject.AddComponent<CanvasGroup>();
        //     }
        //
        //     // 화면 전체를 덮는 경고가 다른 UI 입력을 막지 않게 합니다.
        //     lowHealthFeedbackGroup.interactable = false;
        //     lowHealthFeedbackGroup.blocksRaycasts = false;
        // }

        if (lowHealthAnimators == null)
        {
            return;
        }

        foreach (Animator animator in lowHealthAnimators)
        {
            if (animator != null)
            {
                // 재생을 멈출 때 크기·색이 애니메이션 도중 값에 남지 않고 원래 값으로 돌아가게 합니다.
                animator.writeDefaultValuesOnDisable = true;
            }
        }
    }

    // [체력 경고 오버레이]
    // /// <summary>
    // /// 체력 비율에 맞춰 체력 경고의 CanvasGroup 알파를 목표값으로 옮깁니다.
    // /// immediate가 true이면 서서히 바꾸지 않고 바로 목표값을 적용합니다.
    // /// </summary>
    // private void UpdateLowHealthFeedback(bool immediate)
    // {
    //     if (lowHealthFeedback == null || lowHealthFeedbackGroup == null)
    //     {
    //         return;
    //     }
    //
    //     float targetAlpha = GetLowHealthTargetAlpha();
    //     lowHealthFeedbackGroup.alpha = immediate
    //         ? targetAlpha
    //         : Mathf.MoveTowards(
    //             lowHealthFeedbackGroup.alpha,
    //             targetAlpha,
    //             lowHealthFadeSpeed * Time.unscaledDeltaTime);
    //     // 완전히 투명할 때는 화면을 덮는 그래픽을 그리지 않도록 끕니다.
    //     lowHealthFeedback.enabled = lowHealthFeedbackGroup.alpha > 0f;
    // }

    /// <summary>
    /// 체력이 경고 시작 비율 이하이고 살아 있을 때만 체력 경고 애니메이션(HP 아이콘)을 반복 재생합니다.
    /// 애니메이터를 꺼 두면 체력이 정상일 때 UI를 매 프레임 다시 그리지 않습니다.
    /// </summary>
    private void UpdateLowHealthAnimation()
    {
        if (lowHealthAnimators == null)
        {
            return;
        }

        bool shouldPlay = IsLowHealthFeedbackAllowed() &&
                          statusSnapshot.HpRatio <= lowHealthStartRatio;
        foreach (Animator animator in lowHealthAnimators)
        {
            if (animator != null)
            {
                animator.enabled = shouldPlay;
            }
        }
    }

    private bool IsLowHealthFeedbackAllowed()
    {
        // 바인딩 전후의 빈 스냅샷은 체력 0으로 읽히므로 표시하지 않습니다.
        // 보여 주는 플레이어가 죽었으면 표시하지 않습니다. 관전 중에는 대상 아군의 체력을 따릅니다.
        return statusReadModel != null && !statusSnapshot.IsDead;
    }

    // [체력 경고 오버레이]
    // private float GetLowHealthTargetAlpha()
    // {
    //     if (!IsLowHealthFeedbackAllowed())
    //     {
    //         return 0f;
    //     }
    //
    //     // 시작 비율에서 0, 최대 비율에서 최대 알파가 되며 범위 밖은 그 값으로 고정됩니다.
    //     return lowHealthMaxAlpha * Mathf.InverseLerp(
    //         lowHealthStartRatio,
    //         lowHealthFullRatio,
    //         statusSnapshot.HpRatio);
    // }

    private void EmphasizeSlot(int index)
    {
        SetSlotSprite(index, slotImages[1]);
        SetSlotNumberActive(index, true);

        //SetCarrySlotScale(index, HighlightedCarrySlotScale);
    }

    private void DeemphasizeSlot(int index)
    {
        SetSlotSprite(index, slotImages[0]);
        SetSlotNumberActive(index, false);

        //SetCarrySlotScale(index, DefaultCarrySlotScale);
    }

    /// <summary>
    /// 1~3번 칸은 프레임 이미지를 바꿉니다. 4번 가방 칸은 프레임 없이 가방 아이콘이 슬롯 이미지이므로 아이콘 상태를 다시 고릅니다.
    /// </summary>
    private void SetSlotSprite(int index, Sprite frameSprite)
    {
        if (index == (int)PlayerHotbarSlot.Backpack)
        {
            UpdateBackpackIcon();
            return;
        }

        Image slotImage = GetSlotImage(index);
        if (slotImage != null)
        {
            slotImage.sprite = frameSprite;
        }
    }

    /// <summary>
    /// 슬롯 번호 텍스트를 찾아 원래 색을 기억합니다. 다시 활성화될 때는 처음 기억한 색을 유지합니다.
    /// 가방 슬롯처럼 슬롯 이미지가 슬롯 오브젝트의 자식이면 번호 텍스트는 이미지의 형제에서 찾습니다.
    /// </summary>
    private void InitializeSlotNumberText(int index, Image slotImage)
    {
        // 꺼졌다 켜질 때 강조 색이 원래 색으로 기억되지 않도록 이미 찾은 텍스트는 건너뜁니다.
        if (slotNumberTexts[index] != null || slotImage == null)
        {
            return;
        }

        Transform slotTransform = slotImage.transform;
        TMP_Text numberText = FindSlotNumberText(slotTransform);
        if (numberText == null && slotTransform.parent != null)
        {
            numberText = FindSlotNumberText(slotTransform.parent);
        }

        if (numberText == null)
        {
            Debug.LogWarning(
                $"{nameof(PlayerHUDUI)}: '{slotImage.name}' 슬롯에 '{SlotNumberTextName}' 텍스트가 없어 활성 슬롯 번호 색을 바꾸지 않습니다.",
                slotImage);
            return;
        }

        slotNumberTexts[index] = numberText;
        slotNumberDefaultColors[index] = numberText.color;
    }

    /// <summary>
    /// 직속 자식 중 슬롯 번호 텍스트를 찾습니다.
    /// </summary>
    private static TMP_Text FindSlotNumberText(Transform parent)
    {
        Transform child = parent.Find(SlotNumberTextName);
        return child != null && child.TryGetComponent(out TMP_Text text)
            ? text
            : null;
    }

    /// <summary>
    /// 활성 슬롯이면 번호를 강조 색으로, 아니면 원래 색으로 표시합니다.
    /// </summary>
    private void SetSlotNumberActive(int index, bool active)
    {
        if (index < 0 ||
            index >= slotNumberTexts.Length ||
            slotNumberTexts[index] == null)
        {
            return;
        }

        slotNumberTexts[index].color = active
            ? activeSlotNumberColor
            : slotNumberDefaultColors[index];
    }

    private void UpdateAllSlots()
    {
        if (!HasRequiredHotbarSlots())
        {
            return;
        }

        for (int i = 0; i < PlayerInventory.CarrySlotCount; i++)
        {
            UpdateSlotPreview(i);
        }

        UpdateBackpackIcon();
    }

    /// <summary>
    /// [가방 연출] 우측 하단 휴대 칸 1~3을 보이거나 숨깁니다. BackpackUITransition이 가방 창 연출에 맞춰 호출합니다.
    /// 칸을 끄지 않고 투명하게만 만들어, 닫힘 연출이 날아갈 자리를 레이아웃에 그대로 남겨 둡니다.
    /// </summary>
    public void SetCarrySlotsVisible(bool visible)
    {
        for (int i = 0; i < PlayerInventory.CarrySlotCount; i++)
        {
            Image slotImage = GetSlotImage(i);
            if (slotImage == null)
            {
                continue;
            }

            if (carrySlotGroups[i] == null &&
                !slotImage.TryGetComponent(out carrySlotGroups[i]))
            {
                carrySlotGroups[i] = slotImage.gameObject.AddComponent<CanvasGroup>();
            }

            carrySlotGroups[i].alpha = visible ? 1f : 0f;
            carrySlotGroups[i].blocksRaycasts = visible;
        }
    }

    /// <summary>
    /// [가방 연출] 우측 하단 휴대 칸(0~2)의 RectTransform입니다. 가방 창 아래 휴대 칸이 이 자리에서 날아오고 이 자리로 돌아갑니다.
    /// </summary>
    public RectTransform GetCarrySlotRect(int index)
    {
        if (index < 0 || index >= PlayerInventory.CarrySlotCount)
        {
            return null;
        }

        Image slotImage = GetSlotImage(index);
        return slotImage != null ? slotImage.rectTransform : null;
    }

    private void UpdateSlotPreview(int index)
    {
        Image slotImage = GetSlotImage(index);
        if (slotImage != null)
        {
            InitializeSlotPreview(index, slotImage.gameObject);
        }

        InventoryItemSnapshot[] carryItems = inventorySnapshot.CarryItems;
        InventoryItemSnapshot source =
            carryItems != null && index >= 0 && index < carryItems.Length
                ? carryItems[index]
                : default;
        if (slotPreviews[index] != null)
        {
            slotPreviews[index].SetSource(source);
        }
        SetDurabilitySource(index, source);
    }

    private void InitializeDurabilityBars()
    {
        for (int i = 0; i < DurabilityBarCount; i++)
        {
            // 다시 활성화될 때 같은 경고를 반복하지 않도록 이미 찾은 슬라이더는 건너뜁니다.
            if (durabilityBars[i] != null)
            {
                continue;
            }

            Image slotImage = GetSlotImage(i);
            if (slotImage != null)
            {
                durabilityBars[i] = ItemDurabilityBar.FindInSlot(
                    slotImage.gameObject,
                    nameof(PlayerHUDUI));
            }

            SetDurabilitySource(i, durabilitySources[i]);
        }
    }

    private void SetDurabilitySource(int index, InventoryItemSnapshot source)
    {
        durabilitySources[index] =
            ItemDurabilityBar.ShouldShow(source) ? source : default;
        ItemDurabilityBar.Show(durabilityBars[index], source);
    }

    private bool HasRequiredHotbarSlots()
    {
        if (slots == null || slots.Length < DisplayedHotbarSlotCount)
        {
            return false;
        }

        for (int i = 0; i < DisplayedHotbarSlotCount; i++)
        {
            if (slots[i] == null)
            {
                return false;
            }
        }

        return true;
    }

    private void InitializeSlotPreview(int index, GameObject slotObject)
    {
        if (index < 0 ||
            index >= slotPreviews.Length ||
            slotObject == null ||
            slotPreviews[index] != null)
        {
            return;
        }

        if (!slotObject.TryGetComponent(out slotPreviews[index]))
        {
            Debug.LogError(
                $"{nameof(PlayerHUDUI)}: '{slotObject.name}' 슬롯에 {nameof(InventoryItemSlotIcon)}이 없습니다.",
                slotObject);
        }
    }

    private void ChangeSlot(PlayerHotbarSlot slot)
    {
        if (!HasRequiredHotbarSlots())
        {
            currentActiveSlot = slot;
            return;
        }

        DeemphasizeHotbarSlot(currentActiveSlot);
        EmphasizeHotbarSlot(slot);
        currentActiveSlot = slot;
    }

    /// <summary>
    /// 핫바에 칸이 있는 1~4번 슬롯만 활성 이미지로 바꿉니다.
    /// 맨손(Unarmed)과 예전 강제 휴대(ForcedCarry)는 표시할 칸이 없으므로 아무것도 강조하지 않습니다.
    /// </summary>
    private void EmphasizeHotbarSlot(PlayerHotbarSlot slot)
    {
        if (IsDisplayedHotbarSlot(slot))
        {
            EmphasizeSlot((int)slot);
        }
    }

    private void DeemphasizeHotbarSlot(PlayerHotbarSlot slot)
    {
        if (IsDisplayedHotbarSlot(slot))
        {
            DeemphasizeSlot((int)slot);
        }
    }

    private static bool IsDisplayedHotbarSlot(PlayerHotbarSlot slot)
    {
        return slot == PlayerHotbarSlot.Carry1 ||
               slot == PlayerHotbarSlot.Carry2 ||
               slot == PlayerHotbarSlot.Carry3 ||
               slot == PlayerHotbarSlot.Backpack;
    }

    /// <summary>
    /// 가방이 없으면 점선 테두리, 메고 있으면 기본 가방, 4번을 선택해 앞으로 들었으면 강조 가방 아이콘을 표시합니다.
    /// </summary>
    private void UpdateBackpackIcon()
    {
        if (currentBackpackIcon == null)
        {
            return;
        }

        bool isHeldInFront =
            inventorySnapshot.ActiveHotbarSlot == PlayerHotbarSlot.Backpack;
        currentBackpackIcon.sprite = !backpackSnapshot.HasBackpack
            ? emptyBackpackIcon
            : backpackIcon[isHeldInFront ? 1 : 0];
    }

    private Image GetSlotImage(int index)
    {
        if (slots != null &&
            index >= 0 &&
            index < slots.Length &&
            slots[index] != null)
        {
            return slots[index];
        }

        return index == (int)PlayerHotbarSlot.Backpack
            ? currentBackpackIcon
            : null;
    }

    /*
    private void SetCarrySlotScale(int index, float scale)
    {
        if (index < 0 || index >= PlayerInventory.CarrySlotCount)
        {
            return;
        }

        Image slotImage = GetSlotImage(index);
        if (slotImage != null)
        {
            slotImage.rectTransform.localScale = Vector3.one * scale;
        }
    }
    */

    private void ClearItemPreviews()
    {
        for (int i = 0; i < slotPreviews.Length; i++)
        {
            if (slotPreviews[i] != null)
            {
                slotPreviews[i].Clear();
            }
        }

        for (int i = 0; i < DurabilityBarCount; i++)
        {
            SetDurabilitySource(i, default);
        }
    }
}
