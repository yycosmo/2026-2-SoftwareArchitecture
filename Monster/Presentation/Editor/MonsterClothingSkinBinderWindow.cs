#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// 본 정보가 없는 옷 메시(MeshRenderer)를 몸 SkinnedMeshRenderer의 뼈대에 스키닝합니다.
/// 옷 정점마다 가까운 몸 정점들의 본 가중치를 거리에 따라 섞어 옮기고, 다리 본 가중치를 Hips로 합친 뒤
/// 이웃 정점끼리 평균해 접힘을 부드럽게 만듭니다. 결과 메시는 옷 FBX 옆에 에셋으로 저장하고,
/// 몸과 같은 본 배열을 쓰는 SkinnedMeshRenderer 오브젝트를 몸 옆에 추가한 뒤 원본 옷은 비활성화합니다.
/// </summary>
public sealed class MonsterClothingSkinBinderWindow : EditorWindow
{
    private const string MenuPath = "Tools/Monster/Clothing Skin Binder";
    private const string UndoName = "Bind Clothing Skin";
    private const string SkinnedSuffix = "_Skinned";
    private const int NearestSampleCount = 4;
    private const int MaxBonesPerVertex = 4;
    private const int ProgressInterval = 2048;
    private const float MinBoneWeight = 0.0001f;
    // 거리 가중치 계산에서 0으로 나누지 않도록 더하는 값입니다. 단위는 제곱미터(m²)입니다.
    private const float DistanceWeightEpsilon = 0.000001f;
    // 몸 정점을 나누는 격자 한 칸의 크기입니다. 단위는 미터(m)입니다.
    private const float GridCellSize = 0.02f;
    // UV 경계에서 갈라진 같은 위치 정점을 하나로 묶을 때 쓰는 위치 정밀도입니다. 단위는 옷 메시 로컬 단위입니다.
    private const float WeldPrecision = 0.00001f;
    // 옷이 몸보다 바깥으로 나와도 화면 밖 판정에서 잘리지 않도록 몸 경계 상자를 늘리는 비율입니다.
    private const float BoundsPadding = 0.2f;
    private const int MaxUvChannels = 8;

    private static readonly HumanBodyBones[] LeftLegBones =
    {
        HumanBodyBones.LeftUpperLeg,
        HumanBodyBones.LeftLowerLeg,
        HumanBodyBones.LeftFoot,
        HumanBodyBones.LeftToes
    };

    private static readonly HumanBodyBones[] RightLegBones =
    {
        HumanBodyBones.RightUpperLeg,
        HumanBodyBones.RightLowerLeg,
        HumanBodyBones.RightFoot,
        HumanBodyBones.RightToes
    };

    [SerializeField] private SkinnedMeshRenderer bodyRenderer;
    [SerializeField] private MeshRenderer clothingRenderer;
    [SerializeField] private float legWeightRatio = 0.25f;
    [SerializeField] private int smoothingIterations = 2;
    [SerializeField] private float maxSearchDistance = 0.3f;

    [MenuItem(MenuPath)]
    private static void Open()
    {
        GetWindow<MonsterClothingSkinBinderWindow>("Clothing Skin Binder");
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox(
            "몬스터 프리펩을 Prefab Mode로 연 뒤 몸과 옷을 지정하고 생성 버튼을 누릅니다.\n" +
            "옷은 지금 Scene 뷰에 보이는 위치 그대로 몸에 맞춰 스키닝됩니다.",
            MessageType.Info);

        bodyRenderer = (SkinnedMeshRenderer)EditorGUILayout.ObjectField(
            new GUIContent("몸 SkinnedMeshRenderer", "옷이 따라 움직일 뼈대를 가진 몸 렌더러입니다."),
            bodyRenderer,
            typeof(SkinnedMeshRenderer),
            true);
        clothingRenderer = (MeshRenderer)EditorGUILayout.ObjectField(
            new GUIContent("옷 MeshRenderer", "본 정보가 없는 옷 렌더러입니다. 생성 후 비활성화됩니다."),
            clothingRenderer,
            typeof(MeshRenderer),
            true);

        legWeightRatio = EditorGUILayout.Slider(
            new GUIContent(
                "다리 본 영향 비율",
                "다리 본 가중치 중 허벅지에 남길 비율입니다. 나머지는 Hips로 옮깁니다. " +
                "0이면 코트 자락이 엉덩이만 따라가고, 1이면 다리를 그대로 따라갑니다."),
            legWeightRatio,
            0f,
            1f);
        smoothingIterations = EditorGUILayout.IntSlider(
            new GUIContent(
                "스무딩 반복 횟수",
                "이웃 정점끼리 가중치를 평균하는 횟수입니다. 높을수록 겨드랑이와 어깨가 부드럽게 접히지만 몸에서 미끄러질 수 있습니다."),
            smoothingIterations,
            0,
            10);
        maxSearchDistance = Mathf.Max(
            GridCellSize,
            EditorGUILayout.FloatField(
                new GUIContent(
                    "최대 탐색 거리",
                    "옷 정점에서 가까운 몸 정점을 찾는 최대 거리입니다. 이 안에 몸 정점이 없으면 Hips에 고정합니다. 단위는 미터(m)입니다."),
                maxSearchDistance));

        EditorGUILayout.Space();
        using (new EditorGUI.DisabledScope(bodyRenderer == null || clothingRenderer == null))
        {
            if (GUILayout.Button("스키닝 메시 생성", GUILayout.Height(28f)))
            {
                Bind();
            }
        }
    }

