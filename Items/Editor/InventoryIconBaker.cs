using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 아이템 정의의 프리팹을 미리보기 씬에서 촬영해 인벤토리 아이콘 PNG로 저장하고 정의에 연결합니다.
/// 아이콘이 비었거나 이 도구가 만든 아이콘인 정의만 굽고, 손으로 넣은 아이콘은 덮어쓰지 않습니다.
/// </summary>
public static class InventoryIconBaker
{
    const string MenuPath = "Tools/Items/Bake Inventory Icons";
    const string IconFolder = "Assets/ArtUI/ItemIcons";
    const int IconSize = 256;

    // 직교 카메라 반높이(1)에 대해 모델 실루엣의 긴 쪽 반폭이 차지할 비율입니다.
    // 핫바는 아이콘 칸이 슬롯과 같은 크기라, 슬롯 테두리와 여백이 남도록 PNG 안에 여유를 둡니다.
    const float TargetHalfExtent = 0.8f;
    const float MinimumModelExtent = 0.001f;
    // 카메라는 +Z를 봅니다. 모델 앞면(+Z)이 카메라를 향하게 Y로 돌린 뒤 왼쪽 위 주광 쪽으로 35° 비끼고,
    // 화면 가로축으로 윗면을 카메라 쪽에 기울여 위에서 내려다본 3/4 시점으로 찍습니다.
    const float ViewYaw = 215f;
    const float ViewPitch = 20f;

    // 어두운 재질도 검은 슬롯 배경에서 형태가 보이도록 왼쪽 위 앞 주광, 뒤쪽 테두리광, 그림자 면 주변광으로 찍습니다.
    // 더 세게 하면 흰 수정처럼 밝은 아이템이 하얗게 날아갑니다.
    static readonly Vector3 KeyLightEulerAngles = new(30f, 20f, 0f);
    static readonly Vector3 RimLightEulerAngles = new(30f, 210f, 0f);
    const float KeyLightIntensity = 2f;
    const float RimLightIntensity = 2f;
    static readonly Color AmbientColor = new(0.6f, 0.6f, 0.6f, 0f);

    // 검은 수정처럼 텍스처 자체가 검은 아이템은 조명으로 밝아지지 않으므로, 실루엣 바깥에 옅은 테두리를 둘러 윤곽을 남깁니다.
    const int OutlineRadius = 3;
    const float OutlineAlpha = 0.4f;
    static readonly Color OutlineColor = new(0.85f, 0.85f, 0.85f, 1f);

    [MenuItem(MenuPath)]
    public static void BakeAll()
    {
        PreviewRenderUtility utility = new();
        RenderTexture renderTexture = new(
            IconSize,
            IconSize,
            24,
            RenderTextureFormat.ARGB32,
            RenderTextureReadWrite.sRGB);
        int bakedCount = 0;
        int skippedCount = 0;
        int failedCount = 0;

        try
        {
            Camera camera = utility.camera;
            camera.orthographic = true;
            camera.orthographicSize = 1f;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 20f;
            camera.cullingMask = ~0;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.transform.SetPositionAndRotation(
                new Vector3(0f, 0f, -10f),
                Quaternion.identity);
            SetLight(utility.lights[0], KeyLightEulerAngles, KeyLightIntensity);
            SetLight(utility.lights[1], RimLightEulerAngles, RimLightIntensity);
            utility.ambientColor = AmbientColor;

            Directory.CreateDirectory(IconFolder);
            foreach (string guid in AssetDatabase.FindAssets("t:ItemDefinition"))
            {
                ItemDefinition definition = AssetDatabase.LoadAssetAtPath<ItemDefinition>(
                    AssetDatabase.GUIDToAssetPath(guid));
                if (definition.InventoryIcon != null &&
                    !AssetDatabase.GetAssetPath(definition.InventoryIcon).StartsWith(IconFolder + "/"))
                {
                    skippedCount++;
                    continue;
                }

                if (definition.Prefab == null)
                {
                    Debug.LogWarning($"{nameof(InventoryIconBaker)}: 프리팹이 없어 아이콘을 굽지 않습니다: {definition.name}", definition);
                    failedCount++;
                    continue;
                }

                if (Bake(utility, renderTexture, definition))
                {
                    bakedCount++;
                }
                else
                {
                    failedCount++;
                }
            }
        }
        finally
        {
            utility.Cleanup();
            renderTexture.Release();
            Object.DestroyImmediate(renderTexture);
            AssetDatabase.SaveAssets();
        }

        Debug.Log($"{nameof(InventoryIconBaker)}: 구움 {bakedCount}, 손 아이콘 유지 {skippedCount}, 실패 {failedCount}");
    }

