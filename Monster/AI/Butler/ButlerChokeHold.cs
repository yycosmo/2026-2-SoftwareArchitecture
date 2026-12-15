using Fusion;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 집사의 목 조르기 공격에서 플레이어를 붙잡아 오른손에 고정하고, MonsterAttack의 피해가 들어가면
/// 앞으로 던져 눕힌 뒤 일어날 때까지 붙잡힌 상태(PlayerStatus.GrabPhase)를 이어 갑니다.
/// 공격 선딜과 피해 판정은 MonsterAttack이 그대로 담당하고, 이 컴포넌트는 그 단계를 보고 플레이어 쪽 상태만 움직입니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(MonsterAttack), typeof(ButlerMonsterAI))]
public sealed class ButlerChokeHold : NetworkBehaviour
{
    [Networked] public NetworkObject HeldTarget { get; private set; }
    [Networked] private TickTimer GrabTimer { get; set; }
    [Networked] private TickTimer MissRecoverTimer { get; set; }
    [Networked] private TickTimer PhaseTimer { get; set; }
    [Networked] private Vector3 ThrowVelocity { get; set; }
    [Networked] private int LastAttackSequence { get; set; }

    private const int ThrowAimDirectionCount = 12;
    private const float ThrowAimTieTolerance = 0.1f;

    private MonsterAttack monsterAttack;
    private ButlerMonsterAI monsterAI;
    private MonsterMotor motor;
    private MonsterVision vision;
    private HumanoidMonsterFeedbackAdapter feedbackAdapter;
    private Animator modelAnimator;
    private ButlerChokeConfig config = new();
    // 공격 속도 배율 1일 때 낚아채기까지의 시간입니다. 선딜이 끝난 뒤에는 낚아채기가 조용히 사라지므로 GrabDelay를 선딜 길이로 막습니다.
    private float grabDelay;

    // 공격 동작이 공격 속도 배율만큼 빨리 재생되므로, 손이 목에 닿는 시점도 그만큼 당깁니다.
    private float CurrentGrabDelay => grabDelay / monsterAttack.SpeedMultiplier;

    private PlayerStatus heldStatus;
    private NetworkCharacterController heldNetworkController;
    private CharacterController heldController;
    private PlayerLook heldLook;
    // 잡은 순간 고른 던질 지점입니다. State Authority에서만 쓰므로 복제하지 않습니다.
    private Vector3 throwAimPosition;
    private bool hasThrowAim;

    /// <summary>
    /// 플레이어를 손에 들고 있는 동안(던진 뒤는 제외) true입니다.
    /// </summary>
    public bool IsHolding =>
        HeldTarget != null &&
        TryGetHeldStatus(out PlayerStatus status) &&
        status.GrabPhase == PlayerGrabPhase.Held;

    public bool IsHoldingTarget(NetworkObject target)
    {
        return target != null && HeldTarget == target && IsHolding;
    }

    /// <summary>
    /// 던진 플레이어가 눕고 일어나는 동안 true입니다. 집사는 이 구간에서 추격을 접습니다.
    /// </summary>
    public bool IsThrowingTarget => HeldTarget != null && !IsHolding;

    public bool HasThrowAim => hasThrowAim;

    public Vector3 ThrowAimPosition => throwAimPosition;

    /// <summary>
    /// 공격 시작부터 낚아채기 판정 순간까지, 손을 뻗으며 대상을 따라가는 구간이면 true입니다.
    /// </summary>
    public bool IsReaching =>
        HeldTarget == null &&
        monsterAttack.IsAttacking &&
        monsterAttack.Phase == MonsterAttackPhase.Windup &&
        GrabTimer.IsRunning;

    /// <summary>
    /// 낚아채기에 실패해 제자리에 멈춰 있는 동안 true입니다.
    /// </summary>
    public bool IsRecoveringMiss => !MissRecoverTimer.ExpiredOrNotRunning(Runner);

    public float GrabStandDistance => config.GrabStandDistance;

