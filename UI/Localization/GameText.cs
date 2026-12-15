using System;
using Kamgam.LocalizationForSettings;
using UnityEngine;

/// <summary>
/// [번역] 코드가 화면에 쓰는 문구(메시지, 상태, 상호작용 동작, 아이템 이름 등)를 현재 언어로 바꾸는 도우미입니다.
/// 영어 원문을 번역 키(Term)로 GameLocalizationProvider 번역 표에서 찾아 현재 언어 문구를 돌려주고,
/// 표에 없거나 현재 언어 칸이 비어 있으면 넘겨받은 영어 문구를 그대로 돌려줍니다(임시 아이템 이름, 숫자 등).
/// 이미 번역된 문구를 다시 넘겨도 표에 없으므로 그대로 돌아와, 만드는 쪽과 표시하는 쪽에서 겹쳐 불러도 안전합니다.
/// 번역 표는 씬의 LocalizeTMPro와 설정 창 언어 버튼이 쓰는 것과 같은 에셋이라, 설정 창에서 고른 언어를 그대로 따릅니다.
/// </summary>
public static class GameText
{
    // Resources 폴더 기준 번역 표 경로입니다. SettingsLanguageSetupTool(Tools/Settings Language)이 이 위치에 번역 표를 만듭니다.
    public const string ProviderResourcePath = "Localization/GameLocalizationProvider";

    private static LocalizationProvider provider;
    private static bool hasTriedLoad;

    // 도메인 리로드 없이 플레이를 다시 시작해도 이전 플레이의 번역 표 참조를 쓰지 않도록 처음 상태로 되돌립니다.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        provider = null;
        hasTriedLoad = false;
    }

    /// <summary>
    /// 영어 원문을 번역 키로 써서 현재 언어 문구를 돌려줍니다. 번역이 없으면 영어 원문을 그대로 돌려줍니다.
    /// </summary>
    public static string Get(string english)
    {
        return Get(english, english);
    }

    /// <summary>
    /// 번역 키로 현재 언어 문구를 찾고, 없으면 fallback을 돌려줍니다.
    /// 같은 영어 단어가 쓰임에 따라 다르게 번역돼야 할 때(예: 동작 'Open'과 의뢰 상태 'Open') 영어와 다른 키를 씁니다.
    /// </summary>
    public static string Get(string term, string fallback)
    {
        if (string.IsNullOrEmpty(term))
        {
            return fallback;
        }

        LocalizationProvider loadedProvider = GetProvider();
        if (!LocalizationProvider.IsUsable(loadedProvider))
        {
            return fallback;
        }

        // 표에 없는 키를 Get으로 찾으면 키 자체가 돌아오므로, 먼저 키가 있는지 확인해 fallback을 돌려줍니다.
        ILocalization localization = loadedProvider.GetLocalization();
        if (!localization.HasTerm(term))
        {
            return fallback;
        }

        string text = localization.Get(term);
        return string.IsNullOrEmpty(text) ? fallback : text;
    }

    /// <summary>
    /// 영어 형식 문자열을 현재 언어 형식으로 바꾼 뒤 값을 채웁니다. 예: "Cart {0}" → "장바구니 {0}".
    /// 번역된 형식이 잘못돼 있으면 영어 형식으로 채우고, 영어 형식도 잘못됐으면 FormatException을 그대로 던집니다.
    /// </summary>
    public static string Format(string englishFormat, params object[] args)
    {
        string format = Get(englishFormat);
        try
        {
            return string.Format(format, args);
        }
        catch (FormatException) when (format != englishFormat)
        {
            return string.Format(englishFormat, args);
        }
    }

    /// <summary>
    /// 언어가 바뀌면 listener를 부르도록 등록합니다. GameText로 써 넣은 글자는 스스로 다시 번역되지 않으므로,
    /// 그 글자를 표시하는 쪽이 등록해 두고 알림을 받으면 다시 그립니다. 번역 표가 없으면 아무것도 하지 않습니다.
    /// </summary>
    public static void AddLanguageChangedListener(OnLanguageChangedDelegate listener)
    {
        LocalizationProvider loadedProvider = GetProvider();
        if (LocalizationProvider.IsUsable(loadedProvider))
        {
            loadedProvider.GetLocalization().AddOnLanguageChangedListener(listener);
        }
    }

    /// <summary>
    /// AddLanguageChangedListener로 등록한 listener를 해제합니다.
    /// </summary>
    public static void RemoveLanguageChangedListener(OnLanguageChangedDelegate listener)
    {
        LocalizationProvider loadedProvider = GetProvider();
        if (LocalizationProvider.IsUsable(loadedProvider))
        {
            loadedProvider.GetLocalization().RemoveOnLanguageChangedListener(listener);
        }
    }

    private static LocalizationProvider GetProvider()
    {
        if (provider == null && !hasTriedLoad)
        {
            // 처음 쓸 때 한 번만 불러옵니다. 없으면 경고를 한 번 남기고 이후로는 영어 원문을 그대로 씁니다.
            hasTriedLoad = true;
            provider = Resources.Load<LocalizationProvider>(ProviderResourcePath);
            if (provider == null)
            {
                Debug.LogWarning(
                    $"{nameof(GameText)}: Resources/{ProviderResourcePath} 번역 표를 찾지 못해 코드 문구를 영어로 표시합니다. " +
                    "Tools/Settings Language/1. 언어 데이터·폰트 준비를 실행하세요.");
            }
        }

        return provider;
    }
}