    private void Bind()
    {
        MeshFilter clothingFilter = clothingRenderer.GetComponent<MeshFilter>();
        if (!ValidateMeshes(clothingFilter))
        {
            return;
        }

        string clothingAssetPath = AssetDatabase.GetAssetPath(clothingFilter.sharedMesh);
        bool hasClothingAsset = !string.IsNullOrEmpty(clothingAssetPath);
        string baseName = hasClothingAsset
            ? Path.GetFileNameWithoutExtension(clothingAssetPath)
            : clothingRenderer.name;
        string assetDirectory = hasClothingAsset
            ? Path.GetDirectoryName(clothingAssetPath).Replace('\\', '/')
            : "Assets";
        string meshAssetPath = $"{assetDirectory}/{baseName}{SkinnedSuffix}.asset";

        List<string> restoreReadablePaths = new();
        try
        {
            EnsureReadable(bodyRenderer.sharedMesh, restoreReadablePaths);
            EnsureReadable(clothingFilter.sharedMesh, restoreReadablePaths);
            if (bodyRenderer == null || clothingFilter == null)
            {
                Debug.LogError($"{nameof(MonsterClothingSkinBinderWindow)}: FBX를 다시 불러오는 중 참조가 사라졌습니다. 몸과 옷을 다시 지정한 뒤 실행해 주세요.");
                return;
            }

            if (!ValidateBones())
            {
                return;
            }

            Mesh skinnedMesh = BuildSkinnedMesh(clothingFilter, out int unmatchedCount);
            skinnedMesh = SaveMeshAsset(skinnedMesh, meshAssetPath);
            GameObject skinnedObject = CreateOrUpdateSkinnedObject(baseName + SkinnedSuffix, skinnedMesh);

            Undo.RecordObject(clothingRenderer.gameObject, UndoName);
            clothingRenderer.gameObject.SetActive(false);

            EditorSceneManager.MarkSceneDirty(skinnedObject.scene);
            Selection.activeGameObject = skinnedObject;

            Debug.Log(
                $"{nameof(MonsterClothingSkinBinderWindow)}: '{meshAssetPath}' 생성 완료. " +
                $"정점 {skinnedMesh.vertexCount}개 중 몸 정점을 찾지 못해 Hips에 고정한 정점 {unmatchedCount}개.",
                skinnedObject);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            RestoreReadable(restoreReadablePaths);
        }
    }

    private bool ValidateMeshes(MeshFilter clothingFilter)
    {
        if (bodyRenderer.sharedMesh == null)
        {
            Debug.LogError($"{nameof(MonsterClothingSkinBinderWindow)}: 몸 SkinnedMeshRenderer에 메시가 없습니다.", bodyRenderer);
            return false;
        }

        if (clothingFilter == null || clothingFilter.sharedMesh == null)
        {
            Debug.LogError($"{nameof(MonsterClothingSkinBinderWindow)}: 옷 오브젝트에 MeshFilter나 메시가 없습니다.", clothingRenderer);
            return false;
        }

        return true;
    }

