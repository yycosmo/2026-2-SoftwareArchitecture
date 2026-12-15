using Fusion;
using UnityEngine;

/// <summary>
/// [음료] 손에 들고 좌클릭하면 잠시 마시고, 다 마시면 마신 플레이어에게 일시 강화를 걸고 빈 캔을 앞으로 던지는 일회용 아이템입니다.
/// 실행 순서(호스트와 입력 권한 클라이언트가 같은 틱에 예측): PlayerInventory.ApplyUseItem → Execute가 PlayerStatus.StartDrinking으로 마시기 시작
/// → PlayerStatus가 마시는 시간(DrinkSeconds)이 지나면 FinishDrinking을 불러 PlayerStatus.ApplyBoost를 걸고,
///   호스트만 빈 캔을 시선 앞쪽으로 던지고 줍기를 잠금
///   (마시는 중 슬롯 전환·가방 열기·내려놓기·붙잡힘·사망이면 PlayerStatus가 마시기만 취소하고 음료는 남김.
///    던질 자리가 없으면 손에서 떼어 바로 없앰)
/// → 빈 캔은 EmptyDespawnSeconds 뒤 오브젝트를 없앰.
/// 각 클라이언트는 Render에서 빈 캔 기록(IsEmpty)을 보고 모형 재질을 emptyMaterial(반투명)로 바꿔, 안 마신 캔과 구분되게 합니다.
/// 마시는 중 상태는 클라이언트가 시뮬레이션하지 않는 이 아이템이 아니라 PlayerStatus.IsDrinking에 있어, 달리기 제한이 예측됩니다.
/// PlayerAnimatorController가 같은 값을 isDrinking 파라미터로 옮겨 마시는 동작(DrinkStart → DrinkLoop → DrinkEnd)을 재생합니다.
/// 마시는 동안 캔은 시작 순간의 자세 그대로 손 소켓에 붙어, 마시는 동작이 손을 기울이는 만큼 입 쪽으로 기웁니다.
/// 캔 따기·꿀꺽 소리는 각 클라이언트의 Render가 같은 값을 보고 feedbackPrefab(EnergyDrinkFeedback)으로 재생하고,
/// 강화음은 마신 본인에게만 PlayerFeedbackAdapter가 재생합니다.
/// 수치는 DrinkItemDefinition이 정합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class DrinkItem : InventoryItem, IPrimaryItemAction
{
    [Header("빈 캔")]
    [Tooltip("[음료] 다 마셔 던진 빈 캔의 모형에 DrinkItem.Render가 바꿔 끼우는 재질입니다. 원래 모형과 같은 텍스처를 반투명하게 그립니다.")]
    [SerializeField] private Material emptyMaterial;

    // 빈 캔이 되면 재질을 바꿀 모형 렌더러입니다.
    private Renderer[] modelRenderers = System.Array.Empty<Renderer>();

    // 이 클라이언트에서 빈 캔 재질로 이미 바꿨는지 나타냅니다.
    private bool hasPresentedEmpty;

    // 이 클라이언트에서 마시기 소리를 재생 중인지 나타냅니다.
    private bool presentedDrinking;

    // 마시는 동안 캔을 붙인 손 소켓과, 마시기 시작 순간 그 소켓 기준으로 기억한 캔 자세입니다. 마시지 않으면 비웁니다.
    private Transform drinkHand;
    private Vector3 drinkHandLocalPosition;
    private Quaternion drinkHandLocalRotation;

    // 다 마셔 바닥에 던져진 빈 캔인지 나타냅니다.
    [Networked] private NetworkBool IsEmpty { get; set; }

    // 빈 캔을 없앨 때까지의 시간입니다. 호스트만 확인합니다.
    [Networked] private TickTimer DespawnTimer { get; set; }

    private DrinkItemDefinition DrinkDefinition => Definition as DrinkItemDefinition;

    public override void Spawned()
    {
        base.Spawned();
        modelRenderers = System.Array.FindAll(
            GetComponentsInChildren<Renderer>(true),
            InventoryItemVisual.IsItemModelRenderer);
    }

    /// <summary>
    /// 빈 캔 기록을 보면 이 클라이언트에서 모형 재질을 빈 캔 재질로 한 번 바꿉니다. 빈 캔이 된 뒤 들어온 플레이어도 바뀐 모습으로 봅니다.
    /// </summary>
    public override void Render()
    {
        base.Render();
        PresentDrinking();
        if (!IsEmpty || hasPresentedEmpty || emptyMaterial == null)
        {
            return;
        }

        hasPresentedEmpty = true;
        foreach (Renderer modelRenderer in modelRenderers)
        {
            modelRenderer.sharedMaterial = emptyMaterial;
        }
    }

    /// <summary>
    /// 이 캔을 든 플레이어가 마시기 시작하면 캔 따기 뒤 꿀꺽을 되풀이하는 소리(DrinkStart)를 재생하고,
    /// 다 마시거나 취소하면 멈춥니다. 마시는 중 상태는 PlayerStatus에 복제되므로 각 클라이언트가 보고 재생합니다.
    /// </summary>
    private void PresentDrinking()
    {
        bool drinking = IsHolderDrinking(out _);
        if (drinking == presentedDrinking)
        {
            return;
        }

        presentedDrinking = drinking;
        if (drinking)
        {
            PlayItemFeedback(FeedbackCueId.DrinkStart, transform.position);
        }
        else
        {
            StopItemFeedback(FeedbackCueId.DrinkStart);
        }
    }

    /// <summary>
    /// 마시는 동안에는 마시기 시작 순간의 캔 자세를 손 소켓 기준으로 고정해, 마시는 동작의 손 회전을 그대로 따르게 합니다.
    /// 마시지 않을 때와 붙인 소켓이 바뀐 순간(1인칭 ↔ 전신 시점)에는 다른 쥐는 아이템처럼 시선이 가리키는 곳을 향하는 자세를 씁니다.
    /// </summary>
    public override void CorrectCarryTransform(IPlayerInventoryView inventory)
    {
        Transform hand = IsHolderDrinking(out PlayerInventory holder)
            ? holder.GetCarrySocket(CarryPose)
            : null;
        if (hand == null || hand != drinkHand)
        {
            base.CorrectCarryTransform(inventory);
            drinkHand = hand;
            if (hand != null)
            {
                // 손 뼈 부모의 모델 스케일이 섞이지 않게 회전만으로 소켓 기준 자세를 구합니다.
                Quaternion toHandLocal = Quaternion.Inverse(hand.rotation);
                drinkHandLocalPosition = toHandLocal * (transform.position - hand.position);
                drinkHandLocalRotation = toHandLocal * transform.rotation;
            }

            return;
        }

        transform.SetPositionAndRotation(
            hand.position + hand.rotation * drinkHandLocalPosition,
            hand.rotation * drinkHandLocalRotation);
    }

    private bool IsHolderDrinking(out PlayerInventory holder)
    {
        return TryGetUsingHolder(out holder) &&
               holder.TryGetComponent(out PlayerStatus status) &&
               status.IsDrinking;
    }

    public override void FixedUpdateNetwork()
    {
        base.FixedUpdateNetwork();
        if (HasStateAuthority &&
            IsEmpty &&
            DespawnTimer.ExpiredOrNotRunning(Runner))
        {
            Runner.Despawn(Object);
        }
    }

    /// <summary>
    /// 들고 있는 플레이어가 계속 마실 수 있는지 반환합니다. 손에서 놓거나 가방을 열거나 붙잡히거나 죽으면 false입니다.
    /// </summary>
    public bool CanKeepDrinking => TryGetUsingHolder(out _);

    /// <summary>
    /// 마시기 시작은 마신 플레이어 상태만 바꾸므로 State Authority를 요구하지 않습니다.
    /// 입력 권한 클라이언트도 같은 틱에 시작해 마시는 동안의 달리기 제한을 호스트와 같게 예측합니다.
    /// </summary>
    public bool CanExecute(ItemActionContext context)
    {
        return context.UserObject != null &&
               context.UserObject.TryGetComponent(out PlayerStatus status) &&
               !status.IsDrinking &&
               context.ActiveItemObject == Object &&
               Location == ItemLocation.Carry &&
               ContainerObject == context.UserObject;
    }

    /// <summary>
    /// 좌클릭하면 마시기를 시작합니다. 마시는 시간이 지나면 PlayerStatus가 FinishDrinking을 부릅니다.
    /// </summary>
    public void Execute(ItemActionContext context)
    {
        if (!CanExecute(context))
        {
            return;
        }

        DrinkItemDefinition settings = DrinkDefinition;
        if (settings == null)
        {
            Debug.LogWarning($"{nameof(DrinkItem)}: 음료 정의를 찾지 못해 마시지 않습니다.", this);
            return;
        }

        context.UserObject.GetComponent<PlayerStatus>().StartDrinking(settings.DrinkSeconds);
    }

    /// <summary>
    /// 다 마신 플레이어에게 강화를 걸고, 호스트는 빈 캔을 시선 앞쪽으로 던집니다. 던진 캔은 아무도 줍지 못하고 정해진 시간 뒤 사라집니다.
    /// 던질 자리가 없으면 손에서 떼어 바로 없애고, 둘 다 못 하면 강화 없이 음료를 손에 남깁니다.
    /// 예측 중인 클라이언트는 던지기 결과를 알 수 없으므로 던진 것으로 보고 강화만 겁니다.
    /// </summary>
    internal void FinishDrinking(PlayerInventory inventory, PlayerStatus status)
    {
        DrinkItemDefinition settings = DrinkDefinition;
        if (settings == null)
        {
            return;
        }

        if (!HasStateAuthority)
        {
            status.ApplyBoost(settings.SpeedMultiplier, settings.StaminaDrainMultiplier, settings.BoostSeconds);
            return;
        }

        // 시선 정면(Vector3.forward)으로 던집니다. 궤적·회전은 InventoryItemDropper의 투척 규칙을 그대로 씁니다.
        bool tossed = inventory.TryDropCarrySlot(inventory.ActiveCarrySlotIndex, Vector3.forward, settings.EmptyTossSpeed);
        if (!tossed && !inventory.TryDetachActiveCarryItemForDespawn(Object))
        {
            return;
        }

        status.ApplyBoost(settings.SpeedMultiplier, settings.StaminaDrainMultiplier, settings.BoostSeconds);

        if (!tossed)
        {
            Runner.Despawn(Object);
            return;
        }

        IsEmpty = true;
        DespawnTimer = TickTimer.CreateFromSeconds(Runner, settings.EmptyDespawnSeconds);
        SetPickupLocked(true);
    }
}
