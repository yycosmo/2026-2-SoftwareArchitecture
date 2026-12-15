using Fusion;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 문짝에 붙어 문의 체력을 관리합니다. 기사 발차기로 체력이 깎이고
/// 0이 되면 OpenableDoorController에 파괴를 요청합니다.
/// 콜라이더와 NavMeshObstacle은 로컬 물리 객체라 모든 클라이언트의 Render에서 끕니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider), typeof(NavMeshObstacle))]
public sealed class BreakableDoor : NetworkBehaviour
{
    [Header("체력")]
    [Tooltip("문이 버티는 피해 총량입니다.")]
    [SerializeField, Min(1)] private int maxHealth = 15;

    private OpenableDoorController controller;
    private NetworkFeedbackEmitter feedbackEmitter;
    private BoxCollider leafCollider;
    private NavMeshObstacle leafObstacle;
    private int lastImpactSequence;
    private bool hasAppliedBroken;
    private bool appliedBroken;
    private bool hasAppliedFallen;
    private bool appliedFallen;

    [Networked] public int Health { get; private set; }
    [Networked] public int ImpactSequence { get; private set; }

    public bool IsPassable => controller != null && controller.IsPassable;

    private void Awake()
    {
        controller = GetComponentInParent<OpenableDoorController>();
        feedbackEmitter = GetComponentInParent<NetworkFeedbackEmitter>();
        leafCollider = GetComponent<BoxCollider>();
        leafObstacle = GetComponent<NavMeshObstacle>();
    }

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            Health = maxHealth;
            ImpactSequence = 0;
        }

        lastImpactSequence = ImpactSequence;
        hasAppliedBroken = false;
        hasAppliedFallen = false;
        ApplyBrokenState(true);
        ApplyFallenState(true);
    }

    public override void Render()
    {
        if (ImpactSequence != lastImpactSequence)
        {
            lastImpactSequence = ImpactSequence;
            feedbackEmitter?.PlayLocalOneShot(FeedbackCueId.DoorImpact);
        }

        ApplyBrokenState(false);
        ApplyFallenState(false);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        SetLeafBlockingEnabled(true);
        hasAppliedBroken = false;
        hasAppliedFallen = false;
    }

    /// <summary>상태 권한 측에서 기사 발차기 피해를 적용합니다.</summary>
    public bool TryApplyKick(int damage, Vector3 kickerPosition)
    {
        if (!HasStateAuthority ||
            controller == null ||
            controller.State != OpenableDoorState.Closed)
        {
            return false;
        }

        Health = Mathf.Max(0, Health - damage);
        ImpactSequence++;
        if (Health == 0)
        {
            controller.TryBreak(kickerPosition);
        }

        return true;
    }

    private void ApplyBrokenState(bool force)
    {
        bool broken = controller != null &&
                      controller.IsSpawned &&
                      controller.State == OpenableDoorState.Broken;
        if (!force && hasAppliedBroken && appliedBroken == broken)
        {
            return;
        }

        bool shouldPlayFeedback = !force && broken;
        hasAppliedBroken = true;
        appliedBroken = broken;
        SetLeafBlockingEnabled(!broken);

        if (shouldPlayFeedback)
        {
            feedbackEmitter?.PlayLocalOneShot(FeedbackCueId.DoorBroken);
        }
    }

    // 부서진 문짝이 다 쓰러져 바닥에 닿은 순간의 연출입니다.
    // 이미 누워 있는 문을 처음 보는 경우(Spawned)에는 기준만 잡고 재생하지 않습니다.
    private void ApplyFallenState(bool force)
    {
        bool fallen = controller != null &&
                      controller.IsSpawned &&
                      controller.State == OpenableDoorState.Broken &&
                      controller.RenderOpenProgress >= 1f;
        if (!force && hasAppliedFallen && appliedFallen == fallen)
        {
            return;
        }

        bool shouldPlayFeedback = !force && fallen;
        hasAppliedFallen = true;
        appliedFallen = fallen;

        if (shouldPlayFeedback)
        {
            feedbackEmitter?.PlayLocalOneShot(FeedbackCueId.DoorFallen);
        }
    }

    private void SetLeafBlockingEnabled(bool isEnabled)
    {
        if (leafCollider != null)
        {
            leafCollider.enabled = isEnabled;
        }

        if (leafObstacle != null)
        {
            leafObstacle.enabled = isEnabled;
        }
    }
}
