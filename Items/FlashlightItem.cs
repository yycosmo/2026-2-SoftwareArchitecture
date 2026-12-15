using Fusion;
using UnityEngine;

/// <summary>
/// 손전등의 켜짐 상태를 네트워크로 동기화하고 실제 Spot Light에 반영합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public class FlashlightItem :
    InventoryItem,
    IPrimaryItemAction,
    IResettableItemState
{
    [Header("조명 연결")]
    [Tooltip("손전등 전방을 밝힐 자식 Spot Light입니다.")]
    [SerializeField] private Light flashlightLight;

    [Tooltip("공기 중에 보이는 빛줄기입니다. Spot Light와 함께 켜고 끕니다.")]
    [SerializeField] private VLB.VolumetricLightBeamHD volumetricBeam;

    /// <summary>
    /// 모든 클라이언트에 동기화된 손전등의 현재 상태입니다.
    /// </summary>
    [Networked] public NetworkBool IsLit { get; private set; }

    // Render()에서 IsLit이 이전 프레임과 달라졌을 때만 조명을 갱신하기 위한 캐시입니다.
    private bool hasAppliedLitState;
    private bool appliedLitState;
    private bool StartLit =>
        Definition is FlashlightItemDefinition flashlightDefinition &&
        flashlightDefinition.StartLit;
    private float DurabilityDrainPerSecond =>
        Definition is FlashlightItemDefinition flashlightDefinition
            ? flashlightDefinition.DurabilityDrainPerSecond
            : 0f;

    // 켜져 있는 동안 소모할 내구도(배터리)입니다. 프리팹에 없으면 무제한으로 동작합니다.
    private ItemDurability durability;

    // 빛이 시선 쪽을 비추도록 앞면을 돌리지 않고 손 회전을 그대로 씁니다.
    public override Quaternion CarryFacing => Quaternion.identity;

    private void Awake()
    {
        EnsureLightReference();
        ApplyLightState(StartLit);
    }

    public override void Spawned()
    {
        base.Spawned();
        EnsureLightReference();

        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            IsLit = StartLit;
        }

        ApplyLightState(IsLit);
        appliedLitState = IsLit;
        hasAppliedLitState = true;

        // 고갈 이벤트는 호스트에서만 발생하므로 소등도 호스트에서 처리되어 복제됩니다.
        durability = GetComponent<ItemDurability>();
        if (durability != null)
        {
            durability.Depleted -= HandleDurabilityDepleted;
            durability.Depleted += HandleDurabilityDepleted;
        }
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        base.Despawned(runner, hasState);

        if (durability != null)
        {
            durability.Depleted -= HandleDurabilityDepleted;
        }
    }

    public override void FixedUpdateNetwork()
    {
        base.FixedUpdateNetwork();

        // 핫바 전환과 차량 탑승 시 손전등이 꺼지므로, 켜져 있는 동안은 손에 들고 사용 중인 상태입니다.
        if (!HasStateAuthority || !IsLit || durability == null)
        {
            return;
        }

        durability.TryConsume(DurabilityDrainPerSecond * Runner.DeltaTime);
    }

    /// <summary>
    /// IsLit이 이전에 반영한 값과 달라졌을 때만 조명 상태를 갱신합니다.
    /// </summary>
    public override void Render()
    {
        base.Render();

        if (hasAppliedLitState && appliedLitState == IsLit)
        {
            return;
        }

        appliedLitState = IsLit;
        hasAppliedLitState = true;
        ApplyLightState(IsLit);
    }

    public bool CanExecute(ItemActionContext context)
    {
        return HasStateAuthority &&
               context.UserObject != null &&
               context.ActiveItemObject == Object &&
               Location == ItemLocation.Carry &&
               ContainerObject == context.UserObject;
    }

    public void Execute(ItemActionContext context)
    {
        if (CanExecute(context))
        {
            SetLit(!GetCurrentLitState());
        }
    }

    public void ResetItemStateForSceneTransition()
    {
        // 켜짐 상태만 초기화합니다. 내구도는 씬 전환 스냅샷으로 유지됩니다.
        SetLit(false);
    }

    /// <summary>
    /// 배터리를 모두 소모하면 손전등을 끕니다. 다시 켜는 것은 PlayerInventory의 사용 차단이 막습니다.
    /// </summary>
    private void HandleDurabilityDepleted()
    {
        SetLit(false);
    }

    /// <summary>
    /// State Authority에서 손전등을 지정한 상태로 변경합니다.
    /// </summary>
    /// <param name="lit">켜려면 true, 끄려면 false입니다.</param>
    public void SetLit(bool lit)
    {
        if (Object == null || Runner == null)
        {
            ApplyLightState(lit);
            return;
        }

        if (!HasStateAuthority)
        {
            return;
        }

        ApplyNetworkState(lit);
    }

    protected override void OnLocationChanged(
        ItemLocation previousLocation,
        ItemLocation currentLocation,
        NetworkObject previousContainer,
        NetworkObject currentContainer,
        Vector3 previousWorldPosition)
    {
        base.OnLocationChanged(
            previousLocation,
            currentLocation,
            previousContainer,
            currentContainer,
            previousWorldPosition);

        if (previousLocation == ItemLocation.World &&
            currentLocation == ItemLocation.Carry)
        {
            SetLit(false);
        }
    }

    protected override void OnValidate()
    {
        base.OnValidate();
        EnsureLightReference();
    }

    private bool GetCurrentLitState()
    {
        if (Object == null || Runner == null)
        {
            return flashlightLight != null && flashlightLight.enabled;
        }

        return IsLit;
    }

    private void ApplyNetworkState(bool lit)
    {
        IsLit = lit;
        ApplyLightState(lit);
    }

    private void EnsureLightReference()
    {
        if (flashlightLight == null)
        {
            flashlightLight = GetComponentInChildren<Light>(true);
        }
    }

    private void ApplyLightState(bool lit)
    {
        if (flashlightLight != null)
        {
            flashlightLight.enabled = lit;
        }

        if (volumetricBeam != null)
        {
            volumetricBeam.enabled = lit;
        }
    }
}
