using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 가방 안쪽 벽 박스 하나입니다. 가방 내용물 기준점(BackpackContentsView의 Contents Anchor) 기준이며 단위는 m입니다.
/// </summary>
[Serializable]
public struct BackpackContentsWall
{
    public Vector3 Center;
    public Vector3 Size;
    public Vector3 EulerAngles;
}

/// <summary>
/// 가방 안 아이템 하나의 자리입니다. 내용물 기준점 기준 아이템 원점의 위치·회전과, 원래 크기에 곱할 배율입니다.
/// </summary>
public struct BackpackContentsPlacement
{
    public Vector3 Position;
    public Quaternion Rotation;
    public float Scale;
}

/// <summary>
/// 가방 안 아이템이 놓일 자리를 별도 물리 씬에서 실제 물리로 계산합니다.
/// 가방 안쪽 벽 박스와 아이템 몸체 콜라이더의 사본만 두고, 남아 있던 아이템은 기록한 자리에서 가라앉히고
/// 새 아이템은 입구 위에서 떨어뜨립니다. 네트워크와 화면 표시는 다루지 않습니다.
/// </summary>
public sealed class BackpackContentsPacker
{
    private const string SimulationSceneName = "BackpackContentsPhysics";
    private const float SimulationStep = 0.02f;
    private const int MaxSimulationSteps = 100;
    // 입구를 가로·깊이로 나눠 아이템을 내려 볼 칸 수입니다.
    private const int DropColumns = 7;
    // 닿은 자리에서 이만큼 띄워 놓고 물리로 가라앉힙니다.
    private const float DropClearance = 0.005f;
    private const float LandingTieTolerance = 0.005f;
    private const float MaxYaw = 15f;
    // 넣을 때 살짝 기울이는 최대 각도입니다. 기울여서 입구를 못 지나면 곧게 넣습니다.
    private const float MaxTilt = 10f;
    // 어느 방향으로도 들어가지 않으면 새 아이템만 이 비율씩 줄여 다시 넣어 봅니다.
    private const float ShrinkRatio = 0.85f;
    private const int ShrinkSteps = 8;
    private const float MinSize = 0.001f;

    // 아이템의 세 축을 가방의 가로(X)·높이(Y)·깊이(Z)에 배정하는 여섯 가지 방향입니다.
    private static readonly Vector3Int[] AxisAssignments =
    {
        new(0, 1, 2), new(0, 2, 1), new(1, 0, 2), new(1, 2, 0), new(2, 0, 1), new(2, 1, 0)
    };

    private static Scene simulationScene;

    private readonly BackpackContentsWall[] walls;
    private readonly Vector2 openingSize;
    private readonly float rimHeight;
    private readonly float maxProtrusion;
    private readonly List<(InventoryItem Item, Rigidbody Body, float Scale)> bodies = new();
    private readonly List<(Vector3Int Axes, float Scale, double Order)> candidates = new();
    private readonly List<Vector3> lowestLandings = new();

    /// <param name="openingSize">위에서 본 입구의 가로(X)·깊이(Z)입니다.</param>
    /// <param name="rimHeight">입구 높이입니다. 중심이 이보다 위에 놓이는 아이템은 가방 밖에 얹힌 것으로 봅니다.</param>
    /// <param name="maxProtrusion">긴 아이템이 입구 위로 튀어나와도 되는 높이입니다.</param>
    public BackpackContentsPacker(
        BackpackContentsWall[] walls,
        Vector2 openingSize,
        float rimHeight,
        float maxProtrusion)
    {
        this.walls = walls;
        this.openingSize = openingSize;
        this.rimHeight = rimHeight;
        this.maxProtrusion = maxProtrusion;
    }

