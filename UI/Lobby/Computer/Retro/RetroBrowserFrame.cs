using TMPro;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터] 창 안의 옛날 웹 브라우저 틀입니다. 주소창 문구만 관리하고,
/// 실제 페이지 내용(구매·의뢰 사이트)은 자식 페이지 컴포넌트가 그립니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class RetroBrowserFrame : MonoBehaviour
{
    [Tooltip("[로비 컴퓨터] 가짜 주소를 표시할 주소창 텍스트입니다.")]
    [SerializeField] private TMP_Text addressText;

    [Tooltip("[로비 컴퓨터] 창을 열 때 처음 표시할 사이트 주소입니다.")]
    [SerializeField] private string homeAddress = "http://www.ghostmart.com/";

    public string HomeAddress => homeAddress;

    private void OnEnable()
    {
        SetAddress(homeAddress);
    }

    /// <summary>
    /// 주소창 문구를 바꿉니다. 사이트 안에서 페이지를 옮길 때 페이지 컴포넌트가 호출합니다.
    /// </summary>
    public void SetAddress(string address)
    {
        if (addressText != null)
        {
            addressText.text = address;
        }
    }
}
