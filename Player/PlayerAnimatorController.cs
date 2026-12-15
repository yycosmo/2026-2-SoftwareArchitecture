using Fusion;
using UnityEngine;

public class PlayerAnimatorController : NetworkBehaviour
{
    const string AttackStateName = "1Hand_Up_Attack_A_1_InPlace";

    [Tooltip("8방향 이동 애니메이션 사이를 보간하는 시간입니다.")]
    [SerializeField, Min(0f)] float directionDampTime = 0.12f;
    [Tooltip("한 손 들기 포즈 레이어를 켜고 끄는 블렌드 시간(초)입니다.")]
    [SerializeField, Min(0f)] float oneHandBlendTime = 0.1f;
    [Tooltip("점프 없이 땅에서 떨어졌을 때 낙하 애니메이션으로 넘어가기까지 기다리는 시간(초)입니다. 내리막·계단의 접지 깜빡임을 거릅니다.")]
    [SerializeField, Min(0f)] float fallGraceTime = 0.15f;

    [Header("사물 충돌 튕김")]
    [Tooltip("무기가 사물에 막힌 순간 공격 클립을 멈추는 시간(초)입니다.")]
    [SerializeField, Min(0f)] float hitStopDuration = 0.08f;
    [Tooltip("멈춤 뒤 공격 클립을 되감는 배속입니다.")]
    [SerializeField, Min(0.1f)] float bounceReverseSpeed = 1.5f;

    static readonly int isWalking = Animator.StringToHash("isWalking");
    static readonly int isSprinting = Animator.StringToHash("isSprinting");
    static readonly int isCrouching = Animator.StringToHash("isCrouching");
    static readonly int moveX = Animator.StringToHash("moveX");
    static readonly int moveY = Animator.StringToHash("moveY");
    // 이동 상태의 재생 속도 배수 기준값(m/s). 상태 쪽 기본 Speed가 1/클립 자연 속도라 보폭이 실제 속도를 따라갑니다.
    static readonly int moveSpeed = Animator.StringToHash("moveSpeed");
    static readonly int attack = Animator.StringToHash("doAttack");
    // 공격 상태의 재생 속도 배수입니다. 0이면 멈추고 음수면 되감습니다.
    static readonly int attackSpeed = Animator.StringToHash("attackSpeed");
    static readonly int cancelAttack = Animator.StringToHash("cancelAttack");
    static readonly int doJump = Animator.StringToHash("doJump");
    static readonly int isGrounded = Animator.StringToHash("isGrounded");
    static readonly int isDancing = Animator.StringToHash("isDancing");
    // 몬스터에게 붙잡힌 단계(PlayerGrabPhase 값)입니다. 던져져 눕고 일어나는 상태 전이에 씁니다.
    static readonly int grabPhase = Animator.StringToHash("grabPhase");
    static readonly int doHit = Animator.StringToHash("doHit");
    // 한 손 들기 포즈(ItemCarryPose 값)입니다. 0이면 손전등 쥐기, 1이면 배트 쥐기, 2면 손바닥에 올려 들기입니다.
    static readonly int oneHandPose = Animator.StringToHash("oneHandPose");
    // 양손 들기 포즈의 손 간격입니다. 0이면 가장 좁게, 1이면 가장 넓게 잡습니다.
    static readonly int twoHandWidth = Animator.StringToHash("twoHandWidth");
    // 들고 있는 섬광탄의 던지기 단계(FlashbangItem.ThrowPhase 값)입니다. 1이면 준비자세, 2면 던지는 동작을 재생합니다.
    static readonly int throwPhase = Animator.StringToHash("throwPhase");
    // 들고 있는 음료를 마시는 중인지(PlayerStatus.IsDrinking)입니다. 켜지면 올리기·마시기를, 꺼지면 팔 내리기를 재생합니다.
    static readonly int isDrinking = Animator.StringToHash("isDrinking");
    // 가방을 든 채 주운 아이템을 왼손으로 가방에 한 번 담는 동작입니다.
    static readonly int doBackpackPut = Animator.StringToHash("doBackpackPut");

    enum BouncePhase { None, HitStop, Reverse }

