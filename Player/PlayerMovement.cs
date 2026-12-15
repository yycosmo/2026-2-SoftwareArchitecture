using Fusion;
using UnityEngine;

public class PlayerMovement : NetworkBehaviour
{
    private const float AttackMoveSpeedMultiplier = 0.6f;

    [Header("이동 보간")]
    [Tooltip("최대 이동 속도까지 도달하는 가속도입니다.")]
    [SerializeField, Min(0f)] float acceleration = 50f;

    [Tooltip("이동 입력을 멈췄을 때 적용하는 제동력입니다.")]
    [SerializeField, Min(0f)] float deceleration = 70f;

    [Tooltip("60도 이상 급격하게 방향을 바꿀 때 적용하는 가속도입니다.")]
    [SerializeField, Min(0f)] float directionChangeAcceleration = 140f;

    [Tooltip("이 값보다 수평 속도가 작으면 정지 상태로 판단합니다.")]
    [SerializeField, Min(0f)] float movementThreshold = 0.1f;

    Vector3 moveDir;
    [Networked] public NetworkBool IsWalking { get; set; }
    [Networked] public NetworkBool IsSprinting { get; set; }
    [Networked] public NetworkBool IsCrouching { get; set; }
    [Networked] public Vector2 LocalMoveDirection { get; set; }
    // 점프할 때마다 1씩 늘어 애니메이터가 도약 트리거를 겁니다.
    [Networked] public int JumpSequence { get; set; }
    // 웅크리기·점프 누름을 판정할 이전 틱의 입력 버튼입니다.
    [Networked] private NetworkButtons PreviousButtons { get; set; }

    PlayerStatus status;
    PlayerLook look;
    NetworkCharacterController cc;
    CharacterController characterController;
    // 접지 스냅이 CharacterController와 같은 레이어 충돌 설정으로 바닥을 찾게 합니다.
    int groundMask;
    // [낙하 피해] 잡힘·탑승·사망처럼 이동을 직접 계산하지 않은 뒤의 첫 착지는 낙하로 보지 않습니다.
    // 그동안 남아 있던 수직 속도는 실제로 떨어진 결과가 아니기 때문입니다. 피해는 호스트만 주므로 호스트에서만 의미가 있습니다.
    bool ignoreNextLandingImpact;

    void Awake()
    {
        status = GetComponent<PlayerStatus>();
        look = GetComponent<PlayerLook>();
        characterController = GetComponent<CharacterController>();
        for (int layer = 0; layer < 32; layer++)
        {
            if (!Physics.GetIgnoreLayerCollision(gameObject.layer, layer))
            {
                groundMask |= 1 << layer;
            }
        }
    }

    public override void Spawned()
    {
        cc = GetComponent<NetworkCharacterController>();
        cc.rotationSpeed = 0f;
    }

    public override void FixedUpdateNetwork()
    {
        bool hasInput = GetInput(out NetworkInputData input);
        NetworkButtons pressed = default;
        if (hasInput)
        {
            pressed = input.buttons.GetPressed(PreviousButtons);
            PreviousButtons = input.buttons;
        }

        if (!status.CanMove)
        {
            ignoreNextLandingImpact = true;
            ResetMovementState();
            return;
        }

        if (!hasInput)
        {
            // [재접속 유예] 연결이 끊겨 입력 권한이 비어 있는 아바타는 호스트가 제자리에 멈춘 채 중력만 적용합니다.
            // 끊긴 순간 공중에 있었어도 떠 있지 않고 바닥에 내려앉게 합니다.
            if (HasStateAuthority && Object.InputAuthority == PlayerRef.None)
            {
                ResetMovementState();
                MoveCharacter(Vector3.zero, false);
            }

            return;
        }

        ManageCrouchState(input, pressed);

        bool jump = pressed.IsSet(PlayerInputButton.Jump) &&
                    cc.Grounded &&
                    status.TryConsumeJumpStamina();
        if (jump)
        {
            IsCrouching = false;
            JumpSequence++;
        }

        Move(input, jump);
    }

