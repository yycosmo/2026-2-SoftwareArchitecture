using UnityEditor;
using UnityEngine;

/// <summary>
/// 기능성 열쇠(Key.prefab, KeyItem)의 임시 큐브 모델을 LowPolyDungeons 팩의 Key 모델로 교체합니다.
/// KeyItem·NetworkObject 등 루트 구성은 건드리지 않고 VisualRoot 아래 표시 모델과 BoxCollider만 바꾸므로
/// 씬에 배치된 열쇠와 Key.asset 정의, 문 잠금 기능은 그대로 유지됩니다.
/// 이미 교체된 프리팹은 건너뛰므로 여러 번 실행해도 안전합니다.
/// </summary>
public static class DungeonKeyVisualApplier
{
    const string MenuPath = "Tools/Items/Apply Dungeon Key Model To Key Item";

    const string KeyPrefabPath = "Assets/Prefabs/Items/Key.prefab";
    const string SourceModelPath = "Assets/ThirdParty/LowPolyDungeons/Prefabs/Gold/Key.prefab";

    [MenuItem(MenuPath)]
    public static void Apply()
    {
        GameObject sourceModel = AssetDatabase.LoadAssetAtPath<GameObject>(SourceModelPath);
        if (sourceModel == null)
        {
            Debug.LogError($"[DungeonKeyApplier] 열쇠 모델 프리팹을 찾지 못했습니다: {SourceModelPath}");
            return;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(KeyPrefabPath);
        try
        {
            Transform visualRoot = root.transform.Find("VisualRoot");
            if (visualRoot == null)
            {
                Debug.LogError("[DungeonKeyApplier] Key.prefab에서 VisualRoot를 찾지 못했습니다.");
                return;
            }

            // 이미 열쇠 모델이 중첩돼 있으면 다시 바꾸지 않습니다.
            foreach (Transform child in visualRoot)
            {
                if (PrefabUtility.GetCorrespondingObjectFromOriginalSource(child.gameObject) == sourceModel)
                {
                    Debug.Log("[DungeonKeyApplier] 이미 던전 열쇠 모델이 적용돼 있어 건너뜁니다.");
                    return;
                }
            }

            // 임시 큐브 표시를 제거하고, 큐브 크기를 맞추려고 넣었던 비균등 스케일을 되돌립니다.
            Object.DestroyImmediate(visualRoot.GetComponent<MeshRenderer>());
            Object.DestroyImmediate(visualRoot.GetComponent<MeshFilter>());
            visualRoot.localScale = Vector3.one;

            // 원본 에셋 프리팹을 중첩해 에셋이 바뀌면 따라가게 합니다(수집품 프리팹과 같은 방식).
            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(sourceModel, visualRoot);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            foreach (Transform child in model.GetComponentsInChildren<Transform>(true))
            {
                child.gameObject.layer = root.layer;
            }

            // 비볼록 MeshCollider는 Rigidbody 아이템에 쓸 수 없어 끄고, 충돌은 VisualRoot의 BoxCollider가 맡습니다.
            foreach (MeshCollider meshCollider in model.GetComponentsInChildren<MeshCollider>(true))
            {
                meshCollider.enabled = false;
            }

            BoxCollider boxCollider = visualRoot.GetComponent<BoxCollider>();
            if (boxCollider == null)
            {
                boxCollider = visualRoot.gameObject.AddComponent<BoxCollider>();
            }

            Bounds bounds = CalculateLocalBounds(visualRoot, model);
            boxCollider.center = bounds.center;
            boxCollider.size = bounds.size;

            PrefabUtility.SaveAsPrefabAsset(root, KeyPrefabPath);
            Debug.Log("[DungeonKeyApplier] Key.prefab에 던전 열쇠 모델을 적용했습니다. " +
                      "아이콘은 Tools/Items/Bake Inventory Icons로 다시 구워 주세요.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>
    /// VisualRoot 기준으로 모델의 모든 메시를 감싸는 경계를 구합니다. BoxCollider 크기 계산에 씁니다.
    /// </summary>
    static Bounds CalculateLocalBounds(Transform space, GameObject model)
    {
        Bounds bounds = new(Vector3.zero, Vector3.zero);
        bool hasBounds = false;

        foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null)
            {
                continue;
            }

            Vector3 min = filter.sharedMesh.bounds.min;
            Vector3 max = filter.sharedMesh.bounds.max;

            // 메시 경계의 8개 꼭짓점을 VisualRoot 좌표로 옮겨 합칩니다.
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new(
                    (i & 1) == 0 ? min.x : max.x,
                    (i & 2) == 0 ? min.y : max.y,
                    (i & 4) == 0 ? min.z : max.z);
                Vector3 local = space.InverseTransformPoint(filter.transform.TransformPoint(corner));

                if (!hasBounds)
                {
                    bounds = new Bounds(local, Vector3.zero);
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(local);
                }
            }
        }

        return bounds;
    }
}
