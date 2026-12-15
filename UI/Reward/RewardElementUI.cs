using TMPro;
using UnityEngine;

/// <summary>
/// 보상 목록 한 줄의 텍스트 표시를 담당합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class RewardElementUI : MonoBehaviour
{
    [Tooltip("보상 항목 또는 합계 문구를 표시할 텍스트입니다.")]
    [SerializeField] private TMP_Text valueText;

    public void SetText(string value)
    {
        if (valueText == null)
        {
            Debug.LogWarning(
                $"{nameof(RewardElementUI)}: 표시할 텍스트가 연결되지 않았습니다.",
                this);
            return;
        }

        valueText.text = value ?? string.Empty;
    }
}
