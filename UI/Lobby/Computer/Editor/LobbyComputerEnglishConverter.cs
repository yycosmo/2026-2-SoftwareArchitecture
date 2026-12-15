using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터] 이미 만든 모니터 화면 프리팹(LobbyComputerScreen)의 한글 문구를 영어로, 폰트를 TMP 기본 폰트로 바꿉니다.
/// 프리팹을 다시 만들면 내부 오브젝트 ID가 바뀌어 씬의 LobbyComputerTerminal 연결이 끊길 수 있으므로,
/// 프리팹을 열어 텍스트·직렬화 문자열만 제자리에서 바꿉니다. 구매 사이트 상품 설명의 한글 기본 문구도 함께 바꿉니다.
/// </summary>
public static class LobbyComputerEnglishConverter
{
    private const string LobbySessionCatalogPath = "Assets/Data/Gameplay/LobbySessionCatalog.asset";

    // 생성 도구가 넣었던 한글 문구와 그 영어 문구입니다. 정확히 같은 문구만 바꿔 사용자가 고친 내용은 건드리지 않습니다.
    private static readonly Dictionary<string, string> Translations = new()
    {
        { "고스트마트 - Ghost Explorer", "GhostMart - Ghost Explorer" },
        { "사용법.txt - 메모장", "ReadMe.txt - Notepad" },
        { "사용법.txt", "ReadMe.txt" },
        { "사용법", "ReadMe" },
        { "시스템 종료...", "Shut Down..." },
        { "고스트마트", "GhostMart" },
        { "주소", "Address" },
        { "이동", "Go" },
        { "완료", "Done" },
        { "유령도 반한 최저가! · 결제 즉시 배송 출발", "Prices so low, even ghosts are spooked!" },
        { "장바구니", "Cart" },
        { "장바구니 0개", "Cart 0" },
        { "결제하기", "Checkout" },
        { "비우기", "Clear" },
        { "상품", "Product" },
        { "0원", "$0" },
        { "빼기", "Remove" },
        { "담기", "Add" },
        { "시작", "Start" },
        { "알림", "Notice" },
        { "확인", "OK" },
        { "어둠 속 필수품.", "A must-have in the dark." },
        { "든든한 한 방. 저택 방문 시 꼭 챙기세요.", "A reliable swing. Bring one to the mansion." }
    };

    // ReadMe.txt 창의 한글 사용법은 여러 줄이라 시작 문구로 찾습니다.
    private const string KoreanHelpPrefix = "<b>고스트마트 / 유령장터 사용법</b>";

    [MenuItem(LobbyComputerEditorUtility.MenuRoot + "4. 기존 화면 프리팹 문구를 영어·기본 폰트로 바꾸기")]
    public static void ConvertFromMenu()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(RetroDesktopPrefabBuilder.PrefabPath) == null)
        {
            Debug.LogWarning($"[LobbyComputer] '{RetroDesktopPrefabBuilder.PrefabPath}'가 없어 바꿀 화면 프리팹이 없습니다.");
            return;
        }

        int changedTexts = ConvertScreenPrefab();
        int changedDescriptions = ConvertProductDescriptions();
        AssetDatabase.SaveAssets();
        Debug.Log(
            $"[LobbyComputer] 화면 프리팹 텍스트 {changedTexts}개와 상품 설명 {changedDescriptions}개를 영어로 바꾸고 폰트를 TMP 기본 폰트로 맞췄습니다.");
    }

    private static int ConvertScreenPrefab()
    {
        TMP_FontAsset font = LobbyComputerEditorUtility.LoadScreenFont();
        int changed = 0;
        GameObject contents = PrefabUtility.LoadPrefabContents(RetroDesktopPrefabBuilder.PrefabPath);
        try
        {
            foreach (TMP_Text text in contents.GetComponentsInChildren<TMP_Text>(true))
            {
                if (font != null && text.font != font)
                {
                    text.font = font;
                }

                if (text.text != null && text.text.StartsWith(KoreanHelpPrefix))
                {
                    text.text = RetroDesktopPrefabBuilder.HelpText;
                    changed++;
                }
                else if (text.text != null && Translations.TryGetValue(text.text, out string english))
                {
                    text.text = english;
                    changed++;
                }
            }

            foreach (RetroWindow window in contents.GetComponentsInChildren<RetroWindow>(true))
            {
                TranslateStringField(window, "windowTitle");
            }

            foreach (RetroBrowserFrame browser in contents.GetComponentsInChildren<RetroBrowserFrame>(true))
            {
                TranslateStringField(browser, "homeAddress");
            }

            // 금액 형식에 '원'이 들어 있으면 기본 폰트로도 보이는 '$' 형식으로 바꿉니다.
            ReplaceWonFormat<RetroTaskbar>(contents, "fundsFormat");
            ReplaceWonFormat<ShopProductCard>(contents, "priceFormat");
            ReplaceWonFormat<ShopSitePage>(contents, "moneyFormat");

            PrefabUtility.SaveAsPrefabAsset(contents, RetroDesktopPrefabBuilder.PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }

        return changed;
    }

    private static int ConvertProductDescriptions()
    {
        LobbySessionCatalog catalog = AssetDatabase.LoadAssetAtPath<LobbySessionCatalog>(LobbySessionCatalogPath);
        if (catalog == null)
        {
            return 0;
        }

        int changed = 0;
        LobbyComputerEditorUtility.Set(catalog, "products", property =>
        {
            for (int index = 0; index < property.arraySize; index++)
            {
                SerializedProperty description = property
                    .GetArrayElementAtIndex(index)
                    .FindPropertyRelative("description");
                if (description != null &&
                    Translations.TryGetValue(description.stringValue, out string english))
                {
                    description.stringValue = english;
                    changed++;
                }
            }
        });
        catalog.ClearCache();
        EditorUtility.SetDirty(catalog);
        return changed;
    }

    private static void TranslateStringField(Object target, string fieldName)
    {
        LobbyComputerEditorUtility.Set(target, fieldName, property =>
        {
            if (Translations.TryGetValue(property.stringValue, out string english))
            {
                property.stringValue = english;
            }
        });
    }

    private static void ReplaceWonFormat<T>(GameObject root, string fieldName) where T : Component
    {
        foreach (T component in root.GetComponentsInChildren<T>(true))
        {
            LobbyComputerEditorUtility.Set(component, fieldName, property =>
            {
                if (property.stringValue.Contains("원"))
                {
                    property.stringValue = RetroDesktopPrefabBuilder.MoneyFormat;
                }
            });
        }
    }
}
