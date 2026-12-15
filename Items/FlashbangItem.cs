using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// [섬광탄] 손에 들고 좌클릭을 누르는 동안 준비자세를 취하고, 떼면 바라보는 쪽으로 던지고, 퓨즈 시간 뒤 터져 범위 안 몬스터를 기절시키는 일회용 아이템입니다.
/// 실행 순서(호스트): PlayerInventory.ApplyUseItem → Execute가 준비(Phase.Ready) 시작
/// → PlayerInventory.ApplyReleaseItem → RequestRelease가 뗀 것을 기록
/// → FixedUpdateNetwork에서 최소 준비 시간(ReadySeconds)이 지나면 던지는 동작(Phase.Releasing)으로 넘기고,
///   ReleaseDelay 뒤 Throw가 PlayerInventory.TryDropCarrySlot으로 던지고 퓨즈 시작·줍기 잠금
///   (준비 중 슬롯 전환·가방 열기·붙잡힘·사망이면 던지지 않고 준비만 취소)
/// → FixedUpdateNetwork에서 퓨즈가 끝나면 Detonate가 주변 몬스터(IMonsterStunnable)를 기절시키고 폭발을 기록
/// → DespawnTimer가 끝나면 오브젝트를 없앰.
/// 준비·던지는 동작은 PlayerAnimatorController가 Phase를 읽어 재생합니다.
/// 각 클라이언트는 Render에서 던짐 기록(IsArmed)을 보고 흰 궤적(throwTrail)을 켜고,
/// 폭발 기록(IsDetonated)을 보고 궤적을 끄고 모형을 숨기고, FlashbangBurstLight로 실제 빛을 한 번 번쩍이고,
/// FlashbangPhosphorusBurst로 백린 불똥 파티클을 터뜨리고,
/// DetonationPresented를 발행해 각 플레이어의 PlayerEyelids가 눈을 감을지, 로컬 플레이어의 FlashbangDeafness가 먹먹함을 줄지 판정하게 하고,
/// FlashbangFlashView로 하얀 화면을 판정·재생합니다.
/// 수치는 FlashbangItemDefinition이 정합니다. 소리(던지기·튕김·폭발)는 feedbackPrefab(FlashbangFeedback)이 재생합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class FlashbangItem : InventoryItem, IPrimaryItemAction
{
    // 몬스터와 플레이어가 함께 쓰는 Character 레이어입니다. 플레이어는 IMonsterStunnable이 없어 걸러집니다.
    private const int CharacterLayerMask = 1 << 8;

    // 폭발 지점을 바닥에서 조금 띄워, 기절·눈부심 시야 검사가 바닥 콜라이더에 바로 막히지 않게 합니다.
    private const float DetonationLift = 0.1f;

    // 한 번의 폭발에서 겹침 검사로 받을 콜라이더 수입니다. 몬스터 한 마리가 콜라이더를 여러 개 가질 수 있어 넉넉히 둡니다.
    private const int OverlapBufferSize = 32;

    [Header("섬광탄 연결")]
    [Tooltip("[섬광탄 눈부심] FlashbangItem.Render가 폭발을 보면 Play를 부르는 하얀 화면 연출입니다(Viewmodel 레이어 자식 'Flash Flare'). 비워 두면 자식에서 찾습니다.")]
    [SerializeField] private FlashbangFlashView flashView;

    [Tooltip("[섬광탄 섬광] FlashbangItem.Render가 폭발을 보면 Play를 부르는 실제 점광원 섬광입니다(자식 'Burst Light'). 근처의 모든 플레이어에게 보입니다. 비워 두면 자식에서 찾습니다.")]
    [SerializeField] private FlashbangBurstLight burstLight;

    [Tooltip("[섬광탄 궤적] FlashbangItem.Render가 던짐을 보면 켜고 폭발을 보면 끄는 흰 빛줄기입니다(TransparentFX 레이어 자식 'Throw Trail'). 비워 두면 자식에서 찾습니다.")]
    [SerializeField] private TrailRenderer throwTrail;

    [Tooltip("[섬광탄 백린 파티클] FlashbangItem.Render가 폭발을 보면 Play를 부르는 백린 파티클(자식 'Phosphorus Burst')입니다. 근처의 모든 플레이어에게 보입니다. 비워 두면 자식에서 찾고, 없으면 파티클 없이 터집니다.")]
    [SerializeField] private FlashbangPhosphorusBurst phosphorusBurst;

    /// <summary>
    /// 손에 든 섬광탄을 던지기까지의 단계입니다. 값은 Animator 파라미터 throwPhase(0 없음, 1 준비, 2 던지는 중)와 같습니다.
    /// </summary>
    public enum ThrowPhase : byte
    {
        Idle,
        Ready,
        Releasing,
    }

    /// <summary>준비자세 중인지, 던지는 동작 중인지 나타냅니다. PlayerAnimatorController가 들고 있는 동안 읽습니다.</summary>
    [Networked] public ThrowPhase Phase { get; private set; }

    // Ready에서는 최소 준비 시간, Releasing에서는 손을 떠날 때까지의 시간입니다. 호스트만 확인합니다.
    [Networked] private TickTimer PhaseTimer { get; set; }

    // 준비 중에 좌클릭을 뗐는지 나타냅니다. 최소 준비 시간이 지나면 던지는 동작으로 넘어갑니다.
    [Networked] private NetworkBool IsReleaseRequested { get; set; }

    /// <summary>던져져 퓨즈가 타는 중인지 나타냅니다. 다시 던지거나 줍지 못하게 막는 데 씁니다.</summary>
    [Networked] public NetworkBool IsArmed { get; private set; }

    /// <summary>터졌는지 나타냅니다. 각 클라이언트가 이 값의 변화를 보고 모형을 숨기고 하얀 화면을 판정합니다.</summary>
    [Networked] public NetworkBool IsDetonated { get; private set; }

    /// <summary>터진 지점입니다. 터진 뒤 오브젝트가 굴러가도 하얀 화면 판정은 이 위치로 합니다.</summary>
    [Networked] public Vector3 DetonationPosition { get; private set; }

    // 던진 순간부터 폭발까지의 시간입니다. 호스트만 확인합니다.
    [Networked] private TickTimer FuseTimer { get; set; }

    // 폭발 후 오브젝트를 없앨 때까지의 시간입니다. 호스트만 확인합니다.
    [Networked] private TickTimer DespawnTimer { get; set; }

    /// <summary>
    /// 이 클라이언트가 폭발을 처음 볼 때 (폭발 지점, 섬광탄 정의)를 한 번 알립니다. 늦게 들어온 플레이어에게는 발행하지 않습니다.
    /// 구독자: PlayerEyelids(폭발을 본 캐릭터가 눈을 감음), FlashbangDeafness(가까운 로컬 플레이어에게 먹먹함).
    /// </summary>
    public static event System.Action<Vector3, FlashbangItemDefinition> DetonationPresented;

    private static readonly Collider[] overlapBuffer = new Collider[OverlapBufferSize];
    private static readonly HashSet<IMonsterStunnable> stunnedThisDetonation = new();

    // 폭발 후 숨길 모형 렌더러입니다. InventoryItemVisual이 매 프레임 켜므로 그 뒤(LateUpdate)에 끕니다.
    private Renderer[] modelRenderers = System.Array.Empty<Renderer>();

    // 이 클라이언트에서 하얀 화면 판정을 이미 했는지 나타냅니다. 폭발 뒤 들어온 플레이어는 판정하지 않습니다.
    private bool hasPresentedDetonation;

    // 이 클라이언트에서 던지는 소리를 이미 재생했는지 나타냅니다. 던진 뒤 들어온 플레이어는 재생하지 않습니다.
    private bool hasPresentedThrow;

    private FlashbangItemDefinition FlashbangDefinition => Definition as FlashbangItemDefinition;

    private void Awake()
    {
        EnsureReferences();
    }

    public override void Spawned()
    {
        base.Spawned();
        EnsureReferences();

        // 이미 터진 뒤에 스폰을 받은 경우(늦게 들어온 플레이어)는 지난 폭발의 하얀 화면을 재생하지 않습니다.
        hasPresentedDetonation = IsDetonated;
        hasPresentedThrow = IsArmed || IsDetonated;
    }

    public override void FixedUpdateNetwork()
    {
        base.FixedUpdateNetwork();
        if (!HasStateAuthority)
        {
            return;
        }

        if (IsDetonated)
        {
            if (DespawnTimer.ExpiredOrNotRunning(Runner))
            {
                Runner.Despawn(Object);
            }

            return;
        }

        if (IsArmed && FuseTimer.Expired(Runner))
        {
            Detonate();
        }

        UpdateThrow();
    }

    /// <summary>
    /// 던져지면 던지는 소리를, 폭발이 기록되면 폭발음·섬광·하얀 화면을 이 클라이언트에서 한 번씩 재생합니다.
    /// 바닥에 튕기는 소리는 다른 아이템처럼 InventoryItem의 낙하 충돌 연출(ItemLand)이 냅니다.
    /// </summary>
    public override void Render()
    {
        base.Render();

        if (IsArmed && !hasPresentedThrow)
        {
            hasPresentedThrow = true;
            PlayItemFeedback(FeedbackCueId.FlashbangThrow, transform.position);

            // 손 소켓에서 놓는 위치로 옮겨진 선이 남지 않도록 지운 뒤 그리기 시작합니다.
            if (throwTrail != null)
            {
                throwTrail.Clear();
                throwTrail.emitting = true;
            }
        }

        if (!IsDetonated || hasPresentedDetonation)
        {
            return;
        }

        hasPresentedDetonation = true;
        PlayItemFeedback(FeedbackCueId.FlashbangExplode, DetonationPosition);

        // 남은 선은 TrailRenderer 시간 안에 스스로 사라집니다.
        if (throwTrail != null)
        {
            throwTrail.emitting = false;
        }

        // 보고 있었는지와 관계없이 터진 자리에서 실제 빛이 한 번 번쩍입니다.
        if (burstLight != null)
        {
            burstLight.Play(DetonationPosition);
        }

        // 터진 자리에서 백린 불똥이 튀어 떨어지는 파티클도 보고 있었는지와 관계없이 재생합니다.
        if (phosphorusBurst != null)
        {
            phosphorusBurst.Play(DetonationPosition);
        }

        FlashbangItemDefinition settings = FlashbangDefinition;
        if (settings == null)
        {
            return;
        }

        DetonationPresented?.Invoke(DetonationPosition, settings);
        if (flashView != null)
        {
            flashView.Play(DetonationPosition, settings);
        }
    }

    protected override void LateUpdate()
    {
        base.LateUpdate();

        // 터진 섬광탄은 사라지기 전까지 남아 있는 동안 보이지 않게 합니다.
        if (!IsNetworkReady || !IsDetonated)
        {
            return;
        }

        foreach (Renderer modelRenderer in modelRenderers)
        {
            if (modelRenderer != null)
            {
                modelRenderer.enabled = false;
            }
        }
    }

    public bool CanExecute(ItemActionContext context)
    {
        return HasStateAuthority &&
               Phase == ThrowPhase.Idle &&
               !IsArmed &&
               !IsDetonated &&
               context.UserObject != null &&
               context.ActiveItemObject == Object &&
               Location == ItemLocation.Carry &&
               ContainerObject == context.UserObject;
    }

    /// <summary>
    /// 좌클릭을 누르면 준비자세를 시작합니다. 실제로 던지는 것은 좌클릭을 뗀 뒤 FixedUpdateNetwork가 합니다.
    /// </summary>
    public void Execute(ItemActionContext context)
    {
        if (!CanExecute(context))
        {
            return;
        }

        FlashbangItemDefinition settings = FlashbangDefinition;
        if (settings == null)
        {
            Debug.LogWarning($"{nameof(FlashbangItem)}: 섬광탄 정의를 찾지 못해 던지지 않습니다.", this);
            return;
        }

        Phase = ThrowPhase.Ready;
        PhaseTimer = TickTimer.CreateFromSeconds(Runner, settings.ReadySeconds);
        IsReleaseRequested = false;
    }

    /// <summary>
    /// 좌클릭을 뗐음을 기록합니다. 준비자세 중이 아니면 무시합니다.
    /// </summary>
    public void RequestRelease()
    {
        if (HasStateAuthority && Phase == ThrowPhase.Ready)
        {
            IsReleaseRequested = true;
        }
    }

    /// <summary>
    /// 호스트에서 준비자세를 진행합니다. 들고 있지 못하게 되면 던지지 않고 취소하고,
    /// 뗀 뒤 최소 준비 시간이 지나면 던지는 동작으로 넘기고, 손이 앞으로 뻗는 시점에 던집니다.
    /// </summary>
    private void UpdateThrow()
    {
        if (Phase == ThrowPhase.Idle)
        {
            return;
        }

        if (!TryGetUsingHolder(out PlayerInventory inventory))
        {
            ResetThrow();
            return;
        }

        if (!PhaseTimer.Expired(Runner))
        {
            return;
        }

        if (Phase == ThrowPhase.Ready)
        {
            if (IsReleaseRequested)
            {
                Phase = ThrowPhase.Releasing;
                PhaseTimer = TickTimer.CreateFromSeconds(Runner, FlashbangDefinition.ReleaseDelay);
            }

            return;
        }

        ResetThrow();
        Throw(inventory);
    }

    private void ResetThrow()
    {
        Phase = ThrowPhase.Idle;
        PhaseTimer = default;
        IsReleaseRequested = false;
    }

    /// <summary>
    /// 들고 있는 섬광탄을 바라보는 쪽으로 던지고 퓨즈를 켭니다. 날아가는 동안과 터질 때까지는 아무도 줍지 못합니다.
    /// </summary>
    private void Throw(PlayerInventory inventory)
    {
        FlashbangItemDefinition settings = FlashbangDefinition;
        int carrySlotIndex = inventory.ActiveCarrySlotIndex;
        if (carrySlotIndex < 0 || inventory.GetCarryItem(carrySlotIndex) != Object)
        {
            return;
        }

        // 시선 정면(Vector3.forward)으로 던집니다. 던지는 궤적·회전은 InventoryItemDropper의 투척 규칙을 그대로 씁니다.
        if (!inventory.TryDropCarrySlot(carrySlotIndex, Vector3.forward, settings.ThrowSpeed))
        {
            return;
        }

        IsArmed = true;
        FuseTimer = TickTimer.CreateFromSeconds(Runner, settings.FuseSeconds);
        SetPickupLocked(true);
    }

    /// <summary>
    /// 호스트에서 폭발을 처리합니다. 범위 안의 몬스터를 기절시키고 폭발 지점을 기록한 뒤 오브젝트 제거를 예약합니다.
    /// </summary>
    private void Detonate()
    {
        FlashbangItemDefinition settings = FlashbangDefinition;
        Vector3 origin = WorldPosition + Vector3.up * DetonationLift;

        IsArmed = false;
        IsDetonated = true;
        DetonationPosition = origin;
        DespawnTimer = TickTimer.CreateFromSeconds(Runner, settings != null ? settings.DespawnDelay : 0f);

        if (settings != null)
        {
            StunMonstersAround(origin, settings);
        }
    }

    /// <summary>
    /// 폭발 반경 안의 Character 레이어 콜라이더에서 몬스터(IMonsterStunnable)만 골라 한 번씩 기절시킵니다.
    /// requireLineOfSight면 폭발 지점과 몬스터 콜라이더 중심 사이가 벽에 막힌 몬스터는 건너뜁니다.
    /// </summary>
    private void StunMonstersAround(Vector3 origin, FlashbangItemDefinition settings)
    {
        int count = Physics.OverlapSphereNonAlloc(
            origin,
            settings.StunRadius,
            overlapBuffer,
            CharacterLayerMask,
            QueryTriggerInteraction.Collide);

        stunnedThisDetonation.Clear();
        int stunnedCount = 0;
        for (int i = 0; i < count; i++)
        {
            Collider hit = overlapBuffer[i];
            overlapBuffer[i] = null;
            if (hit == null)
            {
                continue;
            }

            IMonsterStunnable monster = hit.GetComponentInParent<IMonsterStunnable>();
            if (monster == null || stunnedThisDetonation.Contains(monster))
            {
                continue;
            }

            if (settings.RequireLineOfSight &&
                Physics.Linecast(origin, hit.bounds.center, settings.OccluderMask, QueryTriggerInteraction.Ignore))
            {
                continue;
            }

            stunnedThisDetonation.Add(monster);
            if (monster.TryApplyStun(settings.StunSeconds))
            {
                stunnedCount++;
            }
        }

        stunnedThisDetonation.Clear();
        Debug.Log($"[Flashbang] 폭발: 몬스터 {stunnedCount}마리 기절 ({settings.StunSeconds:0.##}초, 반경 {settings.StunRadius:0.##}m)", this);
    }

    private void EnsureReferences()
    {
        if (flashView == null)
        {
            flashView = GetComponentInChildren<FlashbangFlashView>(true);
        }

        if (burstLight == null)
        {
            burstLight = GetComponentInChildren<FlashbangBurstLight>(true);
        }

        if (throwTrail == null)
        {
            throwTrail = GetComponentInChildren<TrailRenderer>(true);
        }

        if (phosphorusBurst == null)
        {
            phosphorusBurst = GetComponentInChildren<FlashbangPhosphorusBurst>(true);
        }

        if (modelRenderers.Length == 0)
        {
            modelRenderers = System.Array.FindAll(
                GetComponentsInChildren<Renderer>(true),
                InventoryItemVisual.IsItemModelRenderer);
        }
    }
}
