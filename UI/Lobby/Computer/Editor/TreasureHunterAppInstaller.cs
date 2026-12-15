using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [의뢰] 이미 만든 모니터 화면 프리팹(LobbyComputerScreen)에 Treasure Hunter 사이트를 추가합니다.
/// 창(브라우저 + 의뢰 목록 페이지), 바탕화면 아이콘, 시작 메뉴 항목을 만들고 RetroDesktop·RetroStartMenu 목록에 연결합니다.
/// 프리팹을 다시 만들면 내부 오브젝트 ID가 바뀌어 씬의 LobbyComputerTerminal 연결이 끊길 수 있으므로,
/// LobbyComputerEnglishConverter처럼 프리팹을 열어 제자리에서 더합니다. 이미 추가되어 있으면 아무것도 하지 않습니다.
/// 페이지 모양이 바뀌면 "6. Treasure Hunter 사이트 페이지 다시 만들기"로 페이지 내용만 다시 만들 수 있습니다.
/// </summary>
public static class TreasureHunterAppInstaller
{
    [MenuItem(LobbyComputerEditorUtility.MenuRoot + "5. 기존 화면 프리팹에 Treasure Hunter 사이트 추가")]
    public static void InstallFromMenu()
    {
        string path = RetroDesktopPrefabBuilder.PrefabPath;
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
        {
            Debug.LogWarning($"[LobbyComputer] '{path}'가 없어 Treasure Hunter 사이트를 추가할 화면 프리팹이 없습니다.");
            return;
        }

        GameObject contents = PrefabUtility.LoadPrefabContents(path);
        try
        {
            if (contents.GetComponentInChildren<TreasureHunterSitePage>(true) != null)
            {
                Debug.Log("[LobbyComputer] 화면 프리팹에 Treasure Hunter 사이트가 이미 있어 추가하지 않았습니다.");
                return;
            }

            RetroDesktop desktop = contents.GetComponentInChildren<RetroDesktop>(true);
            if (desktop == null)
            {
                Debug.LogError("[LobbyComputer] 화면 프리팹에서 RetroDesktop을 찾지 못했습니다.");
                return;
            }

            SerializedObject desktopObject = new(desktop);
            RectTransform windowLayer = desktopObject.FindProperty("windowLayer").objectReferenceValue as RectTransform;
            RetroStartMenu startMenu = desktopObject.FindProperty("startMenu").objectReferenceValue as RetroStartMenu;
            int iconIndex = desktopObject.FindProperty("icons").arraySize;
            RectTransform iconLayer = desktop.transform.Find("Icons") as RectTransform;
            if (windowLayer == null || startMenu == null || iconLayer == null)
            {
                Debug.LogError("[LobbyComputer] 화면 프리팹에서 창 레이어(windowLayer), 시작 메뉴(startMenu) 또는 아이콘 레이어(Icons)를 찾지 못했습니다.");
                return;
            }

            RetroDesktopPrefabBuilder.PrepareResources();
            RetroWindow window = RetroDesktopPrefabBuilder.BuildTreasureHunterWindow(windowLayer);
            RetroDesktopIcon icon = RetroDesktopPrefabBuilder.BuildTreasureHunterIcon(iconLayer, iconIndex, window);
            AppendRef(desktop, "windows", window);
            AppendRef(desktop, "icons", icon);
            AddStartMenuEntry(startMenu, window);

            PrefabUtility.SaveAsPrefabAsset(contents, path);
            Debug.Log("[LobbyComputer] 화면 프리팹에 Treasure Hunter 사이트(창, 바탕화면 아이콘, 시작 메뉴 항목)를 추가했습니다.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    /// <summary>
    /// 이미 추가된 Treasure Hunter 사이트의 페이지 내용(카드 격자·요약)만 지우고 현재 생성 코드로 다시 만듭니다.
    /// 창·바탕화면 아이콘·시작 메뉴와 그 연결은 그대로 두므로 씬 연결도 유지됩니다. 페이지 안에서 손으로 고친 내용은 사라집니다.
    /// </summary>
    [MenuItem(LobbyComputerEditorUtility.MenuRoot + "6. Treasure Hunter 사이트 페이지 다시 만들기 (카드형)")]
    public static void RebuildPageFromMenu()
    {
        string path = RetroDesktopPrefabBuilder.PrefabPath;
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
        {
            Debug.LogWarning($"[LobbyComputer] '{path}'가 없어 Treasure Hunter 페이지를 다시 만들 화면 프리팹이 없습니다.");
            return;
        }

        if (!EditorUtility.DisplayDialog(
                "로비 컴퓨터",
                "Treasure Hunter 사이트 페이지를 카드형으로 다시 만듭니다. 페이지 안에서 손으로 고친 내용은 사라집니다. 계속할까요?",
                "다시 만들기",
                "취소"))
        {
            return;
        }

        GameObject contents = PrefabUtility.LoadPrefabContents(path);
        try
        {
            TreasureHunterSitePage sitePage = contents.GetComponentInChildren<TreasureHunterSitePage>(true);
            if (sitePage == null)
            {
                Debug.LogWarning("[LobbyComputer] 화면 프리팹에 Treasure Hunter 사이트가 없습니다. 먼저 '5. 기존 화면 프리팹에 Treasure Hunter 사이트 추가'를 실행하세요.");
                return;
            }

            RectTransform page = (RectTransform)sitePage.transform;
            RetroBrowserFrame browser = sitePage.GetComponentInParent<RetroBrowserFrame>(true);
            for (int index = page.childCount - 1; index >= 0; index--)
            {
                Object.DestroyImmediate(page.GetChild(index).gameObject);
            }

            Object.DestroyImmediate(sitePage);
            RetroDesktopPrefabBuilder.PrepareResources();
            RetroDesktopPrefabBuilder.BuildTreasureHunterPage(page, browser);

            PrefabUtility.SaveAsPrefabAsset(contents, path);
            Debug.Log("[LobbyComputer] Treasure Hunter 사이트 페이지를 카드형으로 다시 만들었습니다.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    /// <summary>
    /// [의뢰 기간·새 의뢰] 이미 만든 Treasure Hunter 페이지의 의뢰 카드 원본(rowTemplate)에 왼쪽 위 남은 일수 꼬리표(DaysLeft)와
    /// 오른쪽 위 NEW 꼬리표(NewBadge) 가운데 아직 없는 것만 더하고 TreasureHunterRequestRow에 연결합니다.
    /// 페이지를 다시 만들지 않으므로 페이지 안에서 고친 내용과 다른 연결은 그대로 둡니다. 둘 다 연결되어 있으면 아무것도 하지 않습니다.
    /// </summary>
    [MenuItem(LobbyComputerEditorUtility.MenuRoot + "9. Treasure Hunter 의뢰 카드에 남은 기간·NEW 표시 추가")]
    public static void AddCardBadgesFromMenu()
    {
        string path = RetroDesktopPrefabBuilder.PrefabPath;
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
        {
            Debug.LogWarning($"[LobbyComputer] '{path}'가 없어 의뢰 카드에 남은 기간을 더할 화면 프리팹이 없습니다.");
            return;
        }

        GameObject contents = PrefabUtility.LoadPrefabContents(path);
        try
        {
            TreasureHunterSitePage sitePage = contents.GetComponentInChildren<TreasureHunterSitePage>(true);
            TreasureHunterRequestRow card = sitePage != null
                ? new SerializedObject(sitePage).FindProperty("rowTemplate").objectReferenceValue as TreasureHunterRequestRow
                : null;
            if (card == null)
            {
                Debug.LogWarning("[LobbyComputer] 화면 프리팹에서 Treasure Hunter 페이지의 의뢰 카드 원본(rowTemplate)을 찾지 못했습니다.");
                return;
            }

            SerializedObject cardObject = new(card);
            bool needsDaysLeft = cardObject.FindProperty("daysLeftText").objectReferenceValue == null;
            bool needsNewBadge = cardObject.FindProperty("newBadge").objectReferenceValue == null;
            if (!needsDaysLeft && !needsNewBadge)
            {
                Debug.Log("[LobbyComputer] 의뢰 카드에 남은 기간·NEW 표시가 이미 있어 추가하지 않았습니다.");
                return;
            }

            RetroDesktopPrefabBuilder.PrepareResources();
            RectTransform cardRect = (RectTransform)card.transform;
            if (needsDaysLeft)
            {
                TMPro.TextMeshProUGUI daysLeftText = RetroDesktopPrefabBuilder.BuildTreasureCardDaysLeft(cardRect);
                LobbyComputerEditorUtility.SetRef(card, "daysLeftBadge", daysLeftText.transform.parent.GetComponent<UnityEngine.UI.Image>());
                LobbyComputerEditorUtility.SetRef(card, "daysLeftText", daysLeftText);
                LobbyComputerEditorUtility.SetRef(card, "daysLeftBlink", daysLeftText.transform.parent.GetComponent<RetroBlink>());
            }

            if (needsNewBadge)
            {
                LobbyComputerEditorUtility.SetRef(card, "newBadge", RetroDesktopPrefabBuilder.BuildTreasureCardNewBadge(cardRect));
            }

            PrefabUtility.SaveAsPrefabAsset(contents, path);
            Debug.Log($"[LobbyComputer] Treasure Hunter 의뢰 카드에 {(needsDaysLeft ? "왼쪽 위 남은 기간(DaysLeft) " : "")}{(needsNewBadge ? "오른쪽 위 NEW(NewBadge) " : "")}표시를 추가했습니다.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static void AppendRef(Object target, string fieldName, Object value)
    {
        LobbyComputerEditorUtility.Set(target, fieldName, property =>
        {
            property.arraySize++;
            property.GetArrayElementAtIndex(property.arraySize - 1).objectReferenceValue = value;
        });
    }

    // 창 항목 다음 줄에 새 항목을 넣고, 아래에 있던 구분선·시스템 종료를 한 칸 내리며 메뉴를 한 칸 늘립니다.
    private static void AddStartMenuEntry(RetroStartMenu startMenu, RetroWindow window)
    {
        RectTransform menuRect = (RectTransform)startMenu.transform;
        SerializedObject menuObject = new(startMenu);
        SerializedProperty entries = menuObject.FindProperty("entries");
        int index = entries.arraySize;

        float itemHeight = RetroDesktopPrefabBuilder.StartMenuItemHeight;
        foreach (string childName in new[] { "Separator", "Item_Shutdown" })
        {
            if (menuRect.Find(childName) is RectTransform child)
            {
                child.anchoredPosition += Vector2.down * itemHeight;
            }
        }

        menuRect.sizeDelta += new Vector2(0f, itemHeight);
        Button button = RetroDesktopPrefabBuilder.BuildTreasureHunterMenuItem(menuRect, index);

        entries.arraySize++;
        SerializedProperty entry = entries.GetArrayElementAtIndex(index);
        entry.FindPropertyRelative("button").objectReferenceValue = button;
        entry.FindPropertyRelative("window").objectReferenceValue = window;
        menuObject.ApplyModifiedPropertiesWithoutUndo();
    }
}
