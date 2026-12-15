using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 가방에 든 아이템을 가방 안에 쌓인 모습으로 보여 줍니다. 진짜 아이템은 가방에 든 동안 숨겨진 채 그대로 두고,
/// Contents Anchor 아래에 렌더러만 담은 사본을 BackpackContentsPacker가 계산한 자리에 둡니다.
/// 사본은 가방 모델 렌더러의 켜짐·레이어·그림자만 여부를 그대로 따르고, 가방 자식이라 가방과 함께 움직입니다.
/// 자리는 네트워크로 보내지 않고 기기마다 계산하므로 쌓인 모양이 기기마다 조금 다를 수 있습니다.
/// </summary>
// 가방 표시(InventoryItemVisual)와 1인칭 가방 숨김(PlayerFirstPersonPresentation)이 이번 프레임 값을 정한 뒤에 따라갑니다.
[DefaultExecutionOrder(100)]
[DisallowMultipleComponent]
[RequireComponent(typeof(BackpackStorage))]
public sealed class BackpackContentsView : MonoBehaviour
{
    [Tooltip("가방 입구 중심 바로 아래 바닥입니다. +Y가 입구 방향이며, 아이템 사본은 이 아래에 놓여 가방과 함께 움직입니다.")]
    [SerializeField] private Transform contentsAnchor;

    [Tooltip("아이템 사본이 켜짐·레이어·그림자만 여부를 따라갈 가방 모델 렌더러입니다.")]
    [SerializeField] private Renderer lookSource;

    [Header("가방 안쪽 모양")]
    [Tooltip("가방 안쪽을 감싸는 벽 박스입니다. Contents Anchor 기준이며, 이 오브젝트를 선택하면 Scene 뷰에 선으로 보입니다.")]
    [SerializeField] private BackpackContentsWall[] walls;

    [Tooltip("위에서 본 입구의 가로(X)·깊이(Z)입니다. 새 아이템은 이 안에서 떨어뜨립니다. 단위는 m입니다.")]
    [SerializeField] private Vector2 openingSize = new(0.26f, 0.24f);

    [Tooltip("입구 높이입니다. 중심이 이보다 위에 놓이는 아이템은 가방 밖에 얹힌 것으로 보고 다른 방향이나 더 작은 크기로 넣습니다. 단위는 m입니다.")]
    [SerializeField, Min(0f)] private float rimHeight = 0.45f;

    [Tooltip("긴 아이템이 입구 위로 튀어나와도 되는 높이입니다. 입구 높이에 이만큼 더한 길이까지는 세워서 줄이지 않고 넣습니다. 단위는 m입니다.")]
    [SerializeField, Min(0f)] private float maxProtrusion = 0.25f;

    private sealed class ItemCopy
    {
        public Transform Root;
        public MeshRenderer[] Renderers;
        // 사본마다 원본에서 가져온 그림자 설정입니다. 가방이 그림자만 남길 때가 아니면 이 값으로 그립니다.
        public ShadowCastingMode[] ShadowModes;
    }

    private readonly Dictionary<InventoryItem, BackpackContentsPlacement> placements = new();
    private readonly Dictionary<InventoryItem, ItemCopy> copies = new();
    private readonly List<InventoryItem> contents = new(BackpackStorage.Capacity);
    private readonly List<InventoryItem> removedItems = new(BackpackStorage.Capacity);
    private BackpackStorage storage;
    private BackpackContentsPacker packer;
    private bool needsRepack;
    private bool hasAppliedLook;
    private bool appliedVisible;
    private int appliedLayer;
    private bool appliedShadowsOnly;

    private void Awake()
    {
        storage = GetComponent<BackpackStorage>();
        packer = new BackpackContentsPacker(walls, openingSize, rimHeight, maxProtrusion);
        storage.SnapshotChanged += OnSnapshotChanged;
    }

    private void OnDestroy()
    {
        storage.SnapshotChanged -= OnSnapshotChanged;
    }

    private void OnSnapshotChanged(BackpackStorage changedStorage)
    {
        needsRepack = true;
    }

    private void LateUpdate()
    {
        if (needsRepack)
        {
            TryRepack();
        }

        ApplyLook();
    }

