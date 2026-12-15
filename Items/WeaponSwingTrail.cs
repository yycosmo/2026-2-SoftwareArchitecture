using Fusion;
using UnityEngine;

/// <summary>
/// 무기를 든 플레이어의 타격 창이 열려 있는 동안 휘두름 잔상을 그립니다.
/// 타격 창은 몸 Animator의 애니메이션 이벤트로 모든 클라이언트에서 열리므로 네트워크 상태를 추가하지 않습니다.
/// 잔상 렌더러는 이펙트 레이어(TransparentFX)에 두어 InventoryItemVisual의 모델 표시·레이어 전환 대상에서 빠지므로,
/// 지금 손에 든 무기인지는 여기서 직접 확인합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(WeaponItem))]
public sealed class WeaponSwingTrail : MonoBehaviour
{
    [Tooltip("휘두르는 동안에만 궤적을 남길 잔상입니다. 무기 날 끝에 둡니다.")]
    [SerializeField] private TrailRenderer trail;

    private WeaponItem weapon;
    private NetworkObject holderObject;
    private PlayerCombat holderCombat;
    private PlayerInventory holderInventory;

    public TrailRenderer Trail => trail;

    private void Awake()
    {
        weapon = GetComponent<WeaponItem>();
        trail.emitting = false;
    }

    // 무기는 InventoryItem.LateUpdate에서 손 소켓으로 옮겨지고, TrailRenderer는 그 뒤의 위치로 궤적을 갱신합니다.
    private void LateUpdate()
    {
        NetworkObject holder =
            weapon.IsNetworkReady && weapon.Location == ItemLocation.Carry
                ? weapon.ContainerObject
                : null;
        if (holder != holderObject)
        {
            holderObject = holder;
            holderCombat = holder != null ? holder.GetComponent<PlayerCombat>() : null;
            holderInventory = holder != null ? holder.GetComponent<PlayerInventory>() : null;
        }

        trail.emitting = holderCombat != null &&
                         holderInventory != null &&
                         holderCombat.IsHitWindowOpen &&
                         holderInventory.IsActiveCarryItem(weapon.Object);
    }
}
