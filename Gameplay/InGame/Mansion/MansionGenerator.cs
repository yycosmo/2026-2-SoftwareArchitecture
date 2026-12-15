using System;
using System.Collections.Generic;
using System.Diagnostics;
using Fusion;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using Debug = UnityEngine.Debug;

/// <summary>
/// InGame에 도착하면 Host가 고정된 홀의 문·아치 뒤로 방을 한 번 조립합니다.
/// 배치를 계산해 방과 문을 스폰하고, 몬스터가 다닐 NavMesh를 구운 뒤 전용 방에 몬스터를, 방의 가구에 귀중품과 열쇠를 스폰합니다.
/// 보상을 채울 자리가 있는 막다른 방 하나는 문을 잠근 채로 놓고, 그 방을 좋은 귀중품으로 먼저 채웁니다.
/// Client는 스폰된 방을 복제로 받으므로 따로 계산하지 않습니다.
/// [호스트 승계] 생성 완료 여부와 NavMesh 범위·방 개수를 복제합니다. 승계한 Host는 다시 생성하지 않습니다.
/// Client는 방이 모두 도착하면 같은 범위로 NavMesh를 비동기로 미리 구워 둡니다. 그래서 어느 Client가 Host를 이어받아도
/// 몬스터가 바로 길을 찾고, 미리 굽지 못했을 때만 이어받은 Host가 그 자리에서 굽습니다(약 0.1초).
/// </summary>
[DisallowMultipleComponent]
public sealed class MansionGenerator : NetworkBehaviour
{
    [Serializable]
    private struct Region
    {
        [Tooltip("구역 격자의 기준입니다. 홀 벽의 문면 위에 두고, 로컬 +X가 홀에서 멀어지는 방향, 로컬 +Z가 홀 벽을 따라가는 방향입니다.")]
        public Transform origin;
        [Tooltip("홀의 문이 면한 칸의 Z 번호입니다. 문은 홀에 이미 있으므로 새로 스폰하지 않습니다.")]
        public int[] doorRows;
        [Tooltip("홀의 아치가 면한 칸의 Z 번호입니다.")]
        public int[] archRows;
    }

    private const float RoomHeight = 5.2f;

    [Header("방")]
    [Tooltip("홀의 한쪽 면·한 층마다 하나씩 두는 구역입니다. 구역끼리는 홀을 통해서만 이어집니다.")]
    [SerializeField] private Region[] regions;
    [Tooltip("홀의 문·아치 뒤로 붙여 나갈 방 프리팹입니다.")]
    [SerializeField] private MansionRoom[] roomPrefabs;
    [Tooltip("연결된 두 방 사이에 스폰할 문 프리팹입니다.")]
    [SerializeField] private NetworkObject doorPrefab;
    [Tooltip("아치로 이은 두 방 사이에 스폰할 아치 문틀 프리팹입니다. 문짝이 없어 항상 지나다닐 수 있습니다.")]
    [SerializeField] private NetworkObject archPrefab;

    [Header("배치")]
    [Tooltip("홀 뒤로 생성할 방의 목표 개수의 최소값입니다. 판마다 최소~최대 사이에서 무작위로 정합니다. 홀의 문·아치 수보다 적으면 그 수만큼은 생성합니다.")]
    [Min(1)]
    [SerializeField] private int minRoomCount = 24;
    [Tooltip("홀 뒤로 생성할 방의 목표 개수의 최대값입니다. 최소값보다 작으면 최소값에 맞춥니다.")]
    [Min(1)]
    [SerializeField] private int maxRoomCount = 32;
    [Tooltip("배치가 갖춰야 하는 순환 동선(돌아 나갈 길)의 최소 개수입니다. 못 미치면 다시 계산합니다.")]
    [Min(0)]
    [SerializeField] private int minLoops = 2;
    [Tooltip("목표를 채우는 배치가 나올 때까지 다시 계산하는 횟수의 상한입니다.")]
    [Min(1)]
    [SerializeField] private int maxAttempts = 20;

    [Header("길 찾기")]
    [Tooltip("저택 내부의 NavMesh를 굽는 Surface입니다. 씬에 설정된 범위는 홀을 덮어야 하고, 생성된 방만큼 넓혀서 굽습니다.")]
    [SerializeField] private NavMeshSurface surface;

