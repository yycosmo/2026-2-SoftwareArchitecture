using Kamgam.LocalizationForSettings;
using TMPro;
using UnityEngine;

/// <summary>
/// [언어별 폰트] 현재 언어에 맞춰 같은 오브젝트의 TMP 텍스트 폰트를 바꿉니다.
/// 현재 언어는 Settings Generator(Kamgam)의 LocalizationProvider(GameLocalizationProvider)가 들고 있고,
/// 설정 창의 language 설정이 LocalizationConnection을 거쳐 이 언어를 바꿉니다.
/// LanguageFontTable에 현재 언어의 폰트가 있으면(Korean → DNF ForgedBlade) 그 폰트로,
/// 없으면(English) 씬에 지정돼 있던 원래 폰트와 머티리얼로 되돌립니다.
/// 문구 번역은 같은 오브젝트의 LocalizeTMPro(Settings Generator)가 따로 맡습니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(TMP_Text))]
public sealed class LanguageFontSwitcher : MonoBehaviour
{
    [Tooltip("[언어별 폰트] LanguageFontSwitcher가 현재 언어를 읽고 언어 변경 알림을 받는 LocalizationProvider입니다. 같은 텍스트의 LocalizeTMPro와 같은 GameLocalizationProvider를 연결합니다.")]
    [SerializeField] private LocalizationProvider localizationProvider;

    [Tooltip("[언어별 폰트] LanguageFontSwitcher가 언어마다 쓸 폰트를 찾는 표(LanguageFontTable)입니다.")]
    [SerializeField] private LanguageFontTable fontTable;

    private TMP_Text text;
    private TMP_FontAsset defaultFont;
    private Material defaultMaterial;

    private void Awake()
    {
        // 처음 켜질 때 씬에 지정된 폰트와 머티리얼을 기억해 두었다가, 표에 없는 언어(English)로 돌아오면 되돌립니다.
        text = GetComponent<TMP_Text>();
        defaultFont = text.font;
        defaultMaterial = text.fontSharedMaterial;
    }

    private void OnEnable()
    {
        if (!LocalizationProvider.IsUsable(localizationProvider))
        {
            return;
        }

        // 꺼져 있는 동안 바뀐 언어도 반영되도록 켜질 때마다 현재 언어를 한 번 적용하고, 이후 변경은 알림으로 받습니다.
        ILocalization localization = localizationProvider.GetLocalization();
        localization.AddOnLanguageChangedListener(HandleLanguageChanged);
        ApplyFont(localization.GetLanguage());
    }

    private void OnDisable()
    {
        if (!LocalizationProvider.IsUsable(localizationProvider))
        {
            return;
        }

        localizationProvider.GetLocalization().RemoveOnLanguageChangedListener(HandleLanguageChanged);
    }

    private void HandleLanguageChanged(string language)
    {
        ApplyFont(language);
    }

    private void ApplyFont(string language)
    {
        if (fontTable != null && fontTable.TryGetFont(language, out TMP_FontAsset languageFont))
        {
            // 새 폰트를 넣으면 TMP가 그 폰트의 기본 머티리얼을 함께 넣습니다.
            if (text.font != languageFont)
            {
                text.font = languageFont;
            }

            return;
        }

        // 언어가 아직 정해지지 않았거나(null) 표에 없는 언어면 원래 폰트로 둡니다.
        if (text.font != defaultFont)
        {
            text.font = defaultFont;
            text.fontSharedMaterial = defaultMaterial;
        }
    }
}