    Animator anim;
    PlayerStatus status;
    PlayerMovement movement;
    PlayerInventory inventory;
    PlayerCombat combat;
    PlayerFeedbackAdapter feedbackAdapter;
    PlayerEmote emote;
    PlayerHitReaction hitReaction;
    PlayerBackpack backpack;
    NetworkCharacterController characterController;

    int lastAttackSequence;
    int lastBounceSequence;
    int lastJumpSequence;
    int lastHitReactionSequence;
    int lastBackpackPutSequence;
    float airborneTime;
    int twoHandLayer = -1;
    int oneHandLayer = -1;
    int upperBodyLayer = -1;
    float oneHandWeight;
    float twoHandWeight;
    // 공격 클립이 아직 도는 중인지입니다. 공격 타이머가 먼저 끝나거나 튕김이 끝나면 cancelAttack으로 빈 상태로 보냅니다.
    bool isAttackPlaying;
    BouncePhase bouncePhase;
    float bouncePhaseEndTime;

    // 1인칭 팔이 몸과 같은 들기 포즈를 재생하도록 몸 Animator에 적용한 레이어 가중치를 그대로 공개합니다.
    public float OneHandWeight => oneHandWeight;
    public float TwoHandWeight => twoHandWeight;

    /// <summary>
    /// 몸 Animator에 트리거를 건 프레임에 그 트리거의 해시와 함께 발생합니다.
    /// 트리거는 값을 읽어 복사할 수 없으므로 1인칭 팔이 이 이벤트로 같은 트리거를 겁니다.
    /// </summary>
    public event System.Action<int> TriggerSet;

    private void Awake()
    {
        anim = GetComponent<Animator>();
        if (anim != null)
        {
            anim.applyRootMotion = false;
        }

        status = GetComponentInParent<PlayerStatus>();
        movement = GetComponentInParent<PlayerMovement>();
        inventory = GetComponentInParent<PlayerInventory>();
        combat = GetComponentInParent<PlayerCombat>();
        feedbackAdapter = GetComponentInParent<PlayerFeedbackAdapter>();
        emote = GetComponentInParent<PlayerEmote>();
        hitReaction = GetComponentInParent<PlayerHitReaction>();
        backpack = GetComponentInParent<PlayerBackpack>();
        characterController = GetComponentInParent<NetworkCharacterController>();

        if (anim != null)
        {
            twoHandLayer = anim.GetLayerIndex("Two Hand");
            oneHandLayer = anim.GetLayerIndex("One Hand");
            upperBodyLayer = anim.GetLayerIndex("Upper Body");
            ApplyCarryLayerWeights(0f, 0f);
        }
    }

    public override void Spawned()
    {
        if (combat != null)
        {
            lastAttackSequence = combat.AttackSequence;
            lastBounceSequence = combat.AttackBounceSequence;
        }

        if (movement != null)
        {
            lastJumpSequence = movement.JumpSequence;
        }

        if (hitReaction != null)
        {
            lastHitReactionSequence = hitReaction.HitReactionSequence;
        }

        if (backpack != null)
        {
            lastBackpackPutSequence = backpack.PutSequence;
        }

        if (feedbackAdapter != null)
        {
            feedbackAdapter.AttackHitObject += StartBounce;
        }

        if (anim != null && inventory != null)
        {
            oneHandWeight = GetOneHandTargetWeight();
            ApplyCarryLayerWeights(inventory.IsUsingTwoHand ? 1f : 0f, oneHandWeight);
        }
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        if (feedbackAdapter != null)
        {
            feedbackAdapter.AttackHitObject -= StartBounce;
        }
    }

