using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// [언어별 폰트] 언어마다 TMP 텍스트에 쓸 폰트를 정하는 표입니다.
/// 언어 이름은 Settings Generator(Kamgam)의 GameLocalizationProvider 언어 목록(English, Korean)과 같은 철자를 씁니다.
/// LanguageFontSwitcher가 언어가 바뀔 때마다 이 표를 찾아, 항목이 있으면 그 폰트로 바꾸고 없으면 텍스트의 원래 폰트로 되돌립니다.
/// 예: Korean → DNFForgedBlade-Medium SDF. English는 항목을 두지 않아 씬에 지정된 원래 폰트(MedievalSharp 등)를 그대로 씁니다.
/// </summary>
[CreateAssetMenu(fileName = "LanguageFontTable", menuName = "Game/Localization/Language Font Table")]
public sealed class LanguageFontTable : ScriptableObject
{
    /// <summary>
    /// 언어 이름 하나와 그 언어에서 쓸 폰트 한 쌍입니다.
    /// </summary>
    [Serializable]
    private struct LanguageFont
    {
        [Tooltip("[언어별 폰트] LanguageFontSwitcher가 현재 언어와 비교하는 언어 이름입니다. GameLocalizationProvider의 언어 목록(English, Korean)과 철자가 같아야 합니다.")]
        public string language;

        [Tooltip("[언어별 폰트] 현재 언어가 이 언어일 때 LanguageFontSwitcher가 TMP 텍스트에 넣는 폰트입니다.")]
        public TMP_FontAsset font;
    }

    [Tooltip("[언어별 폰트] LanguageFontSwitcher가 언어가 바뀔 때마다 찾는 언어-폰트 목록입니다. 목록에 없는 언어는 텍스트의 원래 폰트를 씁니다.")]
    [SerializeField] private List<LanguageFont> fonts = new();

    /// <summary>
    /// 언어에 지정된 폰트를 찾습니다. 지정이 없거나 폰트가 비어 있으면 false를 돌려줍니다.
    /// </summary>
    public bool TryGetFont(string language, out TMP_FontAsset font)
    {
        if (!string.IsNullOrEmpty(language))
        {
            foreach (LanguageFont entry in fonts)
            {
                if (entry.font != null && entry.language == language)
                {
                    font = entry.font;
                    return true;
                }
            }
        }

        font = null;
        return false;
    }
}