    /// <summary>
    /// 메시를 읽을 수 있게 된 뒤 본 목록과 바인드포즈, 본 가중치가 서로 맞는지 확인합니다.
    /// </summary>
    private bool ValidateBones()
    {
        Mesh bodyMesh = bodyRenderer.sharedMesh;
        Transform[] bones = bodyRenderer.bones;
        int bindposeCount = bodyMesh.bindposes.Length;
        if (bones.Length == 0 || bindposeCount != bones.Length)
        {
            Debug.LogError($"{nameof(MonsterClothingSkinBinderWindow)}: 몸 렌더러의 본 개수({bones.Length})와 바인드포즈 개수({bindposeCount})가 맞지 않습니다.", bodyRenderer);
            return false;
        }

        if (bodyMesh.boneWeights.Length != bodyMesh.vertexCount)
        {
            Debug.LogError($"{nameof(MonsterClothingSkinBinderWindow)}: 몸 메시에 정점별 본 가중치가 없습니다.", bodyRenderer);
            return false;
        }

        return true;
    }

    private Mesh BuildSkinnedMesh(MeshFilter clothingFilter, out int unmatchedCount)
    {
        Mesh bodyMesh = bodyRenderer.sharedMesh;
        Mesh clothingMesh = clothingFilter.sharedMesh;
        Transform[] bones = bodyRenderer.bones;
        Matrix4x4[] bindposes = bodyMesh.bindposes;

        // 본마다 메시 공간 정점을 현재 자세의 월드 위치로 옮기는 행렬입니다.
        Matrix4x4[] skinMatrices = new Matrix4x4[bones.Length];
        for (int index = 0; index < bones.Length; index++)
        {
            skinMatrices[index] = bones[index] != null
                ? bones[index].localToWorldMatrix * bindposes[index]
                : bodyRenderer.transform.localToWorldMatrix;
        }

        Vector3[] bodyVertices = bodyMesh.vertices;
        BoneWeight[] bodyWeights = bodyMesh.boneWeights;
        Vector3[] bodyWorldPositions = new Vector3[bodyVertices.Length];
        for (int index = 0; index < bodyVertices.Length; index++)
        {
            bodyWorldPositions[index] = BlendSkinMatrix(skinMatrices, bodyWeights[index])
                .MultiplyPoint3x4(bodyVertices[index]);
        }

        Dictionary<Vector3Int, List<int>> bodyGrid = BuildGrid(bodyWorldPositions);

        Animator animator = bodyRenderer.GetComponentInParent<Animator>();
        int fallbackBoneIndex = GetFallbackBoneIndex(animator, bones);
        Matrix4x4 clothingToWorld = clothingFilter.transform.localToWorldMatrix;
        Vector3[] clothingVertices = clothingMesh.vertices;
        Dictionary<int, float>[] vertexWeights = new Dictionary<int, float>[clothingVertices.Length];
        int[] nearestIndices = new int[NearestSampleCount];
        float[] nearestSqrDistances = new float[NearestSampleCount];
        unmatchedCount = 0;

        for (int index = 0; index < clothingVertices.Length; index++)
        {
            if (index % ProgressInterval == 0)
            {
                EditorUtility.DisplayProgressBar(
                    "Clothing Skin Binder",
                    "가까운 몸 정점의 본 가중치를 옮기는 중",
                    (float)index / clothingVertices.Length);
            }

            Vector3 worldPosition = clothingToWorld.MultiplyPoint3x4(clothingVertices[index]);
            int foundCount = FindNearest(
                bodyGrid,
                bodyWorldPositions,
                worldPosition,
                nearestIndices,
                nearestSqrDistances);

            Dictionary<int, float> weights = new();
            if (foundCount == 0)
            {
                weights[fallbackBoneIndex] = 1f;
                unmatchedCount++;
            }

            // 가까운 몸 정점일수록 크게 반영합니다.
            for (int sample = 0; sample < foundCount; sample++)
            {
                float sampleWeight = 1f / (nearestSqrDistances[sample] + DistanceWeightEpsilon);
                AddBoneWeight(weights, bodyWeights[nearestIndices[sample]], sampleWeight);
            }

            Normalize(weights);
            vertexWeights[index] = weights;
        }

        ApplyLegWeightRatio(animator, bones, vertexWeights);
        SmoothWeights(clothingMesh, clothingVertices, vertexWeights);

        BoneWeight[] boneWeights = new BoneWeight[clothingVertices.Length];
        for (int index = 0; index < boneWeights.Length; index++)
        {
            boneWeights[index] = ToBoneWeight(vertexWeights[index], fallbackBoneIndex);
        }

        return CreateBoundMesh(clothingMesh, clothingToWorld, skinMatrices, boneWeights, bindposes);
    }

