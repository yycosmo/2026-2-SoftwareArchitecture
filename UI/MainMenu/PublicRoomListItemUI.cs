using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 공개 방 하나의 이름, 참가 인원, 비밀번호 여부를 프리팹 UI에 표시합니다.
/// </summary>
public sealed class PublicRoomListItemUI : MonoBehaviour, IPointerClickHandler
{
    [Tooltip("방 이름을 표시하는 텍스트입니다.")]
    [SerializeField] private TMP_Text roomInformationText;
    [Tooltip("현재 참가 인원과 최대 인원을 '현재/최대' 형식으로 표시하는 텍스트입니다.")]
    [SerializeField] private TMP_Text roomMemberText;
    [Tooltip("비밀번호가 설정된 방에서만 표시하는 자물쇠 이미지 객체입니다.")]
    [SerializeField] private GameObject lockImageRoot;
    [Tooltip("이 방을 참가 대상으로 선택할 때 사용하는 목록 항목 버튼입니다.")]
    [SerializeField] private Button selectionButton;

    private UnityAction selectionAction;
    private UnityAction doubleClickAction;

    /// <summary>
    /// Fusion 세션 정보를 목록 항목의 텍스트와 자물쇠 표시 상태에 반영합니다.
    /// </summary>
    public void Bind(
        string roomName,
        int currentPlayerCount,
        int maximumPlayerCount,
        bool hasPassword,
        UnityAction onSelected,
        UnityAction onDoubleClicked)
    {
        if (roomInformationText != null)
        {
            roomInformationText.text = roomName;
        }

        if (roomMemberText != null)
        {
            roomMemberText.text = $"{currentPlayerCount}/{maximumPlayerCount}";
        }

        if (lockImageRoot != null)
        {
            lockImageRoot.SetActive(hasPassword);
        }

        if (selectionButton != null)
        {
            // 재사용될 경우 기존 선택 콜백을 제거하고 현재 세션 선택 동작만 연결합니다.
            if (selectionAction != null)
            {
                selectionButton.onClick.RemoveListener(selectionAction);
            }

            selectionAction = onSelected;
            selectionButton.onClick.AddListener(selectionAction);
        }

        doubleClickAction = onDoubleClicked;
    }

    /// <summary>
    /// 같은 항목을 왼쪽 버튼으로 연속 두 번 클릭하면 방 참가 콜백을 실행합니다.
    /// </summary>
    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left ||
            eventData.clickCount != 2)
        {
            return;
        }

        doubleClickAction?.Invoke();
    }

    private void OnDestroy()
    {
        // 목록 갱신으로 항목이 제거될 때 버튼에 남은 콜백 참조를 정리합니다.
        if (selectionButton != null && selectionAction != null)
        {
            selectionButton.onClick.RemoveListener(selectionAction);
        }
    }
}
