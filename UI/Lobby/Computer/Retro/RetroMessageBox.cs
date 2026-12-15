using TMPro;
using UnityEngine;
using UnityEngine.UI;

public enum RetroMessageIcon
{
    Info,
    Warning,
    Error
}

/// <summary>
/// [로비 컴퓨터] 바탕화면 맨 앞에 띄우는 옛날 윈도우풍 메시지 상자입니다.
/// 이 오브젝트는 화면 전체를 덮는 투명 차단막이고, 자식 대화상자의 확인·닫기 버튼으로 닫습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class RetroMessageBox : MonoBehaviour
{
    [Tooltip("[로비 컴퓨터] 대화상자 제목 텍스트입니다.")]
    [SerializeField] private TMP_Text titleText;

    [Tooltip("[로비 컴퓨터] 대화상자 본문 텍스트입니다.")]
    [SerializeField] private TMP_Text messageText;

    [Tooltip("[로비 컴퓨터] 정보·경고·오류 그림을 표시할 이미지입니다.")]
    [SerializeField] private Image iconImage;

    [Tooltip("[로비 컴퓨터] 정보 메시지 그림입니다.")]
    [SerializeField] private Sprite infoSprite;

    [Tooltip("[로비 컴퓨터] 경고 메시지 그림입니다.")]
    [SerializeField] private Sprite warningSprite;

    [Tooltip("[로비 컴퓨터] 오류 메시지 그림입니다.")]
    [SerializeField] private Sprite errorSprite;

    [Tooltip("[로비 컴퓨터] 누르면 대화상자를 닫는 확인 버튼입니다.")]
    [SerializeField] private Button okButton;

    [Tooltip("[로비 컴퓨터] 제목 표시줄의 닫기 버튼입니다.")]
    [SerializeField] private Button closeButton;

    // 언어가 바뀌면 다시 번역할 수 있도록 Show가 받은 영어 제목·메시지를 기억합니다.
    private string title;
    private string message;

    public bool IsOpen => gameObject.activeSelf;

    private void OnEnable()
    {
        if (okButton != null)
        {
            okButton.onClick.AddListener(Close);
        }

        if (closeButton != null)
        {
            closeButton.onClick.AddListener(Close);
        }

        GameText.AddLanguageChangedListener(HandleLanguageChanged);
    }

    private void OnDisable()
    {
        if (okButton != null)
        {
            okButton.onClick.RemoveListener(Close);
        }

        if (closeButton != null)
        {
            closeButton.onClick.RemoveListener(Close);
        }

        GameText.RemoveLanguageChangedListener(HandleLanguageChanged);
    }

    private void HandleLanguageChanged(string language)
    {
        ApplyTexts();
    }

    /// <summary>
    /// 메시지 상자를 띄웁니다. 사이트 이름과 결과 메시지(LobbyMarketMessages 등)를 영어로 넘기면 현재 언어 문구로 바꿔 표시합니다.
    /// </summary>
    public void Show(string title, string message, RetroMessageIcon icon)
    {
        this.title = title;
        this.message = message;
        ApplyTexts();

        if (iconImage != null)
        {
            Sprite sprite = icon switch
            {
                RetroMessageIcon.Warning => warningSprite,
                RetroMessageIcon.Error => errorSprite,
                _ => infoSprite
            };
            iconImage.sprite = sprite;
            iconImage.enabled = sprite != null;
        }

        gameObject.SetActive(true);
        // 창과 시작 메뉴보다 앞에 그려 다른 클릭을 막습니다.
        transform.SetAsLastSibling();
    }

    public void Close()
    {
        gameObject.SetActive(false);
    }

    private void ApplyTexts()
    {
        if (titleText != null)
        {
            titleText.text = GameText.Get(title);
        }

        if (messageText != null)
        {
            messageText.text = GameText.Get(message);
        }
    }
}