    public override void Render()
    {
        if (anim == null || status == null || movement == null || combat == null)
        {
            return;
        }

        anim.SetBool(isWalking, movement.IsWalking);
        anim.SetBool(isSprinting, movement.IsSprinting);
        anim.SetBool(isCrouching, movement.IsCrouching);
        anim.SetBool(isDancing, IsDancing);
        anim.SetInteger(grabPhase, (int)status.GrabPhase);
        Vector2 localMoveDirection = movement.LocalMoveDirection;
        anim.SetFloat(
            moveX,
            localMoveDirection.x,
            directionDampTime,
            Time.deltaTime);
        anim.SetFloat(
            moveY,
            localMoveDirection.y,
            directionDampTime,
            Time.deltaTime);
        if (characterController != null)
        {
            Vector3 velocity = characterController.Velocity;
            velocity.y = 0f;
            anim.SetFloat(moveSpeed, velocity.magnitude);
        }

        if (movement.JumpSequence != lastJumpSequence)
        {
            lastJumpSequence = movement.JumpSequence;
            // 점프는 유예 없이 바로 공중으로 봐야 도약 직후 착지 전환이 걸리지 않습니다.
            airborneTime = float.PositiveInfinity;
            SetTrigger(doJump);
        }

        if (characterController != null)
        {
            airborneTime = characterController.Grounded ? 0f : airborneTime + Time.deltaTime;
            anim.SetBool(isGrounded, airborneTime <= fallGraceTime);
        }

        if (combat.AttackSequence != lastAttackSequence)
        {
            lastAttackSequence = combat.AttackSequence;
            bouncePhase = BouncePhase.None;
            isAttackPlaying = true;
            SetAttackSpeed(1f);
            anim.ResetTrigger(cancelAttack);
            anim.ResetTrigger(attack);
            SetTrigger(attack);
        }

        // 휘두른 본인은 로컬 사물 피격 판정(PlayerFeedbackAdapter)으로 즉시 튕기고,
        // 다른 플레이어의 몸은 호스트 판정이 복제된 횟수로 튕깁니다.
        if (combat.AttackBounceSequence != lastBounceSequence)
        {
            lastBounceSequence = combat.AttackBounceSequence;
            if (!HasInputAuthority)
            {
                StartBounce();
            }
        }

        // 피격 횟수는 호스트가 복제하므로 시퀀스가 바뀐 프레임에 각 클라이언트가 재생합니다.
        if (hitReaction != null && hitReaction.HitReactionSequence != lastHitReactionSequence)
        {
            lastHitReactionSequence = hitReaction.HitReactionSequence;
            SetTrigger(doHit);
        }

        // 가방에 담은 횟수도 호스트가 복제하므로 바뀐 프레임에 각 클라이언트가 담는 동작을 재생합니다.
        if (backpack != null && backpack.PutSequence != lastBackpackPutSequence)
        {
            lastBackpackPutSequence = backpack.PutSequence;
            SetTrigger(doBackpackPut);
        }

        UpdateBounce();

        // 공격 타이머가 먼저 끝나면(붙잡힘·사망 포함) 클립이 남아 있어도 빈 상태로 돌아갑니다.
        if (isAttackPlaying && !status.IsAttacking)
        {
            CancelAttackAnimation();
        }

        // 아이템을 내려 한 손 레이어가 빠지는 동안에는 쥐고 있던 포즈를 유지합니다.
        int heldThrowPhase = 0;
        bool heldDrinking = false;
        if (inventory.TryGetActiveCarryItem(out NetworkObject carryItem))
        {
            anim.SetInteger(
                oneHandPose,
                (int)(carryItem.TryGetComponent(out InventoryItem item)
                    ? item.CarryPose
                    : ItemCarryPose.Default));
            if (carryItem.TryGetComponent(out FlashbangItem flashbang))
            {
                heldThrowPhase = (int)flashbang.Phase;
            }

            if (carryItem.TryGetComponent<DrinkItem>(out _))
            {
                heldDrinking = status.IsDrinking;
            }
        }
        else if (backpack != null && backpack.IsHeldInFront)
        {
            // 4번으로 꺼낸 가방은 손잡이를 손전등처럼 쥡니다.
            anim.SetInteger(oneHandPose, (int)ItemCarryPose.Default);
        }

        // 던진 뒤 손에서 떠나 0이 되어도 던지는 동작은 클립 끝까지 재생됩니다.
        anim.SetInteger(throwPhase, heldThrowPhase);
        // 다 마셔 빈 캔을 던지면 손이 비어 false가 되고, 팔 내리기는 빈손으로 끝까지 재생됩니다.
        anim.SetBool(isDrinking, heldDrinking);

        NetworkObject twoHandObject = inventory.TwoHandCarryObject;
        if (twoHandObject != null && twoHandObject.TryGetComponent(out TwoHandCarryPose carryPose))
        {
            anim.SetFloat(twoHandWidth, carryPose.GripWidth);
        }

        // 모델이 껐다 켜지면 Animator가 레이어 가중치를 기본값으로 되돌리므로 매 프레임 다시 적용합니다.
        oneHandWeight = oneHandBlendTime > 0f
            ? Mathf.MoveTowards(oneHandWeight, GetOneHandTargetWeight(), Time.deltaTime / oneHandBlendTime)
            : GetOneHandTargetWeight();
        ApplyCarryLayerWeights(inventory.IsUsingTwoHand && !IsDancing ? 1f : 0f, oneHandWeight);
    }

