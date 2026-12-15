using System;
using Fusion;
using UnityEngine;

/// <summary>
/// 몬스터에게 붙잡힌 단계입니다. None 외에는 모두 조작이 막히고 붙잡은 몬스터의 피해만 받습니다.
/// 플레이어 Animator의 grabPhase 파라미터와 같은 값을 씁니다.
/// </summary>
public enum PlayerGrabPhase : byte
{
    None,
    Held,
    Thrown,
    GettingUp
}

[RequireComponent(typeof(NetworkHealth), typeof(PlayerFeedbackAdapter))]
public class PlayerStatus : NetworkBehaviour,
    IHealthConfigSource,
    IPlayerTarget
{
    [Header("Data")]
    public PlayerStatData statData;
    public bool HasRequiredReferences => statData != null && health != null;

    [Header("Identity")]
    [Networked, Capacity(32)] public string PlayerName { get; set; }

    [Header("Basic Status")]
    [Networked] public float Stamina { get; set; }
    // 스태미나를 쓴 뒤 재생을 시작하기까지 남은 시간입니다.
    [Networked] private TickTimer StaminaRegenDelayTimer { get; set; }

    // [음료] 마신 뒤 강화가 끝날 때까지의 시간과, 그동안 이동 속도·달리기 스태미나 소모에 곱하는 배율입니다.
    // 예측 중인 클라이언트도 호스트와 같은 속도로 계산하도록 네트워크 값으로 둡니다.
    [Networked] private TickTimer BoostTimer { get; set; }
    [Networked] private float BoostSpeedMultiplier { get; set; }
    [Networked] private float BoostStaminaDrainMultiplier { get; set; }
    // [음료] 손에 든 음료를 다 마시는 시각입니다. 마시는 동안 달리기를 막으므로, 예측 중인 클라이언트도
    // 같은 틱에 시작·취소·완료하도록 음료 아이템이 아니라 플레이어 상태로 둡니다.
    [Networked] private TickTimer DrinkTimer { get; set; }

    public float WalkSpeed => statData != null
        ? Mathf.Max(0f, statData.walkSpeed)
        : 0f;
    public float SprintSpeed => statData != null
        ? Mathf.Max(WalkSpeed, statData.sprintSpeed)
        : 0f;
    public float CrouchSpeed => statData != null
        ? Mathf.Max(0f, statData.crouchSpeed)
        : 0f;

    [Header("Movement")]
    [Tooltip("현재 휴대 무게입니다.")]
    [Networked] public float CarriedWeight { get; private set; }

    [Header("State")]
    [Networked] public NetworkBool CanMove { get; set; }
    [Networked] public NetworkBool IsAttacking { get; set; }
    [Networked] public NetworkBool IsBoarded { get; private set; }
    [Networked] public NetworkBool MissedDeparture { get; private set; }
    // 붙잡은 몬스터와 단계입니다. 붙잡힌 동안은 CanMove가 false로 유지됩니다.
    [Networked] public NetworkObject HeldBy { get; private set; }
    [Networked] public PlayerGrabPhase GrabPhase { get; private set; }

    public bool IsHeld => GrabPhase != PlayerGrabPhase.None;

    /// <summary>
    /// 던져져 눕고 일어나는 동안 true입니다. 1인칭 시점이 몸 애니메이션의 머리를 따라가는 구간입니다.
    /// </summary>
    public bool IsDowned =>
        GrabPhase == PlayerGrabPhase.Thrown ||
        GrabPhase == PlayerGrabPhase.GettingUp;

    [Header("Feedback")]
    PlayerFeedbackAdapter feedbackAdapter;

    private int publishedHealth;
    private int publishedMaxHealth;
    private float publishedStamina;
    private string publishedPlayerName;
    private bool publishedIsDead;
    private bool publishedIsBoarded;
    private bool publishedMissedDeparture;
    private bool publishedIsBoosted;
    private int publishedBoostTargetTick;
    private bool hasPublishedState;
    private NetworkHealth health;
    private PlayerInventory inventory;

    public bool IsNetworkSpawned { get; private set; }
    public int CurrentHealth => health != null ? health.CurrentHealth : 0;
    public int MaxHealth => health != null
        ? health.MaxHealth
        : Mathf.Max(1, statData != null ? statData.hp : 1);
    public float MaxStamina => statData != null
        ? Mathf.Max(0f, statData.stamina)
        : 0f;
    private float StaminaConsumeRate => statData != null
        ? Mathf.Max(0f, statData.staminaConsumeRate)
        : 0f;
    private float StaminaRegenRate => statData != null
        ? Mathf.Max(0f, statData.staminaRegenRate)
        : 0f;
    private float StaminaRegenDelay => statData != null
        ? Mathf.Max(0f, statData.staminaRegenDelay)
        : 0f;
    private float JumpStaminaCost => statData != null
        ? Mathf.Max(0f, statData.jumpStaminaCost)
        : 0f;
    private float HalfSpeedWeight => statData != null
        ? Mathf.Max(0.01f, statData.halfSpeedWeight)
        : 0.01f;
    // 휴대 무게가 HalfSpeedWeight와 같으면 2가 되는 부담 배율입니다. 이동 속도는 나누고 달리기 스태미나 소모는 곱합니다.
    private float LoadFactor => 1f + CarriedWeight / HalfSpeedWeight;
    public bool IsBoosted => BoostTimer.IsRunning && !BoostTimer.Expired(Runner);
    /// <summary>[음료] 강화가 끝날 때까지 남은 시간(초)입니다. 강화 중이 아니면 0입니다.</summary>
    public float BoostRemainingSeconds => IsBoosted ? BoostTimer.RemainingTime(Runner) ?? 0f : 0f;
    /// <summary>[음료] 강화가 끝나는 틱입니다. 강화 중이 아니면 0이고, 강화 중에 다시 마시면 새 값으로 바뀝니다.</summary>
    public int BoostTargetTick => IsBoosted ? BoostTimer.TargetTick ?? 0 : 0;
    private float SpeedMultiplier => IsBoosted ? BoostSpeedMultiplier : 1f;
    private float StaminaDrainMultiplier => IsBoosted ? BoostStaminaDrainMultiplier : 1f;

    /// <summary>
    /// [음료] 손에 든 음료를 마시는 중이면 true입니다. 이 동안은 달리지 못하고(PlayerMovement) 달리기 스태미나도 닳지 않으며,
    /// PlayerAnimatorController가 마시는 동작을 재생합니다.
    /// </summary>
    public bool IsDrinking => DrinkTimer.IsRunning;
    public float DamageInvincibilityDuration => statData != null
        ? Mathf.Max(0f, statData.invincibleTime)
        : 0f;
    public bool IsDead => health != null && health.IsDead;
    public bool IsAlive =>
        IsNetworkSpawned &&
        health != null &&
        health.IsAlive;

    int IHealthConfigSource.MaxHealth =>
        Mathf.Max(1, statData != null ? statData.hp : 1);

    public event Action StateChanged;

    private void Awake()
    {
        EnsureReferences();
    }

    private void OnEnable()
    {
        EnsureReferences();
        SubscribeHealthEvents();
    }

    private void OnDisable()
    {
        UnsubscribeHealthEvents();
    }

    public override void Spawned()
    {
        EnsureReferences();
        SubscribeHealthEvents();
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            StateInit();
        }

        IsNetworkSpawned = true;
        PublishStateChangedIfNeeded(true);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        IsNetworkSpawned = false;
        hasPublishedState = false;
        publishedPlayerName = null;
    }

    private void StateInit()
    {
        if (!HasRequiredReferences)
        {
            Debug.LogError(
                $"{nameof(PlayerStatus)}: 플레이어 스탯 데이터 또는 체력 컴포넌트가 연결되지 않았습니다.",
                this);
            return;
        }

        CanMove = true;
        IsAttacking = false;
        IsBoarded = false;
        MissedDeparture = false;
        HeldBy = null;
        GrabPhase = PlayerGrabPhase.None;

        Stamina = MaxStamina;
        CarriedWeight = 0f;

        // TODO: 실제 닉네임 입력/로비 연동 전까지 임시로 고정된 이름을 사용합니다.
        PlayerName = "player name";
    }

    /// <summary>
    /// 이 플레이어의 이름을 설정합니다. 입력 권한을 가진 클라이언트에서 호출하면 StateAuthority에 반영을 요청합니다.
    /// </summary>
    public void SetPlayerName(string newName)
    {
        if (HasInputAuthority)
        {
            RPC_SetPlayerName(newName);
        }
    }

    [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
    private void RPC_SetPlayerName(string newName)
    {
        PlayerName = newName;
    }

    public override void FixedUpdateNetwork()
    {
        // 붙잡은 몬스터가 사라지거나 죽으면 스스로 풀려 CanMove가 영원히 막히지 않게 합니다.
        if (HasStateAuthority && IsHeld && !IsHolderAlive())
        {
            SetGrab(null, PlayerGrabPhase.None);
        }

        UpdateDrinking();

        // 스태미나가 달리기 가능 여부를 정하므로, 입력 권한 클라이언트도 같은 틱에 소모와 회복을 예측합니다.
        GetInput(out NetworkInputData input);
        if (CanMove &&
            input.buttons.IsSet(PlayerInputButton.Sprint) &&
            input.moveInput != Vector2.zero &&
            !IsDrinking)
        {
            ConsumeStamina(StaminaConsumeRate * StaminaDrainMultiplier * LoadFactor * Runner.DeltaTime);
        }
        else
        {
            RegenStamina();
        }
    }

    private bool IsHolderAlive()
    {
        return HeldBy != null &&
               HeldBy.IsValid &&
               HeldBy.TryGetComponent(out IMonsterCollisionSource holder) &&
               holder.IsAlive;
    }

    public override void Render()
    {
        if (IsNetworkSpawned)
        {
            PublishStateChangedIfNeeded(false);
        }
    }

    private void PublishStateChangedIfNeeded(bool force)
    {
        int currentHealth = CurrentHealth;
        int maxHealth = MaxHealth;
        bool isDead = IsDead;
        bool isBoarded = IsBoarded;
        bool missedDeparture = MissedDeparture;
        // [음료] 강화 시작·종료와 재사용(종료 틱 변경)을 UI에 알립니다.
        bool isBoosted = IsBoosted;
        int boostTargetTick = BoostTargetTick;
        if (!force && hasPublishedState &&
            publishedHealth == currentHealth &&
            publishedMaxHealth == maxHealth &&
            publishedStamina == Stamina &&
            string.Equals(
                publishedPlayerName,
                PlayerName,
                StringComparison.Ordinal) &&
            publishedIsDead == isDead &&
            publishedIsBoarded == isBoarded &&
            publishedMissedDeparture == missedDeparture &&
            publishedIsBoosted == isBoosted &&
            publishedBoostTargetTick == boostTargetTick)
        {
            return;
        }

        publishedHealth = currentHealth;
        publishedMaxHealth = maxHealth;
        publishedStamina = Stamina;
        publishedPlayerName = PlayerName;
        publishedIsDead = isDead;
        publishedIsBoarded = isBoarded;
        publishedMissedDeparture = missedDeparture;
        publishedIsBoosted = isBoosted;
        publishedBoostTargetTick = boostTargetTick;
        hasPublishedState = true;
        StateChanged?.Invoke();
    }

    /// <summary>
    /// 스태미나가 조금이라도 남아 있으면 점프 비용을 차감하고 true를 반환합니다.
    /// 예측 중인 클라이언트도 같은 틱에 차감해 뒤이은 달리기 판단이 호스트와 같게 합니다.
    /// </summary>
    public bool TryConsumeJumpStamina()
    {
        if (Stamina <= 0f)
        {
            return false;
        }

        ConsumeStamina(JumpStaminaCost);
        return true;
    }

    private void ConsumeStamina(float amount)
    {
        float previousStamina = Stamina;
        Stamina = Mathf.Max(0f, Stamina - amount);
        StaminaRegenDelayTimer = TickTimer.CreateFromSeconds(Runner, StaminaRegenDelay);

        // 0에 "도달"한 틱에만 피드백을 재생합니다. 예측 중인 클라이언트에서는 PlayerFeedbackAdapter가 무시하고 호스트만 보냅니다.
        if (previousStamina > 0f && Stamina <= 0f)
        {
            feedbackAdapter.PlayExhaustedFeedback();
        }
    }

    private void RegenStamina()
    {
        if (Stamina >= MaxStamina || !StaminaRegenDelayTimer.ExpiredOrNotRunning(Runner))
        {
            return;
        }

        Stamina = Mathf.Min(
            MaxStamina,
            Stamina + StaminaRegenRate * Runner.DeltaTime);
    }

    public float GetSpeed(bool isRunning, bool isCrouching)
    {
        float baseSpeed = isRunning
            ? SprintSpeed
            : isCrouching ? CrouchSpeed : WalkSpeed;
        return baseSpeed * SpeedMultiplier / LoadFactor;
    }

    /// <summary>
    /// [음료] 마시기를 시작합니다. 호스트와 입력 권한 클라이언트가 같은 입력 틱에 호출합니다.
    /// </summary>
    public void StartDrinking(float seconds)
    {
        DrinkTimer = TickTimer.CreateFromSeconds(Runner, seconds);
    }

    /// <summary>
    /// [음료] 들고 있던 음료를 놓거나 가방을 열거나 붙잡히면 마시기를 취소하고, 마시는 시간이 지나면 음료에 끝내기를 맡깁니다.
    /// </summary>
    private void UpdateDrinking()
    {
        if (!IsDrinking)
        {
            return;
        }

        if (inventory == null ||
            !inventory.TryGetActiveCarryItem(out NetworkObject carryItem) ||
            !carryItem.TryGetComponent(out DrinkItem drink) ||
            !drink.CanKeepDrinking)
        {
            DrinkTimer = default;
            return;
        }

        if (!DrinkTimer.Expired(Runner))
        {
            return;
        }

        DrinkTimer = default;
        drink.FinishDrinking(inventory, this);
    }

    /// <summary>
    /// 음료 강화를 겁니다. 강화 중에 다시 걸면 배율을 바꾸고 남은 시간을 seconds로 다시 채웁니다.
    /// 이동 속도를 바꾸므로 호스트와 입력 권한 클라이언트가 같은 틱에 겁니다.
    /// </summary>
    public void ApplyBoost(float speedMultiplier, float staminaDrainMultiplier, float seconds)
    {
        if (IsDead)
        {
            return;
        }

        BoostSpeedMultiplier = speedMultiplier;
        BoostStaminaDrainMultiplier = staminaDrainMultiplier;
        BoostTimer = TickTimer.CreateFromSeconds(Runner, seconds);
    }

    public void SetCarriedWeight(float totalWeight)
    {
        if (HasStateAuthority)
        {
            CarriedWeight = Mathf.Max(0f, totalWeight);
        }
    }

    /// <summary>
    /// State Authority에서 자동차 탑승 여부와 이동 가능 상태를 함께 갱신합니다.
    /// </summary>
    public void SetVehicleBoarded(bool isBoarded)
    {
        if (!HasStateAuthority || IsDead)
        {
            return;
        }

        IsBoarded = isBoarded;
        CanMove = !isBoarded;
    }

    /// <summary>
    /// State Authority에서 몬스터에게 붙잡힌 단계를 바꿉니다. None이 아니면 이동이 막히고, None으로 돌아오면 다시 움직입니다.
    /// </summary>
    public void SetGrab(NetworkObject holder, PlayerGrabPhase phase)
    {
        if (!HasStateAuthority || IsDead)
        {
            return;
        }

        HeldBy = phase == PlayerGrabPhase.None ? null : holder;
        GrabPhase = phase;
        CanMove = phase == PlayerGrabPhase.None;
    }

    /// <summary>
    /// 자동차 출발에서 미탑승 플레이어를 일반 사망과 동일하게 처리합니다.
    /// </summary>
    public bool ForceDeath()
    {
        if (!HasStateAuthority || IsDead || health == null)
        {
            return false;
        }

        MissedDeparture = true;
        if (health.TryKill())
        {
            return true;
        }

        MissedDeparture = false;
        return false;
    }

    /// <summary>
    /// [낙하 피해] State Authority에서 떨어진 높이(m)에 따라 낙하 피해를 줍니다.
    /// 안전 높이를 넘으면 기본 피해를 주고, 그 뒤 단계 높이만큼 더 떨어질 때마다 단계 피해를 더합니다.
    /// </summary>
    public void ApplyFallDamage(float fallHeight)
    {
        if (!HasStateAuthority || health == null || statData == null)
        {
            return;
        }

        float excessHeight = fallHeight - statData.safeFallHeight;
        if (excessHeight <= 0f)
        {
            return;
        }

        int steps = Mathf.FloorToInt(excessHeight / statData.fallDamageStepHeight);
        int damage = statData.fallDamage + steps * statData.fallDamageStepIncrease;
        if (damage <= 0)
        {
            return;
        }

        DamageRequest request = new(
            damage,
            null,
            null,
            transform.position,
            Vector3.down,
            DamageType.Fall);
        if (health.TryApplyDamage(request, out _))
        {
            Debug.Log(
                $"{nameof(PlayerStatus)}: [낙하 피해] Player {Object.InputAuthority.PlayerId}가 {fallHeight:F1}m 떨어져 {damage} 피해를 받았습니다.",
                this);
        }
    }

    private void HandleHealthDamaged(DamageResult result)
    {
        feedbackAdapter.GetDamage(result);
    }

    private void HandleHealthDied()
    {
        IsBoarded = false;
        CanMove = false;
        HeldBy = null;
        GrabPhase = PlayerGrabPhase.None;

        feedbackAdapter.StopFeedbacksWhenDead();
        feedbackAdapter.Died();
    }

    private void EnsureReferences()
    {
        if (health == null)
        {
            health = GetComponent<NetworkHealth>();
        }

        if(feedbackAdapter == null)
        {
            feedbackAdapter = GetComponent<PlayerFeedbackAdapter>();
        }

        if (inventory == null)
        {
            inventory = GetComponent<PlayerInventory>();
        }
    }

    private void SubscribeHealthEvents()
    {
        if (health == null)
        {
            return;
        }

        health.Damaged -= HandleHealthDamaged;
        health.Damaged += HandleHealthDamaged;

        health.Died -= HandleHealthDied;
        health.Died += HandleHealthDied;
    }

    private void UnsubscribeHealthEvents()
    {
        if (health != null)
        {
            health.Damaged -= HandleHealthDamaged;
            health.Died -= HandleHealthDied;
        }
    }

#if UNITY_EDITOR
    /// <summary>
    /// 인스펙터 디버그 버튼에서 호출되는 임시 테스트용 피해 적용입니다.
    /// </summary>
    public void DebugApplyDamage(int damage)
    {
        if (health == null)
        {
            return;
        }

        DamageRequest request = new(
            damage,
            null,
            null,
            transform.position,
            Vector3.zero);
        health.TryApplyDamage(request, out _);
    }
#endif
}