    /// <summary>
    /// contents(슬롯 순서)의 자리를 placements에 채웁니다. placements에 있던 아이템은 그 자리·크기에서 가라앉혀
    /// 빠진 아이템의 빈 곳을 채우게 하고, 없던 아이템은 슬롯 순서대로 하나씩 새로 넣습니다. contents에 없는 아이템의 자리는 지웁니다.
    /// </summary>
    public void Pack(
        IReadOnlyList<InventoryItem> contents,
        Dictionary<InventoryItem, BackpackContentsPlacement> placements)
    {
        Scene scene = GetSimulationScene();
        PhysicsScene physicsScene = scene.GetPhysicsScene();
        GameObject container = new("Backpack Contents Simulation");
        SceneManager.MoveGameObjectToScene(container, scene);
        AddWalls(container.transform);

        bodies.Clear();
        foreach (InventoryItem item in contents)
        {
            if (placements.TryGetValue(item, out BackpackContentsPlacement placement))
            {
                bodies.Add((item, AddBody(container.transform, item, placement), placement.Scale));
            }
        }

        Simulate(physicsScene);

        foreach (InventoryItem item in contents)
        {
            if (placements.ContainsKey(item))
            {
                continue;
            }

            bodies.Add(DropNewItem(container.transform, item));
            Simulate(physicsScene);
        }

        placements.Clear();
        foreach ((InventoryItem item, Rigidbody body, float scale) in bodies)
        {
            placements[item] = new BackpackContentsPlacement
            {
                Position = body.position,
                Rotation = body.rotation,
                Scale = scale
            };
        }

        bodies.Clear();
        // 같은 프레임에 다른 가방이 같은 물리 씬을 쓰므로 바로 지웁니다.
        UnityEngine.Object.DestroyImmediate(container);
    }

