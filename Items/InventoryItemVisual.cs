using Fusion;
using UnityEngine;

public class InventoryItemVisual : NetworkBehaviour
{
    // Unity 기본 레이어 TransparentFX입니다. 볼류메트릭 빔·먼지처럼 아이템에 딸린 효과 렌더러가 놓입니다.
    private const int EffectLayer = 1;

    private Renderer[] cachedRenderers;
    // 손에 들 때 뷰모델 레이어로 바꿨다가 놓을 때 되돌릴 원래 레이어입니다.
    private int[] cachedRendererLayers;

    InventoryItem inventoryItem;

    public override void Spawned()
    {
        inventoryItem = GetComponent<InventoryItem>();
    }

    /// <summary>
    /// 손에 들려 활성화된 상태인 동안 매 틱 위치/회전을 다시 맞춰서,
    /// 장착 시점 이후에도 소지자의 조준(카메라 방향)을 계속 따라가게 합니다.
    /// </summary>
    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority ||
            inventoryItem == null ||
            inventoryItem.Location != ItemLocation.Carry ||
            inventoryItem.ContainerObject == null ||
            !inventoryItem.ContainerObject.TryGetComponent(out IPlayerInventoryView inventory) ||
            !inventory.IsActiveCarryItem(Object))
        {
            return;
        }

        inventoryItem.CorrectCarryTransform(inventory);
    }

    public void ApplyLocationVisual(ItemLocation location, NetworkObject containerObject, WorldItemPhysics worldItemPhysics)
    {
        switch (location)
        {
            case ItemLocation.World:
                SetRenderersVisible(true);
                worldItemPhysics?.SetWorldPresentation(true);
                break;

            case ItemLocation.Carry:
                if (containerObject != null &&
                    containerObject.TryGetComponent(out IPlayerInventoryView inventory))
                {
                    inventoryItem?.CorrectCarryTransform(inventory);
                    SetRenderersVisible(
                        inventory.IsItemPresentationVisible &&
                        inventory.IsActiveCarryItem(Object),
                        inventory.HeldItemLayer);
                    worldItemPhysics?.SetWorldPresentation(false);
                }
                else if (containerObject != null &&
                         containerObject.TryGetComponent(out IItemHolder holder))
                {
                    // 몬스터 손처럼 1인칭 화면이 없는 소지자는 손 본을 따라 원래 레이어로 그립니다.
                    if (holder.TryGetHeldItemPose(out Vector3 heldPosition, out Quaternion heldRotation))
                    {
                        transform.SetPositionAndRotation(heldPosition, heldRotation);
                    }

                    SetRenderersVisible(true);
                    worldItemPhysics?.SetWorldPresentation(false);
                }
                else
                {
                    SetRenderersVisible(false);
                    worldItemPhysics?.SetWorldPresentation(false);
                }
                break;

            case ItemLocation.Equipped:
                if (containerObject != null &&
                    containerObject.TryGetComponent(out IPlayerInventoryView equippedInventory))
                {
                    inventoryItem?.CorrectEquippedTransform(equippedInventory);
                    // 앞에 든 가방만 손 아이템과 함께 뷰모델로 그리고, 등에 멘 가방은 월드에 남겨 그림자를 유지합니다.
                    bool heldInFront =
                        equippedInventory.ActiveHotbarSlot == HotbarSlot.Backpack;
                    SetRenderersVisible(
                        equippedInventory.IsItemPresentationVisible &&
                        TryGetComponent(out BackpackItem _),
                        heldInFront ? equippedInventory.HeldItemLayer : -1);
                }
                else
                {
                    SetRenderersVisible(false);
                }

                worldItemPhysics?.SetWorldPresentation(false);
                break;

            case ItemLocation.Backpack:
                SetRenderersVisible(false);
                worldItemPhysics?.SetWorldPresentation(false);
                break;
        }
    }

    /// <summary>
    /// 양손 아이템이면 든 사람의 오른손 소켓을 기준으로 한 휴대 Pose로 맞춥니다.
    /// </summary>
    public bool TryCorrectTwoHandedCarryTransform(IPlayerInventoryView inventory)
    {
        if (!TryGetComponent(out TwoHandedItem twoHanded) ||
            inventory == null ||
            !inventory.TryGetCarryPose(
                ItemCarryPose.TwoHanded,
                out Vector3 socketPosition,
                out Quaternion socketRotation))
        {
            return false;
        }

        twoHanded.ResolveCarryPose(
            socketPosition,
            socketRotation,
            out Vector3 carryPosition,
            out Quaternion carryRotation);
        transform.SetPositionAndRotation(carryPosition, carryRotation);
        return true;
    }

    /// <summary>
    /// 아이템 모델을 그리는 렌더러인지 반환합니다. 효과 레이어의 렌더러는 손전등 빛줄기처럼 광원이 관리하므로
    /// 표시 전환·뷰모델 레이어·줍기 외곽선·판매 연출 대상에서 뺍니다.
    /// </summary>
    public static bool IsItemModelRenderer(Renderer itemRenderer)
    {
        return itemRenderer.gameObject.layer != EffectLayer;
    }

    /// <summary>
    /// LODGroup의 낮은 단계(LOD1 이상)에만 들어 있는 렌더러인지 반환합니다. 렌더러만 복사한 사본에는 LODGroup이 없어
    /// 모든 단계가 겹쳐 그려지므로, 사본을 만들 때 이 렌더러는 뺍니다.
    /// </summary>
    public static bool IsLowerLodRenderer(Renderer itemRenderer)
    {
        LODGroup group = itemRenderer.GetComponentInParent<LODGroup>(true);
        if (group == null)
        {
            return false;
        }

        LOD[] lods = group.GetLODs();
        if (lods.Length == 0 || System.Array.IndexOf(lods[0].renderers, itemRenderer) >= 0)
        {
            return false;
        }

        for (int i = 1; i < lods.Length; i++)
        {
            if (System.Array.IndexOf(lods[i].renderers, itemRenderer) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 아이템 모델을 렌더러만 담은 사본으로 parent 아래에 만듭니다. 사본 루트가 이 아이템 원점에 해당하며 원래 크기입니다.
    /// 원본의 콜라이더·물리·네트워크는 담지 않으므로 사본을 옮겨도 원본은 그대로입니다. 효과 레이어 렌더러와 줍기 외곽선은 뺍니다.
    /// </summary>
    public Transform CreateModelCopy(Transform parent)
    {
        Transform copyRoot = new GameObject(name).transform;
        copyRoot.SetParent(parent, false);
        copyRoot.localScale = transform.lossyScale;

        TryGetComponent(out PickupTargetOutline outline);
        foreach (MeshRenderer source in GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!IsItemModelRenderer(source) ||
                IsLowerLodRenderer(source) ||
                (outline != null && outline.IsOutlineVisual(source.transform)) ||
                !source.TryGetComponent(out MeshFilter filter) ||
                filter.sharedMesh == null)
            {
                continue;
            }

            Matrix4x4 localPose = transform.worldToLocalMatrix * source.transform.localToWorldMatrix;
            Transform copy = new GameObject(source.name).transform;
            copy.SetParent(copyRoot, false);
            copy.SetLocalPositionAndRotation(localPose.GetPosition(), localPose.rotation);
            copy.localScale = localPose.lossyScale;
            copy.gameObject.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            MeshRenderer copyRenderer = copy.gameObject.AddComponent<MeshRenderer>();
            copyRenderer.sharedMaterials = source.sharedMaterials;
            copyRenderer.shadowCastingMode = source.shadowCastingMode;
        }

        return copyRoot;
    }

    /// <param name="layer">렌더러 오브젝트에 줄 레이어입니다. 음수면 원래 레이어로 되돌립니다.</param>
    private void SetRenderersVisible(bool visible, int layer = -1)
    {
        if (cachedRenderers == null)
        {
            cachedRenderers = System.Array.FindAll(
                GetComponentsInChildren<Renderer>(true),
                IsItemModelRenderer);
            cachedRendererLayers = new int[cachedRenderers.Length];
            for (int i = 0; i < cachedRenderers.Length; i++)
            {
                cachedRendererLayers[i] = cachedRenderers[i].gameObject.layer;
            }
        }

        for (int i = 0; i < cachedRenderers.Length; i++)
        {
            Renderer itemRenderer = cachedRenderers[i];
            if (itemRenderer == null)
            {
                continue;
            }

            itemRenderer.enabled = visible;
            itemRenderer.gameObject.layer = layer >= 0
                ? layer
                : cachedRendererLayers[i];
        }
    }
}