    /// <summary>
    /// 옷 정점을 현재 자세에서 역으로 스키닝해 몸 메시와 같은 바인드 포즈 공간으로 옮긴 메시를 만듭니다.
    /// </summary>
    private static Mesh CreateBoundMesh(
        Mesh clothingMesh,
        Matrix4x4 clothingToWorld,
        Matrix4x4[] skinMatrices,
        BoneWeight[] boneWeights,
        Matrix4x4[] bindposes)
    {
        Vector3[] vertices = clothingMesh.vertices;
        Vector3[] normals = clothingMesh.normals;
        Vector4[] tangents = clothingMesh.tangents;
        bool hasNormals = normals.Length == vertices.Length;
        bool hasTangents = tangents.Length == vertices.Length;
        Matrix4x4 normalToWorld = clothingToWorld.inverse.transpose;

        for (int index = 0; index < vertices.Length; index++)
        {
            Matrix4x4 skinMatrix = BlendSkinMatrix(skinMatrices, boneWeights[index]);
            Matrix4x4 worldToMesh = skinMatrix.inverse;
            vertices[index] = worldToMesh.MultiplyPoint3x4(
                clothingToWorld.MultiplyPoint3x4(vertices[index]));

            // 법선은 위치 변환의 역전치 행렬로 옮깁니다. worldToMesh의 역전치는 skinMatrix의 전치입니다.
            if (hasNormals)
            {
                Vector3 worldNormal = normalToWorld.MultiplyVector(normals[index]);
                normals[index] = skinMatrix.transpose.MultiplyVector(worldNormal).normalized;
            }

            if (hasTangents)
            {
                Vector4 tangent = tangents[index];
                Vector3 worldTangent = clothingToWorld.MultiplyVector(tangent);
                Vector3 meshTangent = worldToMesh.MultiplyVector(worldTangent).normalized;
                tangents[index] = new Vector4(meshTangent.x, meshTangent.y, meshTangent.z, tangent.w);
            }
        }

        Mesh mesh = new()
        {
            name = clothingMesh.name + SkinnedSuffix,
            indexFormat = clothingMesh.indexFormat
        };
        mesh.vertices = vertices;
        if (hasNormals)
        {
            mesh.normals = normals;
        }

        if (hasTangents)
        {
            mesh.tangents = tangents;
        }

        CopyUvs(clothingMesh, mesh);
        Color32[] colors = clothingMesh.colors32;
        if (colors.Length == vertices.Length)
        {
            mesh.colors32 = colors;
        }

        mesh.subMeshCount = clothingMesh.subMeshCount;
        for (int subMesh = 0; subMesh < clothingMesh.subMeshCount; subMesh++)
        {
            mesh.SetIndices(
                clothingMesh.GetIndices(subMesh),
                clothingMesh.GetTopology(subMesh),
                subMesh);
        }

        mesh.boneWeights = boneWeights;
        mesh.bindposes = bindposes;
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void CopyUvs(Mesh source, Mesh destination)
    {
        for (int channel = 0; channel < MaxUvChannels; channel++)
        {
            VertexAttribute attribute = VertexAttribute.TexCoord0 + channel;
            if (!source.HasVertexAttribute(attribute))
            {
                continue;
            }

            switch (source.GetVertexAttributeDimension(attribute))
            {
                case 2:
                    List<Vector2> uv2 = new();
                    source.GetUVs(channel, uv2);
                    destination.SetUVs(channel, uv2);
                    break;
                case 3:
                    List<Vector3> uv3 = new();
                    source.GetUVs(channel, uv3);
                    destination.SetUVs(channel, uv3);
                    break;
                default:
                    List<Vector4> uv4 = new();
                    source.GetUVs(channel, uv4);
                    destination.SetUVs(channel, uv4);
                    break;
            }
        }
    }

    private static Dictionary<Vector3Int, List<int>> BuildGrid(Vector3[] positions)
    {
        Dictionary<Vector3Int, List<int>> grid = new();
        for (int index = 0; index < positions.Length; index++)
        {
            Vector3Int cell = ToCell(positions[index]);
            if (!grid.TryGetValue(cell, out List<int> cellIndices))
            {
                cellIndices = new List<int>();
                grid.Add(cell, cellIndices);
            }

            cellIndices.Add(index);
        }

        return grid;
    }

    private static Vector3Int ToCell(Vector3 position)
    {
        return new Vector3Int(
            Mathf.FloorToInt(position.x / GridCellSize),
            Mathf.FloorToInt(position.y / GridCellSize),
            Mathf.FloorToInt(position.z / GridCellSize));
    }

    /// <summary>
    /// 최대 탐색 거리 안에서 가장 가까운 몸 정점을 가까운 순서대로 최대 NearestSampleCount개 찾습니다.
    /// 격자를 안쪽 고리부터 넓혀 가며, 남은 고리의 점이 지금 찾은 점보다 가까울 수 없으면 멈춥니다.
    /// </summary>
    private int FindNearest(
        Dictionary<Vector3Int, List<int>> grid,
        Vector3[] positions,
        Vector3 origin,
        int[] nearestIndices,
        float[] nearestSqrDistances)
    {
        int foundCount = 0;
        float maxSqrDistance = maxSearchDistance * maxSearchDistance;
        Vector3Int centerCell = ToCell(origin);
        int maxRing = Mathf.CeilToInt(maxSearchDistance / GridCellSize) + 1;

        for (int ring = 0; ring <= maxRing; ring++)
        {
            for (int x = -ring; x <= ring; x++)
            {
                for (int y = -ring; y <= ring; y++)
                {
                    for (int z = -ring; z <= ring; z++)
                    {
                        // 이번 고리의 껍데기 칸만 확인합니다. 안쪽 칸은 이전 고리에서 이미 확인했습니다.
                        if (Mathf.Max(Mathf.Abs(x), Mathf.Max(Mathf.Abs(y), Mathf.Abs(z))) != ring ||
                            !grid.TryGetValue(centerCell + new Vector3Int(x, y, z), out List<int> cellIndices))
                        {
                            continue;
                        }

                        foreach (int candidate in cellIndices)
                        {
                            float sqrDistance = (positions[candidate] - origin).sqrMagnitude;
                            if (sqrDistance <= maxSqrDistance)
                            {
                                InsertNearest(candidate, sqrDistance, nearestIndices, nearestSqrDistances, ref foundCount);
                            }
                        }
                    }
                }
            }

            // 다음 고리부터의 점은 원점에서 최소 ring * 칸 크기만큼 떨어져 있습니다.
            float coveredDistance = ring * GridCellSize;
            if (foundCount == NearestSampleCount &&
                nearestSqrDistances[foundCount - 1] <= coveredDistance * coveredDistance)
            {
                break;
            }
        }

        return foundCount;
    }

    private static void InsertNearest(
        int candidate,
        float sqrDistance,
        int[] nearestIndices,
        float[] nearestSqrDistances,
        ref int foundCount)
    {
        if (foundCount < NearestSampleCount)
        {
            foundCount++;
        }
        else if (sqrDistance >= nearestSqrDistances[foundCount - 1])
        {
            return;
        }

        int slot = foundCount - 1;
        while (slot > 0 && nearestSqrDistances[slot - 1] > sqrDistance)
        {
            nearestSqrDistances[slot] = nearestSqrDistances[slot - 1];
            nearestIndices[slot] = nearestIndices[slot - 1];
            slot--;
        }

        nearestSqrDistances[slot] = sqrDistance;
        nearestIndices[slot] = candidate;
    }

    /// <summary>
    /// 다리 본 가중치를 허벅지와 Hips로 나눕니다. 코트 자락이 다리를 그대로 따라가면 걸을 때 찢어지듯 늘어나기 때문입니다.
    /// </summary>
    private void ApplyLegWeightRatio(
        Animator animator,
        Transform[] bones,
        Dictionary<int, float>[] vertexWeights)
    {
        if (animator == null || !animator.isHuman)
        {
            Debug.LogWarning($"{nameof(MonsterClothingSkinBinderWindow)}: 몸에 Humanoid Animator가 없어 다리 본 처리를 건너뜁니다.", bodyRenderer);
            return;
        }

        int hipsIndex = IndexOfBone(bones, animator.GetBoneTransform(HumanBodyBones.Hips));
        if (hipsIndex < 0)
        {
            Debug.LogWarning($"{nameof(MonsterClothingSkinBinderWindow)}: 몸 렌더러의 본 목록에 Hips가 없어 다리 본 처리를 건너뜁니다.", bodyRenderer);
            return;
        }

        // 다리 본 인덱스 → 같은 쪽 허벅지 본 인덱스
        Dictionary<int, int> legToUpperLeg = new();
        AddLegBones(animator, bones, LeftLegBones, legToUpperLeg);
        AddLegBones(animator, bones, RightLegBones, legToUpperLeg);

        Dictionary<int, float> movedWeights = new();
        foreach (Dictionary<int, float> weights in vertexWeights)
        {
            movedWeights.Clear();
            foreach (KeyValuePair<int, int> legBone in legToUpperLeg)
            {
                if (!weights.Remove(legBone.Key, out float legWeight))
                {
                    continue;
                }

                AddWeight(movedWeights, legBone.Value, legWeight * legWeightRatio);
                AddWeight(movedWeights, hipsIndex, legWeight * (1f - legWeightRatio));
            }

            foreach (KeyValuePair<int, float> moved in movedWeights)
            {
                AddWeight(weights, moved.Key, moved.Value);
            }
        }
    }

    private static void AddLegBones(
        Animator animator,
        Transform[] bones,
        HumanBodyBones[] legBones,
        Dictionary<int, int> legToUpperLeg)
    {
        // legBones의 첫 항목이 허벅지입니다.
        int upperLegIndex = IndexOfBone(bones, animator.GetBoneTransform(legBones[0]));
        if (upperLegIndex < 0)
        {
            return;
        }

        foreach (HumanBodyBones legBone in legBones)
        {
            int boneIndex = IndexOfBone(bones, animator.GetBoneTransform(legBone));
            if (boneIndex >= 0)
            {
                legToUpperLeg[boneIndex] = upperLegIndex;
            }
        }
    }

    /// <summary>
    /// 같은 위치 정점을 하나로 묶은 뒤, 삼각형으로 이어진 이웃끼리 가중치를 평균합니다.
    /// 반복 횟수가 0이어도 같은 위치 정점의 가중치는 맞춰서 UV 경계가 갈라지지 않게 합니다.
    /// </summary>
    private void SmoothWeights(
        Mesh mesh,
        Vector3[] vertices,
        Dictionary<int, float>[] vertexWeights)
    {
        int[] groupOfVertex = new int[vertices.Length];
        Dictionary<Vector3Int, int> groupLookup = new();
        List<List<int>> groupMembers = new();
        for (int index = 0; index < vertices.Length; index++)
        {
            Vector3 position = vertices[index] / WeldPrecision;
            Vector3Int key = new(
                Mathf.RoundToInt(position.x),
                Mathf.RoundToInt(position.y),
                Mathf.RoundToInt(position.z));
            if (!groupLookup.TryGetValue(key, out int group))
            {
                group = groupMembers.Count;
                groupLookup.Add(key, group);
                groupMembers.Add(new List<int>());
            }

            groupOfVertex[index] = group;
            groupMembers[group].Add(index);
        }

        int groupCount = groupMembers.Count;
        Dictionary<int, float>[] groupWeights = new Dictionary<int, float>[groupCount];
        for (int group = 0; group < groupCount; group++)
        {
            Dictionary<int, float> averaged = new();
            List<int> members = groupMembers[group];
            foreach (int member in members)
            {
                AddScaled(averaged, vertexWeights[member], 1f / members.Count);
            }

            groupWeights[group] = averaged;
        }

        HashSet<int>[] neighbors = new HashSet<int>[groupCount];
        for (int group = 0; group < groupCount; group++)
        {
            neighbors[group] = new HashSet<int>();
        }

        for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
        {
            if (mesh.GetTopology(subMesh) != MeshTopology.Triangles)
            {
                continue;
            }

            int[] triangles = mesh.GetTriangles(subMesh);
            for (int index = 0; index + 2 < triangles.Length; index += 3)
            {
                int a = groupOfVertex[triangles[index]];
                int b = groupOfVertex[triangles[index + 1]];
                int c = groupOfVertex[triangles[index + 2]];
                LinkNeighbors(neighbors, a, b);
                LinkNeighbors(neighbors, b, c);
                LinkNeighbors(neighbors, c, a);
            }
        }

        for (int iteration = 0; iteration < smoothingIterations; iteration++)
        {
            EditorUtility.DisplayProgressBar(
                "Clothing Skin Binder",
                $"가중치 스무딩 중 ({iteration + 1}/{smoothingIterations})",
                (float)iteration / smoothingIterations);

            Dictionary<int, float>[] smoothed = new Dictionary<int, float>[groupCount];
            for (int group = 0; group < groupCount; group++)
            {
                Dictionary<int, float> result = new();
                HashSet<int> groupNeighbors = neighbors[group];
                if (groupNeighbors.Count == 0)
                {
                    AddScaled(result, groupWeights[group], 1f);
                }
                else
                {
                    // 자기 가중치 절반, 이웃 평균 절반으로 섞습니다.
                    AddScaled(result, groupWeights[group], 0.5f);
                    float neighborShare = 0.5f / groupNeighbors.Count;
                    foreach (int neighbor in groupNeighbors)
                    {
                        AddScaled(result, groupWeights[neighbor], neighborShare);
                    }
                }

                Normalize(result);
                smoothed[group] = result;
            }

            groupWeights = smoothed;
        }

        for (int index = 0; index < vertices.Length; index++)
        {
            vertexWeights[index] = groupWeights[groupOfVertex[index]];
        }
    }

    private static void LinkNeighbors(HashSet<int>[] neighbors, int from, int to)
    {
        if (from == to)
        {
            return;
        }

        neighbors[from].Add(to);
        neighbors[to].Add(from);
    }

    private static int GetFallbackBoneIndex(Animator animator, Transform[] bones)
    {
        if (animator != null && animator.isHuman)
        {
            int hipsIndex = IndexOfBone(bones, animator.GetBoneTransform(HumanBodyBones.Hips));
            if (hipsIndex >= 0)
            {
                return hipsIndex;
            }
        }

        return 0;
    }

    private static int IndexOfBone(Transform[] bones, Transform bone)
    {
        return bone == null ? -1 : System.Array.IndexOf(bones, bone);
    }

    private static Matrix4x4 BlendSkinMatrix(Matrix4x4[] skinMatrices, BoneWeight boneWeight)
    {
        Matrix4x4 blended = new();
        AddScaledMatrix(ref blended, skinMatrices[boneWeight.boneIndex0], boneWeight.weight0);
        AddScaledMatrix(ref blended, skinMatrices[boneWeight.boneIndex1], boneWeight.weight1);
        AddScaledMatrix(ref blended, skinMatrices[boneWeight.boneIndex2], boneWeight.weight2);
        AddScaledMatrix(ref blended, skinMatrices[boneWeight.boneIndex3], boneWeight.weight3);
        return blended;
    }

    private static void AddScaledMatrix(ref Matrix4x4 target, Matrix4x4 source, float scale)
    {
        if (scale <= 0f)
        {
            return;
        }

        for (int element = 0; element < 16; element++)
        {
            target[element] += source[element] * scale;
        }
    }

    private static void AddBoneWeight(Dictionary<int, float> weights, BoneWeight boneWeight, float scale)
    {
        AddWeight(weights, boneWeight.boneIndex0, boneWeight.weight0 * scale);
        AddWeight(weights, boneWeight.boneIndex1, boneWeight.weight1 * scale);
        AddWeight(weights, boneWeight.boneIndex2, boneWeight.weight2 * scale);
        AddWeight(weights, boneWeight.boneIndex3, boneWeight.weight3 * scale);
    }

    private static void AddScaled(Dictionary<int, float> target, Dictionary<int, float> source, float scale)
    {
        foreach (KeyValuePair<int, float> pair in source)
        {
            AddWeight(target, pair.Key, pair.Value * scale);
        }
    }

    private static void AddWeight(Dictionary<int, float> weights, int boneIndex, float weight)
    {
        if (weight <= 0f)
        {
            return;
        }

        weights.TryGetValue(boneIndex, out float current);
        weights[boneIndex] = current + weight;
    }

    private static void Normalize(Dictionary<int, float> weights)
    {
        float total = 0f;
        foreach (float weight in weights.Values)
        {
            total += weight;
        }

        if (total <= 0f)
        {
            return;
        }

        List<int> boneIndices = new(weights.Keys);
        foreach (int boneIndex in boneIndices)
        {
            weights[boneIndex] /= total;
        }
    }

    /// <summary>
    /// 가중치가 큰 본 최대 4개만 남기고 합이 1이 되도록 맞춥니다.
    /// </summary>
    private static BoneWeight ToBoneWeight(Dictionary<int, float> weights, int fallbackBoneIndex)
    {
        List<KeyValuePair<int, float>> sorted = new();
        foreach (KeyValuePair<int, float> pair in weights)
        {
            if (pair.Value >= MinBoneWeight)
            {
                sorted.Add(pair);
            }
        }

        if (sorted.Count == 0)
        {
            return new BoneWeight { boneIndex0 = fallbackBoneIndex, weight0 = 1f };
        }

        sorted.Sort((left, right) => right.Value.CompareTo(left.Value));
        int count = Mathf.Min(MaxBonesPerVertex, sorted.Count);
        float total = 0f;
        for (int index = 0; index < count; index++)
        {
            total += sorted[index].Value;
        }

        BoneWeight boneWeight = new();
        for (int index = 0; index < count; index++)
        {
            int boneIndex = sorted[index].Key;
            float weight = sorted[index].Value / total;
            switch (index)
            {
                case 0:
                    boneWeight.boneIndex0 = boneIndex;
                    boneWeight.weight0 = weight;
                    break;
                case 1:
                    boneWeight.boneIndex1 = boneIndex;
                    boneWeight.weight1 = weight;
                    break;
                case 2:
                    boneWeight.boneIndex2 = boneIndex;
                    boneWeight.weight2 = weight;
                    break;
                default:
                    boneWeight.boneIndex3 = boneIndex;
                    boneWeight.weight3 = weight;
                    break;
            }
        }

        return boneWeight;
    }

    /// <summary>
    /// 같은 경로에 에셋이 있으면 내용만 덮어써서 프리펩의 기존 참조를 유지합니다.
    /// </summary>
    private static Mesh SaveMeshAsset(Mesh mesh, string assetPath)
    {
        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(mesh, assetPath);
        }
        else
        {
            EditorUtility.CopySerialized(mesh, existing);
            DestroyImmediate(mesh);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssets();
            // 덮어쓴 메시는 메모리의 스키닝 내부 데이터가 옛 내용으로 남아 엉뚱한 자세로 그려지므로,
            // 메모리에서 내린 뒤 디스크에서 다시 읽어 새 내용으로 그리게 합니다.
            Resources.UnloadAsset(existing);
            return AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
        }

        AssetDatabase.SaveAssets();
        return mesh;
    }