    // 춤추는 동안에는 들기 포즈 레이어가 춤 팔 동작을 덮지 않게 내립니다.
    bool IsDancing => emote != null && emote.IsDancing;

    /// <summary>
    /// 한 손 들기 포즈 목표 가중치입니다. 공격 중에는 위의 Upper Body 레이어가 팔을 덮으므로 따로 내리지 않습니다.
    /// </summary>
    float GetOneHandTargetWeight()
    {
        return inventory.IsUsingOneHand && inventory.IsItemPresentationVisible && !IsDancing ? 1f : 0f;
    }

    void ApplyCarryLayerWeights(float twoHand, float oneHand)
    {
        twoHandWeight = twoHand;
        if (twoHandLayer >= 0) anim.SetLayerWeight(twoHandLayer, twoHand);
        if (oneHandLayer >= 0) anim.SetLayerWeight(oneHandLayer, oneHand);
    }

    void CancelAttackAnimation()
    {
        isAttackPlaying = false;
        // 클립의 닫기 이벤트에 닿기 전에 공격이 끊기면 다른 플레이어 화면에서는 타격 창이 열린 채 남으므로 여기서 닫습니다.
        combat.CloseHitWindow();
        SetTrigger(cancelAttack);
    }

    void SetTrigger(int trigger)
    {
        anim.SetTrigger(trigger);
        TriggerSet?.Invoke(trigger);
    }

    /// <summary>
    /// 공격 클립을 잠깐 멈춘 뒤 되감아 무기가 사물에 튕기는 연출을 시작합니다. 새 클립 없이 같은 클립을 씁니다.
    /// </summary>
    void StartBounce()
    {
        if (upperBodyLayer < 0 || bouncePhase != BouncePhase.None || !isAttackPlaying)
        {
            return;
        }

        bouncePhase = BouncePhase.HitStop;
        bouncePhaseEndTime = Time.time + hitStopDuration;
        // 튕긴 뒤에는 클립이 되감겨 닫기 이벤트를 지나지 않으므로 타격 창을 여기서 닫습니다.
        combat.CloseHitWindow();
        SetAttackSpeed(0f);
    }

    void UpdateBounce()
    {
        switch (bouncePhase)
        {
            case BouncePhase.HitStop:
                if (Time.time >= bouncePhaseEndTime)
                {
                    bouncePhase = BouncePhase.Reverse;
                    SetAttackSpeed(-bounceReverseSpeed);
                }
                break;

            case BouncePhase.Reverse:
                AnimatorStateInfo state = anim.GetCurrentAnimatorStateInfo(upperBodyLayer);
                if (!state.IsName(AttackStateName) || state.normalizedTime <= 0f)
                {
                    bouncePhase = BouncePhase.None;
                    // 빈 상태로 블렌드되는 동안 클립이 다시 앞으로 흐르지 않게 멈춰 둡니다. 다음 공격 시작 때 되돌립니다.
                    SetAttackSpeed(0f);
                    if (isAttackPlaying)
                    {
                        CancelAttackAnimation();
                    }
                }
                break;
        }
    }

    void SetAttackSpeed(float multiplier)
    {
        anim.SetFloat(attackSpeed, multiplier);
    }

    // 공격 클립의 애니메이션 이벤트가 호출합니다. 1인칭 팔 Animator도 같은 클립을 재생하지만 수신자 없이 넘어갑니다.
    // 튕겨 되감을 때도 이벤트 시점을 지나며 호출되므로, 튕기는 동안에는 판정 구간을 다시 열지 않습니다.
    void AttackHitWindowBegin()
    {
        if (combat != null && bouncePhase == BouncePhase.None)
        {
            combat.OpenHitWindow();
        }
    }

    void AttackHitWindowEnd()
    {
        if (combat != null)
        {
            combat.CloseHitWindow();
        }
    }
}
