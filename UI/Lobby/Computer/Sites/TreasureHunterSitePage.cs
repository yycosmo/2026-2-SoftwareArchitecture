using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// [의뢰] Treasure Hunter 사이트 페이지입니다. 의뢰는 자동으로 진행되므로 이 페이지는 의뢰와 추가보수를 확인하는 용도입니다.
/// 올라와 있는 의뢰(최대 LobbyRequestBoard.RequestCapacity개)를 분류 없이 한 격자에 카드로 보여 주고, 납품한 의뢰는 'Delivered' 도장을 찍어 둡니다.
/// 의뢰 상태는 ILobbyComputerServices.Requests(LobbyRequestBoard)에서 읽습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class TreasureHunterSitePage : MonoBehaviour
{
    // 예전에는 납품 대기·새 의뢰 두 구역으로 나눴고, 남긴 구역이 '새 의뢰'(activeContainer) 자리라 그 연결을 이어받습니다.
    [Tooltip("[의뢰] 의뢰 카드를 늘어놓을 격자입니다. TreasureHunterSitePage가 의뢰마다 카드를 복제해 넣고, 의뢰가 없으면 숨깁니다.")]
    [FormerlySerializedAs("activeContainer")]
    [SerializeField] private RectTransform requestContainer;

    [Tooltip("[의뢰] 의뢰마다 복제할 카드 원본입니다. 비활성 상태로 둡니다.")]
    [SerializeField] private TreasureHunterRequestRow rowTemplate;

    [Tooltip("[의뢰] 올라온 의뢰가 없을 때 표시할 안내 텍스트입니다.")]
    [SerializeField] private TMP_Text emptyText;

    private readonly List<TreasureHunterRequestRow> requestRows = new();
    private readonly List<LobbyRequest> requests = new();

    private RetroDesktop desktop;
    private LobbyRequestBoard boundBoard;

    private ILobbyComputerServices Services => desktop != null ? desktop.Services : null;

    private void Awake()
    {
        desktop = GetComponentInParent<RetroDesktop>(true);
        if (rowTemplate != null)
        {
            rowTemplate.gameObject.SetActive(false);
        }
    }

    private void OnEnable()
    {
        if (desktop != null)
        {
            desktop.ServicesChanged += HandleServicesChanged;
        }

        GameText.AddLanguageChangedListener(HandleLanguageChanged);
        HandleServicesChanged();
    }

    private void OnDisable()
    {
        if (desktop != null)
        {
            desktop.ServicesChanged -= HandleServicesChanged;
        }

        GameText.RemoveLanguageChangedListener(HandleLanguageChanged);
        BindBoard(null);
    }

    private void HandleLanguageChanged(string language)
    {
        // 카드·빈 목록 문구는 GameText로 써 넣은 글자라 현재 언어로 다시 씁니다.
        Refresh();
    }

    private void HandleServicesChanged()
    {
        ILobbyComputerServices services = Services;
        BindBoard(services != null ? services.Requests : null);
        Refresh();
    }

    private void BindBoard(LobbyRequestBoard board)
    {
        if (boundBoard == board)
        {
            return;
        }

        if (boundBoard != null)
        {
            boundBoard.StateChanged -= Refresh;
        }

        boundBoard = board;
        if (boundBoard != null)
        {
            boundBoard.StateChanged += Refresh;
        }
    }

    private void Refresh()
    {
        bool hasBoard = boundBoard != null && boundBoard.IsReady;
        int requestCount = 0;
        if (hasBoard)
        {
            // 의뢰를 나누지 않고 올라온 순서대로 한 격자에 놓아, 새 의뢰가 격자 끝(오른쪽 아래)에 붙습니다.
            // 납품한 의뢰도 다음 탐험을 떠날 때까지 제자리에 도장을 찍어 보여 줍니다.
            boundBoard.GetRequestsInPostedOrder(requests);
            foreach (LobbyRequest request in requests)
            {
                BindRow(GetOrCreateRow(requestRows, requestContainer, requestCount++), request);
            }
        }

        HideUnusedRows(requestRows, requestCount);
        if (requestContainer != null)
        {
            requestContainer.gameObject.SetActive(requestCount > 0);
        }

        if (emptyText != null)
        {
            emptyText.gameObject.SetActive(requestCount == 0);
            emptyText.text = GameText.Get(hasBoard
                ? "No requests posted."
                : "Connecting to the server...");
        }
    }

    private void BindRow(TreasureHunterRequestRow row, in LobbyRequest request)
    {
        if (row == null)
        {
            return;
        }

        // 추가보수는 원래 판매가보다 더 받는 금액입니다. 납품하면 판매가 대신 보수를 받으므로 보수에서 판매가를 뺍니다.
        boundBoard.TryGetTargetItem(request, out ValuableItemDefinition targetItem);
        int saleValue = targetItem != null ? targetItem.Value : 0;
        row.gameObject.SetActive(true);
        row.Bind(
            targetItem != null ? targetItem.InventoryIcon : null,
            boundBoard.GetTargetName(request),
            Mathf.Max(0, request.Reward - saleValue),
            request.DaysLeft,
            boundBoard.IsNewRequest(request),
            request.IsDelivered);
    }

    private static void HideUnusedRows(List<TreasureHunterRequestRow> rows, int usedCount)
    {
        for (int index = usedCount; index < rows.Count; index++)
        {
            rows[index].gameObject.SetActive(false);
        }
    }

    private TreasureHunterRequestRow GetOrCreateRow(List<TreasureHunterRequestRow> rows, RectTransform container, int index)
    {
        if (rowTemplate == null || container == null)
        {
            return null;
        }

        while (rows.Count <= index)
        {
            TreasureHunterRequestRow created = Instantiate(rowTemplate, container);
            created.name = $"RequestCard_{rows.Count}";
            rows.Add(created);
        }

        return rows[index];
    }
}
