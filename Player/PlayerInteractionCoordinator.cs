using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// 로컬 플레이어가 조준한 환경 대상과 월드 아이템 중 하나를 골라 상호작용과 줍기를 조정합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(
    typeof(PlayerInventory),
    typeof(PlayerStatus),
    typeof(PlayerInteractionAuthorityGateway))]
[RequireComponent(typeof(PlayerLook))]
public sealed class PlayerInteractionCoordinator : MonoBehaviour,
    IEnvironmentInteractor,
    IInteractionAuthorityRequester
{
    private const string PickupVerb = "Pick Up";
    private const string HandsFullVerb = "Hands Full";
    private const string PutInBackpackVerb = "Put In Backpack";
    private const string BackpackFullVerb = "Backpack Full";

    private readonly struct CandidateData
    {
        public CandidateData(float score, int priority, bool isDirectHit)
        {
            Score = score;
            Priority = priority;
            IsDirectHit = isDirectHit;
        }

        public float Score { get; }
        public int Priority { get; }

        // 시선이 Collider에 직접 닿은 후보는 보정 반경으로 잡힌 후보보다 항상 우선합니다.
        public bool IsDirectHit { get; }
    }

    [Header("상호작용 탐색")]
    [SerializeField] private PlayerActionAreaData interactionAreaData;

    [Tooltip("환경 상호작용 대상과 월드 아이템을 검색할 물리 레이어입니다.")]
    [SerializeField] private LayerMask interactionLayerMask = (1 << 9) | (1 << 11);

    [Tooltip("눈과 대상 사이를 막으면 시선 선택을 차단할 물리 레이어입니다.")]
    [SerializeField] private LayerMask gazeObstructionMask = 1 << 0;

    [SerializeField] private Material pickupOutlineMaterial;

    private readonly InteractionTargetScanner targetScanner = new();
    private readonly Dictionary<Component, CandidateData> candidates = new();

    // 프롬프트에 올릴 동작을 모으는 재사용 목록입니다. 직전 스냅샷과 다를 때만 배열로 복사해 발행합니다.
    private readonly List<InteractionPromptAction> promptActions = new();
    private PlayerInventory inventory;
    private PlayerStatus status;
    private PlayerLook look;
    private PlayerInteractionAuthorityGateway interactionAuthorityGateway;
    private MonoBehaviour currentTarget;
    private MonoBehaviour capturedTarget;
    // 누른 뒤 안내를 지운 대상(HidesPromptAfterPress)입니다. 선택이 다른 대상으로 옮겨지면 비웁니다.
    private MonoBehaviour dismissedTarget;
    private NetworkObject currentItemTarget;
    private PickupTargetOutline highlightedPickupOutline;
    private EnvironmentInteractionMode capturedModes;
    private bool hasWarnedBufferSaturation;
    private bool isLocallyBound;
    private bool isLocalInputEnabled;
    private InteractionPromptSnapshot promptSnapshot;

    public InteractionPromptSnapshot PromptSnapshot => promptSnapshot;
    public NetworkObject PlayerObject => inventory != null ? inventory.Object : null;
    public Transform PlayerTransform => transform;
    public bool HasInputAuthority =>
        PlayerObject != null && PlayerObject.HasInputAuthority;
    public event Action<InteractionPromptSnapshot> PromptChanged;
    public event Action<string> NoticeRaised;
    public bool HasRequiredReferences => interactionAreaData != null;

    public void ShowNotice(string message)
    {
        NoticeRaised?.Invoke(message);
    }

    // 환경 대상과 아이템 중 하나만 선택되므로 둘 중 채워진 쪽이 현재 선택입니다.
    private Component CurrentSelection => currentTarget != null
        ? (Component)currentTarget
        : currentItemTarget;

    private void Awake()
    {
        inventory = GetComponent<PlayerInventory>();
        status = GetComponent<PlayerStatus>();
        look = GetComponent<PlayerLook>();
        interactionAuthorityGateway =
            GetComponent<PlayerInteractionAuthorityGateway>();

        if (!HasRequiredReferences)
        {
            Debug.LogError($"{nameof(PlayerInteractionCoordinator)}: 상호작용 범위 데이터가 연결되지 않았습니다.",
                this);
        }
    }

    public void BindLocalPlayer()
    {
        isLocallyBound = true;
        isLocalInputEnabled = true;
        HidePrompt();
    }

    public void UnbindLocalPlayer()
    {
        isLocallyBound = false;
        isLocalInputEnabled = false;
        ClearTargets();
    }

    public void SetLocalInputEnabled(bool enabled)
    {
        isLocalInputEnabled = enabled;
        if (!enabled)
        {
            ClearTargets();
        }
    }

    private void OnDisable()
    {
        UnbindLocalPlayer();
    }

    private void Update()
    {
        if (!CanHandleLocalInput())
        {
            ClearTargets();
            return;
        }

        RefreshTargets();
        UpdatePickupOutline();
        RefreshPrompt();
    }

    /// <summary>
    /// 조준한 대상에 Context 입력을 시작합니다.
    /// </summary>
    /// <returns>길게 누르기를 실행할 수 있는 대상을 잡아 탭/홀드 판정을 기다려야 하면 그 종류입니다.</returns>
    public ContextInteractionCapture BeginInteraction()
    {
        ClearCapturedInteraction();
        if (!CanHandleLocalInput())
        {
            return ContextInteractionCapture.None;
        }

        RefreshTargets();
        if (currentItemTarget != null)
        {
            if (inventory.CanPreviewPickup(currentItemTarget))
            {
                RequestInteraction(
                    currentItemTarget,
                    InteractionSlot.Item,
                    InteractionGesture.Press,
                    PlayerItemInteractionAuthority.PickupOptionId);
            }

            return ContextInteractionCapture.None;
        }

        // 안내를 지운 대상은 시선을 돌렸다 다시 볼 때까지 입력도 받지 않습니다.
        if (currentTarget == dismissedTarget ||
            !TryGetInteractable(
                currentTarget,
                out IEnvironmentInteractable interactable) ||
            !interactable.TryGetInteraction(
                this,
                out EnvironmentInteractionInfo info) ||
            info.Modes == EnvironmentInteractionMode.None)
        {
            RefreshPrompt();
            return ContextInteractionCapture.None;
        }

        bool supportsPress = SupportsMode(
            info.Modes,
            EnvironmentInteractionMode.Press);
        bool supportsHold = SupportsMode(
            info.Modes,
            EnvironmentInteractionMode.Hold);
        if (supportsHold)
        {
            capturedTarget = currentTarget;
            capturedModes = info.Modes;
            RefreshPrompt();
        }

        if (supportsPress && !supportsHold)
        {
            // 상호작용이 씬 전환을 시작할 수 있으므로 실행 이후에는
            // 이전 씬의 대상이나 UI를 다시 조회하지 않습니다.
            TryExecuteTarget(currentTarget, EnvironmentInteractionMode.Press);
        }

        if (!supportsHold)
        {
            return ContextInteractionCapture.None;
        }

        // 짧게 누르기가 막힌 대상(가득 찬 가방)은 프롬프트가 Press 줄을 비활성으로 보여 주므로,
        // 탭 판정창을 두지 않고 누르는 즉시 홀드 진행도를 채웁니다.
        return supportsPress && info.IsPressActionable
            ? ContextInteractionCapture.TapOrHold
            : ContextInteractionCapture.Hold;
    }

    public void TapInteraction()
    {
        MonoBehaviour target = capturedTarget;
        EnvironmentInteractionMode modes = capturedModes;
        ClearCapturedInteraction();

        if (!CanHandleLocalInput() ||
            !SupportsMode(modes, EnvironmentInteractionMode.Press))
        {
            return;
        }

        TryExecuteTarget(target, EnvironmentInteractionMode.Press);
    }

    public void HoldInteraction()
    {
        MonoBehaviour target = capturedTarget;
        EnvironmentInteractionMode modes = capturedModes;
        ClearCapturedInteraction();

        if (!CanHandleLocalInput() ||
            !SupportsMode(modes, EnvironmentInteractionMode.Hold))
        {
            return;
        }

        // 차량 출발처럼 현재 플레이어를 디스폰할 수 있는 동작 뒤에는
        // 이전 씬의 상호작용 대상 갱신을 다음 프레임으로 넘깁니다.
        TryExecuteTarget(target, EnvironmentInteractionMode.Hold);
    }

    public void CancelInteraction()
    {
        ClearCapturedInteraction();
    }

    private bool CanHandleLocalInput()
    {
        return isLocallyBound &&
               isLocalInputEnabled &&
               HasRequiredReferences &&
               inventory != null &&
               status != null &&
               interactionAuthorityGateway != null &&
               !status.IsDead &&
               !status.IsAttacking &&
               !status.IsHeld &&
               inventory.HasInputAuthority;
    }

    private void RefreshTargets()
    {
        Component selection = capturedTarget != null
            ? (Component)capturedTarget
            : FindBestTarget();
        currentItemTarget = selection as NetworkObject;
        currentTarget = currentItemTarget == null
            ? selection as MonoBehaviour
            : null;
        if (currentTarget != dismissedTarget)
        {
            dismissedTarget = null;
        }
    }

    private void ClearTargets()
    {
        currentTarget = null;
        currentItemTarget = null;
        ClearPickupOutline();
        ClearCapturedInteraction();
        HidePrompt();
    }

    private Component FindBestTarget()
    {
        int colliderCount = CollectNearbyColliders();
        // 자동차 안에서는 주변 아이템을 조준 없이 집지 않도록 환경 대상만 고릅니다.
        bool canSelectItems = !status.IsBoarded && !status.IsHeld;
        candidates.Clear();

        for (int i = 0; i < colliderCount; i++)
        {
            Collider detectedCollider = targetScanner.GetCollider(i);
            if (detectedCollider == null ||
                !TryEvaluateCandidate(
                    detectedCollider,
                    canSelectItems,
                    out Component target,
                    out CandidateData candidate))
            {
                continue;
            }

            if (!candidates.TryGetValue(target, out CandidateData previous) ||
                IsBetterCandidate(target, candidate, target, previous))
            {
                candidates[target] = candidate;
            }
        }

        Component bestTarget = null;
        CandidateData best = default;
        foreach (KeyValuePair<Component, CandidateData> candidate in candidates)
        {
            if (bestTarget == null ||
                IsBetterCandidate(
                    candidate.Key,
                    candidate.Value,
                    bestTarget,
                    best))
            {
                bestTarget = candidate.Key;
                best = candidate.Value;
            }
        }

        Component current = CurrentSelection;
        // 선택 고정 여유(SelectionStickiness)는 비슷한 후보끼리 선택이 깜빡이지 않게 하려는 것입니다.
        // 서랍 안 아이템은 시선이 서랍 바닥보다 몇 cm 앞에서 먼저 닿아 점수 차가 여유보다 작으므로,
        // 아이템과 환경 대상 사이에 고정을 적용하면 서랍을 연 뒤 아이템으로 넘어가지 못하고 서랍만 계속 선택됩니다.
        // 그래서 고정은 같은 종류(아이템끼리, 환경 대상끼리) 사이에서만 적용합니다.
        bool isSameCandidateKind =
            (current is NetworkObject) == (bestTarget is NetworkObject);
        if (bestTarget == null ||
            current == null ||
            current == bestTarget ||
            !isSameCandidateKind ||
            !candidates.TryGetValue(current, out CandidateData currentData) ||
            currentData.IsDirectHit != best.IsDirectHit ||
            currentData.Priority != best.Priority ||
            !InteractionCandidateSelector.ShouldKeepCurrent(
                currentData.Score,
                best.Score))
        {
            return bestTarget;
        }

        return current;
    }

    private bool TryEvaluateCandidate(
        Collider detectedCollider,
        bool canSelectItems,
        out Component target,
        out CandidateData candidate)
    {
        target = null;
        candidate = default;
        Collider gazeCollider;
        int priority;
        // 작은 아이템은 정의의 줍기 시선 보정 반경만큼 빗나간 조준도 인정합니다. 환경 대상은 0입니다.
        float gazeAssistBonus = 0f;

        IEnvironmentInteractable interactable =
            detectedCollider.GetComponentInParent<IEnvironmentInteractable>();
        if (interactable != null)
        {
            // 환경 대상은 서버 검증과 같은 자기 Collider로 시선을 판정합니다.
            MonoBehaviour behaviour = interactable as MonoBehaviour;
            if (behaviour == null ||
                !behaviour.isActiveAndEnabled ||
                !interactable.TryGetInteraction(
                    this,
                    out EnvironmentInteractionInfo info) ||
                info.Modes == EnvironmentInteractionMode.None ||
                interactable.InteractionCollider == null)
            {
                return false;
            }

            target = behaviour;
            gazeCollider = interactable.InteractionCollider;
            priority = info.Priority;
        }
        else
        {
            NetworkObject itemObject =
                detectedCollider.GetComponentInParent<NetworkObject>();
            if (!canSelectItems ||
                !inventory.IsPickupCandidate(itemObject))
            {
                return false;
            }

            target = itemObject;
            gazeCollider = detectedCollider;
            priority = 0;
            gazeAssistBonus = ItemDefinition.GetPickupGazeAssistRadius(itemObject);
        }

        if (!TryCalculateGazeScore(
                gazeCollider,
                gazeAssistBonus,
                out float score,
                out bool isDirectHit))
        {
            return false;
        }

        candidate = new CandidateData(score, priority, isDirectHit);
        return true;
    }

    private int CollectNearbyColliders()
    {
        int colliderCount = targetScanner.Collect(
            look.RenderViewOrigin,
            interactionAreaData.gazeMaxDistance +
            interactionAreaData.gazeAssistRadius,
            interactionLayerMask);
        if (targetScanner.IsSaturated &&
            !hasWarnedBufferSaturation)
        {
            hasWarnedBufferSaturation = true;
            Debug.LogWarning(
                $"{nameof(PlayerInteractionCoordinator)}: 주변 상호작용 Collider가 {InteractionTargetScanner.MaximumCapacity}개를 넘어 일부 대상을 탐색하지 못할 수 있습니다.",
                this);
        }

        return colliderCount;
    }

    private bool IsBetterCandidate(
        Component candidate,
        CandidateData candidateData,
        Component currentBest,
        CandidateData currentBestData)
    {
        // 우선순위가 높은 대상이 시선 옆을 스친다고 정확히 겨눈 대상을 빼앗지 않도록 직격 여부를 먼저 봅니다.
        if (candidateData.IsDirectHit != currentBestData.IsDirectHit)
        {
            return candidateData.IsDirectHit;
        }

        if (candidateData.Priority != currentBestData.Priority)
        {
            return candidateData.Priority > currentBestData.Priority;
        }

        if (!Mathf.Approximately(candidateData.Score, currentBestData.Score))
        {
            return candidateData.Score < currentBestData.Score;
        }

        return candidate.GetInstanceID() < currentBest.GetInstanceID();
    }

    private void UpdatePickupOutline()
    {
        PickupTargetOutline nextOutline = null;
        if (pickupOutlineMaterial != null &&
            TryGetOutlineItem(out InventoryItem item))
        {
            if (!item.TryGetComponent(out nextOutline))
            {
                nextOutline = item.gameObject.AddComponent<PickupTargetOutline>();
            }

            nextOutline.Initialize(pickupOutlineMaterial);
        }

        if (highlightedPickupOutline != nextOutline)
        {
            highlightedPickupOutline?.SetHighlighted(false);
            highlightedPickupOutline = nextOutline;
        }

        highlightedPickupOutline?.SetHighlighted(true);
    }

    /// <summary>
    /// 지금 조준한 대상 중 윤곽선을 켤 아이템을 찾습니다.
    /// 주울 수 있는 월드 아이템과, 넣거나 열 수 있는 가방처럼 아이템이면서 환경 상호작용 대상인 것이 해당합니다.
    /// </summary>
    private bool TryGetOutlineItem(out InventoryItem item)
    {
        item = null;
        if (currentItemTarget != null)
        {
            return inventory.CanPreviewPickup(currentItemTarget) &&
                   currentItemTarget.TryGetComponent(out item);
        }

        return TryGetInteractable(
                   currentTarget,
                   out IEnvironmentInteractable interactable) &&
               currentTarget.TryGetComponent(out item) &&
               interactable.TryGetInteraction(
                   this,
                   out EnvironmentInteractionInfo info) &&
               info.IsActionable;
    }

    private void ClearPickupOutline()
    {
        highlightedPickupOutline?.SetHighlighted(false);
        highlightedPickupOutline = null;
    }

    private bool TryCalculateScore(MonoBehaviour target, out float score)
    {
        score = Mathf.Infinity;
        return TryGetInteractable(target, out IEnvironmentInteractable interactable) &&
               interactable.InteractionCollider != null &&
               TryCalculateGazeScore(
                   interactable.InteractionCollider,
                   0f,
                   out score,
                   out _);
    }

    // gazeAssistBonus는 공용 보정 반경(interactionAreaData.gazeAssistRadius)에 더할 대상별 보정 반경(m)입니다.
    private bool TryCalculateGazeScore(
        Collider targetCollider,
        float gazeAssistBonus,
        out float score,
        out bool isDirectHit)
    {
        // 자동차 안에서는 대상을 조준하지 않아도 하차와 출발을 할 수 있어야 합니다.
        if (status.IsBoarded)
        {
            score = 0f;
            isDirectHit = true;
            return true;
        }

        Ray viewRay = new(
            look.RenderViewOrigin,
            look.RenderViewRotation * Vector3.forward);
        return InteractionGazeUtility.TryEvaluate(
            viewRay,
            targetCollider,
            interactionAreaData.gazeMaxDistance,
            interactionAreaData.gazeAssistRadius + gazeAssistBonus,
            gazeObstructionMask,
            out score,
            out isDirectHit);
    }

    private void TryExecuteTarget(
        MonoBehaviour target,
        EnvironmentInteractionMode expectedMode)
    {
        if (!TryGetInteractable(target, out IEnvironmentInteractable interactable) ||
            !interactable.TryGetInteraction(
                this,
                out EnvironmentInteractionInfo info) ||
            !SupportsMode(info.Modes, expectedMode) ||
            !TryCalculateScore(target, out _))
        {
            return;
        }

        interactable.Interact(this, expectedMode);
        if (expectedMode == EnvironmentInteractionMode.Press &&
            info.HidesPromptAfterPress)
        {
            dismissedTarget = target;
        }
    }

    private void RefreshPrompt()
    {
        promptActions.Clear();
        if (!CanHandleLocalInput())
        {
            PublishPrompt();
            return;
        }

        if (currentItemTarget != null)
        {
            // 자리가 없어 주울 수 없는 아이템은 실행할 수 없는 안내만 보여 줍니다.
            bool canPickUp = inventory.CanPreviewPickup(currentItemTarget);
            AddPromptAction(
                InteractionGesture.Press,
                GetPickupVerb(canPickUp),
                canPickUp);
            PublishPrompt();
            return;
        }

        if (currentTarget == dismissedTarget ||
            !TryGetInteractable(
                currentTarget,
                out IEnvironmentInteractable interactable) ||
            !interactable.TryGetInteraction(
                this,
                out EnvironmentInteractionInfo info) ||
            info.Modes == EnvironmentInteractionMode.None ||
            !TryCalculateScore(currentTarget, out _))
        {
            PublishPrompt();
            return;
        }

        if (!info.IsActionable)
        {
            // 실행할 수 없는 대상(예: 잠긴 문)은 이유 한 줄만 보여 줍니다.
            AddPromptAction(InteractionGesture.Press, info.Verb, false);
            PublishPrompt();
            return;
        }

        // 홀드 동작을 먼저 넣어 첫 줄(조준선 위)에 두고, 탭 동작은 다음 줄(조준선 아래)에 둡니다.
        // 홀드만 받는 대상은 Verb가 곧 홀드 안내이고, 탭과 홀드를 함께 받는 대상은 HoldVerb를 따로 둡니다.
        bool supportsPress = SupportsMode(
            info.Modes,
            EnvironmentInteractionMode.Press);
        if (SupportsMode(info.Modes, EnvironmentInteractionMode.Hold))
        {
            AddPromptAction(
                InteractionGesture.Hold,
                supportsPress ? info.HoldVerb : info.Verb,
                true);
        }

        if (supportsPress)
        {
            AddPromptAction(
                InteractionGesture.Press,
                info.Verb,
                info.IsPressActionable);
        }

        PublishPrompt();
    }

    // 4번으로 가방을 들었으면 가방에 들어가는 아이템은 "가방에 넣기"로,
    // 가방에 넣을 수 있는 아이템인데 가방과 손이 모두 차 있으면 "가방이 가득 참"으로 안내합니다.
    private string GetPickupVerb(bool canPickUp)
    {
        if (canPickUp)
        {
            return inventory.WouldStoreInBackpack(currentItemTarget) ? PutInBackpackVerb : PickupVerb;
        }

        return inventory.ActiveHotbarSlot == HotbarSlot.Backpack &&
               BackpackStorage.CanHold(currentItemTarget)
            ? BackpackFullVerb
            : HandsFullVerb;
    }

    // 문구가 비어 있는 동작은 줄을 만들지 않습니다.
    private void AddPromptAction(InteractionGesture gesture, string verb, bool isActionable)
    {
        if (!string.IsNullOrEmpty(verb))
        {
            promptActions.Add(new InteractionPromptAction(
                InteractionSlot.Context,
                gesture,
                verb,
                isActionable));
        }
    }

    private void HidePrompt()
    {
        promptActions.Clear();
        PublishPrompt();
    }

    private void PublishPrompt()
    {
        if (IsSamePrompt(promptSnapshot.Actions, promptActions))
        {
            return;
        }

        promptSnapshot = new InteractionPromptSnapshot(promptActions.ToArray());
        PromptChanged?.Invoke(promptSnapshot);
    }

    private static bool IsSamePrompt(
        IReadOnlyList<InteractionPromptAction> published,
        List<InteractionPromptAction> next)
    {
        if (published.Count != next.Count)
        {
            return false;
        }

        for (int index = 0; index < next.Count; index++)
        {
            InteractionPromptAction a = published[index];
            InteractionPromptAction b = next[index];
            if (a.Slot != b.Slot ||
                a.Gesture != b.Gesture ||
                a.IsActionable != b.IsActionable ||
                a.Verb != b.Verb)
            {
                return false;
            }
        }

        return true;
    }

    private void ClearCapturedInteraction()
    {
        capturedTarget = null;
        capturedModes = EnvironmentInteractionMode.None;
    }

    private static bool SupportsMode(
        EnvironmentInteractionMode modes,
        EnvironmentInteractionMode expectedMode)
    {
        return (modes & expectedMode) == expectedMode;
    }

    public void RequestInteraction(
        NetworkObject targetObject,
        InteractionSlot slot,
        InteractionGesture gesture,
        byte optionId)
    {
        if (HasInputAuthority)
        {
            interactionAuthorityGateway?.RequestInteraction(
                targetObject,
                slot,
                gesture,
                optionId);
        }
    }

    private static bool TryGetInteractable(
        MonoBehaviour target,
        out IEnvironmentInteractable interactable)
    {
        interactable = target as IEnvironmentInteractable;
        return target != null && interactable != null;
    }

    private void OnDrawGizmosSelected()
    {
        if (interactionAreaData == null)
        {
            return;
        }

        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(
            look != null ? look.RenderViewOrigin : transform.position,
            interactionAreaData.gazeMaxDistance);
    }
}