    [Header("내용물")]
    [Tooltip("생성된 방에 귀중품과 열쇠를 스폰하는 컴포넌트입니다.")]
    [SerializeField] private MansionItemSpawner itemSpawner;

    // Client가 방 도착을 확인하는 간격과, 방이 다 온 뒤 문·아치가 마저 도착하길 기다리는 시간입니다.
    private const float ClientBakeCheckInterval = 0.5f;
    private const float ClientBakeSettleSeconds = 1f;

    // [호스트 승계] 생성을 마쳤는지입니다. 로컬 값이면 새 Host가 방·문·몬스터·아이템을 한 번 더 만듭니다.
    [Networked] private NetworkBool IsGenerated { get; set; }

    // [호스트 승계] Host가 구운 NavMesh 범위(Surface 기준)와 생성된 방 개수입니다. Client가 같은 NavMesh를 미리 굽는 데 씁니다.
    [Networked] private Vector3 BakeCenter { get; set; }
    [Networked] private Vector3 BakeSize { get; set; }
    [Networked] private int RoomCount { get; set; }

    private bool hasLocalNavMesh;
    private AsyncOperation localBakeOperation;
    private Stopwatch localBakeStopwatch;
    private float nextClientBakeCheckTime;
    private float roomsCompleteSince = -1f;

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority ||
            Runner.IsSceneManagerBusy ||
            HostMigrationResumer.IsAwaitingSnapshotRestore(Runner))
        {
            return;
        }

        if (IsGenerated)
        {
            EnsureNavMeshForResumedHost();
            return;
        }

        IsGenerated = true;
        Generate();
    }

    public override void Render()
    {
        if (!HasStateAuthority && !hasLocalNavMesh)
        {
            UpdateClientPreBake();
        }
    }

    /// <summary>
    /// [호스트 승계] Client에서 방이 모두 도착했는지 가끔 확인하고, 다 왔으면 Host와 같은 범위로 NavMesh를 비동기로 굽습니다.
    /// </summary>
    private void UpdateClientPreBake()
    {
        if (localBakeOperation != null)
        {
            if (localBakeOperation.isDone)
            {
                FinishLocalBake("미리 굽기");
            }

            return;
        }

        float now = Time.unscaledTime;
        if (!IsGenerated || RoomCount <= 0 || now < nextClientBakeCheckTime)
        {
            return;
        }

        nextClientBakeCheckTime = now + ClientBakeCheckInterval;
        if (FindObjectsByType<MansionRoom>(FindObjectsSortMode.None).Length < RoomCount)
        {
            roomsCompleteSince = -1f;
            return;
        }

        if (roomsCompleteSince < 0f)
        {
            roomsCompleteSince = now;
            return;
        }

        if (now - roomsCompleteSince >= ClientBakeSettleSeconds)
        {
            StartLocalBake();
        }
    }

    /// <summary>
    /// [호스트 승계] 이어받은 Host에서, Client일 때 미리 구운 NavMesh가 없으면 지금 굽습니다.
    /// 미리 굽기가 진행 중이면 끝나기를 기다립니다.
    /// </summary>
    private void EnsureNavMeshForResumedHost()
    {
        if (hasLocalNavMesh)
        {
            return;
        }

        if (localBakeOperation != null)
        {
            if (localBakeOperation.isDone)
            {
                FinishLocalBake("미리 굽기(승계 중 완료)");
            }

            return;
        }

        localBakeStopwatch = Stopwatch.StartNew();
        ApplyBakeBounds();
        surface.BuildNavMesh();
        FinishLocalBake("승계 뒤 굽기");
    }

    private void StartLocalBake()
    {
        localBakeStopwatch = Stopwatch.StartNew();
        ApplyBakeBounds();
        NavMeshData data = new(surface.agentTypeID)
        {
            name = surface.gameObject.name,
            position = surface.transform.position,
            rotation = surface.transform.rotation
        };
        surface.RemoveData();
        surface.navMeshData = data;
        surface.AddData();
        localBakeOperation = surface.UpdateNavMesh(data);
    }

    private void ApplyBakeBounds()
    {
        // 스폰된 콜라이더 위치를 물리에 반영한 뒤 Host와 같은 범위로 굽습니다.
        Physics.SyncTransforms();
        surface.center = BakeCenter;
        surface.size = BakeSize;
    }

    /// <summary>
    /// 문 링크는 NavMesh가 없을 때 등록됐으므로 구운 NavMesh 위에 다시 등록합니다.
    /// </summary>
    private void FinishLocalBake(string label)
    {
        localBakeOperation = null;
        hasLocalNavMesh = true;
        foreach (NavMeshLink link in FindObjectsByType<NavMeshLink>(FindObjectsSortMode.None))
        {
            link.UpdateLink();
        }

        Debug.Log(
            $"{nameof(MansionGenerator)}: [호스트 승계] 저택 NavMesh {label} 완료 ({localBakeStopwatch?.ElapsedMilliseconds ?? 0}ms)",
            this);
    }

    private void Generate()
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        List<MansionLayout.Opening> openings = new();
        for (int i = 0; i < regions.Length; i++)
        {
            foreach (int row in regions[i].doorRows)
            {
                openings.Add(new MansionLayout.Opening { Region = i, Row = row });
            }

            foreach (int row in regions[i].archRows)
            {
                openings.Add(new MansionLayout.Opening { Region = i, Row = row, IsArch = true });
            }
        }

        int seed = Environment.TickCount;
        int roomCount = new System.Random(seed).Next(minRoomCount, maxRoomCount + 1);
        MansionLayout.Result layout = MansionLayout.Build(
            openings,
            roomPrefabs,
            itemSpawner.FindRequestRooms(Runner, roomPrefabs),
            itemSpawner.FindLockableRooms(roomPrefabs),
            roomCount,
            minLoops,
            maxAttempts,
            seed);

        Bounds bounds = new(surface.transform.TransformPoint(surface.center), surface.size);
        List<MansionRoom> spawnedRooms = new();
        List<NavMeshLink> links = new(surface.GetComponentsInChildren<NavMeshLink>(true));
        // 같은 방 프리팹이 여러 번 나와도 소품 변형이 달라지도록 방마다 다른 씨앗을 줍니다.
        int roomIndex = 0;
        foreach (MansionLayout.Placement placement in layout.Rooms)
        {
            int variantSeed = layout.Seed * 31 + roomIndex++;
            MansionRoom prefab = roomPrefabs[placement.Template];
            Transform origin = regions[placement.Origin.y].origin;
            Vector2Int size = MansionLayout.RotateSize(prefab.Size, placement.Rotation);
            Vector3Int pivot = placement.Origin +
                               MansionLayout.PivotOffset(prefab.Size, placement.Rotation);
            NetworkObject roomObject = Runner.Spawn(
                prefab.gameObject,
                origin.TransformPoint(CellToLocal(pivot)),
                origin.rotation * Quaternion.Euler(0f, 90f * placement.Rotation, 0f),
                onBeforeSpawned: (_, spawned) => spawned.GetComponent<MansionRoom>()
                    .SetConnections(placement.OpenMask, placement.ArchMask, variantSeed));
            spawnedRooms.Add(roomObject.GetComponent<MansionRoom>());
            bounds.Encapsulate(origin.TransformPoint(CellToLocal(placement.Origin)));
            bounds.Encapsulate(origin.TransformPoint(
                CellToLocal(placement.Origin + new Vector3Int(size.x, 0, size.y)) +
                Vector3.up * RoomHeight));
        }

        for (int i = 0; i < layout.Doors.Count; i++)
        {
            MansionLayout.Door door = layout.Doors[i];
            Transform origin = regions[door.Cell.y].origin;
            Vector3 edgeCenter =
                CellToLocal(door.Cell) +
                new Vector3(MansionLayout.CellSize, 0f, MansionLayout.CellSize) * 0.5f +
                (Vector3)MansionLayout.Direction(door.Side) * (MansionLayout.CellSize * 0.5f);
            bool isAlongX = door.Side == MansionSide.North || door.Side == MansionSide.South;
            NetworkObject doorObject = Runner.Spawn(
                doorPrefab,
                origin.TransformPoint(edgeCenter),
                origin.rotation * Quaternion.Euler(0f, isAlongX ? 0f : 90f, 0f));
            links.AddRange(doorObject.GetComponentsInChildren<NavMeshLink>(true));
            if (i == layout.LockedDoor)
            {
                doorObject.GetComponent<DoorLock>().Lock();
            }
        }

        // 아치로 이은 자리에는 문짝 없는 아치 문틀을 놓아 두 방의 벽 사이 틈을 덮습니다.
        if (archPrefab != null)
        {
            foreach (MansionLayout.Door arch in layout.Arches)
            {
                Transform origin = regions[arch.Cell.y].origin;
                Vector3 edgeCenter =
                    CellToLocal(arch.Cell) +
                    new Vector3(MansionLayout.CellSize, 0f, MansionLayout.CellSize) * 0.5f +
                    (Vector3)MansionLayout.Direction(arch.Side) * (MansionLayout.CellSize * 0.5f);
                bool isAlongX = arch.Side == MansionSide.North || arch.Side == MansionSide.South;
                Runner.Spawn(
                    archPrefab,
                    origin.TransformPoint(edgeCenter),
                    origin.rotation * Quaternion.Euler(0f, isAlongX ? 0f : 90f, 0f));
            }
        }

        long spawnMilliseconds = stopwatch.ElapsedMilliseconds;
        stopwatch.Restart();

        // 스폰한 콜라이더의 위치를 물리에 반영한 뒤 굽습니다. 범위 경계에 걸친 바닥이 빠지지 않게 여유를 둡니다.
        Physics.SyncTransforms();
        bounds.Expand(2f);
        surface.center = surface.transform.InverseTransformPoint(bounds.center);
        surface.size = bounds.size;
        surface.BuildNavMesh();

        // [호스트 승계] Client가 같은 NavMesh를 미리 굽도록 범위와 방 개수를 복제합니다.
        BakeCenter = surface.center;
        BakeSize = surface.size;
        RoomCount = FindObjectsByType<MansionRoom>(FindObjectsSortMode.None).Length;
        hasLocalNavMesh = true;

        // 문의 링크는 NavMesh가 없을 때 등록됐으므로 구운 NavMesh 위에 다시 등록합니다.
        foreach (NavMeshLink link in links)
        {
            link.UpdateLink();
        }

        long bakeMilliseconds = stopwatch.ElapsedMilliseconds;

        // 몬스터는 스폰될 때 NavMesh를 읽으므로 굽기가 끝난 뒤에 스폰합니다.
        foreach (MansionRoom room in spawnedRooms)
        {
            if (room.MonsterPrefab != null)
            {
                Runner.Spawn(
                    room.MonsterPrefab,
                    room.MonsterPoint.position,
                    room.MonsterPoint.rotation);
            }
        }

        itemSpawner.Spawn(Runner, spawnedRooms, layout.LockedRoom);

        Debug.Log(
            $"{nameof(MansionGenerator)}: 시드 {layout.Seed}, 방 {layout.Rooms.Count}개, 새 문 {layout.Doors.Count}개, 아치 {layout.ArchCount}개, 순환 {layout.LoopCount}개, " +
            $"계산 {layout.Attempts}회, 홀 출입구 {(layout.HasAllOpenings ? "모두 연결" : "일부 미연결")}, 필수 방 {(layout.HasAllRequired ? "모두 포함" : "일부 누락")}, " +
            $"잠긴 방 {(layout.LockedRoom >= 0 ? "있음" : "없음")}, " +
            $"배치·스폰 {spawnMilliseconds}ms, NavMesh {bakeMilliseconds}ms",
            this);
    }

    private void OnValidate()
    {
        maxRoomCount = Mathf.Max(minRoomCount, maxRoomCount);
    }

    /// <summary>
    /// 칸 좌표를 구역 기준의 로컬 위치로 바꿉니다. 칸의 y는 구역 번호라 높이에는 쓰지 않습니다.
    /// </summary>
    private static Vector3 CellToLocal(Vector3Int cell)
    {
        return new Vector3(
            cell.x * MansionLayout.CellSize,
            0f,
            cell.z * MansionLayout.CellSize);
    }
}
