using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터] 작업 표시줄에서 열린 창 하나를 나타내는 버튼입니다.
/// 맨 앞 창이면 눌린 테두리로 표시하고, 누르면 RetroTaskbar가 넘겨준 동작(복원·최소화·앞으로 가져오기)을 실행합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class RetroTaskbarButton : MonoBehaviour
{
    [Tooltip("[로비 컴퓨터] 누르면 연결된 창을 RetroDesktop.ToggleFromTaskbar로 넘길 버튼입니다.")]
    [SerializeField] private Button button;

    [Tooltip("[로비 컴퓨터] 버튼 배경입니다. 맨 앞 창이면 눌린 테두리 스프라이트로 바꿉니다.")]
    [SerializeField] private Image background;

    [Tooltip("[로비 컴퓨터] 창 이름을 표시할 텍스트입니다.")]
    [SerializeField] private TMP_Text label;

    [Tooltip("[로비 컴퓨터] 창 아이콘을 표시할 이미지입니다.")]
    [SerializeField] private Image icon;

    [Tooltip("[로비 컴퓨터] 평소 버튼 테두리(볼록) 스프라이트입니다.")]
    [SerializeField] private Sprite raisedSprite;

    [Tooltip("[로비 컴퓨터] 맨 앞 창일 때 버튼 테두리(오목) 스프라이트입니다.")]
    [SerializeField] private Sprite pressedSprite;

    private RetroWindow window;
    private Action<RetroWindow> clicked;

    public RetroWindow Window => window;

    private void OnEnable()
    {
        if (button != null)
        {
            button.onClick.AddListener(HandleClicked);
        }
    }

    private void OnDisable()
    {
        if (button != null)
        {
            button.onClick.RemoveListener(HandleClicked);
        }
    }

    /// <summary>
    /// 이 버튼이 나타낼 창과 눌렀을 때의 동작을 연결합니다.
    /// </summary>
    public void Bind(RetroWindow targetWindow, Action<RetroWindow> onClicked)
    {
        window = targetWindow;
        clicked = onClicked;
        if (label != null)
        {
            label.text = window != null ? window.Title : string.Empty;
        }

        if (icon != null)
        {
            Sprite windowIcon = window != null ? window.Icon : null;
            icon.sprite = windowIcon;
            icon.enabled = windowIcon != null;
        }
    }

    public void SetPressed(bool pressed)
    {
        if (background == null)
        {
            return;
        }

        Sprite sprite = pressed ? pressedSprite : raisedSprite;
        if (sprite != null)
        {
            background.sprite = sprite;
        }
    }

    private void HandleClicked()
    {
        clicked?.Invoke(window);
    }
}
