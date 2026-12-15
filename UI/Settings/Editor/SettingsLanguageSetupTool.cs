using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Kamgam.LocalizationForSettings;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
// UnityEditor.SettingsProvider, UnityEngine.Logger 등과 이름이 겹치지 않도록 Settings Generator 타입은 별칭으로 씁니다.
using IntButtonResolver = Kamgam.SettingsGenerator.IntButtonSettingUGUIResolver;
using IntButtonInteraction = Kamgam.SettingsGenerator.GenericButtonSettingUGUIResolver<int>.InteractionType;
using LanguageConnectionAsset = Kamgam.SettingsGenerator.LocalizationConnectionSO;
using SettingOption = Kamgam.SettingsGenerator.SettingOption;
using SGConfig = Kamgam.SettingsGenerator.SettingsGeneratorSettings;
using SGLocalization = Kamgam.LocalizationForSettings.Localization;
using SGSettings = Kamgam.SettingsGenerator.Settings;
using SGSettingsProvider = Kamgam.SettingsGenerator.SettingsProvider;

/// <summary>
/// [설정 창·언어 선택] Settings Generator(Kamgam) 에셋으로 설정 창과 English/한국어 선택, 화면 문구 번역을 구성하는 에디터 메뉴입니다.
/// 1번은 언어 데이터(번역 표, language 설정, 언어별 폰트)를 준비하고,
/// 2번은 열린 MainMenu 씬에 설정 모달을 만들고 메인 메뉴 문구에 번역(LocalizeTMPro)과 언어별 폰트(LanguageFontSwitcher)를 연결합니다.
/// 3번은 로비 UI 프리팹(로비 컴퓨터, HUD, 조작 안내 줄)과 Lobby 씬의 문구에 번역과 언어별 폰트를 연결하고 저장합니다.
/// 4번은 MainMenu 씬의 설정 모달을 그대로 복제해 GamePlayUI 프리팹의 ESC 패널(PauseMenuUI)에 넣고 Setting 버튼에 연결합니다.
/// 코드가 내용을 쓰는 글자에는 번역 컴포넌트를 붙이지 않고 언어별 폰트만 붙이며, 그 문구는 코드가 GameText로 번역합니다.
/// 여러 번 실행해도 이미 있는 에셋과 번역은 덮어쓰지 않고 빠진 것만 채웁니다.
/// </summary>
public static class SettingsLanguageSetupTool
{
    private const string MenuRoot = "Tools/Settings Language/";
    private const string LobbyMenuPath = MenuRoot + "3. Lobby 씬·로비 UI 프리팹 번역 연결";
    private const string PauseMenuPath = MenuRoot + "4. ESC 메뉴(GamePlayUI)에 설정 창 연결";
    private const string DialogTitle = "설정 창·언어 선택";
    private const string LogPrefix = "[SettingsLanguage]";
    private const string UndoName = "설정 창·언어 선택 구성";

    // ---- 데이터 에셋 ----
    private const string DataFolder = "Assets/Data/Localization";
    // 코드 문구 번역(GameText)이 Resources.Load로 읽으므로 번역 표는 Resources 폴더에 둡니다.
    private const string LocalizationProviderPath = "Assets/Resources/" + GameText.ProviderResourcePath + ".asset";
    private const string LanguageConnectionPath = DataFolder + "/GameLanguageConnection.asset";
    private const string LanguageFontTablePath = DataFolder + "/LanguageFontTable.asset";

    // Settings Generator가 Resources/SettingsGenerator에서 읽는 설정 목록 프로바이더 이름입니다. 제품 이름의 '&'는 파일 이름에 쓰지 않습니다.
    private const string SettingsProviderName = "SettingsProvider (HauntAndHaul)";

    // 한국어 문구에 쓰는 기존 DNF ForgedBlade 폰트입니다. 굵기를 바꾸려면 LanguageFontTable 에셋의 Korean 항목을 바꿉니다.
    private const string KoreanFontPath = "Assets/Fonts/DNF_ForgedBlade/DNFForgedBlade-Medium SDF.asset";

    // ---- 언어와 설정 ----
    // 언어 이름의 순서가 language 설정 값(0 = English, 1 = Korean)이 됩니다.
    private const string LanguageSettingId = "language";
    private const string EnglishLanguage = "English";
    private const string KoreanLanguage = "Korean";
    private const string KoreanLanguageName = "한국어";

    // ---- MainMenu 씬 구조 ----
    private const string ModalsName = "Modals";
    private const string PasswordModalName = "EnterPassword";
    private const string SettingsModalName = "SettingsModal";
    private const string SettingsPanelName = "SettingsPanel";
    private const string CloseButtonName = "CloseButton";

    // 설정 패널(554x339) 가운데에 놓는 'Language' 제목의 위치와 크기입니다. 위쪽 제목과 아래쪽 언어 버튼 사이에 들어갑니다.
    private const float LanguageLabelY = 5f;
    private const float LanguageLabelFontSize = 36f;
    private static readonly Vector2 LanguageLabelSize = new(460f, 60f);

    // ---- 로비 ----
    private const string LobbyScenePath = "Assets/Scenes/Lobby.unity";

    // 로비에서 보이는 글자가 든 UI 프리팹입니다. 프리팹 원본에 연결하므로 InGame 등 같은 프리팹을 쓰는 다른 씬에도 함께 적용됩니다.
    private static readonly string[] LobbyPrefabPaths =
    {
        "Assets/Prefabs/UI/LobbyComputer/LobbyComputerScreen.prefab",
        "Assets/Prefabs/UI/GamePlayUI.prefab",
        "Assets/Prefabs/UI/ControlHintRow.prefab",
    };

    // 영어 알파벳이 하나도 없는 글자('>' 기호, 숫자, 빈 칸)는 번역 대상에서 뺍니다.
    private static readonly Regex LetterPattern = new("[A-Za-z]");

    /// <summary>
    /// 1번 메뉴가 준비하고 2·3번 메뉴가 연결에 쓰는 에셋 묶음입니다.
    /// </summary>
    private sealed class LanguageData
    {
        public readonly LocalizationProvider Localization;
        public readonly LanguageFontTable FontTable;
        public readonly TMP_FontAsset KoreanFont;
        public readonly SGSettingsProvider SettingsProvider;

        public LanguageData(
            LocalizationProvider localization,
            LanguageFontTable fontTable,
            TMP_FontAsset koreanFont,
            SGSettingsProvider settingsProvider)
        {
            Localization = localization;
            FontTable = fontTable;
            KoreanFont = koreanFont;
            SettingsProvider = settingsProvider;
        }
    }

    /// <summary>
    /// 3번 메뉴가 프리팹과 씬을 처리하며 모으는 결과입니다.
    /// </summary>
    private sealed class LobbyReport
    {
        public int LocalizedTexts;
        public int FontSwitchedTexts;
        public readonly List<string> UntranslatedTerms = new();
    }

    // =====================================================================
    // 1. 언어 데이터·폰트 준비
    // =====================================================================

