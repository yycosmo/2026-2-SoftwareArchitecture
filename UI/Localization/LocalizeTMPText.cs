using Kamgam.LocalizationForSettings;
using TMPro;
using UnityEngine;

/// <summary>
/// [번역] TMP 글자의 번역 키(Term)를 현재 언어 문구로 바꿉니다. 월드에 놓인 3D TextMeshPro에도 씁니다.
/// Settings Generator의 LocalizeTMPro는 UI 글자(TextMeshProUGUI)만 받으므로, 로비 표지판(Delivery, SELL) 같은
/// 3D 글자는 이 컴포넌트로 번역합니다. 켜질 때 번역하고 언어가 바뀌면 다시 번역하는 동작은 LocalizeBase가 맡습니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(TMP_Text))]
public sealed class LocalizeTMPText : LocalizeBase
{
    [Tooltip("[번역] LocalizeTMPText가 번역 문구를 써 넣을 TMP 글자입니다. 같은 오브젝트의 TextMeshPro(3D) 또는 TextMeshProUGUI입니다.")]
    [SerializeField] private TMP_Text textField;

    public override void Awake()
    {
        // 연결이 비어 있으면 같은 오브젝트의 TMP 글자를 씁니다. LocalizeBase.Awake가 언어 변경 알림을 구독합니다.
        if (textField == null)
        {
            textField = GetComponent<TMP_Text>();
        }

        base.Awake();
    }

    public override string GetText()
    {
        return textField != null ? textField.text : null;
    }

    public override void SetText(string text)
    {
        if (textField != null)
        {
            textField.text = text;
        }
    }

#if UNITY_EDITOR
    public override void Reset()
    {
        // 에디터에서 처음 붙일 때 LocalizeBase.Reset이 지금 글자를 번역 키로 읽을 수 있도록 글자를 먼저 연결합니다.
        textField = GetComponent<TMP_Text>();
        base.Reset();
    }
#endif
}
