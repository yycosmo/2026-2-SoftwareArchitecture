using Kamgam.LocalizationForSettings;
using Kamgam.SettingsGenerator;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [설정 창] 언어 버튼 하나(English 또는 한국어)의 선택 표시를 맡습니다.
/// 실행 순서: 버튼 클릭 → 같은 오브젝트의 IntButtonSettingUGUIResolver(Settings Generator)가 language 설정 값을
/// InteractionValue(언어 순번)로 바꿈 → language 설정의 LocalizationConnection이 GameLocalizationProvider의 언어를 바꿈
/// → 언어 변경 알림을 받은 이 컴포넌트가 현재 언어 버튼만 선택 이미지로 바꿈.
/// 언어 순번은 GameLocalizationProvider의 언어 목록 순서(0 = English, 1 = Korean)와 같습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class LanguageOptionButtonView : MonoBehaviour
{
    [Tooltip("[설정 창] LanguageOptionButtonView가 현재 언어 순번을 읽고 언어 변경 알림을 받는 LocalizationProvider입니다. language 설정의 연결(GameLanguageConnection)이 가리키는 GameLocalizationProvider와 같아야 합니다.")]
    [SerializeField] private LocalizationProvider localizationProvider;

    [Tooltip("[설정 창] 이 버튼을 누르면 language 설정을 바꾸는 IntButtonSettingUGUIResolver입니다. LanguageOptionButtonView는 이 리졸버의 InteractionValue를 이 버튼의 언어 순번으로 봅니다.")]
    [SerializeField] private IntButtonSettingUGUIResolver resolver;

    [Tooltip("[설정 창] LanguageOptionButtonView가 선택 여부에 따라 스프라이트를 바꾸는 버튼 배경 Image입니다.")]
    [SerializeField] private Image background;

    [Tooltip("[설정 창] 현재 언어 버튼일 때 LanguageOptionButtonView가 background에 넣는 스프라이트입니다(빨간 BtnConfirm).")]
    [SerializeField] private Sprite selectedSprite;

    [Tooltip("[설정 창] 현재 언어가 아닐 때 LanguageOptionButtonView가 background에 넣는 스프라이트입니다(회색 BtnCancel).")]
    [SerializeField] private Sprite normalSprite;

    private void OnEnable()
    {
        if (LocalizationProvider.IsUsable(localizationProvider))
        {
            localizationProvider.GetLocalization().AddOnLanguageChangedListener(HandleLanguageChanged);
        }

        // 모달이 닫혀 있는 동안 바뀐 언어도 열 때 맞춰 보이도록 켜질 때마다 한 번 갱신합니다.
        RefreshSelection();
    }

    private void OnDisable()
    {
        if (LocalizationProvider.IsUsable(localizationProvider))
        {
            localizationProvider.GetLocalization().RemoveOnLanguageChangedListener(HandleLanguageChanged);
        }
    }

    private void HandleLanguageChanged(string language)
    {
        // IntButtonSettingUGUIResolver는 마지막으로 읽은 설정 값을 따로 들고 있다가, 누를 때 그 값과 같으면 무시합니다.
        // 다른 언어 버튼이 설정을 바꾼 뒤에는 이 값이 낡아 이 버튼을 눌러도 무시되므로, 언어가 바뀔 때마다 설정 값을 다시 읽게 합니다.
        if (resolver != null && resolver.isActiveAndEnabled)
        {
            resolver.Refresh();
        }

        RefreshSelection();
    }

    private void RefreshSelection()
    {
        if (background == null || resolver == null || !LocalizationProvider.IsUsable(localizationProvider))
        {
            return;
        }

        bool isSelected = localizationProvider.GetLocalization().GetLanguageIndex() == resolver.InteractionValue;
        Sprite sprite = isSelected ? selectedSprite : normalSprite;
        if (sprite != null)
        {
            background.sprite = sprite;
        }
    }
}