    [MenuItem(MenuRoot + "1. 언어 데이터·폰트 준비")]
    public static void PrepareDataFromMenu()
    {
        if (TryPrepareData(out LanguageData data))
        {
            Debug.Log(
                $"{LogPrefix} 언어 데이터를 준비했습니다. 번역 표: {LocalizationProviderPath}, " +
                $"설정 목록: {AssetDatabase.GetAssetPath(data.SettingsProvider)} (language만 켬), 한국어 폰트: {KoreanFontPath}. " +
                "다음으로 MainMenu 씬을 열고 '2. 열린 MainMenu 씬에 설정 창·번역 연결'을, 로비는 '3. Lobby 씬·로비 UI 프리팹 번역 연결'을 실행하세요.",
                data.Localization);
        }
    }

    /// <summary>
    /// 번역 표, language 설정이 쓰는 연결, 언어별 폰트 표, 한국어 폰트 설정, Settings Generator 프로바이더를 만들거나 빠진 것만 채웁니다.
    /// </summary>
    private static bool TryPrepareData(out LanguageData data)
    {
        data = null;

        TMP_FontAsset koreanFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(KoreanFontPath);
        if (koreanFont == null)
        {
            EditorUtility.DisplayDialog(DialogTitle, $"한국어 폰트를 찾지 못했습니다.\n{KoreanFontPath}", "확인");
            return false;
        }

        LocalizationProvider localization = LoadOrCreateAsset<LocalizationProvider>(LocalizationProviderPath, out bool localizationCreated);
        PrepareLocalization(localization, localizationCreated);

        // language 설정 값이 바뀌면 이 연결이 GameLocalizationProvider의 언어를 바꿉니다(Settings Generator LocalizationConnection).
        LanguageConnectionAsset connection = LoadOrCreateAsset<LanguageConnectionAsset>(LanguageConnectionPath, out _);
        if (connection.LocalizationProvider != localization)
        {
            connection.LocalizationProvider = localization;
            EditorUtility.SetDirty(connection);
        }

        LanguageFontTable fontTable = LoadOrCreateAsset<LanguageFontTable>(LanguageFontTablePath, out _);
        EnsureFontEntry(fontTable, KoreanLanguage, koreanFont);

        PrepareKoreanFont(koreanFont);

        int englishIndex = localization.GetLocalization().GetLanguageIndex(EnglishLanguage);
        SGSettingsProvider settingsProvider = PrepareSettingsProvider(connection, englishIndex);
        if (settingsProvider == null)
        {
            return false;
        }

        SaveIfDirty(
            localization,
            connection,
            fontTable,
            koreanFont,
            TMP_Settings.instance,
            settingsProvider,
            settingsProvider.SettingsAsset,
            SGConfig.GetOrCreate());

        data = new LanguageData(localization, fontTable, koreanFont, settingsProvider);
        return true;
    }

    private static void PrepareLocalization(LocalizationProvider provider, bool isNew)
    {
        ILocalization localization = provider.GetLocalization();

        if (isNew && localization is SGLocalization concrete)
        {
            // 처음 실행은 OS 언어와 관계없이 영어로 시작합니다. 플레이어가 설정 창에서 고른 언어는 Settings Generator가 저장해 다음 실행에도 씁니다.
            concrete.DefaultLanguage = EnglishLanguage;
            concrete.AutoDetectLanguage = false;
        }

        if (localization.GetLanguageIndex(EnglishLanguage) < 0)
        {
            localization.AddLanguage(EnglishLanguage);
        }

        if (localization.GetLanguageIndex(KoreanLanguage) < 0)
        {
            localization.AddLanguage(KoreanLanguage);
        }

        foreach (SettingsLanguageSeeds.Seed seed in SettingsLanguageSeeds.All)
        {
            EnsureTranslation(localization, seed.Term, seed.English, seed.Korean);
        }

        // 언어 이름 자체는 어느 언어 화면에서든 그 언어의 글자로 보여 줍니다(드롭다운 등 Settings Generator 옵션 UI용).
        EnsureTranslation(localization, EnglishLanguage, EnglishLanguage, EnglishLanguage);
        EnsureTranslation(localization, KoreanLanguage, KoreanLanguageName, KoreanLanguageName);

        EditorUtility.SetDirty(provider);
    }

    /// <summary>
    /// 번역 키가 없으면 만들고, 비어 있는 언어 칸만 채웁니다. 새로 만들었으면 true를 돌려줍니다.
    /// </summary>
    private static bool EnsureTranslation(ILocalization localization, string term, string english, string korean)
    {
        int index = FindTranslationIndex(localization, term);
        bool created = index < 0;
        if (created)
        {
            // CreateOrUpdateTranslation은 새 키를 만들 때 언어 칸을 비워 두므로 아래에서 직접 채웁니다.
            index = localization.CreateOrUpdateTranslation(term, EnglishLanguage, english);
        }

        Translation translation = localization.GetTranslationAt(index);
        FillIfEmpty(translation, localization.GetLanguageIndex(EnglishLanguage), english);
        FillIfEmpty(translation, localization.GetLanguageIndex(KoreanLanguage), korean);
        return created;
    }

    private static int FindTranslationIndex(ILocalization localization, string term)
    {
        for (int index = 0; index < localization.GetTranslationCount(); index++)
        {
            if (localization.GetTranslationAt(index).GetTerm() == term)
            {
                return index;
            }
        }

        return -1;
    }

    private static void FillIfEmpty(Translation translation, int languageIndex, string text)
    {
        if (translation == null || languageIndex < 0)
        {
            return;
        }

        if (translation.HasText(languageIndex) && !string.IsNullOrEmpty(translation.GetText(languageIndex)))
        {
            return;
        }

        translation.SetText(languageIndex, text);
    }

