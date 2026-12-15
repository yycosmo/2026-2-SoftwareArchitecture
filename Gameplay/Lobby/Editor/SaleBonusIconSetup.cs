using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore;

/// <summary>
/// [의뢰 추가보수 연출] 판매 연출의 추가보수 +금액 뒤에 붙일 엄지척 아이콘을 준비하고 연결합니다.
/// 1. Assets/ArtUI/Sale/ThumbsUp.png를 스프라이트(Single)로 가져오도록 설정합니다.
/// 2. 그 그림으로 TMP 스프라이트 묶음(ThumbsUp.asset)을 Unity 기본 메뉴(Assets/Create/TextMeshPro/Sprite Asset)로 만들고,
///    아이콘이 글자 줄에 맞게 앉도록 위치·간격을 맞춥니다. 이미 있으면 다시 만들지 않습니다.
/// 3. 열려 있는 씬(Lobby)의 SalePlateSaleFeedback에 스프라이트 묶음을 연결하고 씬을 변경됨으로 표시합니다. 저장은 사용자가 합니다.
/// </summary>
public static class SaleBonusIconSetup
{
    private const string MenuPath = "Tools/Sale/1. 의뢰 추가보수 엄지척 아이콘 만들고 연결";
    private const string LogPrefix = "[SaleBonusIcon]";
    private const string TexturePath = "Assets/ArtUI/Sale/ThumbsUp.png";
    private const string SpriteAssetPath = "Assets/ArtUI/Sale/ThumbsUp.asset";

    // 아이콘 아랫부분을 글자 기준선 아래로 내릴 비율입니다. 숫자와 세로 가운데가 비슷하게 맞도록 살짝 내립니다.
    private const float BelowBaselineRatio = 0.15f;

    [MenuItem(MenuPath)]
    public static void SetupFromMenu()
    {
        Texture2D texture = PrepareTexture();
        if (texture == null)
        {
            return;
        }

        TMP_SpriteAsset spriteAsset = EnsureSpriteAsset(texture);
        if (spriteAsset == null)
        {
            return;
        }

        LinkInOpenScenes(spriteAsset);
    }

    // 그림을 투명 배경 스프라이트(Single, 밉맵 없음)로 가져오게 합니다. 바뀐 설정이 있을 때만 다시 가져옵니다.
    private static Texture2D PrepareTexture()
    {
        if (AssetImporter.GetAtPath(TexturePath) is not TextureImporter importer)
        {
            Debug.LogError($"{LogPrefix} '{TexturePath}' 그림을 찾지 못했습니다.");
            return null;
        }

        bool changed =
            importer.textureType != TextureImporterType.Sprite ||
            importer.spriteImportMode != SpriteImportMode.Single ||
            importer.mipmapEnabled ||
            !importer.alphaIsTransparency;
        if (changed)
        {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
    }

    // TMP 기본 메뉴로 스프라이트 묶음을 만듭니다. 그 메뉴는 선택한 그림을 대상으로 하므로 먼저 그림을 선택합니다.
    private static TMP_SpriteAsset EnsureSpriteAsset(Texture2D texture)
    {
        TMP_SpriteAsset spriteAsset = AssetDatabase.LoadAssetAtPath<TMP_SpriteAsset>(SpriteAssetPath);
        if (spriteAsset != null)
        {
            return spriteAsset;
        }

        Object previousSelection = Selection.activeObject;
        Selection.activeObject = texture;
        bool executed = EditorApplication.ExecuteMenuItem("Assets/Create/TextMeshPro/Sprite Asset");
        Selection.activeObject = previousSelection;

        spriteAsset = AssetDatabase.LoadAssetAtPath<TMP_SpriteAsset>(SpriteAssetPath);
        if (!executed || spriteAsset == null || spriteAsset.spriteGlyphTable.Count == 0)
        {
            Debug.LogError(
                $"{LogPrefix} TMP 스프라이트 묶음을 만들지 못했습니다. '{TexturePath}'를 우클릭해 Create/TextMeshPro/Sprite Asset으로 직접 만든 뒤 메뉴를 다시 실행하세요.");
            return null;
        }

        // 기본값은 그림 가운데가 기준선에 오므로, 아랫부분만 살짝 기준선 아래로 내려 숫자 옆에 나란히 앉게 합니다.
        TMP_SpriteGlyph glyph = spriteAsset.spriteGlyphTable[0];
        float width = glyph.glyphRect.width;
        float height = glyph.glyphRect.height;
        glyph.metrics = new GlyphMetrics(width, height, 0f, height * (1f - BelowBaselineRatio), width);
        spriteAsset.UpdateLookupTables();
        EditorUtility.SetDirty(spriteAsset);
        AssetDatabase.SaveAssets();
        Debug.Log($"{LogPrefix} '{SpriteAssetPath}' TMP 스프라이트 묶음을 만들었습니다(아이콘 이름: {texture.name}).");
        return spriteAsset;
    }

    // 열려 있는 씬의 판매 연출에 스프라이트 묶음을 연결합니다. 판매 연출은 Lobby 씬에 있습니다.
    private static void LinkInOpenScenes(TMP_SpriteAsset spriteAsset)
    {
        SalePlateSaleFeedback[] feedbacks = Object.FindObjectsByType<SalePlateSaleFeedback>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (feedbacks.Length == 0)
        {
            Debug.LogWarning($"{LogPrefix} 열린 씬에 SalePlateSaleFeedback이 없습니다. Lobby 씬을 열고 메뉴를 다시 실행하세요.");
            return;
        }

        foreach (SalePlateSaleFeedback feedback in feedbacks)
        {
            SerializedObject feedbackObject = new(feedback);
            feedbackObject.FindProperty("bonusIconSpriteAsset").objectReferenceValue = spriteAsset;
            feedbackObject.ApplyModifiedProperties();
            Scene scene = feedback.gameObject.scene;
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log($"{LogPrefix} {scene.name} 씬의 '{feedback.name}' 판매 연출에 엄지척 아이콘을 연결했습니다. 씬을 저장하세요.", feedback);
        }
    }
}