    private void Awake()
    {
        monsterAttack = GetComponent<MonsterAttack>();
        monsterAI = GetComponent<ButlerMonsterAI>();
        motor = GetComponent<MonsterMotor>();
        vision = GetComponent<MonsterVision>();
        feedbackAdapter = GetComponent<HumanoidMonsterFeedbackAdapter>();
        modelAnimator = GetComponentInChildren<Animator>();
        grabDelay = config.GrabDelay;
        ButlerMonsterDefinition definition = monsterAI.Definition;
        if (definition != null && definition.Choke != null)
        {
            config = definition.Choke;
            grabDelay = Mathf.Min(config.GrabDelay, definition.Attack.AttackWindup);
        }
    }

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (!HasStateAuthority || Object.IsResume)
        {
            return;
        }

        HeldTarget = null;
        GrabTimer = default;
        MissRecoverTimer = default;
        PhaseTimer = default;
        ThrowVelocity = Vector3.zero;
        LastAttackSequence = monsterAttack.AttackSequence;
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        if (monsterAttack.AttackSequence != LastAttackSequence)
        {
            LastAttackSequence = monsterAttack.AttackSequence;
            GrabTimer = TickTimer.CreateFromSeconds(Runner, CurrentGrabDelay);
        }

        if (HeldTarget == null)
        {
            TryGrab();
            return;
        }

        if (!TryGetHeldStatus(out PlayerStatus status) || !status.IsAlive)
        {
            Release();
            return;
        }