    private static void EnsureFontEntry(LanguageFontTable table, string language, TMP_FontAsset font)
    {
        SerializedObject serializedTable = new(table);
        SerializedProperty fonts = serializedTable.FindProperty("fonts");
        for (int index = 0; index < fonts.arraySize; index++)
        {
            SerializedProperty entry = fonts.GetArrayElementAtIndex(index);
            if (entry.FindPropertyRelative("language").stringValue != language)
            {
                continue;
            }

            // 이미 다른 굵기를 골라 두었으면 덮어쓰지 않고, 비어 있을 때만 채웁니다.
            SerializedProperty fontProperty = entry.FindPropertyRelative("font");
            if (fontProperty.objectReferenceValue == null)
            {
                fontProperty.objectReferenceValue = font;
            }

            serializedTable.ApplyModifiedPropertiesWithoutUndo();
            return;
        }

        fonts.arraySize++;
        SerializedProperty added = fonts.GetArrayElementAtIndex(fonts.arraySize - 1);
        added.FindPropertyRelative("language").stringValue = language;
        added.FindPropertyRelative("font").objectReferenceValue = font;
        serializedTable.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void PrepareKoreanFont(TMP_FontAsset koreanFont)
    {
        // 다이내믹 폰트의 1024 아틀라스 하나는 이 굵기(샘플 90pt)에서 한글 80자 안팎만 담습니다.
        // 가득 차면 새 아틀라스를 이어 붙여 글자가 빠지지 않도록 Multi Atlas Textures를 켭니다.
        // Static으로 구운 폰트(DNF ForgedBlade는 한글 2,350자 포함 Static 아틀라스 + Dynamic fallback)는 아틀라스가 고정이라 건드리지 않습니다.
        if (koreanFont.atlasPopulationMode == AtlasPopulationMode.Dynamic && !koreanFont.isMultiAtlasTexturesEnabled)
        {
            koreanFont.isMultiAtlasTexturesEnabled = true;
            EditorUtility.SetDirty(koreanFont);
        }

        // 영어 화면의 MedievalSharp·LiberationSans 텍스트에 한글(한국어 방 이름 등)이 섞여도 네모 대신 DNF 글자가 나오도록
        // TMP Settings의 전역 대체 폰트에 넣습니다.
        TMP_Settings settings = TMP_Settings.instance;
        if (settings == null)
        {
            Debug.LogWarning($"{LogPrefix} TMP Settings를 찾지 못해 전역 대체 폰트에 한국어 폰트를 넣지 못했습니다.");
            return;
        }

        List<TMP_FontAsset> fallbacks = TMP_Settings.fallbackFontAssets;
        if (fallbacks == null)
        {
            fallbacks = new List<TMP_FontAsset>();
            TMP_Settings.fallbackFontAssets = fallbacks;
        }

        if (!fallbacks.Contains(koreanFont))
        {
            fallbacks.Add(koreanFont);
            EditorUtility.SetDirty(settings);
        }
    }

    /// <summary>
    /// Settings Generator 기본 프로바이더를 준비하고 language 설정을 켜서 GameLanguageConnection에 연결합니다.
    /// 프로바이더를 새로 만들면 템플릿의 모든 설정이 꺼진 채로 만들어지므로, 그래픽·오디오 등 다른 설정은 게임에 손대지 않습니다.
    /// </summary>
    private static SGSettingsProvider PrepareSettingsProvider(LanguageConnectionAsset connection, int defaultLanguageIndex)
    {
        SGConfig config = SGConfig.GetOrCreate();
        SGSettingsProvider provider = config.DefaultProvider;

        // 에셋 예제(Kamgam 폴더 안) 프로바이더는 쓰지 않습니다.
        if (provider != null && provider.EditorIsExampleProvider())
        {
            provider = null;
        }

        if (provider == null)
        {
            List<SGSettingsProvider> customProviders = SGSettingsProvider.EditorFindAllProviders(
                excludeExampleProviders: true,
                limitToDefaultResources: true);
            provider = customProviders.Count > 0
                ? customProviders[0]
                : SGSettingsProvider.EditorCreateProviderBasedOnTemplate(SGConfig.SettingsDirPath, SettingsProviderName);
        }

        if (provider == null || provider.SettingsAsset == null)
        {
            EditorUtility.DisplayDialog(
                DialogTitle,
                "Settings Generator 설정 목록(SettingsProvider)을 만들지 못했습니다. Window > Settings Creator를 한 번 열어 Assets/Resources/SettingsGenerator에 프로바이더가 생겼는지 확인한 뒤 다시 실행하세요.",
                "확인");
            return null;
        }

        if (config.DefaultProvider != provider)
        {
            config.DefaultProvider = provider;
            EditorUtility.SetDirty(config);
        }

        SGSettings settings = provider.SettingsAsset;
        SettingOption language = settings.GetOption(LanguageSettingId);
        if (language == null)
        {
            EditorUtility.DisplayDialog(
                DialogTitle,
                $"설정 목록 '{settings.name}'에 '{LanguageSettingId}' 설정이 없습니다. Settings Creator의 Settings Details에서 language 옵션 설정을 추가한 뒤 다시 실행하세요.",
                "확인");
            return null;
        }

        // 값이 바뀌는 즉시 연결로 보내 언어를 바꾸고, 저장된 값이 없을 때는 연결이 아닌 이 기본값(영어)으로 시작합니다.
        language.IsActive = true;
        language.ApplyImmediately = true;
        language.IgnoreConnectionDefaults = true;
        language.SetDefault(defaultLanguageIndex < 0 ? 0 : defaultLanguageIndex);
        if (language.GetConnectionSO() != connection)
        {
            language.SetConnectionSO(connection);
        }

        EditorUtility.SetDirty(settings);
        return provider;
    }

    // =====================================================================
    // 2. 열린 MainMenu 씬에 설정 창·번역 연결
    // =====================================================================

    [MenuItem(MenuRoot + "2. 열린 MainMenu 씬에 설정 창·번역 연결")]
    public static void BuildMainMenuFromMenu()
    {
        MainMenuUIController menu = FindInLoadedScenes<MainMenuUIController>();
        if (menu == null)
        {
            EditorUtility.DisplayDialog(
                DialogTitle,
                "열린 씬에서 MainMenuUIController를 찾지 못했습니다. Assets/Scenes/MainMenu.unity를 연 뒤 실행하세요.",
                "확인");
            return;
        }

        Transform canvas = menu.transform;
        Transform modals = canvas.Find(ModalsName);
        Transform passwordModal = modals != null ? modals.Find(PasswordModalName) : null;
        if (modals == null || passwordModal == null)
        {
            EditorUtility.DisplayDialog(
                DialogTitle,
                $"Canvas 아래에서 {ModalsName}/{PasswordModalName}를 찾지 못했습니다. 설정 모달은 비밀번호 모달의 모양을 복제해 만듭니다.",
                "확인");
            return;
        }

        if (!TryPrepareData(out LanguageData data))
        {
            return;
        }

        GameObject modal = GetOrBuildSettingsModal(modals, passwordModal, data);
        if (modal == null)
        {
            return;
        }

        ConnectSettingsModal(menu, modal);
        List<string> untranslatedTerms = new();
        int localizedCount = LocalizeCanvasTexts(canvas, data, untranslatedTerms);
        ConnectSessionEndNotice(canvas);

        EditorSceneManager.MarkSceneDirty(menu.gameObject.scene);
        Selection.activeGameObject = modal;

        Debug.Log(
            $"{LogPrefix} 설정 모달({ModalsName}/{SettingsModalName})을 연결하고 메인 메뉴 문구 {localizedCount}개에 번역과 언어별 폰트를 연결했습니다. " +
            "씬을 저장한 뒤 Bootstrap부터 플레이해 SETTINGS → 한국어/English를 눌러 확인하세요.",
            modal);
        LogUntranslatedTerms(untranslatedTerms, data);
    }

    private static GameObject GetOrBuildSettingsModal(Transform modals, Transform passwordModal, LanguageData data)
    {
        Transform existing = modals.Find(SettingsModalName);
        if (existing != null)
        {
            bool rebuild = EditorUtility.DisplayDialog(
                DialogTitle,
                $"{ModalsName} 아래에 {SettingsModalName}이 이미 있습니다. 지우고 다시 만들까요?\n'유지'를 고르면 기존 모달은 그대로 두고 참조와 번역만 다시 연결합니다.",
                "다시 만들기",
                "유지");
            if (!rebuild)
            {
                return existing.gameObject;
            }

            Undo.DestroyObjectImmediate(existing.gameObject);
        }

        GameObject modal = BuildSettingsModal(modals, passwordModal, data);
        if (modal != null)
        {
            // 구성을 모두 마친 뒤 한 번에 생성으로 기록해 Undo 한 번으로 통째로 되돌릴 수 있게 합니다.
            Undo.RegisterCreatedObjectUndo(modal, UndoName);
        }

        return modal;
    }

    /// <summary>
    /// 비밀번호 모달(어두운 배경, 프레임, 제목, X 버튼, 버튼 두 개)을 복제해 설정 모달을 만듭니다.
    /// 제목은 SETTINGS, 가운데에 Language 제목, 아래 버튼 두 개는 English(왼쪽)·한국어(오른쪽) 언어 버튼으로 바꿉니다.
    /// </summary>
    private static GameObject BuildSettingsModal(Transform modals, Transform passwordModal, LanguageData data)
    {
        GameObject modal = Object.Instantiate(passwordModal.gameObject, modals);
        modal.name = SettingsModalName;
        modal.SetActive(false);
        modal.transform.SetSiblingIndex(passwordModal.GetSiblingIndex() + 1);

        // 비밀번호 모달에 붙어 있던 번역·폰트 컴포넌트가 복제되면 설정 창 문구가 'Password' 등으로 바뀌므로 먼저 떼어 냅니다.
        foreach (LocalizeBase copiedLocalizer in modal.GetComponentsInChildren<LocalizeBase>(true))
        {
            Object.DestroyImmediate(copiedLocalizer);
        }

        foreach (LanguageFontSwitcher copiedSwitcher in modal.GetComponentsInChildren<LanguageFontSwitcher>(true))
        {
            Object.DestroyImmediate(copiedSwitcher);
        }

        Transform panel = modal.transform.Find("EnterPasswordPanel");
        Transform title = panel != null ? panel.Find("PanelText") : null;
        Transform close = panel != null ? panel.Find("CancelIcon") : null;
        Transform buttons = panel != null ? panel.Find("Buttons") : null;
        Transform englishButton = buttons != null ? buttons.Find("CancelButton") : null;
        Transform koreanButton = buttons != null ? buttons.Find("ConfirmButton") : null;
        Image englishImage = englishButton != null ? englishButton.GetComponent<Image>() : null;
        Image koreanImage = koreanButton != null ? koreanButton.GetComponent<Image>() : null;
        if (title == null || close == null || englishImage == null || koreanImage == null)
        {
            Object.DestroyImmediate(modal);
            EditorUtility.DisplayDialog(
                DialogTitle,
                "EnterPassword 모달 구조(EnterPasswordPanel/PanelText, CancelIcon, Buttons/CancelButton, ConfirmButton)가 예상과 달라 설정 모달을 만들지 못했습니다.",
                "확인");
            return null;
        }

        panel.name = SettingsPanelName;
        title.name = "TitleText";
        close.name = CloseButtonName;
        buttons.name = "LanguageButtons";
        englishButton.name = "EnglishButton";
        koreanButton.name = "KoreanButton";

        // 비밀번호 입력칸은 설정 창에 필요 없습니다.
        Transform passwordInput = panel.Find("PasswordInput");
        if (passwordInput != null)
        {
            Object.DestroyImmediate(passwordInput.gameObject);
        }

        SetText(title, "SETTINGS");
        CreateLanguageLabel(panel, title, buttons);

        // 복제한 확인 버튼(빨강)을 선택 이미지, 취소 버튼(회색)을 비선택 이미지로 씁니다.
        Sprite selectedSprite = koreanImage.sprite;
        Sprite normalSprite = englishImage.sprite;
        ILocalization localization = data.Localization.GetLocalization();
        int englishIndex = localization.GetLanguageIndex(EnglishLanguage);
        int koreanIndex = localization.GetLanguageIndex(KoreanLanguage);
        int lastIndex = localization.GetLanguageCount() - 1;

        // 한국어 버튼 글자는 영어 화면에서도 한글로 보이도록 DNF 폰트를 직접 씁니다. English 버튼은 원래 폰트를 그대로 둡니다.
        SetupLanguageButton(englishButton, EnglishLanguage, null, englishIndex, lastIndex, data, selectedSprite, normalSprite);
        SetupLanguageButton(koreanButton, KoreanLanguageName, data.KoreanFont, koreanIndex, lastIndex, data, selectedSprite, normalSprite);

        // 편집 화면 미리보기는 기본 언어(English)가 선택된 모습으로 둡니다. 실행 중에는 LanguageOptionButtonView가 현재 언어로 맞춥니다.
        englishImage.sprite = selectedSprite;
        koreanImage.sprite = normalSprite;

        return modal;
    }

    private static void CreateLanguageLabel(Transform panel, Transform title, Transform buttons)
    {
        // 패널 제목을 복제해 폰트·색·정렬을 맞추고, 제목과 언어 버튼 사이 가운데로 옮깁니다.
        GameObject label = Object.Instantiate(title.gameObject, panel);
        label.name = "LanguageLabel";
        label.transform.SetSiblingIndex(buttons.GetSiblingIndex());

        RectTransform rect = (RectTransform)label.transform;
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, LanguageLabelY);
        rect.sizeDelta = LanguageLabelSize;

        TMP_Text text = label.GetComponent<TMP_Text>();
        text.text = "Language";
        text.fontSize = LanguageLabelFontSize;
    }

