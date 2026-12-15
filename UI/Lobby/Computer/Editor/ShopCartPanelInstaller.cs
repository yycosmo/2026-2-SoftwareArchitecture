using UnityEditor;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터 구매] 이미 만든 모니터 화면 프리팹(LobbyComputerScreen)의 구매 사이트를 장바구니 패널 화면으로 바꿉니다.
/// 오른쪽 Sidebar(Cart 제목·요약 글자·Checkout·Clear 버튼)를 지우고 담은 상품 줄 목록·Total·Purchase가 있는 패널로 다시 만들며,
/// 상품 카드 원본은 오브젝트를 그대로 두고 자리만 옮겨 수량(x2)을 오른쪽 위로, Add 버튼을 오른쪽 아래로 보내고 Remove 버튼을 지웁니다.
/// 프리팹을 통째로 다시 만들면 내부 오브젝트 ID가 바뀌어 씬 연결과 손으로 고친 내용이 사라지므로, 다른 설치 도구처럼 프리팹을 열어 제자리에서 바꿉니다.
/// 다시 실행하면 Sidebar를 지우고 다시 만들 뿐이라 결과가 같습니다.
/// 새로 생긴 글자(Remove all·Total·Purchase·Remove)의 번역·언어별 폰트는 Tools/Settings Language/1 → 3을 다시 실행해 붙입니다.
/// </summary>
public static class ShopCartPanelInstaller
{
    private const string MenuPath = LobbyComputerEditorUtility.MenuRoot + "8. 구매 사이트를 장바구니 패널 화면으로 바꾸기";

    [MenuItem(MenuPath)]
    public static void InstallFromMenu()
    {
        string path = RetroDesktopPrefabBuilder.PrefabPath;
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
        {
            Debug.LogWarning($"[LobbyComputer] '{path}'가 없어 장바구니 패널을 넣을 화면 프리팹이 없습니다.");
            return;
        }

        if (!EditorUtility.DisplayDialog(
                "로비 컴퓨터",
                "구매 사이트 오른쪽 장바구니 영역(Sidebar)을 새 장바구니 패널로 다시 만들고 상품 카드 배치를 바꿉니다. Sidebar 안에서 손으로 고친 내용은 사라집니다. 계속할까요?",
                "바꾸기",
                "취소"))
        {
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

            RetroDesktopPrefabBuilder.PrepareResources();
            RectTransform page = (RectTransform)shopPage.transform;

            // 같은 이름의 패널이 다른 페이지에도 있을 수 있으므로 구매 사이트 페이지 바로 아래의 Sidebar만 지웁니다.
            if (page.Find("Sidebar") is Transform oldSidebar)
            {
                Object.DestroyImmediate(oldSidebar.gameObject);
            }

            RetroDesktopPrefabBuilder.BuildCartSidebar(page, shopPage);

            ShopProductCard cardTemplate = new SerializedObject(shopPage)
                .FindProperty("productCardTemplate")
                .objectReferenceValue as ShopProductCard;
            if (cardTemplate != null)
            {
                RetroDesktopPrefabBuilder.ApplyProductCardLayout(cardTemplate);
            }
            else
            {
                Debug.LogWarning("[LobbyComputer] 구매 사이트의 상품 카드 원본(productCardTemplate)이 연결되어 있지 않아 카드 배치는 바꾸지 않았습니다.");
            }

            PrefabUtility.SaveAsPrefabAsset(contents, path);
            Debug.Log("[LobbyComputer] 구매 사이트를 장바구니 패널 화면으로 바꿨습니다. 번역은 Tools/Settings Language/1 → 3을 다시 실행해 붙이세요.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    [MenuItem(MenuPath, true)]
    private static bool ValidateInstall()
    {
        // 플레이 중에는 프리팹 변경이 섞이지 않도록 메뉴를 끕니다.
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }
}
