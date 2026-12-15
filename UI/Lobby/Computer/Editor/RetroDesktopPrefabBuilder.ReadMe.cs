using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터 ReadMe] ReadMe.txt 창 본문을 만듭니다.
/// 맨 위 목표·순서 글자(HelpText) 아래에 이동·조작 제목과 HUD 조작 안내와 같은 키캡 줄(ControlHintRow)을 두 칸으로 놓고,
/// 맨 아래에 ESC 안내를 둡니다. 키캡 줄은 HUD용 ControlHintRow 프리팹의 변형(ReadMeControlHintRow)으로 메모장 창 크기·색에 맞춥니다.
/// </summary>
public static partial class RetroDesktopPrefabBuilder
{
    public const string ReadMeHintRowPath = PrefabFolder + "/ReadMeControlHintRow.prefab";

    internal static readonly Vector2 HelpWindowSize = new(640f, 600f);
    internal static readonly Vector2 HelpWindowOffset = new(-100f, 20f);
    internal const float HelpFontSize = 20f;

    private const float HelpTitleSize = 24f;
    private const string HintRowPrefabPath = "Assets/Prefabs/UI/ControlHintRow.prefab";
    private const string InputActionsPath = "Assets/InputSystem_Actions.inputactions";
    private const string KeyboardMouseGroup = "Keyboard&Mouse";
    private static readonly Vector2 HintCellSize = new(304f, 36f);

    // 키캡 줄마다 입력 액션 이름, 키캡 글자(비우면 바인딩 표시 문자열), 동작 이름(GameText 번역 키)입니다.
    // WASD는 복합 바인딩이라, Shift·Ctrl은 표시 문자열이 'Left Shift'·'Control'로 길어 직접 적습니다.
    private static readonly (string Action, string Key, string Label)[] MoveHints =
    {
        ("Move", "WASD", "Move"),
        ("Sprint", "Shift", "Sprint"),
        ("Jump", "", "Jump"),
        ("Crouch", "Ctrl", "Crouch"),
    };

    private static readonly (string Action, string Key, string Label)[] ActionHints =
    {
        ("Interact", "", "Interact"),
        ("UseItem", "", "Use Item"),
        ("DropItem", "", "Drop"),
        ("OpenBackpack", "", "Open Backpack"),
        ("PauseMenu", "", "Menu"),
    };

    /// <summary>
    /// HelpWindow 본문(Body)에 위에서부터 목표·순서 글자, 이동 제목·키캡 줄, 조작 제목·키캡 줄, ESC 안내를 쌓습니다.
    /// introText는 Body 바로 아래의 목표·순서 글자이며, 번역 연결을 유지하려고 새로 만들지 않고 내용만 바꿉니다.
    /// </summary>
    internal static void BuildHelpBody(RectTransform body, TextMeshProUGUI introText)
    {
        VerticalLayoutGroup layout = body.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(10, 10, 8, 8);
        layout.spacing = 8f;
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        introText.text = HelpText;
        introText.fontSize = HelpFontSize;
        introText.transform.SetAsFirstSibling();

        GameObject rowPrefab = EnsureReadMeHintRowPrefab();
        // 입력 에셋에는 액션마다 이름 변경 대비용 숨긴 사본이 하나 더 있으므로, Inspector에 보이는 원본만 씁니다.
        Dictionary<string, InputActionReference> actions = AssetDatabase.LoadAllAssetsAtPath(InputActionsPath)
            .OfType<InputActionReference>()
            .Where(reference => reference.action != null && !reference.hideFlags.HasFlag(HideFlags.HideInHierarchy))
            .ToDictionary(reference => reference.action.name);

        AddText(NewRect("MoveTitle", body), "MOVEMENT", HelpTitleSize, Navy, TextAlignmentOptions.TopLeft, FontStyles.Bold);
        BuildHintGrid(body, "MoveKeys", MoveHints, rowPrefab, actions);
        AddText(NewRect("ActionTitle", body), "CONTROLS", HelpTitleSize, Navy, TextAlignmentOptions.TopLeft, FontStyles.Bold);
        BuildHintGrid(body, "ActionKeys", ActionHints, rowPrefab, actions);
        AddText(NewRect("Footer", body), "ESC: close window · again: leave computer", HelpFontSize, TextBlack, TextAlignmentOptions.TopLeft);
    }