    /// <summary>
    /// 언어 버튼 하나에 Settings Generator 리졸버(누르면 language 설정 = languageIndex)와 선택 표시(LanguageOptionButtonView)를 붙입니다.
    /// </summary>
    private static void SetupLanguageButton(
        Transform button,
        string labelText,
        TMP_FontAsset labelFont,
        int languageIndex,
        int lastLanguageIndex,
        LanguageData data,
        Sprite selectedSprite,
        Sprite normalSprite)
    {
        TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
        if (label != null)
        {
            label.gameObject.name = "Label";
            label.text = labelText;
            if (labelFont != null)
            {
                label.font = labelFont;
            }
        }

        IntButtonResolver resolver = button.gameObject.AddComponent<IntButtonResolver>();
        resolver.SettingsProvider = data.SettingsProvider;
        resolver.LocalizationProvider = data.Localization;
        resolver.ID = LanguageSettingId;
        resolver.Interaction = IntButtonInteraction.Set;
        resolver.InteractionValue = languageIndex;
        resolver.MinValue = 0;
        resolver.MaxValue = lastLanguageIndex;

        LanguageOptionButtonView view = button.gameObject.AddComponent<LanguageOptionButtonView>();
        SerializedObject serializedView = new(view);
        serializedView.FindProperty("localizationProvider").objectReferenceValue = data.Localization;
        serializedView.FindProperty("resolver").objectReferenceValue = resolver;
        serializedView.FindProperty("background").objectReferenceValue = button.GetComponent<Image>();
        serializedView.FindProperty("selectedSprite").objectReferenceValue = selectedSprite;
        serializedView.FindProperty("normalSprite").objectReferenceValue = normalSprite;
        serializedView.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Canvas에 SettingsModalUI를 붙여 모달과 닫기 버튼을 연결하고, MainMenuUIController의 설정 버튼이 그 모달을 열게 합니다.
    /// </summary>
    private static void ConnectSettingsModal(MainMenuUIController menu, GameObject modal)
    {
        Transform closeTransform = modal.transform.Find($"{SettingsPanelName}/{CloseButtonName}");
        Button closeButton = closeTransform != null ? closeTransform.GetComponent<Button>() : null;
        if (closeButton == null)
        {
            Debug.LogWarning(
                $"{LogPrefix} {SettingsModalName}/{SettingsPanelName}/{CloseButtonName} 버튼을 찾지 못했습니다. Canvas의 SettingsModalUI에 닫기 버튼을 직접 연결하세요.",
                modal);
        }

        SettingsModalUI modalUI = menu.GetComponent<SettingsModalUI>();
        if (modalUI == null)
        {
            modalUI = Undo.AddComponent<SettingsModalUI>(menu.gameObject);
        }

        SetReference(modalUI, "modalRoot", modal);
        SetReference(modalUI, "closeButton", closeButton);
        SetReference(menu, "settingsModal", modalUI);
    }

    /// <summary>
    /// Canvas 아래의 고정 문구(TextMeshProUGUI)마다 LocalizeTMPro(번역)와 LanguageFontSwitcher(언어별 폰트)를 붙입니다.
    /// 플레이어 입력 글자, 기호만 있는 글자, 언어 이름 버튼 글자는 건너뜁니다. 연결한 문구 수를 돌려줍니다.
    /// </summary>
    private static int LocalizeCanvasTexts(Transform canvas, LanguageData data, List<string> untranslatedTerms)
    {
        HashSet<TMP_Text> inputTexts = new();
        foreach (TMP_InputField inputField in canvas.GetComponentsInChildren<TMP_InputField>(true))
        {
            if (inputField.textComponent != null)
            {
                inputTexts.Add(inputField.textComponent);
            }
        }

        ILocalization localization = data.Localization.GetLocalization();
        int localizedCount = 0;
        foreach (TextMeshProUGUI text in canvas.GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            if (inputTexts.Contains(text) ||
                text.GetComponentInParent<LanguageOptionButtonView>(true) != null)
            {
                continue;
            }

            string sourceText = text.text != null ? text.text.Trim() : string.Empty;
            if (!LetterPattern.IsMatch(sourceText))
            {
                continue;
            }

            LocalizeBase localizer = EnsureLocalizer(text, data, recordUndo: true);
            // 이미 번역 표에 있는 키를 쓰고 있으면 유지하고, 비었거나 표에 없는 키면 지금 글자(앞뒤 공백·줄바꿈 제거)를 키로 씁니다.
            if (string.IsNullOrEmpty(localizer.Term) || !localization.HasTerm(localizer.Term))
            {
                localizer.Term = sourceText;
            }

            EditorUtility.SetDirty(localizer);

            if (EnsureTranslation(localization, localizer.Term, localizer.Term, localizer.Term))
            {
                untranslatedTerms.Add(localizer.Term);
            }

            EnsureFontSwitcher(text, data, recordUndo: true);
            localizedCount++;
        }

        SaveTranslations(data);
        return localizedCount;
    }

    /// <summary>
    /// 세션 종료 안내 문구가 코드에서 번역 키를 바꿀 수 있도록 SessionEndNoticeUI에 안내 문구의 LocalizeTMPro를 연결합니다.
    /// </summary>
    private static void ConnectSessionEndNotice(Transform canvas)
    {
        SessionEndNoticeUI notice = canvas.GetComponent<SessionEndNoticeUI>();
        if (notice == null)
        {
            return;
        }

        SerializedObject serializedNotice = new(notice);
        TMP_Text messageText = serializedNotice.FindProperty("messageText").objectReferenceValue as TMP_Text;
        LocalizeTMPro localizer = messageText != null ? messageText.GetComponent<LocalizeTMPro>() : null;
        if (localizer == null)
        {
            Debug.LogWarning($"{LogPrefix} SessionEndNoticeUI 안내 문구에서 LocalizeTMPro를 찾지 못해 영어 문구로 둡니다.", notice);
            return;
        }

        SetReference(notice, "messageLocalizer", localizer);
    }

    // =====================================================================
    // 3. Lobby 씬·로비 UI 프리팹 번역 연결
    // =====================================================================

    [MenuItem(LobbyMenuPath)]
    public static void LocalizeLobbyFromMenu()
    {
        if (!TryPrepareData(out LanguageData data))
        {
            return;
        }

        LobbyReport report = new();
        List<string> prefabNames = new();
        foreach (string prefabPath in LobbyPrefabPaths)
        {
            if (LocalizePrefab(prefabPath, data, report))
            {
                prefabNames.Add(Path.GetFileNameWithoutExtension(prefabPath));
            }
        }

        string sceneResult = LocalizeLobbyScene(data, report);
        SaveTranslations(data);

        Debug.Log(
            $"{LogPrefix} 로비 번역 연결: 프리팹({string.Join(", ", prefabNames)})과 Lobby 씬에서 고정 문구 {report.LocalizedTexts}개에 번역을, " +
            $"글자 {report.FontSwitchedTexts}개에 언어별 폰트를 연결했습니다. {sceneResult} " +
            "코드가 쓰는 문구(컴퓨터 메시지, 상호작용 동작, 의뢰 이름 등)는 GameText가 번역 표에서 찾아 바꿉니다. " +
            "MainMenu에서 언어를 고른 뒤 Bootstrap부터 플레이해 로비에서 확인하세요.");
        LogUntranslatedTerms(report.UntranslatedTerms, data);
    }

    [MenuItem(LobbyMenuPath, true)]
    private static bool ValidateLocalizeLobbyFromMenu()
    {
        // 플레이 중에는 씬·프리팹 변경이 플레이를 멈출 때 사라지거나 섞이므로 메뉴를 끕니다.
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }

    /// <summary>
    /// 프리팹 원본을 열어 글자에 번역과 언어별 폰트를 연결하고 저장합니다. 처리했으면 true를 돌려줍니다.
    /// </summary>
    private static bool LocalizePrefab(string prefabPath, LanguageData data, LobbyReport report)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
        {
            Debug.LogWarning($"{LogPrefix} 프리팹을 찾지 못해 건너뜁니다: {prefabPath}");
            return false;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            LocalizeLobbyTexts(new[] { root }, data, recordUndo: false, report);
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool saved);
            if (!saved)
            {
                Debug.LogError($"{LogPrefix} 프리팹을 저장하지 못했습니다: {prefabPath}");
            }

            return saved;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>
    /// Lobby 씬의 글자(표지판, 지도 선택 등 씬에 직접 있는 글자)에 번역과 언어별 폰트를 연결하고 씬을 저장합니다.
    /// 씬이 열려 있지 않으면 지금 열린 씬(Bootstrap 등)은 그대로 두고 Lobby만 추가로 열었다가 저장 후 닫습니다.
    /// 결과 설명 문장을 돌려줍니다.
    /// </summary>
    private static string LocalizeLobbyScene(LanguageData data, LobbyReport report)
    {
        Scene scene = SceneManager.GetSceneByPath(LobbyScenePath);
        bool openedByTool = !scene.isLoaded;
        if (openedByTool)
        {
            scene = EditorSceneManager.OpenScene(LobbyScenePath, OpenSceneMode.Additive);
        }

        // 사용자가 Lobby를 열어 두고 저장하지 않은 수정이 있으면 그 수정까지 함께 저장하지 않도록 자동 저장을 건너뜁니다.
        bool canAutoSave = openedByTool || !scene.isDirty;
        try
        {
            LocalizeLobbyTexts(scene.GetRootGameObjects(), data, recordUndo: !openedByTool, report);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!canAutoSave)
            {
                return "Lobby 씬에 저장하지 않은 수정이 있어 자동 저장하지 않았습니다. 확인 후 씬을 저장하세요.";
            }

            return EditorSceneManager.SaveScene(scene)
                ? "Lobby 씬을 저장했습니다."
                : "Lobby 씬을 저장하지 못했습니다. 씬을 열어 직접 저장하세요.";
        }
        finally
        {
            if (openedByTool)
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }
    }