    private static Scene GetSimulationScene()
    {
        // 씬을 통째로 바꾸면 함께 언로드되므로 그때 다시 만듭니다.
        if (!simulationScene.IsValid() || !simulationScene.isLoaded)
        {
            simulationScene = SceneManager.CreateScene(
                SimulationSceneName,
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        }

        return simulationScene;
    }

    private void AddWalls(Transform container)
    {
        foreach (BackpackContentsWall wall in walls)
        {
            GameObject wallObject = new("Wall");
            wallObject.transform.SetParent(container, false);
            wallObject.transform.SetLocalPositionAndRotation(wall.Center, Quaternion.Euler(wall.EulerAngles));
            wallObject.AddComponent<BoxCollider>().size = wall.Size;
        }
    }

    /// <summary>
    /// 아이템 몸체 콜라이더를 그대로 본뜬 물리 몸체를 만듭니다. 몸체 원점이 아이템 원점에 해당합니다.
    /// </summary>
    private static Rigidbody AddBody(
        Transform container,
        InventoryItem item,
        BackpackContentsPlacement placement)
    {
        GameObject body = new(item.name);
        body.transform.SetParent(container, false);
        body.transform.SetLocalPositionAndRotation(placement.Position, placement.Rotation);
        body.transform.localScale = item.transform.lossyScale * placement.Scale;
        foreach (Collider source in item.GetComponent<WorldItemPhysics>().BodyColliders)
        {
            CopyCollider(source, item.transform, body.transform);
        }

        Rigidbody rigidbody = body.AddComponent<Rigidbody>();
        // 얇은 아이템이 서로 뚫고 지나가지 않게 합니다.
        rigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        return rigidbody;
    }

    private static void CopyCollider(Collider source, Transform itemRoot, Transform body)
    {
        Matrix4x4 localPose = itemRoot.worldToLocalMatrix * source.transform.localToWorldMatrix;
        GameObject copy = new(source.name);
        copy.transform.SetParent(body, false);
        copy.transform.SetLocalPositionAndRotation(localPose.GetPosition(), localPose.rotation);
        copy.transform.localScale = localPose.lossyScale;

        switch (source)
        {
            case BoxCollider box:
                BoxCollider boxCopy = copy.AddComponent<BoxCollider>();
                boxCopy.center = box.center;
                boxCopy.size = box.size;
                break;
            case SphereCollider sphere:
                SphereCollider sphereCopy = copy.AddComponent<SphereCollider>();
                sphereCopy.center = sphere.center;
                sphereCopy.radius = sphere.radius;
                break;
            case CapsuleCollider capsule:
                CapsuleCollider capsuleCopy = copy.AddComponent<CapsuleCollider>();
                capsuleCopy.center = capsule.center;
                capsuleCopy.radius = capsule.radius;
                capsuleCopy.height = capsule.height;
                capsuleCopy.direction = capsule.direction;
                break;
            case MeshCollider mesh:
                MeshCollider meshCopy = copy.AddComponent<MeshCollider>();
                meshCopy.sharedMesh = mesh.sharedMesh;
                // 움직이는 물리 몸체는 볼록 메시만 쓸 수 있습니다.
                meshCopy.convex = true;
                break;
        }
    }

    private void Simulate(PhysicsScene physicsScene)
    {
        for (int step = 0; step < MaxSimulationSteps; step++)
        {
            physicsScene.Simulate(SimulationStep);
            if (AreAllBodiesSleeping())
            {
                return;
            }
        }
    }

    private bool AreAllBodiesSleeping()
    {
        foreach ((_, Rigidbody body, _) in bodies)
        {
            if (!body.IsSleeping())
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 새 아이템을 입구 위에서 떨어뜨릴 크기·방향·자리를 정해 몸체를 놓습니다.
    /// 세 축을 가방 가로·높이·깊이에 배정하는 여섯 방향을 들어가는 배율이 큰 순서로, 기울여서 한 번·곧게 한 번 내려 보고,
    /// 중심이 입구 아래에 놓이는 첫 경우를 씁니다. 난수는 아이템 NetworkId로 정해 기기마다 같은 방향·자리에서 넣습니다.
    /// </summary>
    private (InventoryItem Item, Rigidbody Body, float Scale) DropNewItem(Transform container, InventoryItem item)
    {
        System.Random random = new(unchecked((int)item.Object.Id.Raw));
        Rigidbody body = AddBody(
            container,
            item,
            new BackpackContentsPlacement { Rotation = Quaternion.identity, Scale = 1f });
        // 자리를 찾는 동안은 다른 몸체를 밀지 않게 멈춰 둡니다.
        body.isKinematic = true;
        Physics.SyncTransforms();
        Vector3 size = GetBodyBounds(body).size;

        // 방향과 줄이는 단계마다 배율을 매기고, 같은 배율끼리는 순서를 섞어 누운 아이템과 선 아이템이 섞이게 합니다.
        candidates.Clear();
        foreach (Vector3Int axes in AxisAssignments)
        {
            float candidateScale = GetFitScale(size, axes);
            for (int step = 0; step < ShrinkSteps; step++)
            {
                candidates.Add((axes, candidateScale, random.NextDouble()));
                candidateScale *= ShrinkRatio;
            }
        }

        candidates.Sort((left, right) => left.Scale != right.Scale
            ? right.Scale.CompareTo(left.Scale)
            : left.Order.CompareTo(right.Order));

        Vector3 itemScale = item.transform.lossyScale;
        float scale = 1f;
        Quaternion rotation = Quaternion.identity;
        Vector3 position = Vector3.zero;
        foreach ((Vector3Int axes, float candidateScale, _) in candidates)
        {
            Quaternion straight = GetStraightRotation(axes, random);
            Quaternion tilted =
                Quaternion.AngleAxis(RandomRange(random, MaxTilt), Vector3.right) *
                Quaternion.AngleAxis(RandomRange(random, MaxTilt), Vector3.forward) *
                straight;
            scale = candidateScale;
            rotation = tilted;
            if (FindLowestLanding(body, itemScale * scale, rotation, random, out position) <= rimHeight)
            {
                break;
            }

            // 기울여서 입구에 걸리거나 높이 얹히면 곧게 넣어 봅니다.
            rotation = straight;
            if (FindLowestLanding(body, itemScale * scale, rotation, random, out position) <= rimHeight)
            {
                break;
            }
        }

        // 가장 작게 줄여도 안 들어가면 마지막으로 내려 본 자리에 그대로 둡니다.
        body.transform.localScale = itemScale * scale;
        Physics.SyncTransforms();
        body.position = position;
        body.rotation = rotation;
        body.isKinematic = false;
        return (item, body, scale);
    }

    /// <summary>
    /// 몸체를 주어진 크기·방향으로 입구 각 칸 위에 두고 아래로 쓸어 내려, 가장 깊이 닿는 자리를 찾습니다.
    /// 똑같이 깊은 칸이 여럿이면 그중 하나를 고릅니다.
    /// </summary>
    /// <param name="position">닿은 자리 바로 위의 몸체 원점 위치입니다.</param>
    /// <returns>그 자리에서 몸체 범위의 중심 높이입니다.</returns>
    private float FindLowestLanding(
        Rigidbody body,
        Vector3 scale,
        Quaternion rotation,
        System.Random random,
        out Vector3 position)
    {
        // 크기만 Transform으로 바꾸고, 위치·회전은 아래 칸마다 옮기는 것과 같이 리지드바디로 둡니다.
        body.transform.localScale = scale;
        Physics.SyncTransforms();
        body.position = Vector3.zero;
        body.rotation = rotation;
        Bounds bounds = GetBodyBounds(body);

        float roomX = Mathf.Max(0f, openingSize.x * 0.5f - bounds.extents.x);
        float roomZ = Mathf.Max(0f, openingSize.y * 0.5f - bounds.extents.z);
        // 쌓인 아이템과 입구보다 위에서 내려야 처음부터 겹친 면을 놓치지 않습니다.
        float startY = Mathf.Max(GetPileTop(body), rimHeight) + DropClearance - bounds.min.y;

        float lowestY = float.MaxValue;
        lowestLandings.Clear();
        for (int ix = 0; ix < DropColumns; ix++)
        {
            for (int iz = 0; iz < DropColumns; iz++)
            {
                Vector3 start = new(
                    Mathf.Lerp(-roomX, roomX, ix / (DropColumns - 1f)) - bounds.center.x,
                    startY,
                    Mathf.Lerp(-roomZ, roomZ, iz / (DropColumns - 1f)) - bounds.center.z);
                body.position = start;
                float landingY = body.SweepTest(Vector3.down, out RaycastHit hit, startY + 1f)
                    ? startY - hit.distance
                    : 0f;
                if (landingY < lowestY - LandingTieTolerance)
                {
                    lowestY = landingY;
                    lowestLandings.Clear();
                }

                if (landingY <= lowestY + LandingTieTolerance)
                {
                    lowestLandings.Add(new Vector3(start.x, landingY + DropClearance, start.z));
                }
            }
        }

        position = lowestLandings[random.Next(lowestLandings.Count)];
        return position.y + bounds.center.y;
    }

    private float GetPileTop(Rigidbody exclude)
    {
        float top = 0f;
        foreach ((_, Rigidbody body, _) in bodies)
        {
            if (body != exclude)
            {
                top = Mathf.Max(top, GetBodyBounds(body).max.y);
            }
        }

        return top;
    }

    private static Bounds GetBodyBounds(Rigidbody body)
    {
        Collider[] colliders = body.GetComponentsInChildren<Collider>();
        Bounds bounds = colliders.Length > 0 ? colliders[0].bounds : new Bounds(body.position, Vector3.zero);
        for (int i = 1; i < colliders.Length; i++)
        {
            bounds.Encapsulate(colliders[i].bounds);
        }

        return bounds;
    }

    /// <param name="axes">가방 가로·높이·깊이에 놓을 아이템 축 번호입니다.</param>
    private float GetFitScale(Vector3 size, Vector3Int axes)
    {
        return Mathf.Min(
            1f,
            openingSize.x / Mathf.Max(size[axes.x], MinSize),
            (rimHeight + maxProtrusion) / Mathf.Max(size[axes.y], MinSize),
            openingSize.y / Mathf.Max(size[axes.z], MinSize));
    }

    /// <summary>
    /// 아이템 축을 가방 가로·높이·깊이에 배정한 방향에서, 앞뒤와 위아래를 무작위로 뒤집고 세로축으로 조금 돌린 회전입니다.
    /// </summary>
    private static Quaternion GetStraightRotation(Vector3Int axes, System.Random random)
    {
        Quaternion fitted = Quaternion.Inverse(
            Quaternion.LookRotation(AxisOf(axes.z), AxisOf(axes.y)));
        return Quaternion.AngleAxis(random.Next(2) * 180f + RandomRange(random, MaxYaw), Vector3.up) *
               Quaternion.AngleAxis(random.Next(2) * 180f, Vector3.forward) *
               fitted;
    }

    private static Vector3 AxisOf(int axis)
    {
        Vector3 direction = Vector3.zero;
        direction[axis] = 1f;
        return direction;
    }

    private static float RandomRange(System.Random random, float maxMagnitude)
    {
        return ((float)random.NextDouble() * 2f - 1f) * maxMagnitude;
    }
}
