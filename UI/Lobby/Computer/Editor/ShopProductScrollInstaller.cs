using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터 구매] 이미 만든 모니터 화면 프리팹(LobbyComputerScreen)의 구매 사이트 상품 카드 격자에 세로 스크롤을 덧붙입니다.
/// 상품이 늘어 카드가 페이지 아래로 삐져나오는 문제를 고칩니다. 격자를 ProductScroll(ScrollRect + Viewport + 스크롤바)로 감쌀 뿐이라
/// ShopSitePage 연결과 카드 원본은 그대로 둡니다.
/// 프리팹을 다시 만들면 내부 오브젝트 ID가 바뀌어 씬 연결과 손으로 고친 내용이 사라지므로, TreasureHunterAppInstaller처럼 프리팹을 열어 제자리에서 더합니다.
/// 이미 스크롤이 있으면 아무것도 하지 않습니다.
/// </summary>
public static class ShopProductScrollInstaller
{
    [MenuItem(LobbyComputerEditorUtility.MenuRoot + "7. 구매 사이트 상품 목록에 스크롤 넣기")]
    public static void InstallFromMenu()
    {
        string path = RetroDesktopPrefabBuilder.PrefabPath;
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
        {
            Debug.LogWarning($"[LobbyComputer] '{path}'가 없어 스크롤을 넣을 화면 프리팹이 없습니다.");
            return;
        }

        GameObject contents = PrefabUtility.LoadPrefabContents(path);
        try
        {
            ShopSitePage shopPage = contents.GetComponentInChildren<ShopSitePage>(true);
            if (shopPage == null)
            {
                Debug.LogError("[LobbyComputer] 화면 프리팹에서 구매 사이트(ShopSitePage)를 찾지 못했습니다.");
                return;
            }

            RectTransform products = new SerializedObject(shopPage)
                .FindProperty("productContainer")
                .objectReferenceValue as RectTransform;
            if (products == null)
            {
                Debug.LogError("[LobbyComputer] 구매 사이트의 상품 카드 부모(productContainer)가 연결되어 있지 않습니다.");
                return;
            }

            if (products.GetComponentInParent<ScrollRect>(true) != null)
            {
                Debug.Log("[LobbyComputer] 구매 사이트 상품 목록에 스크롤이 이미 있어 넣지 않았습니다.");
                return;
            }

            RetroDesktopPrefabBuilder.PrepareResources();
            RetroDesktopPrefabBuilder.WrapProductsInScroll(products);

            PrefabUtility.SaveAsPrefabAsset(contents, path);
            Debug.Log("[LobbyComputer] 구매 사이트 상품 목록을 스크롤 영역(ProductScroll)으로 감쌌습니다.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    [MenuItem(LobbyComputerEditorUtility.MenuRoot + "7. 구매 사이트 상품 목록에 스크롤 넣기", true)]
    private static bool ValidateInstall()
    {
        // 플레이 중에는 프리팹 변경이 섞이지 않도록 메뉴를 끕니다.
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }
}