    private GameObject CreateOrUpdateSkinnedObject(string objectName, Mesh mesh)
    {
        Transform bodyTransform = bodyRenderer.transform;
        Transform parent = bodyTransform.parent;
        Transform existing = parent != null ? parent.Find(objectName) : null;

        GameObject skinnedObject;
        if (existing != null)
        {
            skinnedObject = existing.gameObject;
        }
        else
        {
            // Prefab Mode에서도 프리펩 쪽 씬에 만들어지도록 몸과 같은 씬으로 먼저 옮깁니다.
            skinnedObject = new GameObject(objectName);
            SceneManager.MoveGameObjectToScene(skinnedObject, bodyRenderer.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(skinnedObject, UndoName);
            Undo.SetTransformParent(skinnedObject.transform, parent, UndoName);
            skinnedObject.transform.SetLocalPositionAndRotation(
                bodyTransform.localPosition,
                bodyTransform.localRotation);
            skinnedObject.transform.localScale = bodyTransform.localScale;
            skinnedObject.layer = bodyRenderer.gameObject.layer;
        }

        SkinnedMeshRenderer skinnedRenderer = skinnedObject.GetComponent<SkinnedMeshRenderer>();
        if (skinnedRenderer == null)
        {
            skinnedRenderer = Undo.AddComponent<SkinnedMeshRenderer>(skinnedObject);
        }
        else
        {
            Undo.RecordObject(skinnedRenderer, UndoName);
        }

        skinnedRenderer.sharedMesh = mesh;
        skinnedRenderer.bones = bodyRenderer.bones;
        skinnedRenderer.rootBone = bodyRenderer.rootBone;
        skinnedRenderer.sharedMaterials = clothingRenderer.sharedMaterials;
        skinnedRenderer.quality = bodyRenderer.quality;
        skinnedRenderer.updateWhenOffscreen = bodyRenderer.updateWhenOffscreen;
        skinnedRenderer.shadowCastingMode = clothingRenderer.shadowCastingMode;
        skinnedRenderer.receiveShadows = clothingRenderer.receiveShadows;

        Bounds bounds = bodyRenderer.localBounds;
        bounds.Expand(bounds.size * BoundsPadding);
        skinnedRenderer.localBounds = bounds;
        return skinnedObject;
    }

    /// <summary>
    /// 메시를 스크립트에서 읽을 수 있도록 FBX의 Read/Write를 잠시 켭니다. 켠 경로는 끝난 뒤 되돌립니다.
    /// </summary>
    private static void EnsureReadable(Mesh mesh, List<string> restorePaths)
    {
        if (mesh == null || mesh.isReadable)
        {
            return;
        }

        string assetPath = AssetDatabase.GetAssetPath(mesh);
        if (restorePaths.Contains(assetPath) ||
            AssetImporter.GetAtPath(assetPath) is not ModelImporter importer ||
            importer.isReadable)
        {
            return;
        }

        importer.isReadable = true;
        importer.SaveAndReimport();
        restorePaths.Add(assetPath);
    }

    private static void RestoreReadable(List<string> restorePaths)
    {
        foreach (string assetPath in restorePaths)
        {
            if (AssetImporter.GetAtPath(assetPath) is ModelImporter importer && importer.isReadable)
            {
                importer.isReadable = false;
                importer.SaveAndReimport();
            }
        }
    }
}
#endif
