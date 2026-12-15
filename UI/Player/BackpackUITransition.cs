using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [가방 연출] 가방 창을 열고 닫을 때의 화면 연출을 재생합니다.
/// 열 때는 가방 칸 구역이 화면 가운데에서 확대되며 나타나고, 가방 창 아래 휴대 칸 3개가 우측 하단 HUD 휴대 칸 자리에서 날아옵니다.
/// 연출은 일정한 속도로 진행하며, 닫을 때는 같은 연출을 거꾸로 재생한 뒤 가방 창을 끄고 HUD 휴대 칸을 다시 보입니다.
/// 이 기기의 화면 연출만 담당하며 네트워크 상태는 바꾸지 않습니다.
/// 연출 값은 "[가방 연출 조정]" 표시가 붙은 필드에서 바꿉니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class BackpackUITransition : MonoBehaviour
{
    private const int CarrySlotCount = PlayerInventory.CarrySlotCount;

    [Header("대상")]
    [Tooltip("가방 창 전체(BackpackPanel)입니다. 닫힘 연출이 끝나면 끕니다.")]
    [SerializeField] private GameObject panel;
    [Tooltip("화면 가운데에서 확대되며 나타날 가방 칸 구역(BackpackSection)입니다.")]
    [SerializeField] private RectTransform window;
    [Tooltip("가방 창 아래 휴대 칸(InventorySection의 Slot 1~3)입니다. 1번부터 순서대로 연결합니다.")]
    [SerializeField] private RectTransform[] carrySlots;
    [Tooltip("휴대 칸이 날아올 출발 자리인 우측 하단 휴대 칸을 가진 HUD입니다.")]
    [SerializeField] private PlayerHUDUI hud;

    [Header("연출 [가방 연출 조정]")]
    // [가방 연출 조정] 열기 연출 길이
    [Tooltip("[가방 연출 조정] 가방 창이 열리는 연출의 길이(초)입니다.")]
    [Min(0f)]
    [SerializeField] private float openDuration = 0.22f;
    // [가방 연출 조정] 닫기 연출 길이
    [Tooltip("[가방 연출 조정] 가방 창이 닫히는 연출의 길이(초)입니다. 열기를 거꾸로 재생합니다.")]
    [Min(0f)]
    [SerializeField] private float closeDuration = 0.16f;
    // [가방 연출 조정] 가방 칸 구역 시작 크기
    [Tooltip("[가방 연출 조정] 가방 칸 구역이 나타나기 시작할 때의 크기 배율입니다. 1이면 확대 없이 투명도만 바뀝니다.")]
    [Range(0f, 1f)]
    [SerializeField] private float windowStartScale = 0.6f;

    [Header("효과음")]
    [Tooltip("가방 창이 열리기 시작할 때 이 기기에서만 재생하는 소리입니다. 비워 두면 재생하지 않습니다.")]
    [SerializeField] private AudioClip openSound;
    [Tooltip("가방 창이 닫히기 시작할 때 이 기기에서만 재생하는 소리입니다. 비워 두면 재생하지 않습니다.")]
    [SerializeField] private AudioClip closeSound;

    private readonly Vector3[] slotRestScales = new Vector3[CarrySlotCount];
    private readonly Vector3[] slotStartPositions = new Vector3[CarrySlotCount];
    private readonly Vector3[] slotEndPositions = new Vector3[CarrySlotCount];
    private readonly Vector3[] slotStartScales = new Vector3[CarrySlotCount];
    // 연출 중 끌기·클릭을 막는 가방 창 전체의 CanvasGroup과, 가방 칸 구역의 투명도를 맡는 CanvasGroup입니다. 없으면 처음 쓸 때 붙입니다.
    private CanvasGroup panelGroup;
    private CanvasGroup windowGroup;
    // 휴대 칸의 자리를 정하는 레이아웃 영역(InventorySection)입니다.
    private RectTransform carrySlotArea;
    // 휴대 칸의 배치와 영역 크기를 정하는 레이아웃입니다. 연출 중에는 꺼서 연출 위치를 덮어쓰지 않게 합니다.
    private LayoutGroup carrySlotLayout;
    private ContentSizeFitter carrySlotFitter;
    private Vector3 windowRestScale;
    // 목표 상태와, 닫힘(0)에서 열림(1)까지 시간에 비례해 움직이는 진행도입니다.
    private bool isOpen;
    private float progress;
    private bool isAnimating;
    private bool isInitialized;
    private bool hasLoggedMissingReferences;

    public bool HasRequiredReferences =>
        panel != null &&
        window != null &&
        hud != null &&
        HasRequiredCarrySlots();

    private void Update()
    {
        if (!isAnimating)
        {
            return;
        }

        float target = isOpen ? 1f : 0f;
        float duration = isOpen ? openDuration : closeDuration;
        progress = duration > 0f
            ? Mathf.MoveTowards(progress, target, Time.unscaledDeltaTime / duration)
            : target;
        if (progress == target)
        {
            Finish();
            return;
        }

        ApplyProgress();
    }

    /// <summary>
    /// 가방 창을 열거나 닫습니다. immediate가 true이면 연출 없이 바로 끝 상태로 만듭니다.
    /// 연출 도중 반대로 바뀌면 지금 진행도에서 거꾸로 재생합니다.
    /// </summary>
    public void SetOpen(bool open, bool immediate)
    {
        if (!EnsureInitialized())
        {
            if (panel != null)
            {
                panel.SetActive(open);
            }

            return;
        }

        bool changed = isOpen != open;
        isOpen = open;
        if (immediate)
        {
            Finish();
            return;
        }

        if (!changed)
        {
            return;
        }

        // 닫혀 있거나 다 열린 상태에서 출발할 때만 경로를 새로 잽니다. 도중에 뒤집히면 같은 경로를 되돌아갑니다.
        if (!isAnimating)
        {
            BeginFromRest();
        }

        UISoundPlayback.Play(open ? openSound : closeSound);
        isAnimating = true;
        ApplyProgress();
    }

    private bool EnsureInitialized()
    {
        if (isInitialized)
        {
            return true;
        }

        if (!HasRequiredReferences)
        {
            if (!hasLoggedMissingReferences)
            {
                hasLoggedMissingReferences = true;
                Debug.LogError(
                    $"{nameof(BackpackUITransition)}: 가방 창, 가방 칸 구역, 휴대 칸 {CarrySlotCount}개, HUD가 모두 연결되어야 연출을 재생합니다.",
                    this);
            }

            return false;
        }

        panelGroup = GetOrAddCanvasGroup(panel);
        windowGroup = GetOrAddCanvasGroup(window.gameObject);
        carrySlotArea = (RectTransform)carrySlots[0].parent;
        carrySlotLayout = carrySlotArea.GetComponent<LayoutGroup>();
        carrySlotFitter = carrySlotArea.GetComponent<ContentSizeFitter>();
        windowRestScale = window.localScale;
        for (int i = 0; i < CarrySlotCount; i++)
        {
            slotRestScales[i] = carrySlots[i].localScale;
        }

        isInitialized = true;
        return true;
    }

    private void BeginFromRest()
    {
        panel.SetActive(true);
        // 연출 중에는 끌기·클릭을 받지 않습니다. 다 열리면 Finish에서 다시 받습니다.
        panelGroup.blocksRaycasts = false;
        hud.SetCarrySlotsVisible(false);
        CaptureSlotPaths();
    }

    /// <summary>
    /// 휴대 칸마다 출발 자리(HUD 휴대 칸)와 도착 자리(레이아웃이 정한 가방 창 아래 자리)의 위치·크기를 잽니다.
    /// 해상도가 바뀌어도 맞도록 연출을 시작할 때마다 다시 잽니다.
    /// </summary>
    private void CaptureSlotPaths()
    {
        SetCarrySlotLayoutEnabled(true);
        for (int i = 0; i < CarrySlotCount; i++)
        {
            carrySlots[i].localScale = slotRestScales[i];
        }

        LayoutRebuilder.ForceRebuildLayoutImmediate(carrySlotArea);
        for (int i = 0; i < CarrySlotCount; i++)
        {
            RectTransform slot = carrySlots[i];
            RectTransform hudSlot = hud.GetCarrySlotRect(i);
            slotEndPositions[i] = slot.position;
            slotStartPositions[i] = slot.position;
            slotStartScales[i] = slotRestScales[i];
            if (hudSlot == null)
            {
                continue;
            }

            // 피벗이 달라도 두 칸의 중심이 겹치도록 중심끼리의 차이만큼 옮깁니다.
            slotStartPositions[i] += GetWorldCenter(hudSlot) - GetWorldCenter(slot);
            float slotWidth = slot.rect.width * slot.lossyScale.x;
            if (slotWidth > 0.0001f)
            {
                slotStartScales[i] = slotRestScales[i] *
                    (hudSlot.rect.width * hudSlot.lossyScale.x / slotWidth);
            }
        }

        // 도착 위치를 잰 뒤에는 레이아웃을 꺼서, 가방 창을 켜거나 아이콘이 바뀔 때 예약되는 재계산이 연출 위치를 덮어쓰지 않게 합니다.
        SetCarrySlotLayoutEnabled(false);
    }

    private void ApplyProgress()
    {
        // 진행도(닫힘 0 ~ 열림 1)를 그대로 써서 일정한 속도로 움직입니다.
        float t = progress;
        window.localScale = windowRestScale * Mathf.Lerp(windowStartScale, 1f, t);
        windowGroup.alpha = t;
        for (int i = 0; i < CarrySlotCount; i++)
        {
            carrySlots[i].position = Vector3.Lerp(slotStartPositions[i], slotEndPositions[i], t);
            carrySlots[i].localScale = Vector3.Lerp(slotStartScales[i], slotRestScales[i], t);
        }
    }

    /// <summary>
    /// 연출을 끝 상태로 정리합니다. 다 열렸으면 조작을 받고, 다 닫혔으면 가방 창을 끄고 HUD 휴대 칸을 다시 보입니다.
    /// </summary>
    private void Finish()
    {
        isAnimating = false;
        progress = isOpen ? 1f : 0f;
        window.localScale = windowRestScale;
        windowGroup.alpha = 1f;
        for (int i = 0; i < CarrySlotCount; i++)
        {
            carrySlots[i].localScale = slotRestScales[i];
        }

        // 연출이 옮겨 둔 휴대 칸을 레이아웃이 정한 자리로 되돌립니다.
        SetCarrySlotLayoutEnabled(true);
        LayoutRebuilder.MarkLayoutForRebuild(carrySlotArea);
        panelGroup.blocksRaycasts = isOpen;
        panel.SetActive(isOpen);
        hud.SetCarrySlotsVisible(!isOpen);
    }

    /// <summary>
    /// 휴대 칸 레이아웃(배치·크기 맞춤)을 켜거나 끕니다. 둘 다 꺼 두면 레이아웃 재계산이 일어나도
    /// 영역 크기와 칸 위치가 마지막 계산값 그대로 유지됩니다. 하나만 끄면 남은 쪽이 크기나 위치를 바꾸므로 함께 바꿉니다.
    /// </summary>
    private void SetCarrySlotLayoutEnabled(bool enabled)
    {
        if (carrySlotLayout != null)
        {
            carrySlotLayout.enabled = enabled;
        }

        if (carrySlotFitter != null)
        {
            carrySlotFitter.enabled = enabled;
        }
    }

    private bool HasRequiredCarrySlots()
    {
        if (carrySlots == null || carrySlots.Length < CarrySlotCount)
        {
            return false;
        }

        for (int i = 0; i < CarrySlotCount; i++)
        {
            if (carrySlots[i] == null)
            {
                return false;
            }
        }

        return carrySlots[0].parent is RectTransform;
    }

    private static Vector3 GetWorldCenter(RectTransform rectTransform)
    {
        return rectTransform.TransformPoint(rectTransform.rect.center);
    }

    private static CanvasGroup GetOrAddCanvasGroup(GameObject target)
    {
        return target.TryGetComponent(out CanvasGroup group)
            ? group
            : target.AddComponent<CanvasGroup>();
    }
}