        switch (status.GrabPhase)
        {
            case PlayerGrabPhase.Held:
                UpdateHeld(status);
                break;
            case PlayerGrabPhase.Thrown:
                UpdateThrown(status);
                break;
            case PlayerGrabPhase.GettingUp:
                if (PhaseTimer.ExpiredOrNotRunning(Runner))
                {
                    Release();
                }
                break;
            default:
                Release();
                break;
        }
    }

    private void TryGrab()
    {
        if (!GrabTimer.Expired(Runner))
        {
            return;
        }

        GrabTimer = default;
        if (monsterAttack.Phase != MonsterAttackPhase.Windup)
        {
            return;
        }

        // 낚아채기 순간 정면 사거리 안에 보이는 플레이어만 잡힙니다. 선딜 동안 벽 뒤로 돌아갔으면 헛손질입니다.
        NetworkObject target = monsterAttack.AttackTarget;
        if (!PlayerTargetUtility.IsTargetable(target) ||
            !target.TryGetComponent(out PlayerStatus status) ||
            status.IsHeld ||
            !IsInGrabReach(target) ||
            !vision.CanSeePlayer(target) ||
            !target.TryGetComponent(out NetworkCharacterController networkController) ||
            !target.TryGetComponent(out CharacterController controller))
        {
            Miss();
            return;
        }

        if (target.TryGetComponent(out PlayerBackpack backpack))
        {
            backpack.ForceClose();
        }

        if (target.TryGetComponent(out PlayerCombat combat))
        {
            combat.ForceEndAttack();
        }

        status.SetGrab(Object, PlayerGrabPhase.Held);
        // 잡힌 플레이어 시점이 이 틱부터 집사 얼굴 쪽으로 고정되므로 웃음도 지금 냅니다.
        feedbackAdapter.PlayTauntFeedback();

        HeldTarget = target;
        heldStatus = status;
        heldNetworkController = networkController;
        heldController = controller;
        heldLook = target.GetComponent<PlayerLook>();

        MoveHeldToPin();
        ChooseThrowAim();
    }

    /// <summary>
    /// 들린 몸을 CharacterController.Move로 손 자리까지 옮겨 벽·문에 막히게 하고, 집사를 마주 보게 돌립니다.
    /// autoSyncTransforms가 꺼져 있어 Move가 transform 위치를 덮어쓰므로 위치는 Move로만 바꾸고 회전은 그 뒤에 대입합니다.
    /// </summary>
    private void MoveHeldToPin()
    {
        Transform heldTransform = HeldTarget.transform;
        heldController.Move(GetPinPosition() - heldTransform.position);
        Quaternion facing = GetHeldFacing(heldTransform.position);
        heldTransform.rotation = facing;
        SnapHeldLook(facing);
    }

    /// <summary>
    /// 들린 플레이어가 집사를 마주 보는 회전입니다.
    /// </summary>
    private Quaternion GetHeldFacing(Vector3 pinPosition)
    {
        Vector3 towardButler = transform.position - pinPosition;
        towardButler.y = 0f;
        return towardButler.sqrMagnitude > Mathf.Epsilon
            ? Quaternion.LookRotation(towardButler)
            : Quaternion.Euler(0f, transform.eulerAngles.y + 180f, 0f);
    }

    private void SnapHeldLook(Quaternion facing)
    {
        if (heldLook != null)
        {
            heldLook.SnapYaw(facing.eulerAngles.y);
        }
    }

    /// <summary>
    /// 잡은 자리에서 전방위로 NavMesh 레이캐스트를 쏴 가장 멀리 트인 방향을 던질 지점으로 삼습니다. 동률이면 그중 무작위입니다.
    /// </summary>
    private void ChooseThrowAim()
    {
        Vector3 origin = transform.position;
        float bestClearance = -1f;
        int bestCount = 0;
        Vector3 bestAim = origin + transform.forward;
        for (int index = 0; index < ThrowAimDirectionCount; index++)
        {
            Vector3 direction =
                Quaternion.Euler(0f, index * (360f / ThrowAimDirectionCount), 0f) * Vector3.forward;
            Vector3 end = origin + direction * config.ThrowClearanceDistance;
            float clearance = NavMesh.Raycast(origin, end, out NavMeshHit hit, motor.AreaMask)
                ? hit.distance
                : config.ThrowClearanceDistance;
            if (clearance <= Mathf.Epsilon)
            {
                continue;
            }

            if (clearance > bestClearance + ThrowAimTieTolerance)
            {
                bestClearance = clearance;
                bestCount = 1;
                bestAim = origin + direction * clearance;
            }
            else if (clearance >= bestClearance - ThrowAimTieTolerance &&
                     Random.Range(0, ++bestCount) == 0)
            {
                bestAim = origin + direction * clearance;
            }
        }

        throwAimPosition = bestAim;
        hasThrowAim = true;
    }

    private bool IsInGrabReach(NetworkObject target)
    {
        Vector3 offset = target.transform.position - transform.position;
        offset.y = 0f;
        float reach = monsterAttack.HitRange;
        return offset.sqrMagnitude <= reach * reach &&
               Vector3.Angle(transform.forward, offset) <= config.GrabHalfAngle;
    }

    private void Miss()
    {
        monsterAttack.CancelAttack(false);
        MissRecoverTimer = TickTimer.CreateFromSeconds(Runner, config.MissRecoverDuration);
    }

    private void UpdateHeld(PlayerStatus status)
    {
        if (monsterAttack.AttackTarget != HeldTarget || !EnsureHeldControllers())
        {
            Release();
            return;
        }

        switch (monsterAttack.Phase)
        {
            case MonsterAttackPhase.Windup:
                // 집사가 던질 방향으로 도는 동안 들린 몸과 시점도 손을 따라 돕니다. NCC가 틱 끝에 transform을 버퍼로 복사합니다.
                MoveHeldToPin();
                break;
            case MonsterAttackPhase.Recovery:
                Throw(status);
                break;
            default:
                Release();
                break;
        }
    }

    private void Throw(PlayerStatus status)
    {
        if (HeldTarget.TryGetComponent(out PlayerInventory inventory))
        {
            inventory.ForceDropValuables(config.ItemScatterSpeed);
        }

        Vector3 forward = transform.forward;
        forward.y = 0f;
        Vector3 horizontal = forward.sqrMagnitude > Mathf.Epsilon
            ? forward.normalized * config.ThrowSpeed
            : Vector3.zero;
        ThrowVelocity = horizontal + Vector3.up * config.ThrowUpSpeed;
        PhaseTimer = TickTimer.CreateFromSeconds(Runner, config.ThrowDuration);
        status.SetGrab(Object, PlayerGrabPhase.Thrown);
    }

    private void UpdateThrown(PlayerStatus status)
    {
        if (!EnsureHeldControllers())
        {
            Release();
            return;
        }

        float deltaTime = Runner.DeltaTime;
        Vector3 velocity = ThrowVelocity;
        velocity.y += heldNetworkController.gravity * deltaTime;

        Vector3 previousPosition = HeldTarget.transform.position;
        heldController.Move(velocity * deltaTime);
        bool isGrounded = heldController.isGrounded;
        // 착지하면 바닥을 미끄러지지 않도록 수평 속도도 함께 끊습니다. 첫 틱은 위로 띄우는 속도라 접지로 보지 않습니다.
        if (isGrounded && velocity.y <= 0f)
        {
            velocity = Vector3.zero;
        }

        ThrowVelocity = velocity;
        Vector3 actualVelocity =
            (HeldTarget.transform.position - previousPosition) / deltaTime;
        actualVelocity.y = isGrounded ? 0f : velocity.y;
        heldNetworkController.Velocity = actualVelocity;
        heldNetworkController.Grounded = isGrounded;

        if (PhaseTimer.ExpiredOrNotRunning(Runner))
        {
            PhaseTimer = TickTimer.CreateFromSeconds(Runner, config.GetUpDuration);
            status.SetGrab(Object, PlayerGrabPhase.GettingUp);
        }
    }

    private void Release()
    {
        if (HeldTarget != null && EnsureHeldControllers())
        {
            heldNetworkController.Velocity = Vector3.zero;
            heldNetworkController.Grounded = heldController.isGrounded;
        }

        if (TryGetHeldStatus(out PlayerStatus status))
        {
            status.SetGrab(null, PlayerGrabPhase.None);
        }

        HeldTarget = null;
        PhaseTimer = default;
        ThrowVelocity = Vector3.zero;
        heldStatus = null;
        heldNetworkController = null;
        heldController = null;
        heldLook = null;
        hasThrowAim = false;
    }

    /// <summary>
    /// 오른손 손가락(중지 첫 마디)에서 손이 뻗는 방향으로 GrabHandOffset만큼 나간 뒤 GrabNeckHeight만큼 내린 자리입니다.
    /// 손목 본을 쓰면 손목이 목에 오므로 손가락 본을 기준으로 합니다. 떨어뜨리는 구간에 바닥 아래로 가지 않게 집사 발 높이로 막습니다.
    /// </summary>
    private Vector3 GetPinPosition()
    {
        Transform wrist = modelAnimator != null
            ? modelAnimator.GetBoneTransform(HumanBodyBones.RightHand)
            : null;
        if (wrist == null)
        {
            Vector3 fallback = transform.position + transform.forward;
            fallback.y = transform.position.y;
            return fallback;
        }

        Transform finger = modelAnimator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
        Vector3 grip = finger != null ? finger.position : wrist.position;
        Vector3 handDirection = grip - wrist.position;
        handDirection.y = 0f;
        if (handDirection.sqrMagnitude <= 0.0004f)
        {
            handDirection = grip - transform.position;
            handDirection.y = 0f;
        }

        Vector3 pin = grip + handDirection.normalized * config.GrabHandOffset;
        pin.y = Mathf.Max(grip.y - config.GrabNeckHeight, transform.position.y);
        return pin;
    }

    private bool TryGetHeldStatus(out PlayerStatus status)
    {
        if (heldStatus != null && HeldTarget != null && heldStatus.Object == HeldTarget)
        {
            status = heldStatus;
            return true;
        }

        status = null;
        return HeldTarget != null &&
               HeldTarget.IsValid &&
               HeldTarget.TryGetComponent(out status);
    }

    private bool EnsureHeldControllers()
    {
        if (heldNetworkController != null && heldController != null)
        {
            return true;
        }

        return HeldTarget != null &&
               HeldTarget.IsValid &&
               HeldTarget.TryGetComponent(out heldNetworkController) &&
               HeldTarget.TryGetComponent(out heldController);
    }
}
