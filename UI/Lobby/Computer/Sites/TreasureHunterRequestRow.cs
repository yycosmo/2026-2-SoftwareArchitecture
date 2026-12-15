using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [의뢰] Treasure Hunter 사이트의 의뢰 카드 하나입니다. 위에 목표 아이템 그림을 크게, 아래에 이름과 추가보수를 표시합니다.
/// 납품을 마친 카드는 상태 배지(그림을 어둡게 덮는 막 + 비스듬한 'Delivered' 도장)를 켭니다.
/// 왼쪽 위 구석에는 의뢰가 사라지기까지 남은 일수를 D-day 꼬리표로, 오른쪽 위 구석에는 이번 로비에서 새로 올라온 의뢰에만 NEW 꼬리표를 표시합니다.
/// 두 꼬리표 모두 납품을 마친 카드에서는 숨깁니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class TreasureHunterRequestRow : MonoBehaviour
{
    [Tooltip("[의뢰] 목표 아이템 그림을 표시할 이미지입니다. 카드에서는 크게 표시하며 비율을 유지합니다.")]
    [SerializeField] private Image iconImage;

    [Tooltip("[의뢰] 납품을 마친 의뢰에만 켜는 상태 배지(그림을 어둡게 덮는 막과 'Delivered' 도장)입니다.")]
    [SerializeField] private GameObject statusBadge;

    [Tooltip("[의뢰] 목표 아이템 이름을 표시할 텍스트입니다.")]
    [SerializeField] private TMP_Text nameText;

    [Tooltip("[의뢰] 원래 판매가보다 더 받는 추가보수를 +$120처럼 크게 표시할 텍스트입니다.")]
    [SerializeField] private TMP_Text rewardText;

    [Tooltip("[의뢰] 상태 배지 도장의 글자입니다.")]
    [SerializeField] private TMP_Text statusText;

    [Tooltip("[의뢰 기간] 카드 왼쪽 위 구석의 남은 일수 꼬리표 배경입니다. TreasureHunterRequestRow가 남은 일수에 따라 색을 바꾸고, 납품을 마친 카드에서는 통째로 숨깁니다.")]
    [SerializeField] private Image daysLeftBadge;

    [Tooltip("[의뢰 기간] 꼬리표 안에 남은 일수를 D-3·D-1·D-DAY처럼 표시할 텍스트입니다. TreasureHunterRequestRow가 LobbyRequest.DaysLeft로 채웁니다. 비워 두면 표시하지 않습니다.")]
    [SerializeField] private TMP_Text daysLeftText;

    [Tooltip("[의뢰 기간] 남은 일수별 꼬리표 배경·글자 색입니다. 0번이 D-DAY, 1번이 D-1 …이고, 목록보다 많이 남은 의뢰는 마지막 항목을 씁니다.")]
    [SerializeField] private DaysLeftStyle[] daysLeftStyles =
    {
        new() { background = new Color(0.80f, 0.05f, 0.05f, 1f), text = Color.white },
        new() { background = new Color(0.95f, 0.50f, 0.05f, 1f), text = Color.black },
        new() { background = new Color(0.95f, 0.80f, 0.10f, 1f), text = Color.black },
        new() { background = new Color(0.15f, 0.60f, 0.20f, 1f), text = Color.white }
    };

    [Tooltip("[의뢰 기간] 남은 일수 꼬리표의 깜빡임입니다. TreasureHunterRequestRow가 D-DAY(0일)일 때만 켭니다. 비워 두면 깜빡이지 않습니다.")]
    [SerializeField] private RetroBlink daysLeftBlink;

    [Tooltip("[새 의뢰] 카드 오른쪽 위 구석의 NEW 꼬리표입니다. TreasureHunterRequestRow가 이번 로비에서 새로 올라온 의뢰(LobbyRequestBoard.IsNewRequest)에만 켭니다. 비워 두면 표시하지 않습니다.")]
    [SerializeField] private GameObject newBadge;

    [Serializable]
    private struct DaysLeftStyle
    {
        public Color background;
        public Color text;
    }

    /// <summary>
    /// 표시할 의뢰를 연결합니다. bonus는 원래 판매가보다 더 받는 추가보수이고, daysLeft는 의뢰가 사라지기까지 남은 일수,
    /// isNew는 이번 로비에서 새로 올라온 의뢰인지입니다.
    /// </summary>
    public void Bind(Sprite icon, string targetLabel, int bonus, int daysLeft, bool isNew, bool delivered)
    {
        if (iconImage != null)
        {
            iconImage.sprite = icon;
            iconImage.enabled = icon != null;
        }

        // 목표 이름과 문구는 GameText 번역 표에서 현재 언어 문구로 바꿉니다.
        if (nameText != null)
        {
            nameText.text = GameText.Get(targetLabel);
        }

        if (rewardText != null)
        {
            // 짧고 크게 보이도록 언어와 관계없이 +$로 표시합니다.
            rewardText.text = $"+${bonus:N0}";
        }

        if (statusBadge != null)
        {
            statusBadge.SetActive(delivered);
        }

        if (statusText != null)
        {
            statusText.text = GameText.Get("Delivered");
        }

        // 남은 일수는 NEW처럼 언어와 관계없이 D-day로 표시하고, 급할수록 초록 → 노랑 → 주황 → 빨강으로 칠합니다.
        // 납품을 마친 의뢰는 더 이상 기간이 의미 없으므로 꼬리표를 숨깁니다.
        daysLeft = Mathf.Max(0, daysLeft);
        bool hasStyle = daysLeftStyles != null && daysLeftStyles.Length > 0;
        DaysLeftStyle style = hasStyle ? daysLeftStyles[Mathf.Min(daysLeft, daysLeftStyles.Length - 1)] : default;
        if (daysLeftBadge != null)
        {
            daysLeftBadge.gameObject.SetActive(!delivered);
            if (hasStyle)
            {
                daysLeftBadge.color = style.background;
            }
        }

        if (daysLeftText != null)
        {
            daysLeftText.text = daysLeft > 0 ? $"D-{daysLeft}" : "D-DAY";
            if (hasStyle)
            {
                daysLeftText.color = style.text;
            }
        }

        // 마감 날(D-DAY) 의뢰는 꼬리표를 깜빡여 바로 눈에 띄게 합니다.
        if (daysLeftBlink != null)
        {
            daysLeftBlink.enabled = daysLeft == 0 && !delivered;
        }

        if (newBadge != null)
        {
            newBadge.SetActive(isNew && !delivered);
        }
    }
}
