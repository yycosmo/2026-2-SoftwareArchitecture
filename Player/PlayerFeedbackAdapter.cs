using Fusion;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkFeedbackEmitter))]
public class PlayerFeedbackAdapter : NetworkBehaviour
{
    [Tooltip("타격 공격의 피해량이 이 값 이상이면 강한 피격음(DamagedHeavy), 미만이면 약한 피격음(Damaged)을 재생합니다.")]
    [SerializeField, Min(1)] int heavyDamageThreshold = 30;

    NetworkFeedbackEmitter feedbackEmitter;
    PlayerUIFeedbackAdapter feedbackUI;

    PlayerStatus status;
    PlayerCombat combat;
    PlayerInventory inventory;
    PlayerBackpack backpack;
    int lastAttackSequence;
    bool observedBackpackLifted;
    int observedBoostTargetTick;

    /// <summary>
    /// 입력 권한 클라이언트가 무기 히트박스가 사물에 막힌 것을 판정한 프레임에 발생합니다.
    /// </summary>
    public event System.Action AttackHitObject;

    void Awake()
    {
        feedbackEmitter = GetComponent<NetworkFeedbackEmitter>();
        status = GetComponent<PlayerStatus>();
        combat = GetComponent<PlayerCombat>();
        inventory = GetComponent<PlayerInventory>();
        backpack = GetComponent<PlayerBackpack>();
    }

    public override void Spawned()
    {
        feedbackUI = FindFirstObjectByType<PlayerUIFeedbackAdapter>();

        // 이미 진행된 공격의 연출이 스폰 직후에 재생되지 않도록 현재 값에서 시작합니다.
        if (combat != null)
        {
            lastAttackSequence = combat.AttackSequence;
        }

        // 가방과 음료 강화도 스폰 시점의 상태를 기준으로 삼아 이후의 변화에만 반응합니다.
        ObserveBackpack(false);
        ObserveBoost(false);

        if (HasStateAuthority && combat != null)
        {
            combat.WeaponImpacted += HandleWeaponImpacted;
        }
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        if (combat != null)
        {
            combat.WeaponImpacted -= HandleWeaponImpacted;
        }
    }

    public override void Render()
    {
        ObserveBackpack(true);
        ObserveBoost(true);

        if (combat == null)
        {
            return;
        }

        if (combat.AttackSequence != lastAttackSequence)
        {
            lastAttackSequence = combat.AttackSequence;
            PlayWeaponFeedback(FeedbackCueId.Attack);
        }

        UpdateObjectImpact();
    }

    /// <summary>
    /// 가방을 앞으로 드는 동작을 가방 연출 Cue로 바꿉니다.
    /// 가방 조작음은 조작한 본인에게만 들리므로 입력 권한 클라이언트에서만 재생하며,
    /// 이미 복제되는 가방 상태만 읽고 네트워크 상태를 추가하지 않습니다.
    /// </summary>
    void ObserveBackpack(bool playFeedback)
    {
        if (!HasInputAuthority || backpack == null)
        {
            return;
        }

        bool isLifted =
            backpack.IsHeldInFront && backpack.EquippedBackpackObject != null;
        bool wasLifted = observedBackpackLifted;
        observedBackpackLifted = isLifted;

        if (playFeedback && isLifted && !wasLifted)
        {
            feedbackEmitter.PlayLocalOneShot(FeedbackCueId.BackpackLift);
        }
    }

    /// <summary>
    /// [음료] 강화가 걸리면 강화음을 재생합니다. 화면 강화 효과처럼 마신 본인에게만 들리므로 입력 권한 클라이언트에서만 재생하고,
    /// 강화 중에 다시 마셔 종료 틱이 바뀌어도 다시 재생합니다. 이미 복제되는 강화 상태만 읽습니다.
    /// </summary>
    void ObserveBoost(bool playFeedback)
    {
        if (!HasInputAuthority || status == null)
        {
            return;
        }

        int targetTick = status.BoostTargetTick;
        bool boostStarted = targetTick != 0 && targetTick != observedBoostTargetTick;
        observedBoostTargetTick = targetTick;

        if (playFeedback && boostStarted)
        {
            feedbackEmitter.PlayLocalOneShot(FeedbackCueId.SpeedBoost);
        }
    }

    /// <summary>
    /// 공격 연출의 내용은 무기마다 다르므로 손에 든 무기의 FeedbackPlayer가 재생합니다.
    /// 공격 순번은 이미 복제되므로 네트워크 상태를 추가하지 않고 각 클라이언트에서 재생합니다.
    /// 휘두른 본인 클라이언트에서는 무기에 연결된 1인칭 연출을 재생합니다.
    /// </summary>
    void PlayWeaponFeedback(FeedbackCueId cueId)
    {
        if (inventory == null ||
            !inventory.TryGetActiveCarryItem(out NetworkObject itemObject) ||
            !itemObject.TryGetComponent(out FeedbackPlayer weaponFeedback))
        {
            return;
        }

        weaponFeedback.Play(cueId, HasInputAuthority);
    }

