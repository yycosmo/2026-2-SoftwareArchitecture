using System;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터] Editor 생성 도구(RetroDesktopPrefabBuilder, LobbyMarketAssetBuilder, LobbyComputerSceneBuilder)가 함께 쓰는 도우미입니다.
/// 비공개 직렬화 필드 설정, 폴더·재질 생성, 단순 도형 생성을 담당합니다.
/// </summary>
public static class LobbyComputerEditorUtility
{
    public const string MenuRoot = "Tools/Lobby Computer/";
    public const string ArtFolder = "Assets/ArtUI/LobbyComputer";
    public const string MaterialFolder = "Assets/Materials/LobbyComputer";

    /// <summary>
    /// "Assets/A/B" 형식 경로의 폴더를 없으면 만듭니다.
    /// </summary>
    public static void EnsureFolder(string folderPath)
    {
        if (AssetDatabase.IsValidFolder(folderPath))
        {
            return;
        }

        string parent = Path.GetDirectoryName(folderPath)?.Replace('\\', '/');
        string leaf = Path.GetFileName(folderPath);
        if (!string.IsNullOrEmpty(parent))
        {
            EnsureFolder(parent);
        }

        AssetDatabase.CreateFolder(parent, leaf);
    }

    /// <summary>
    /// 모니터 화면과 표지판에 쓸 폰트입니다. 화면 문구를 영어로 쓰므로 TMP 기본 폰트(TMP Settings의 Default Font Asset)를 씁니다.
    /// </summary>
    public static TMP_FontAsset LoadScreenFont()
    {
        TMP_FontAsset font = TMP_Settings.defaultFontAsset;
        if (font == null)
        {
            Debug.LogWarning("[LobbyComputer] TMP Settings에 기본 폰트가 없어 텍스트 폰트를 비워 둡니다.");
        }

        return font;
    }

    // ---- 비공개 직렬화 필드 설정 ----

    public static void Set(UnityEngine.Object target, string fieldName, Action<SerializedProperty> apply)
    {
        if (target == null)
        {
            return;
        }

        SerializedObject serializedObject = new(target);
        SerializedProperty property = serializedObject.FindProperty(fieldName);
        if (property == null)
        {
            Debug.LogError($"[LobbyComputer] {target.GetType().Name}에서 '{fieldName}' 필드를 찾지 못했습니다.", target);
            return;
        }

        apply(property);
        serializedObject.ApplyModifiedPropertiesWithoutUndo();
    }

    public static void SetRef(UnityEngine.Object target, string fieldName, UnityEngine.Object value) =>
        Set(target, fieldName, property => property.objectReferenceValue = value);

    public static void SetInt(UnityEngine.Object target, string fieldName, int value) =>
        Set(target, fieldName, property => property.intValue = value);

    public static void SetFloat(UnityEngine.Object target, string fieldName, float value) =>
        Set(target, fieldName, property => property.floatValue = value);

    public static void SetString(UnityEngine.Object target, string fieldName, string value) =>
        Set(target, fieldName, property => property.stringValue = value);

    public static void SetColor(UnityEngine.Object target, string fieldName, Color value) =>
        Set(target, fieldName, property => property.colorValue = value);

    public static void SetRefArray(UnityEngine.Object target, string fieldName, UnityEngine.Object[] values) =>
        Set(target, fieldName, property =>
        {
            property.arraySize = values.Length;
            for (int index = 0; index < values.Length; index++)
            {
                property.GetArrayElementAtIndex(index).objectReferenceValue = values[index];
            }
        });

    // ---- 재질과 단순 도형 ----

    /// <summary>
    /// URP Lit 단색 재질을 경로에 만들거나 이미 있으면 그대로 불러옵니다.
    /// </summary>
    public static Material GetOrCreateLitMaterial(string fileName, Color color)
    {
        EnsureFolder(MaterialFolder);
        string path = $"{MaterialFolder}/{fileName}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
        {
            return material;
        }

        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        material = new Material(shader) { color = color };
        if (material.HasProperty("_BaseColor"))
        {
            material.SetColor("_BaseColor", color);
        }

        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    /// <summary>
    /// 단순 상자 모양을 만듭니다. keepCollider가 false면 기본 BoxCollider를 지워 시선·물리 판정에 끼지 않게 합니다.
    /// </summary>
    public static GameObject CreateBox(
        string name,
        Transform parent,
        Vector3 localPosition,
        Vector3 localScale,
        Material material,
        bool keepCollider)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.transform.SetParent(parent, false);
        box.transform.localPosition = localPosition;
        box.transform.localRotation = Quaternion.identity;
        box.transform.localScale = localScale;
        if (box.TryGetComponent(out MeshRenderer renderer) && material != null)
        {
            renderer.sharedMaterial = material;
        }

        if (!keepCollider && box.TryGetComponent(out Collider collider))
        {
            UnityEngine.Object.DestroyImmediate(collider);
        }

        return box;
    }

    public static GameObject CreateEmpty(string name, Transform parent, Vector3 localPosition)
    {
        GameObject created = new(name);
        created.transform.SetParent(parent, false);
        created.transform.localPosition = localPosition;
        return created;
    }

    public static void SetLayerRecursively(GameObject root, int layer)
    {
        if (layer < 0)
        {
            return;
        }

        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            child.gameObject.layer = layer;
        }
    }

    /// <summary>
    /// 클래스 이름으로 MonoScript 에셋을 찾습니다. 프리팹 컴포넌트의 스크립트를 바꿀 때 씁니다.
    /// </summary>
    public static MonoScript FindMonoScript(Type type)
    {
        foreach (string guid in AssetDatabase.FindAssets($"t:MonoScript {type.Name}"))
        {
            MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(guid));
            if (script != null && script.GetClass() == type)
            {
                return script;
            }
        }

        return null;
    }

    public static T FindFirstAsset<T>() where T : UnityEngine.Object
    {
        foreach (string guid in AssetDatabase.FindAssets($"t:{typeof(T).Name}"))
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid));
            if (asset != null)
            {
                return asset;
            }
        }

        return null;
    }
}