    public override void Render()
    {
        // 붙잡혀 있는 동안(붙잡힘·던져짐·일어나기)에는 호스트의 몬스터가 몸을 움직여 이 클라이언트가 예측할 수 없습니다.
        // 그동안은 본인 몸도 다른 플레이어처럼 원격 시간대로 보간해, 몬스터와 같은 시점에 끊김 없이 그립니다.
        // 풀려날 때는 일어나기를 마친 정지 상태라 로컬 시간대로 돌아가도 위치가 튀지 않습니다.
        if (HasInputAuthority && !HasStateAuthority)
        {
            Object.ForceRemoteRenderTimeframe = status.IsHeld;
        }
    }

    // 이동
    void Move(NetworkInputData input, bool jump)
    {
        Vector3 localMoveInput = new(input.moveInput.x, 0f, input.moveInput.y);
        if (localMoveInput.sqrMagnitude > 1f)
        {
            localMoveInput.Normalize();
        }

        // 몸 회전 적용 순서에 의존하지 않도록 입력에 담긴 시선으로 이동 방향을 구합니다.
        float worldYaw = look != null
            ? look.ResolveWorldYaw(input)
            : transform.eulerAngles.y;
        moveDir = Quaternion.Euler(0f, worldYaw, 0f) * localMoveInput;

        bool wantsToSprint = moveDir.sqrMagnitude > Mathf.Epsilon &&
                             input.buttons.IsSet(PlayerInputButton.Sprint) &&
                             status.Stamina > 0f &&
                             !status.IsDrinking;
        float maxSpeed = status.GetSpeed(wantsToSprint, IsCrouching);
        if (status.IsAttacking)
        {
            maxSpeed *= AttackMoveSpeedMultiplier;
        }

        MoveCharacter(moveDir * maxSpeed, jump);

        UpdateMovementAnimationState(wantsToSprint);
    }

    void MoveCharacter(Vector3 targetHorizontalVelocity, bool jump)
    {
        float deltaTime = Runner.DeltaTime;
        Vector3 velocity = cc.Velocity;
        bool wasGrounded = cc.Grounded;
        Vector3 currentHorizontalVelocity = new(
            velocity.x,
            0f,
            velocity.z);
        float velocityChangeRate = GetVelocityChangeRate(
            currentHorizontalVelocity,
            targetHorizontalVelocity);
        Vector3 nextHorizontalVelocity = Vector3.MoveTowards(
            currentHorizontalVelocity,
            targetHorizontalVelocity,
            velocityChangeRate * deltaTime);

        // 접지 중에는 수직 속도를 지워 경사에서 튀어오르지 않게 하고, 위로 향하는 속도는 점프에서만 생깁니다.
        if (cc.Grounded)
        {
            velocity.y = jump ? cc.jumpImpulse : 0f;
        }

        velocity.y += cc.gravity * deltaTime;
        velocity.x = nextHorizontalVelocity.x;
        velocity.z = nextHorizontalVelocity.z;

        Vector3 previousPosition = transform.position;
        CollisionFlags collisionFlags = characterController.Move(velocity * deltaTime);

        bool isGrounded = characterController.isGrounded;
        // 걸어서 계단·턱을 넘으면 stepOffset 높이 안의 바닥에 내려붙여 접지를 유지합니다.
        if (cc.Grounded && !jump && !isGrounded && TryFindGroundBelow(out float groundDistance))
        {
            characterController.Move(Vector3.down * groundDistance);
            isGrounded = characterController.isGrounded;
        }

        if (isGrounded)
        {
            if (!wasGrounded)
            {
                ApplyLandingImpact(velocity.y);
            }

            ignoreNextLandingImpact = false;
        }

        bool hitCeiling = (collisionFlags & CollisionFlags.Above) != 0;
        Vector3 actualVelocity =
            (transform.position - previousPosition) / deltaTime;
        // 겹친 몸을 풀며 밀려난 거리는 위치에만 반영하고 속도로 남기지 않습니다. 충돌은 속도를 줄일 수만 있습니다.
        Vector3 actualHorizontalVelocity = Vector3.ClampMagnitude(
            new Vector3(actualVelocity.x, 0f, actualVelocity.z),
            nextHorizontalVelocity.magnitude);
        actualVelocity.x = actualHorizontalVelocity.x;
        actualVelocity.z = actualHorizontalVelocity.z;
        actualVelocity.y = isGrounded || (hitCeiling && velocity.y > 0f)
            ? 0f
            : velocity.y;

        cc.Velocity = actualVelocity;
        cc.Grounded = isGrounded;
    }