    static void SetLight(Light light, Vector3 eulerAngles, float intensity)
    {
        light.color = Color.white;
        light.intensity = intensity;
        light.transform.rotation = Quaternion.Euler(eulerAngles);
    }

    static bool Bake(
        PreviewRenderUtility utility,
        RenderTexture renderTexture,
        ItemDefinition definition)
    {
        GameObject instance = utility.InstantiatePrefabInScene(definition.Prefab.gameObject);
        Texture2D texture = new(IconSize, IconSize, TextureFormat.RGBA32, false, false);
        try
        {
            PrepareForIcon(instance);

            Transform root = instance.transform;
            root.SetPositionAndRotation(
                Vector3.zero,
                Quaternion.Euler(-ViewPitch, 0f, 0f) *
                Quaternion.Euler(0f, ViewYaw, 0f) *
                Quaternion.Euler(definition.InventoryPreviewEulerAngles));
            root.localScale = Vector3.one;
            if (!TryGetBounds(instance, out Bounds bounds))
            {
                Debug.LogWarning($"{nameof(InventoryIconBaker)}: 아이콘을 찍을 메시가 없습니다: {definition.name}", definition);
                return false;
            }

            // 렌더러 바운드는 돌린 메시 상자를 다시 감싼 상자라 대각선으로 놓인 긴 물체일수록 실루엣보다 훨씬 큽니다.
            // 바운드로 화면 안에 넣어 한 번 찍고, 찍힌 실루엣의 크기와 중심으로 다시 맞춰 찍습니다.
            root.localScale = Vector3.one *
                              (TargetHalfExtent /
                               Mathf.Max(Mathf.Max(bounds.extents.x, bounds.extents.y), MinimumModelExtent));
            TryGetBounds(instance, out bounds);
            root.position -= bounds.center;
            Render(utility, renderTexture, texture);
            if (!TryGetSilhouette(texture, out Rect silhouette))
            {
                Debug.LogWarning($"{nameof(InventoryIconBaker)}: 찍힌 모델이 화면에 없습니다: {definition.name}", definition);
                return false;
            }

            float fit = TargetHalfExtent * definition.InventoryPreviewScale /
                        Mathf.Max(Mathf.Max(silhouette.width, silhouette.height) * 0.5f, MinimumModelExtent);
            root.localScale *= fit;
            root.position = (root.position - (Vector3)silhouette.center) * fit;
            Render(utility, renderTexture, texture);

            string path = $"{IconFolder}/{definition.name}.png";
            WritePng(texture, path);
            AssignIcon(definition, ImportAsSprite(path));
            return true;
        }
        finally
        {
            Object.DestroyImmediate(instance);
            Object.DestroyImmediate(texture);
        }
    }

