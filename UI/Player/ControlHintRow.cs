using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 조작 안내 한 줄을 키 아이콘과 동작 이름으로 그립니다.
/// 마우스 왼쪽 버튼은 마우스 아이콘을, 그 밖의 키는 키캡 위 글자를 씁니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class ControlHintRow : MonoBehaviour
{
    private const string LeftMousePath = "<Mouse>/leftButton";

    [Tooltip("동작 이름을 표시할 글자입니다.")]
    [SerializeField] private TMP_Text label;

    [Tooltip("키캡 배경입니다. 키 글자 길이에 맞춰 가로로 늘어납니다.")]
    [SerializeField] private LayoutElement keyCap;

    [Tooltip("키캡 위에 표시할 키 글자입니다.")]
    [SerializeField] private TMP_Text keyText;

    [Tooltip("마우스 버튼일 때 키 글자 대신 표시할 마우스 아이콘입니다.")]
    [SerializeField] private RectTransform mouseIcon;

    [Tooltip("키캡의 최소 너비입니다. 한 글자 키는 이 크기의 정사각형입니다.")]
    [SerializeField, Min(0f)] private float minKeyWidth = 36f;

    [Tooltip("긴 키 글자 양옆에 더할 여백의 합입니다.")]
    [SerializeField, Min(0f)] private float keyTextPadding = 20f;

    [Tooltip("비어 있지 않으면 시작할 때 이 안내를 표시합니다. 내용이 바뀌지 않는 고정 줄에 씁니다.")]
    [SerializeField] private ControlHint initialHint;

    // 마지막으로 표시한 영어 동작 이름입니다. 언어가 바뀌면 이 이름으로 다시 번역합니다.
    private string englishLabel;

    private void Awake()
    {
        if (initialHint.Action != null)
        {
            Set(initialHint);
        }
    }

    private void OnEnable()
    {
        // 꺼져 있는 동안 바뀐 언어도 반영되도록 켜질 때마다 이름을 다시 쓰고, 이후 변경은 알림으로 받습니다.
        GameText.AddLanguageChangedListener(HandleLanguageChanged);
        ApplyLabel();
    }

    private void OnDisable()
    {
        GameText.RemoveLanguageChangedListener(HandleLanguageChanged);
    }

    public void Set(ControlHint hint)
    {
        InputAction action = hint.Action;
        bool isMouse = GetBindingPath(action, hint.BindingIndex) == LeftMousePath;
        mouseIcon.gameObject.SetActive(isMouse);
        keyText.gameObject.SetActive(!isMouse);
        float keyWidth = minKeyWidth;
        if (!isMouse)
        {
            keyText.text = string.IsNullOrEmpty(hint.KeyText)
                ? GetBindingDisplay(action, hint.BindingIndex)
                : hint.KeyText;
            keyWidth = Mathf.Max(
                minKeyWidth,
                keyText.GetPreferredValues(keyText.text).x + keyTextPadding);
        }

        keyCap.minWidth = keyWidth;
        keyCap.preferredWidth = keyWidth;
        englishLabel = hint.Label;
        ApplyLabel();
    }

    private void HandleLanguageChanged(string language)
    {
        ApplyLabel();
    }

    private void ApplyLabel()
    {
        if (englishLabel == null)
        {
            return;
        }

        // 아이템·HUD 데이터에 영어로 적힌 동작 이름("Use", "Drop" 등)을 GameText 번역 표에서 현재 언어 문구로 바꿉니다.
        label.text = GameText.Get(englishLabel);
    }

    private static string GetBindingPath(InputAction action, int bindingIndex)
    {
        return action != null && bindingIndex < action.bindings.Count
            ? action.bindings[bindingIndex].effectivePath
            : string.Empty;
    }

    private static string GetBindingDisplay(InputAction action, int bindingIndex)
    {
        return action != null && bindingIndex < action.bindings.Count
            ? action.GetBindingDisplayString(bindingIndex)
            : "?";
    }
}