    private void TryRepack()
    {
        if (storage.Object == null || !storage.Object.IsValid)
        {
            return;
        }

        contents.Clear();
        for (int index = 0; index < BackpackStorage.Capacity; index++)
        {
            NetworkObject itemObject = storage.GetItem(index);
            if (itemObject == null)
            {
                continue;
            }

            // 늦게 들어온 기기에서는 가방이 아이템보다 먼저 준비될 수 있으므로, 아이템이 준비되면 다음 프레임에 다시 넣습니다.
            if (!itemObject.TryGetComponent(out InventoryItem item) || !item.IsNetworkReady)
            {
                return;
            }

            contents.Add(item);
        }

        removedItems.Clear();
        foreach (InventoryItem item in copies.Keys)
        {
            if (!contents.Contains(item))
            {
                removedItems.Add(item);
            }
        }

        foreach (InventoryItem item in removedItems)
        {
            Destroy(copies[item].Root.gameObject);
            copies.Remove(item);
        }

        packer.Pack(contents, placements);
        foreach (InventoryItem item in contents)
        {
            if (!copies.TryGetValue(item, out ItemCopy copy))
            {
                copy = CreateCopy(item);
                copies.Add(item, copy);
            }

            BackpackContentsPlacement placement = placements[item];
            copy.Root.SetLocalPositionAndRotation(placement.Position, placement.Rotation);
            copy.Root.localScale = item.transform.lossyScale * placement.Scale;
        }

        needsRepack = false;
        hasAppliedLook = false;
    }

    private ItemCopy CreateCopy(InventoryItem item)
    {
        Transform root = item.GetComponent<InventoryItemVisual>().CreateModelCopy(contentsAnchor);
        MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(true);
        ShadowCastingMode[] shadowModes = new ShadowCastingMode[renderers.Length];
        for (int i = 0; i < renderers.Length; i++)
        {
            shadowModes[i] = renderers[i].shadowCastingMode;
        }

        return new ItemCopy
        {
            Root = root,
            Renderers = renderers,
            ShadowModes = shadowModes
        };
    }

    /// <summary>
    /// 사본을 가방 모델 렌더러와 같은 표시 상태로 맞춥니다. 4번으로 들면 뷰모델 레이어, 죽거나 차에 타면 숨김,
    /// 1인칭에서 등에 멘 자기 가방이면 그림자만 남습니다. 가방 쪽 값이 바뀌었을 때만 적용합니다.
    /// </summary>
    private void ApplyLook()
    {
        bool visible = lookSource.enabled;
        int layer = lookSource.gameObject.layer;
        bool shadowsOnly = lookSource.shadowCastingMode == ShadowCastingMode.ShadowsOnly;
        if (hasAppliedLook &&
            visible == appliedVisible &&
            layer == appliedLayer &&
            shadowsOnly == appliedShadowsOnly)
        {
            return;
        }

        foreach (ItemCopy copy in copies.Values)
        {
            for (int i = 0; i < copy.Renderers.Length; i++)
            {
                MeshRenderer copyRenderer = copy.Renderers[i];
                copyRenderer.enabled = visible;
                copyRenderer.gameObject.layer = layer;
                copyRenderer.shadowCastingMode = shadowsOnly
                    ? ShadowCastingMode.ShadowsOnly
                    : copy.ShadowModes[i];
            }
        }

        hasAppliedLook = true;
        appliedVisible = visible;
        appliedLayer = layer;
        appliedShadowsOnly = shadowsOnly;
    }

    private void OnDrawGizmosSelected()
    {
        if (contentsAnchor == null)
        {
            return;
        }

        Gizmos.color = Color.cyan;
        if (walls != null)
        {
            foreach (BackpackContentsWall wall in walls)
            {
                Gizmos.matrix = contentsAnchor.localToWorldMatrix *
                                Matrix4x4.TRS(wall.Center, Quaternion.Euler(wall.EulerAngles), Vector3.one);
                Gizmos.DrawWireCube(Vector3.zero, wall.Size);
            }
        }

        Gizmos.color = Color.yellow;
        Gizmos.matrix = contentsAnchor.localToWorldMatrix;
        Gizmos.DrawWireCube(new Vector3(0f, rimHeight, 0f), new Vector3(openingSize.x, 0f, openingSize.y));
    }
}