    /// <summary>
    /// 루트 오브젝트들 아래의 TMP 글자(UI·3D)에 언어별 폰트를 붙이고, 고정 문구에는 번역 컴포넌트도 붙입니다.
    /// 코드가 내용을 쓰는 글자는 번역 컴포넌트가 코드 문구를 덮어쓰지 않도록 언어별 폰트만 붙입니다.
    /// 다른 프리팹에서 온 글자는 그 프리팹 원본에서 처리하므로 건너뜁니다.
    /// </summary>
    private static void LocalizeLobbyTexts(IReadOnlyList<GameObject> roots, LanguageData data, bool recordUndo, LobbyReport report)
    {
        List<TMP_Text> texts = new();
        List<MonoBehaviour> behaviours = new();
        HashSet<TMP_Text> inputTexts = new();
        foreach (GameObject root in roots)
        {
            texts.AddRange(root.GetComponentsInChildren<TMP_Text>(true));
            behaviours.AddRange(root.GetComponentsInChildren<MonoBehaviour>(true));
            foreach (TMP_InputField inputField in root.GetComponentsInChildren<TMP_InputField>(true))
            {
                if (inputField.textComponent != null)
                {
                    inputTexts.Add(inputField.textComponent);
                }
            }
        }

        HashSet<TMP_Text> codeDrivenTexts = CollectCodeDrivenTexts(behaviours);
        ILocalization localization = data.Localization.GetLocalization();
        foreach (TMP_Text text in texts)
        {
            // 언어 이름 버튼 글자(ESC 메뉴 설정 창의 English·한국어)는 메인 메뉴처럼 각 언어 이름·폰트 그대로 둡니다.
            // 사이트 로고처럼 영어로 고정한 글자(SettingsLanguageSeeds.FixedEnglishPaths)도 그대로 둡니다.
            if (text == null ||
                inputTexts.Contains(text) ||
                PrefabUtility.IsPartOfPrefabInstance(text) ||
                text.GetComponentInParent<LanguageOptionButtonView>(true) != null ||
                SettingsLanguageSeeds.FixedEnglishPaths.Contains(GetHierarchyPath(text.transform)))
            {
                continue;
            }

            // 한국어 화면에서 글꼴이 섞이지 않도록 코드가 쓰는 글자와 숫자·기호 글자까지 모두 언어별 폰트를 붙입니다.
            EnsureFontSwitcher(text, data, recordUndo);
            report.FontSwitchedTexts++;

            // 한 글자 기호('X' 닫기 버튼 등)와 영어가 없는 글자, 코드가 쓰는 글자는 번역 컴포넌트를 붙이지 않습니다.
            string sourceText = text.text != null ? text.text.Trim() : string.Empty;
            if (codeDrivenTexts.Contains(text) || sourceText.Length < 2 || !LetterPattern.IsMatch(sourceText))
            {
                continue;
            }

            string term = sourceText;
            string english = sourceText;
            string korean = sourceText;
            if (SettingsLanguageSeeds.PathTerms.TryGetValue(GetHierarchyPath(text.transform), out (string Term, string Korean) pathTerm))
            {
                // 여러 줄 안내문은 짧은 키를 쓰고, 영어 칸에는 지금 글자를 줄바꿈까지 그대로 넣습니다.
                term = pathTerm.Term;
                english = text.text;
                korean = pathTerm.Korean;
            }

            LocalizeBase localizer = EnsureLocalizer(text, data, recordUndo);
            // 이미 번역 표에 있는 키를 쓰고 있으면 유지해 다시 실행해도 결과가 같게 합니다.
            if (string.IsNullOrEmpty(localizer.Term) || !localization.HasTerm(localizer.Term))
            {
                localizer.Term = term;
            }

            EditorUtility.SetDirty(localizer);

            // 목록에 없는 문구는 영어 그대로 표에 넣고, 번역이 필요한 문구로 알립니다.
            if (EnsureTranslation(localization, localizer.Term, english, korean) && korean == english)
            {
                report.UntranslatedTerms.Add(localizer.Term);
            }

            report.LocalizedTexts++;
        }
    }