    // 인벤토리 슬롯에는 모델 표면만 보이도록 프리팹 안의 조명과 파티클·라인 같은 부가 렌더러를 끕니다.
    static void PrepareForIcon(GameObject instance)
    {
        foreach (Light light in instance.GetComponentsInChildren<Light>(true))
        {
            light.enabled = false;
        }

        foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>(true))
        {
            renderer.enabled = HasMesh(renderer);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }
    }

    static bool HasMesh(Renderer renderer)
    {
        return renderer switch
        {
            MeshRenderer => renderer.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null,
            SkinnedMeshRenderer skinned => skinned.sharedMesh != null,
            _ => false
        };
    }

    static bool TryGetBounds(GameObject instance, out Bounds bounds)
    {
        bounds = default;
        bool hasBounds = false;
        foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled)
            {
                continue;
            }

            if (hasBounds)
            {
                bounds.Encapsulate(renderer.bounds);
            }
            else
            {
                bounds = renderer.bounds;
                hasBounds = true;
            }
        }

        return hasBounds;
    }

    // 미리보기 RT는 HDR 선형 포맷이므로 sRGB 출력 텍스처로 옮겨 PNG 색을 맞춥니다.
    static void Render(PreviewRenderUtility utility, RenderTexture renderTexture, Texture2D texture)
    {
        utility.BeginPreview(new Rect(0f, 0f, IconSize, IconSize), GUIStyle.none);
        utility.Render(true);
        RenderTexture previous = RenderTexture.active;
        Graphics.Blit(utility.EndPreview(), renderTexture);
        RenderTexture.active = renderTexture;
        texture.ReadPixels(new Rect(0, 0, IconSize, IconSize), 0, 0);
        RenderTexture.active = previous;
    }

    // 모델이 그려진 픽셀 영역을 카메라 기준 월드 단위(화면 반높이 1)로 돌려줍니다.
    static bool TryGetSilhouette(Texture2D texture, out Rect silhouette)
    {
        Color32[] pixels = texture.GetPixels32();
        int minX = IconSize, minY = IconSize, maxX = -1, maxY = -1;
        for (int y = 0; y < IconSize; y++)
        {
            for (int x = 0; x < IconSize; x++)
            {
                if (pixels[y * IconSize + x].a == 0)
                {
                    continue;
                }

                minX = Mathf.Min(minX, x);
                maxX = Mathf.Max(maxX, x);
                minY = Mathf.Min(minY, y);
                maxY = Mathf.Max(maxY, y);
            }
        }

        const float unitsPerPixel = 2f / IconSize;
        silhouette = Rect.MinMaxRect(
            minX * unitsPerPixel - 1f,
            minY * unitsPerPixel - 1f,
            (maxX + 1) * unitsPerPixel - 1f,
            (maxY + 1) * unitsPerPixel - 1f);
        return maxX >= 0;
    }

    static void WritePng(Texture2D texture, string path)
    {
        texture.SetPixels(AddOutline(texture.GetPixels()));
        texture.Apply();
        File.WriteAllBytes(path, texture.EncodeToPNG());
    }

    // 실루엣을 OutlineRadius만큼 넓힌 테두리를 모델 뒤에 깔고, 바깥 끝 1~2px은 부드럽게 사라지게 합니다.
    // UI가 선형 공간에서 섞이므로 합성도 선형 값으로 합니다.
    static Color[] AddOutline(Color[] pixels)
    {
        Color[] result = new Color[pixels.Length];
        Color outlineLinear = OutlineColor.linear;
        for (int y = 0; y < IconSize; y++)
        {
            for (int x = 0; x < IconSize; x++)
            {
                float coverage = 0f;
                for (int dy = -OutlineRadius - 1; dy <= OutlineRadius + 1; dy++)
                {
                    for (int dx = -OutlineRadius - 1; dx <= OutlineRadius + 1; dx++)
                    {
                        int sx = x + dx;
                        int sy = y + dy;
                        if (sx < 0 || sx >= IconSize || sy < 0 || sy >= IconSize)
                        {
                            continue;
                        }

                        float falloff = Mathf.Clamp01((OutlineRadius + 1f - Mathf.Sqrt(dx * dx + dy * dy)) * 0.5f);
                        coverage = Mathf.Max(coverage, pixels[sy * IconSize + sx].a * falloff);
                    }
                }

                int index = y * IconSize + x;
                Color icon = pixels[index];
                float outline = coverage * OutlineAlpha * (1f - icon.a);
                float alpha = icon.a + outline;
                if (alpha <= 0f)
                {
                    result[index] = Color.clear;
                    continue;
                }

                Color iconLinear = icon.linear;
                Color mixed = new Color(
                    (iconLinear.r * icon.a + outlineLinear.r * outline) / alpha,
                    (iconLinear.g * icon.a + outlineLinear.g * outline) / alpha,
                    (iconLinear.b * icon.a + outlineLinear.b * outline) / alpha).gamma;
                mixed.a = alpha;
                result[index] = mixed;
            }
        }

        return result;
    }

    static Sprite ImportAsSprite(string path)
    {
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    static void AssignIcon(ItemDefinition definition, Sprite icon)
    {
        SerializedObject serializedDefinition = new(definition);
        serializedDefinition.FindProperty("inventoryIcon").objectReferenceValue = icon;
        serializedDefinition.ApplyModifiedPropertiesWithoutUndo();
    }
}