    private static void BuildHintGrid(
        RectTransform body,
        string name,
        (string Action, string Key, string Label)[] hints,
        GameObject rowPrefab,
        Dictionary<string, InputActionReference> actions)
    {
        RectTransform grid = NewRect(name, body);
        GridLayoutGroup layout = grid.gameObject.AddComponent<GridLayoutGroup>();
        layout.cellSize = HintCellSize;
        layout.spacing = new Vector2(0f, 4f);
        layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        layout.constraintCount = 2;

        foreach ((string actionName, string key, string label) in hints)
        {
            InputActionReference action = actions[actionName];
            GameObject rowObject = (GameObject)PrefabUtility.InstantiatePrefab(rowPrefab, grid);
            rowObject.name = actionName;
            ControlHintRow row = rowObject.GetComponent<ControlHintRow>();
            LobbyComputerEditorUtility.Set(row, "initialHint", property =>
            {
                property.FindPropertyRelative("action").objectReferenceValue = action;
                property.FindPropertyRelative("bindingIndex").intValue =
                    Mathf.Max(0, action.action.GetBindingIndex(InputBinding.MaskByGroup(KeyboardMouseGroup)));
                property.FindPropertyRelative("keyText").stringValue = key;
                property.FindPropertyRelative("label").stringValue = label;
            });

            // 에디터에서 프리팹을 열었을 때도 실제 키·이름이 보이도록 한 번 그려 둡니다. 실행 중에는 Awake가 다시 그립니다.
            ControlHint hint = (ControlHint)new SerializedObject(row).FindProperty("initialHint").boxedValue;
            row.Set(hint);
        }
    }

    /// <summary>
    /// ReadMe용 키캡 줄 프리팹 변형을 찾고, 없으면 HUD용 ControlHintRow를 메모장 창에 맞게 줄여 만듭니다.
    /// 키캡 높이 30·키 글자 16(흰색)·동작 이름 20(검정)·화면 기본 폰트를 쓰고, 한국어 폰트는 기존 LanguageFontSwitcher가 바꿉니다.
    /// </summary>
    private static GameObject EnsureReadMeHintRowPrefab()
    {
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(ReadMeHintRowPath);
        if (existing != null)
        {
            return existing;
        }

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(HintRowPrefabPath));
        try
        {
            ControlHintRow row = instance.GetComponent<ControlHintRow>();
            SerializedObject serializedRow = new(row);
            TMP_Text label = (TMP_Text)serializedRow.FindProperty("label").objectReferenceValue;
            TMP_Text keyText = (TMP_Text)serializedRow.FindProperty("keyText").objectReferenceValue;
            LayoutElement keyCap = (LayoutElement)serializedRow.FindProperty("keyCap").objectReferenceValue;
            RectTransform mouseIcon = (RectTransform)serializedRow.FindProperty("mouseIcon").objectReferenceValue;

            instance.GetComponent<HorizontalLayoutGroup>().spacing = 10f;
            LobbyComputerEditorUtility.SetFloat(row, "minKeyWidth", 30f);
            LobbyComputerEditorUtility.SetFloat(row, "keyTextPadding", 16f);
            ((RectTransform)keyCap.transform).sizeDelta = new Vector2(30f, 30f);
            mouseIcon.sizeDelta = new Vector2(15f, 28f);

            keyText.font = font;
            keyText.fontSize = 16f;
            keyText.color = Color.white;
            label.font = font;
            label.fontSize = HelpFontSize;
            label.color = TextBlack;

            return PrefabUtility.SaveAsPrefabAsset(instance, ReadMeHintRowPath);
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }
    }
}