    /// <summary>
    /// 게임 스크립트가 직렬화 필드로 들고 있으면서 스크립트 코드에 '필드.text =' 또는 '필드.SetText('가 있는 TMP 글자를 모읍니다.
    /// 이런 글자는 코드가 내용을 바꾸므로, 번역 컴포넌트를 붙이면 켜질 때나 언어가 바뀔 때 코드가 쓴 문구를 번역 키 문구로 덮어씁니다.
    /// 색만 바꾸는 참조(바탕화면 아이콘 글자 등)는 고정 문구로 봅니다.
    /// </summary>
    private static HashSet<TMP_Text> CollectCodeDrivenTexts(IEnumerable<MonoBehaviour> behaviours)
    {
        HashSet<TMP_Text> codeDrivenTexts = new();
        Dictionary<MonoScript, string> sources = new();
        foreach (MonoBehaviour behaviour in behaviours)
        {
            // 게임 스크립트는 전역 네임스페이스에 있습니다. Unity·TMP·서드파티 컴포넌트와 번역·폰트 컴포넌트는 건너뜁니다.
            if (behaviour == null ||
                behaviour.GetType().Namespace != null ||
                behaviour is LocalizeBase ||
                behaviour is LanguageFontSwitcher)
            {
                continue;
            }

            MonoScript script = MonoScript.FromMonoBehaviour(behaviour);
            if (script == null)
            {
                continue;
            }

            if (!sources.TryGetValue(script, out string source))
            {
                source = script.text ?? string.Empty;
                sources[script] = source;
            }

            SerializedProperty property = new SerializedObject(behaviour).GetIterator();
            while (property.Next(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference ||
                    property.objectReferenceValue is not TMP_Text referencedText)
                {
                    continue;
                }

                // 배열 원소(필드.Array.data[0])도 맨 앞 필드 이름으로 코드를 찾습니다.
                string fieldName = property.propertyPath.Split('.')[0];
                if (WritesText(source, fieldName))
                {
                    codeDrivenTexts.Add(referencedText);
                }
            }
        }

        return codeDrivenTexts;
    }

    private static bool WritesText(string source, string fieldName)
    {
        return Regex.IsMatch(source, $@"\b{Regex.Escape(fieldName)}\s*\.\s*(text\s*=[^=]|SetText\s*\()");
    }

    private static string GetHierarchyPath(Transform target)
    {
        string path = target.name;
        for (Transform parent = target.parent; parent != null; parent = parent.parent)
        {
            path = parent.name + "/" + path;
        }

        return path;
    }

    // =====================================================================
    // 4. ESC 메뉴(GamePlayUI)에 설정 창 연결
    // =====================================================================

    private const string MainMenuScenePath = "Assets/Scenes/MainMenu.unity";
    private const string GamePlayUIPrefabPath = "Assets/Prefabs/UI/GamePlayUI.prefab";

    // PauseMenuUI 오브젝트 기준 ESC 패널과 그 안의 Setting 버튼 경로입니다.
    private const string PausePanelName = "PauseMenuPanel";
    private const string PauseSettingButtonPath = PausePanelName + "/Buttons/Setting";