    /// <summary>
    /// 사물 피격 연출은 휘두른 본인에게만 들리므로 호스트 판정을 기다리지 않고
    /// 입력 권한 클라이언트가 타격 창이 열린 동안 매 프레임 화면의 무기 자세로 직접 판정합니다.
    /// 호스트 본인 플레이어도 입력 권한을 가지므로 같은 경로를 탑니다.
    /// </summary>
    void UpdateObjectImpact()
    {
        if (!HasInputAuthority ||
            status == null ||
            !status.IsAttacking ||
            !combat.DetectObjectImpact(out Vector3 impactPoint))
        {
            return;
        }

        // 막힌 뒤에는 되감기 중 다시 닿아도 연출을 반복하지 않습니다.
        combat.CloseHitWindow();
        PlayWeaponFeedback(FeedbackCueId.AttackHitObject);
        feedbackEmitter.PlayLocalOneShot(FeedbackCueId.AttackImpact, impactPoint);
        AttackHitObject?.Invoke();
    }

    /// <summary>
    /// 호스트가 판정한 타격 지점을 모든 클라이언트에 알려 그 자리에 타격 이펙트를 띄웁니다.
    /// 한 틱에 여러 대상을 맞힐 수 있는 일회성 연출이라 상태 대신 RPC로 지점을 보냅니다.
    /// </summary>
    void HandleWeaponImpacted(Vector3 point, bool blockedByObject)
    {
        RPC_PlayAttackImpact(point, blockedByObject);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_PlayAttackImpact(Vector3 point, NetworkBool blockedByObject)
    {
        // 사물에 막힌 타격은 휘두른 원격 클라이언트가 UpdateObjectImpact에서 자기 화면 기준으로 이미 재생했습니다.
        if (blockedByObject && HasInputAuthority && !HasStateAuthority)
        {
            return;
        }

        feedbackEmitter.PlayLocalOneShot(FeedbackCueId.AttackImpact, point);
    }

    /// <summary>
    /// State Authority(호스트)에서 피격이 확정되면 맞은 플레이어의 몸에서 나는 피격 연출을
    /// 모든 클라이언트에서 재생하고, 피격 화면 연출은 맞은 본인의 클라이언트에서만 재생합니다.
    /// </summary>
    public void GetDamage(DamageResult result)
    {
        if (!HasStateAuthority)
        {
            return;
        }

        // 몸에서 나는 피격음은 주변 플레이어에게도 들려야 하므로 모든 클라이언트에서 재생합니다.
        // 타격은 공격 피해량으로 강약을 나누고, 잡기는 피격음 없이 화면 연출만 냅니다.
        // 화면 연출은 Damaged Cue를 쓰지만 UI 쪽 FeedbackPlayer가 따로 재생합니다.
        if (result.Request.AttackKind == AttackKind.Strike)
        {
            FeedbackCueId cueId = result.Request.Amount >= heavyDamageThreshold
                ? FeedbackCueId.DamagedHeavy
                : FeedbackCueId.Damaged;
            feedbackEmitter.EmitOneShot(
                cueId,
                FeedbackAudience.AllClients,
                PlayerRef.None);
        }

        RPC_PlayDamagedFeedback();
    }

    /// <summary>
    /// State Authority에서 사망이 확정되면 사망음을 죽은 본인의 클라이언트에서만 재생합니다.
    /// 사망음은 거리감 없는 2D 연출이라 AllClients로 보내면 다른 플레이어에게도 그대로 들리므로,
    /// 입력 권한자를 대상으로 OwnerOnly로 보냅니다. 호스트 본인이 죽은 경우에도 같은 경로로 재생됩니다.
    /// </summary>
    public void Died()
    {
        // 입력 권한자가 없는 플레이어(접속이 끊긴 뒤 처리되는 사망 등)는 들을 사람이 없으므로 생략합니다.
        PlayerRef owner = Object.InputAuthority;
        if (owner == PlayerRef.None)
        {
            return;
        }

        feedbackEmitter.EmitOneShot(
            FeedbackCueId.Died,
            FeedbackAudience.OwnerOnly,
            owner);
    }

    public void PlayExhaustedFeedback()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        RPC_PlayExhaustedFeedback();
    }

    // 피격 화면 연출은 맞은 본인에게만 필요하므로 입력 권한자에게만 보냅니다.
    // 호스트 본인이 맞은 경우에는 네트워크를 거치지 않고 로컬에서 바로 실행됩니다.
    [Rpc(RpcSources.StateAuthority, RpcTargets.InputAuthority)]
    private void RPC_PlayDamagedFeedback()
    {
        // 스폰 시점에 UI를 찾지 못했을 수 있으므로 실제 재생 시점에 다시 찾습니다.
        feedbackUI ??= FindFirstObjectByType<PlayerUIFeedbackAdapter>();
        if (feedbackUI == null)
        {
            return;
        }

        feedbackUI.PlayDamagedFeedback();
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.InputAuthority)]
    private void RPC_PlayExhaustedFeedback()
    {
        if (feedbackEmitter.IsLocalOneShotPlaying(FeedbackCueId.Exhausted))
        {
            return;
        }

        feedbackEmitter.PlayLocalOneShot(FeedbackCueId.Exhausted);
    }

    public void StopFeedbacksWhenDead()
    {
        RPC_StopLocalRPCFeedbacks();
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.InputAuthority)]
    private void RPC_StopLocalRPCFeedbacks()
    {
        feedbackEmitter.StopLocalOneShot(FeedbackCueId.Exhausted);
    }
}
