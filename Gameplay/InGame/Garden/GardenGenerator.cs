using System;
using System.Diagnostics;
using Fusion;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using Debug = UnityEngine.Debug;
using Random = UnityEngine.Random;

/// <summary>
/// 정원 시드를 복제하고 모든 컴퓨터에서 같은 시드로 정원을 만들게 합니다.
/// Host는 씬 오브젝트로 등록될 때(Spawned) 시드를 정해 바로 만듭니다. 이 시점은 플레이어 스폰과 트럭 좌석 복원보다 앞이라,
/// 플레이어가 옮겨진 트럭에 앉습니다. Client는 첫 상태를 받을 때 같은 시드로 만들고 Host의 배치 해시와 비교합니다.
/// 투명 벽 안 전체(울타리 밖 숲과 트럭 자리 포함)의 NavMesh는 비동기로 굽고, Host는 다 구운 뒤 묘비 근처 뼈 더미 자리마다 스켈레톤을 스폰합니다.
/// [호스트 승계] Client도 같은 NavMesh를 미리 구워 둡니다. 그래야 어느 Client가 Host를 이어받아도 굽는 시간(약 1.6초) 없이 스켈레톤이 바로 움직입니다.
/// 스켈레톤 스폰 여부는 복제해 승계 뒤 다시 스폰하지 않고, 승계한 Runner에서는 스냅샷 복원이 끝난 뒤의 시드로만 정원을 만듭니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class GardenGenerator : NetworkBehaviour
{
    [Tooltip("정원을 만드는 컴포넌트입니다.")]
    [SerializeField] private GardenBuilder builder;
    [Tooltip("정원 NavMesh를 굽는 Surface입니다. 정원은 스켈레톤만 걸으므로 에이전트 타입은 스켈레톤 NavMeshAgent와 같은 Skeleton이어야 합니다. 범위(Volume) 수집이어야 하며, 범위는 판마다 투명 벽 안 전체로 바꿉니다.")]
    [SerializeField] private NavMeshSurface surface;

    [Header("스켈레톤")]
    [Tooltip("묘비 근처 뼈 더미 자리(GardenCemetery)마다 스폰할 스켈레톤입니다. 마릿수는 묘비 수와 뼈 더미 비율로 정해집니다.")]
    [SerializeField] private NetworkObject skeletonPrefab;

    [Header("시험")]
    [Tooltip("0이 아니면 매 판 이 시드로 만듭니다. 특정 배치를 다시 볼 때만 씁니다.")]
    [SerializeField] private int fixedSeed;

    [Networked] private int Seed { get; set; }
    [Networked] private int LayoutChecksum { get; set; }

    // [호스트 승계] 스켈레톤을 이미 스폰했는지입니다. 로컬 값이면 새 Host가 스켈레톤을 한 번 더 스폰하므로 복제합니다.
    [Networked] private NetworkBool HasSpawnedSkeletons { get; set; }

    private bool isBuilt;
    private bool hasStartedBake;
    private bool hasBoundResumedSkeletons;
    private AsyncOperation bakeOperation;
    private Stopwatch bakeStopwatch;

    public override void Spawned()
    {
        // 승계로 Runner만 바뀌고 씬이 그대로라면 이미 만든 정원을 다시 만들지 않습니다.
        if (isBuilt)
        {
            return;
        }

        // [호스트 승계] 승계한 Runner에서 스냅샷 복원 전이면 시드가 아직 비어 있으므로, 새 시드를 고르지 않고 복원된 시드를 기다립니다.
        if (HasStateAuthority &&
            Seed == 0 &&
            !HostMigrationResumer.IsAwaitingSnapshotRestore(Runner))
        {
            Seed = fixedSeed != 0 ? fixedSeed : CreateSeed();
            LayoutChecksum = builder.Build(Seed);
            isBuilt = true;
            return;
        }

        TryBuildFromState();
    }

    public override void Render()
    {
        if (!isBuilt)
        {
            TryBuildFromState();
            return;
        }

        // [호스트 승계] Client도 정원이 만들어지면 NavMesh를 미리 구워 둡니다. Host는 FixedUpdateNetwork에서 굽습니다.
        if (!HasStateAuthority && !hasStartedBake && builder.IsBuilt)
        {
            StartBake();
        }
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority || !builder.IsBuilt || Runner.IsSceneManagerBusy)
        {
            return;
        }

        if (HasSpawnedSkeletons)
        {
            BindResumedSkeletonsOnce();
            return;
        }

        if (!hasStartedBake)
        {
            StartBake();
            return;
        }

        if (!bakeOperation.isDone)
        {
            return;
        }

        HasSpawnedSkeletons = true;
        hasBoundResumedSkeletons = true;
        int spawned = SpawnSkeletons();
        Debug.Log($"{nameof(GardenGenerator)}: 정원 NavMesh {bakeStopwatch.ElapsedMilliseconds}ms, 스켈레톤 {spawned}마리", this);
    }

    /// <summary>
    /// [호스트 승계] 스냅샷에서 되살린 스켈레톤에는 스폰 직전에 넣던 순찰 구역(울타리 안) 판정이 없으므로, 새 Host에서 한 번 다시 연결합니다.
    /// 직접 스폰한 Host에서는 이미 연결돼 있어 건너뜁니다.
    /// </summary>
    private void BindResumedSkeletonsOnce()
    {
        if (hasBoundResumedSkeletons)
        {
            return;
        }

        hasBoundResumedSkeletons = true;
        int bound = 0;
        foreach (SkeletonMonsterAI skeleton in FindObjectsByType<SkeletonMonsterAI>(FindObjectsSortMode.None))
        {
            if (skeleton.Object != null && skeleton.Object.HasStateAuthority)
            {
                skeleton.SetPatrolArea(builder.IsInsideFence);
                bound++;
            }
        }

        if (bound > 0)
        {
            Debug.Log($"{nameof(GardenGenerator)}: [호스트 승계] 되살린 스켈레톤 {bound}마리에 순찰 구역을 다시 연결했습니다.", this);
        }
    }

    private static int CreateSeed()
    {
        int seed = Environment.TickCount ^ Random.Range(1, int.MaxValue);
        return seed == 0 ? 1 : seed;
    }

    private void TryBuildFromState()
    {
        int seed = Seed;
        if (seed == 0)
        {
            return;
        }

        isBuilt = true;
        int checksum = builder.Build(seed);
        if (checksum != LayoutChecksum)
        {
            Debug.LogWarning(
                $"{nameof(GardenGenerator)}: 정원 배치가 Host와 다릅니다(시드 {seed}, Host 해시 {LayoutChecksum}, 이 컴퓨터 해시 {checksum}).",
                this);
        }
    }

    // 같은 틱에 저택이 동기로 굽기 때문에 정원은 비동기로 구워 Host 화면이 한꺼번에 멈추지 않게 합니다.
    private void StartBake()
    {
        hasStartedBake = true;
        bakeStopwatch = Stopwatch.StartNew();
        Bounds bounds = builder.NavMeshBounds;
        surface.center = surface.transform.InverseTransformPoint(bounds.center);
        surface.size = bounds.size;
        Physics.SyncTransforms();
        NavMeshData data = new(surface.agentTypeID)
        {
            name = surface.gameObject.name,
            position = surface.transform.position,
            rotation = surface.transform.rotation
        };
        surface.RemoveData();
        surface.navMeshData = data;
        surface.AddData();
        bakeOperation = surface.UpdateNavMesh(data);
    }

    private int SpawnSkeletons()
    {
        if (skeletonPrefab == null)
        {
            return 0;
        }

        NavMeshAgent agent = skeletonPrefab.GetComponent<NavMeshAgent>();
        NavMeshQueryFilter filter = new() { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
        int spawned = 0;
        foreach (Vector3 candidate in builder.SkeletonCandidates)
        {
            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 2f, filter))
            {
                continue;
            }

            // 정원 NavMesh는 울타리 밖 숲과 트럭 자리까지 구워 추격은 어디든 따라가지만,
            // 배회 목적지는 울타리 안에서만 고르게 합니다.
            Runner.Spawn(
                skeletonPrefab,
                hit.position,
                Quaternion.Euler(0f, Random.Range(0f, 360f), 0f),
                onBeforeSpawned: (_, skeleton) => skeleton.GetComponent<SkeletonMonsterAI>().SetPatrolArea(builder.IsInsideFence));
            spawned++;
        }

        return spawned;
    }
}