    // ESC 패널(PauseMenuUI.pauseSortingOrder)보다 이만큼 높은 정렬 순서로 설정 모달을 그립니다.
    private const int PauseModalSortingOffset = 10;

    [MenuItem(PauseMenuPath)]
    public static void ConnectPauseSettingsFromMenu()
    {
        // 메인 메뉴 모달을 원본으로 쓰므로 MainMenu 씬이 열려 있지 않으면 지금 열린 씬은 그대로 두고 추가로 열었다가 닫습니다.
        // MainMenu 씬은 읽기만 하고 저장하지 않습니다.
        Scene scene = SceneManager.GetSceneByPath(MainMenuScenePath);
        bool openedByTool = !scene.isLoaded;
        if (openedByTool)
        {
            scene = EditorSceneManager.OpenScene(MainMenuScenePath, OpenSceneMode.Additive);
        }

        try
        {
            GameObject sourceModal = FindSettingsModalRoot(scene);
            if (sourceModal == null)
            {
                EditorUtility.DisplayDialog(
                    DialogTitle,
                    "MainMenu 씬에서 SettingsModalUI의 설정 모달을 찾지 못했습니다. 먼저 '2. 열린 MainMenu 씬에 설정 창·번역 연결'을 실행하고 씬을 저장하세요.",
                    "확인");
                return;
            }

            if (ConnectPauseSettings(sourceModal, out string message))
            {
                Debug.Log($"{LogPrefix} {message}");
            }
            else
            {
                EditorUtility.DisplayDialog(DialogTitle, message, "확인");
            }
        }
        finally
        {
            if (openedByTool)
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }
    }

    [MenuItem(PauseMenuPath, true)]
    private static bool ValidateConnectPauseSettingsFromMenu()
    {
        // 플레이 중에는 프리팹 변경이 플레이를 멈출 때 사라지거나 섞이므로 메뉴를 끕니다.
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }

    /// <summary>
    /// 씬의 SettingsModalUI가 가리키는 설정 모달 루트(메인 메뉴 Canvas/Modals/SettingsModal)를 찾습니다.
    /// </summary>
    private static GameObject FindSettingsModalRoot(Scene scene)
    {
        if (!scene.isLoaded)
        {
            return null;
        }

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (SettingsModalUI modalUI in root.GetComponentsInChildren<SettingsModalUI>(true))
            {
                GameObject modalRoot = new SerializedObject(modalUI).FindProperty("modalRoot").objectReferenceValue as GameObject;
                if (modalRoot != null)
                {
                    return modalRoot;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// GamePlayUI 프리팹 원본을 열어 PauseMenuUI 아래에 메인 메뉴 설정 모달 복제본을 넣고,
    /// PauseMenuUI 오브젝트의 SettingsModalUI와 PauseMenuUI의 Setting 버튼·설정 모달 참조를 연결한 뒤 저장합니다.
    /// 이미 복제본이 있으면 지우고 지금 메인 메뉴 모달로 다시 만들어 두 화면의 설정 창을 같게 맞춥니다.
    /// </summary>
    private static bool ConnectPauseSettings(GameObject sourceModal, out string message)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(GamePlayUIPrefabPath);
        try
        {
            PauseMenuUI pause = root.GetComponentInChildren<PauseMenuUI>(true);
            Transform pausePanel = pause != null ? pause.transform.Find(PausePanelName) : null;
            Transform settingTransform = pause != null ? pause.transform.Find(PauseSettingButtonPath) : null;
            Button settingButton = settingTransform != null ? settingTransform.GetComponent<Button>() : null;
            if (pause == null || pausePanel == null || settingButton == null)
            {
                message = $"GamePlayUI 프리팹에서 PauseMenuUI/{PauseSettingButtonPath} 버튼을 찾지 못했습니다. ESC 패널 구조가 바뀌었는지 확인하세요.";
                return false;
            }

            Transform existing = pause.transform.Find(SettingsModalName);
            if (existing != null)
            {
                Object.DestroyImmediate(existing.gameObject);
            }

            // 모달은 화면 전체를 덮는 어두운 배경이 있어 700x500인 ESC 패널 안이 아니라 화면 전체 크기인 PauseMenuUI 아래에 둡니다.
            // 메인 메뉴 모달의 번역(LocalizeTMPro)·언어별 폰트·언어 버튼 리졸버는 모두 에셋을 가리키므로 복제해도 그대로 동작합니다.
            GameObject modal = Object.Instantiate(sourceModal, pause.transform);
            modal.name = SettingsModalName;
            modal.SetActive(false);
            modal.transform.SetAsLastSibling();

            CopyClickSound(pausePanel, modal);

            Transform closeTransform = modal.transform.Find($"{SettingsPanelName}/{CloseButtonName}");
            Button closeButton = closeTransform != null ? closeTransform.GetComponent<Button>() : null;
            if (closeButton == null)
            {
                Debug.LogWarning($"{LogPrefix} 복제한 설정 모달에서 {SettingsPanelName}/{CloseButtonName} 버튼을 찾지 못했습니다. PauseMenuUI의 SettingsModalUI에 닫기 버튼을 직접 연결하세요.", modal);
            }

            // SettingsModalUI는 Awake에서 모달을 닫으므로 항상 켜져 있는 PauseMenuUI 오브젝트에 붙입니다.
            SettingsModalUI modalUI = pause.GetComponent<SettingsModalUI>();
            if (modalUI == null)
            {
                modalUI = pause.gameObject.AddComponent<SettingsModalUI>();
            }

            SerializedObject serializedPause = new(pause);
            int pauseSortingOrder = serializedPause.FindProperty("pauseSortingOrder").intValue;

            SerializedObject serializedModalUI = new(modalUI);
            serializedModalUI.FindProperty("modalRoot").objectReferenceValue = modal;
            serializedModalUI.FindProperty("closeButton").objectReferenceValue = closeButton;
            // ESC 패널은 열릴 때 중첩 Canvas로 정렬 순서를 덮어쓰므로, 설정 모달도 그보다 높은 순서로 그려야 위에 보이고 클릭됩니다.
            serializedModalUI.FindProperty("drawOnTop").boolValue = true;
            serializedModalUI.FindProperty("sortingOrder").intValue = pauseSortingOrder + PauseModalSortingOffset;
            serializedModalUI.ApplyModifiedPropertiesWithoutUndo();

            serializedPause.FindProperty("settingsButton").objectReferenceValue = settingButton;
            serializedPause.FindProperty("settingsModal").objectReferenceValue = modalUI;
            serializedPause.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(root, GamePlayUIPrefabPath, out bool saved);
            message = saved
                ? $"GamePlayUI 프리팹의 PauseMenuUI 아래에 메인 메뉴와 같은 설정 모달({SettingsModalName})을 넣고 ESC 패널 Setting 버튼에 연결했습니다. " +
                  "Bootstrap부터 플레이해 로비·인게임에서 ESC → Setting → 한국어/English를 눌러 확인하세요."
                : $"GamePlayUI 프리팹을 저장하지 못했습니다: {GamePlayUIPrefabPath}";
            return saved;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>
    /// 메인 메뉴 Canvas처럼 설정 모달 버튼에도 클릭 소리가 나도록 ESC 패널의 UIClickSoundPlayer 설정을 모달 루트에 복사합니다.
    /// ESC 패널의 클릭 소리는 그 패널 아래 버튼에만 반응하므로, 그 위에 뜨는 모달은 따로 붙여야 합니다.
    /// </summary>
    private static void CopyClickSound(Transform pausePanel, GameObject modal)
    {
        UIClickSoundPlayer panelSound = pausePanel.GetComponent<UIClickSoundPlayer>();
        if (panelSound == null)
        {
            return;
        }

        UIClickSoundPlayer modalSound = modal.GetComponent<UIClickSoundPlayer>();
        if (modalSound == null)
        {
            modalSound = modal.AddComponent<UIClickSoundPlayer>();
        }

        // 클립·볼륨·반응 범위만 옮깁니다. 확정 버튼 목록은 ESC 패널 버튼을 가리킬 수 있고 설정 모달에는 게임 입장 버튼이 없어 비워 둡니다.
        SerializedObject serializedPanelSound = new(panelSound);
        SerializedObject serializedModalSound = new(modalSound);
        foreach (string propertyName in ClickSoundCopiedProperties)
        {
            SerializedProperty sourceProperty = serializedPanelSound.FindProperty(propertyName);
            if (sourceProperty != null)
            {
                serializedModalSound.CopyFromSerializedProperty(sourceProperty);
            }
        }

        serializedModalSound.FindProperty("confirmButtons").arraySize = 0;
        serializedModalSound.ApplyModifiedPropertiesWithoutUndo();
    }

    // CopyClickSound가 ESC 패널의 UIClickSoundPlayer에서 설정 모달로 옮기는 필드 이름입니다.
    private static readonly string[] ClickSoundCopiedProperties =
    {
        "clickClip",
        "volume",
        "onlyChildButtons",
        "buttonsOnly",
        "confirmClip",
        "confirmVolume",
    };

    // =====================================================================
    // 공용 도우미
    // =====================================================================

    /// <summary>
    /// 글자에 번역 컴포넌트를 붙이고 번역 표를 연결합니다. UI 글자는 Settings Generator의 LocalizeTMPro,
    /// 3D 글자(TextMeshPro)는 LocalizeTMPro가 받지 못하므로 LocalizeTMPText를 씁니다. 이미 있으면 그것을 씁니다.
    /// </summary>
    private static LocalizeBase EnsureLocalizer(TMP_Text text, LanguageData data, bool recordUndo)
    {
        LocalizeBase localizer = text.GetComponent<LocalizeBase>();
        if (localizer == null)
        {
            if (text is TextMeshProUGUI)
            {
                localizer = AddComponent<LocalizeTMPro>(text.gameObject, recordUndo);
            }
            else
            {
                localizer = AddComponent<LocalizeTMPText>(text.gameObject, recordUndo);
            }
        }

        if (recordUndo)
        {
            Undo.RecordObject(localizer, UndoName);
        }

        localizer.LocalizationProvider = data.Localization;
        if (localizer is LocalizeTMPro uguiLocalizer && text is TextMeshProUGUI uguiText)
        {
            uguiLocalizer.Textfield = uguiText;
        }
        else if (localizer is LocalizeTMPText)
        {
            SetReference(localizer, "textField", text, recordUndo);
        }

        return localizer;
    }

    /// <summary>
    /// 글자에 언어별 폰트 컴포넌트(LanguageFontSwitcher)를 붙이고 번역 표와 언어별 폰트 표를 연결합니다.
    /// </summary>
    private static void EnsureFontSwitcher(TMP_Text text, LanguageData data, bool recordUndo)
    {
        LanguageFontSwitcher switcher = text.GetComponent<LanguageFontSwitcher>();
        if (switcher == null)
        {
            switcher = AddComponent<LanguageFontSwitcher>(text.gameObject, recordUndo);
        }

        SetReference(switcher, "localizationProvider", data.Localization, recordUndo);
        SetReference(switcher, "fontTable", data.FontTable, recordUndo);
    }

    // 열린 씬은 Undo로 되돌릴 수 있게 붙이고, 프리팹 원본 편집처럼 바로 저장하는 곳에서는 Undo 기록 없이 붙입니다.
    private static T AddComponent<T>(GameObject target, bool recordUndo) where T : Component
    {
        return recordUndo ? Undo.AddComponent<T>(target) : target.AddComponent<T>();
    }

    // 글자를 연결하며 번역 표에 새로 넣은 키(목록에 없던 문구, 여러 줄 안내문 키)를 저장합니다.
    private static void SaveTranslations(LanguageData data)
    {
        EditorUtility.SetDirty(data.Localization);
        AssetDatabase.SaveAssetIfDirty(data.Localization);
    }

    private static void LogUntranslatedTerms(List<string> untranslatedTerms, LanguageData data)
    {
        if (untranslatedTerms.Count == 0)
        {
            return;
        }

        Debug.LogWarning(
            $"{LogPrefix} 한국어 번역이 없는 문구 {untranslatedTerms.Count}개를 영어 그대로 번역 표에 넣었습니다. GameLocalizationProvider에서 Korean 칸을 채우세요: " +
            string.Join(", ", untranslatedTerms),
            data.Localization);
    }

    private static T FindInLoadedScenes<T>() where T : Component
    {
        for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
        {
            Scene scene = SceneManager.GetSceneAt(sceneIndex);
            if (!scene.isLoaded)
            {
                continue;
            }

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                T found = root.GetComponentInChildren<T>(true);
                if (found != null)
                {
                    return found;
                }
            }
        }

        return null;
    }

    private static void SetText(Transform target, string value)
    {
        TMP_Text text = target.GetComponent<TMP_Text>();
        if (text != null)
        {
            text.text = value;
        }
    }

    /// <summary>
    /// 직렬화 필드에 참조를 넣습니다. 열린 씬에서는 Undo에 기록하고, 프리팹 원본 편집에서는 기록 없이 넣습니다.
    /// </summary>
    private static void SetReference(Object target, string propertyName, Object value, bool recordUndo = true)
    {
        SerializedObject serializedTarget = new(target);
        SerializedProperty property = serializedTarget.FindProperty(propertyName);
        if (property == null)
        {
            Debug.LogError($"{LogPrefix} {target.GetType().Name}에서 '{propertyName}' 필드를 찾지 못했습니다.", target);
            return;
        }

        property.objectReferenceValue = value;
        if (recordUndo)
        {
            serializedTarget.ApplyModifiedProperties();
        }
        else
        {
            serializedTarget.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    private static T LoadOrCreateAsset<T>(string path, out bool created) where T : ScriptableObject
    {
        T asset = AssetDatabase.LoadAssetAtPath<T>(path);
        created = asset == null;
        if (created)
        {
            EnsureFolder(Path.GetDirectoryName(path)?.Replace('\\', '/'));
            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
        }

        return asset;
    }

    private static void EnsureFolder(string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath) || AssetDatabase.IsValidFolder(folderPath))
        {
            return;
        }

        string parent = Path.GetDirectoryName(folderPath)?.Replace('\\', '/');
        if (!string.IsNullOrEmpty(parent))
        {
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folderPath));
        }
    }

    private static void SaveIfDirty(params Object[] assets)
    {
        foreach (Object asset in assets)
        {
            if (asset != null)
            {
                AssetDatabase.SaveAssetIfDirty(asset);
            }
        }
    }
}
