using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// 방의 한 변이 향하는 방향입니다. 방이 회전하면 이 순서대로 한 칸씩 돌아갑니다.
/// </summary>
public enum MansionSide : byte
{
    North, // +Z
    East,  // +X
    South, // -Z
    West   // -X
}

/// <summary>
/// 저택 내부를 조립하는 방 모듈입니다. 차지하는 칸과 문을 낼 수 있는 자리(슬롯)를 선언하고,
/// 생성기가 정한 연결에 따라 슬롯의 벽을 막힌 벽, 문 구멍 벽, 아치 벽 중 하나로 바꿉니다.
/// 루트는 차지하는 칸의 최소 X·Z 모서리 바닥에 둡니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class MansionRoom : NetworkBehaviour
{
    [Serializable]
    public struct Slot
    {
        [Tooltip("슬롯이 붙은 칸입니다. 방 안의 가로(x)·세로(y) 칸 좌표입니다.")]
        public Vector2Int cell;
        [Tooltip("그 칸에서 슬롯이 향하는 변입니다.")]
        public MansionSide side;
        [Tooltip("이웃 방과 연결되지 않았을 때 켜는 막힌 벽입니다.")]
        public GameObject closedWall;
        [Tooltip("이웃 방과 문으로 연결됐을 때 켜는 문 구멍 벽입니다.")]
        public GameObject openWall;
        [Tooltip("홀의 아치나 이웃 방과 아치로 연결됐을 때 켜는 아치 벽입니다.")]
        public GameObject archWall;
        [Tooltip("이 자리를 아치로 이을 수 있는지입니다. 마주 본 두 자리가 모두 켜져 있을 때만 아치로 잇고 문을 놓지 않습니다.")]
        public bool allowArch;
    }

    [Tooltip("방이 차지하는 가로(x)·세로(y) 칸 수입니다.")]
    [SerializeField] private Vector2Int size = Vector2Int.one;
    [Tooltip("문을 낼 수 있는 자리입니다. 최대 32곳입니다.")]
    [SerializeField] private Slot[] slots = Array.Empty<Slot>();
    [Tooltip("이 방에 스폰할 전용 몬스터입니다. 지정하면 이 방은 매 판 반드시 포함됩니다.")]
    [SerializeField] private NetworkObject monsterPrefab;
    [Tooltip("전용 몬스터가 스폰될 위치와 방향입니다.")]
    [SerializeField] private Transform monsterPoint;
    [Tooltip("무작위로 붙이는 방 가운데 이 방이 뽑히는 비중입니다. 0이면 전용 몬스터가 있거나 의뢰 아이템을 놓는 데 필요할 때만 나옵니다.")]
    [Min(0f)]
    [SerializeField] private float weight = 1f;
    [Tooltip("한 판에 이 방이 나올 수 있는 최대 개수입니다. 0이면 제한이 없습니다. 전용 몬스터가 있는 방은 항상 하나만 나오므로 쓰지 않습니다.")]
    [Min(0)]
    [SerializeField] private int maxCount;

    [Networked] private int OpenMask { get; set; }
    [Networked] private int ArchMask { get; set; }
    [Networked] private int VariantSeed { get; set; }

    private int appliedOpenMask = -1;
    private int appliedArchMask = -1;
    private int appliedVariantSeed;
    private bool hasAppliedVariants;
    private RandomPropVariant[] variants;

    public Vector2Int Size => size;
    public IReadOnlyList<Slot> Slots => slots;
    public bool IsRequired => monsterPrefab != null;
    public NetworkObject MonsterPrefab => monsterPrefab;
    public Transform MonsterPoint => monsterPoint;
    public float Weight => weight;
    public int MaxCount => maxCount;

    /// <summary>
    /// 연결된 슬롯과 그중 아치로 연결된 슬롯을 비트로, 소품 변형을 고를 씨앗을 지정합니다. State Authority만 호출합니다.
    /// </summary>
    public void SetConnections(int openMask, int archMask, int variantSeed)
    {
        OpenMask = openMask;
        ArchMask = archMask;
        VariantSeed = variantSeed;
    }

    public override void Spawned()
    {
        ApplyConnections();
        ApplyVariants();
    }

    public override void Render()
    {
        if (appliedOpenMask != OpenMask || appliedArchMask != ArchMask)
        {
            ApplyConnections();
        }

        if (!hasAppliedVariants || appliedVariantSeed != VariantSeed)
        {
            ApplyVariants();
        }
    }

    /// <summary>생김새만 다른 소품 묶음마다 씨앗으로 하나씩 골라 켭니다.</summary>
    private void ApplyVariants()
    {
        appliedVariantSeed = VariantSeed;
        hasAppliedVariants = true;
        variants ??= GetComponentsInChildren<RandomPropVariant>(true);
        for (int i = 0; i < variants.Length; i++)
        {
            variants[i].Apply(appliedVariantSeed, i);
        }
    }

    private void ApplyConnections()
    {
        appliedOpenMask = OpenMask;
        appliedArchMask = ArchMask;
        for (int i = 0; i < slots.Length; i++)
        {
            bool isOpen = (appliedOpenMask & (1 << i)) != 0;
            bool isArch = (appliedArchMask & (1 << i)) != 0;
            slots[i].closedWall.SetActive(!isOpen);
            slots[i].openWall.SetActive(isOpen && !isArch);
            slots[i].archWall.SetActive(isOpen && isArch);
        }
    }

    /// <summary>
    /// 문 자리 앞에 가구를 두면 안 되는 영역입니다. 방 루트를 기준으로 한 로컬 좌표이고 단위는 미터(m)입니다.
    /// 문 구멍이 폭 1.5m, 아치가 폭 3.5m이고, 문짝이 방 안쪽으로 열릴 자리로 깊이 1.2m를 둡니다.
    /// </summary>
    public static Bounds GetSlotClearance(Slot slot)
    {
        const float wallInset = 0.15f;
        const float depth = 1.2f;
        const float height = 2.86f;
        float width = slot.allowArch ? 3.5f : 1.5f;

        Vector3 edgeCenter = new(
            (slot.cell.x + 0.5f) * MansionLayout.CellSize,
            0f,
            (slot.cell.y + 0.5f) * MansionLayout.CellSize);
        Vector3Int direction = MansionLayout.Direction(slot.side);
        Vector3 outward = new(direction.x, 0f, direction.z);
        edgeCenter += outward * (MansionLayout.CellSize * 0.5f);

        Vector3 center = edgeCenter - outward * (wallInset + depth * 0.5f) + Vector3.up * (height * 0.5f);
        bool isAlongX = slot.side == MansionSide.North || slot.side == MansionSide.South;
        Vector3 size = isAlongX ? new Vector3(width, height, depth) : new Vector3(depth, height, width);
        return new Bounds(center, size);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.matrix = transform.localToWorldMatrix;

        // 방이 차지하는 칸입니다.
        Gizmos.color = new Color(0.4f, 0.8f, 1f, 1f);
        for (int x = 0; x < size.x; x++)
        {
            for (int y = 0; y < size.y; y++)
            {
                Vector3 cellCenter = new(
                    (x + 0.5f) * MansionLayout.CellSize,
                    0f,
                    (y + 0.5f) * MansionLayout.CellSize);
                Gizmos.DrawWireCube(
                    cellCenter,
                    new Vector3(MansionLayout.CellSize, 0f, MansionLayout.CellSize));
            }
        }

        // 문 자리 앞의 가구 금지 영역입니다. 아치를 허용한 자리는 넓습니다.
        for (int i = 0; i < slots.Length; i++)
        {
            Bounds clearance = GetSlotClearance(slots[i]);
            Gizmos.color = slots[i].allowArch ? Color.cyan : Color.yellow;
            Gizmos.DrawWireCube(clearance.center, clearance.size);
        }
    }
}