    // [낙하 피해] 공중에서 땅에 닿은 틱에, 착지 직전 수직 속도를 떨어진 높이로 바꿔 PlayerStatus에 넘깁니다.
    // 위치 대신 속도로 재므로 부활·구역 이동·차량 승하차 같은 순간이동을 낙하로 오인하지 않습니다.
    // 중력이 일정해 높이 = 속도² / (2 × 중력)으로 떨어지기 시작한 높이를 되찾습니다.
    void ApplyLandingImpact(float verticalVelocity)
    {
        if (!HasStateAuthority ||
            ignoreNextLandingImpact ||
            verticalVelocity >= 0f ||
            cc.gravity >= 0f)
        {
            return;
        }

        float fallHeight = verticalVelocity * verticalVelocity / (2f * -cc.gravity);
        status.ApplyFallDamage(fallHeight);
    }

    bool TryFindGroundBelow(out float distance)
    {
        // 캡슐 아래쪽 구에서 stepOffset만큼 아래로 훑어 내려설 바닥을 찾습니다.
        float radius = characterController.radius;
        Vector3 bottomSphereCenter = transform.TransformPoint(characterController.center) +
                                     Vector3.down * (characterController.height * 0.5f - radius);
        bool hit = Physics.SphereCast(
            bottomSphereCenter,
            radius,
            Vector3.down,
            out RaycastHit groundHit,
            characterController.stepOffset + characterController.skinWidth,
            groundMask,
            QueryTriggerInteraction.Ignore);
        distance = hit ? groundHit.distance : 0f;
        return hit;
    }

    float GetVelocityChangeRate(
        Vector3 currentHorizontalVelocity,
        Vector3 targetHorizontalVelocity)
    {
        if (targetHorizontalVelocity.sqrMagnitude <= Mathf.Epsilon)
        {
            return deceleration;
        }

        if (currentHorizontalVelocity.sqrMagnitude <= Mathf.Epsilon)
        {
            return acceleration;
        }

        float directionAlignment = Vector3.Dot(
            currentHorizontalVelocity.normalized,
            targetHorizontalVelocity.normalized);
        return directionAlignment < 0.5f
            ? directionChangeAcceleration
            : acceleration;
    }

    // 웅크리기
    void ManageCrouchState(NetworkInputData input, NetworkButtons pressed)
    {
        if (pressed.IsSet(PlayerInputButton.Crouch))
        {
            IsCrouching = !IsCrouching;
        }
        if (input.buttons.IsSet(PlayerInputButton.Sprint) || status.IsAttacking)
        {
            IsCrouching = false;
        }
    }

    void UpdateMovementAnimationState(bool wantsToSprint)
    {
        Vector3 horizontalVelocity = cc.Velocity;
        horizontalVelocity.y = 0f;
        float horizontalSpeed = horizontalVelocity.magnitude;

        IsWalking = horizontalSpeed > movementThreshold;
        IsSprinting = IsWalking && wantsToSprint;

        if (!IsWalking)
        {
            LocalMoveDirection = Vector2.zero;
            return;
        }

        Vector3 localVelocityDirection = transform.InverseTransformDirection(
            horizontalVelocity / horizontalSpeed);
        LocalMoveDirection = new Vector2(
            localVelocityDirection.x,
            localVelocityDirection.z).normalized;
    }

    void ResetMovementState()
    {
        if (cc != null)
        {
            Vector3 velocity = cc.Velocity;
            velocity.x = 0f;
            velocity.z = 0f;
            cc.Velocity = velocity;
        }

        moveDir = Vector3.zero;
        IsWalking = false;
        IsSprinting = false;
        IsCrouching = false;
        LocalMoveDirection = Vector2.zero;
    }
}
