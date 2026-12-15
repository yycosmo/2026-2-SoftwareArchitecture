using Fusion;
using UnityEngine;

/// <summary>
/// 플레이어가 항상 메고 있는 가방 아이템입니다. 줍거나 내려놓을 수 없고, 창은 Tab으로만 엽니다.
/// 4번으로 앞에 들면 줍는 아이템이 가방에 바로 들어갑니다. 실제 내용물은 같은 오브젝트의 BackpackStorage가 관리합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BackpackStorage))]
public sealed class BackpackItem : InventoryItem
{
    [Tooltip("손에 들었을 때만 보이는 모델입니다. 등에 멘 모델과 뒷부분만 다릅니다.")]
    [SerializeField] private GameObject carryModel;

    [Header("등에 멨을 때")]
    [Tooltip("플레이어의 Backpack Mount에서 이 가방 원점까지의 오프셋입니다. 가방 자신의 축 기준이며 단위는 m입니다.")]
    [SerializeField] private Vector3 backOffset;

    [Tooltip("등에 멨을 때만 보이는 모델입니다.")]
    [SerializeField] private GameObject backModel;

    public BackpackStorage Storage => GetComponent<BackpackStorage>();

    protected override bool IsVisibleWhenEquipped => true;

    // 손에 든 방향은 carryEulerAngles로 따로 맞추므로 앞면을 돌리지 않습니다.
    public override Quaternion CarryFacing => Quaternion.identity;

    protected override bool CanMoveToContainer(
        ItemLocation targetLocation,
        NetworkObject targetContainer)
    {
        return targetLocation == ItemLocation.Equipped &&
               targetContainer != null &&
               targetContainer.TryGetComponent<IPlayerInventoryView>(out _);
    }

    public override void CorrectEquippedTransform(IPlayerInventoryView inventory)
    {
        if (!TryGetOwningPlayer(out IPlayerInventoryView owner) ||
            owner.OwnerObject == null)
        {
            return;
        }

        // 가방 슬롯을 선택하면 등에서 내려 다른 한 손 아이템처럼 오른손에 듭니다.
        bool heldInFront = owner.ActiveHotbarSlot == HotbarSlot.Backpack;
        carryModel.SetActive(heldInFront);
        backModel.SetActive(!heldInFront);
        if (heldInFront)
        {
            CorrectCarryTransform(owner);
            return;
        }

        if (!owner.OwnerObject.TryGetComponent(out IPlayerBackpackView backpack) ||
            !backpack.TryGetEquippedPose(out Vector3 position, out Quaternion rotation))
        {
            return;
        }

        transform.SetPositionAndRotation(position + rotation * backOffset, rotation);
    }
}
