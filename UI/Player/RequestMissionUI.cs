using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [의뢰] GamePlayUI의 미션 창(Mission)에 아직 납품하지 않은 의뢰를 모두 표시합니다. 납품한 의뢰는 목록에서 빠집니다.
/// 줄마다 목표 아이템 이름을 표시하고, 의뢰가 올라온 뒤의 탐험에서 아이템을 모으면(수집됨) 체크박스를 체크 이미지로 바꿉니다.
/// 표시할 의뢰가 없으면 줄 목록을 숨기고 빈 문구를 표시합니다. 창 배경은 레이아웃으로 줄 수에 맞춰 늘어납니다.
/// 의뢰가 RowsPerColumn개보다 많으면 왼쪽 열을 RowsPerColumn줄까지 채우고 나머지를 구분선 오른쪽 열에 놓아, 창이 RowsPerColumn줄보다 길어지지 않습니다.
/// 의뢰 상태(LobbyRequestBoard)는 LobbyManager와 InGameManager가 Bind로 연결합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class RequestMissionUI : MonoBehaviour
{
    // 의뢰 줄 원본 안에서 체크박스와 의뢰 문구를 찾을 자식 이름입니다.
    private const string CheckBoxName = "CheckBox";
    private const string TextName = "Text";

    // 한 열에 놓는 최대 줄 수입니다. 이보다 많으면 오른쪽 열에 이어 놓습니다.
    private const int RowsPerColumn = 4;

    [Tooltip("[의뢰] 의뢰 하나를 표시할 줄 원본입니다(CurrentMission/Mission). 표시할 의뢰 수만큼 복제해, 앞쪽 4줄은 원본과 같은 부모(왼쪽 열)에, 나머지는 오른쪽 열에 놓습니다. 자식에 CheckBox(Image)와 Text(TMP)가 있어야 합니다.")]
    [SerializeField] private RectTransform rowTemplate;

    [Tooltip("[의뢰] 왼쪽 열·구분선·오른쪽 열을 담은 줄 목록 전체(RequestList)입니다. 표시할 의뢰가 없으면 통째로 숨깁니다.")]
    [SerializeField] private GameObject rowList;

    [Tooltip("[의뢰] 의뢰가 4개보다 많을 때 다섯째 줄부터 놓는 오른쪽 열(SecondColumn)입니다.")]
    [SerializeField] private RectTransform secondColumn;

    [Tooltip("[의뢰] 두 열 사이의 세로 구분선(ColumnDivider)입니다. 오른쪽 열과 함께 켜고 끕니다.")]
    [SerializeField] private GameObject columnDivider;

    [Tooltip("[의뢰] 목표 아이템을 모았을 때 체크박스에 표시할 이미지입니다. 비워 두면 체크박스 이미지는 바꾸지 않습니다.")]
    [SerializeField] private Sprite collectedCheckSprite;

    [Tooltip("[의뢰] 표시할 의뢰가 없을 때 줄 목록 대신 표시할 문구 오브젝트입니다.")]
    [SerializeField] private GameObject emptyMessage;

    private sealed class Row
    {
        public GameObject Root;
        public Image CheckBox;
        public TMP_Text Text;
    }

    private readonly List<Row> rows = new();
    private readonly List<LobbyRequest> requests = new();
    private LobbyRequestBoard board;

    // 원본 줄이 체크 표시 중일 때 복제될 수 있으므로, 처음 원본 줄의 빈 체크박스 이미지를 기억해 둡니다.
    private Sprite uncheckedSprite;

    private void Awake()
    {
        EnsureRows(1);
        GameText.AddLanguageChangedListener(HandleLanguageChanged);
        Refresh();
    }

    private void OnDestroy()
    {
        GameText.RemoveLanguageChangedListener(HandleLanguageChanged);
        Unbind();
    }

    private void HandleLanguageChanged(string language)
    {
        // 의뢰 줄의 목표 이름은 GameText로 써 넣은 글자라 현재 언어로 다시 씁니다.
        Refresh();
    }

    /// <summary>
    /// 표시할 의뢰 상태를 연결합니다. null이면 연결을 끊고 줄 목록을 숨깁니다.
    /// </summary>
    public void Bind(LobbyRequestBoard requestBoard)
    {
        if (board == requestBoard)
        {
            Refresh();
            return;
        }

        Unbind();
        board = requestBoard;
        if (board != null)
        {
            board.StateChanged += Refresh;
        }

        Refresh();
    }

    /// <summary>
    /// 의뢰 상태 연결을 끊고 줄 목록을 숨깁니다.
    /// </summary>
    public void Unbind()
    {
        if (board != null)
        {
            board.StateChanged -= Refresh;
        }

        board = null;
        Refresh();
    }

    private void Refresh()
    {
        if (rows.Count == 0)
        {
            return;
        }

        int shownCount = 0;
        if (board != null && board.IsReady)
        {
            // 의뢰를 나누지 않고, 아직 납품하지 않은 의뢰를 올라온 순서대로 모두 보여 줍니다. 새 의뢰는 맨 아래에 붙습니다.
            board.GetRequestsInPostedOrder(requests);
            foreach (LobbyRequest request in requests)
            {
                if (!board.IsPendingRequest(request))
                {
                    continue;
                }

                EnsureRows(shownCount + 1);
                ShowRow(rows[shownCount], board.GetTargetName(request), request.IsCollected);
                shownCount++;
            }
        }

        for (int index = 0; index < rows.Count; index++)
        {
            SetActive(rows[index].Root, index < shownCount);
        }

        // 표시할 의뢰가 없으면 줄 목록을 통째로 숨겨 빈 간격이 남지 않게 하고 빈 문구를 대신 표시합니다.
        SetActive(rowList, shownCount > 0);
        SetActive(emptyMessage, shownCount == 0);

        bool hasSecondColumn = shownCount > RowsPerColumn;
        SetActive(columnDivider, hasSecondColumn);
        if (secondColumn != null)
        {
            SetActive(secondColumn.gameObject, hasSecondColumn);
        }
    }

    private void ShowRow(Row row, string message, bool isCollected)
    {
        if (row.Text != null)
        {
            // 목표 아이템 이름은 데이터에 영어로 있으므로 GameText 번역 표에서 현재 언어 문구로 바꿉니다.
            row.Text.text = GameText.Get(message);
        }

        if (row.CheckBox != null)
        {
            row.CheckBox.sprite = isCollected && collectedCheckSprite != null
                ? collectedCheckSprite
                : uncheckedSprite;
        }
    }

    // 줄 원본을 첫 줄로 쓰고, 모자란 줄은 원본을 복제해 왼쪽 열 끝에, 왼쪽 열이 다 차면 오른쪽 열 끝에 차례로 놓습니다.
    // 줄은 늘기만 하고 남는 줄은 숨기므로, 한 번 놓인 줄은 열을 옮기지 않습니다.
    private void EnsureRows(int count)
    {
        if (rowTemplate == null)
        {
            return;
        }

        if (rows.Count == 0)
        {
            rows.Add(CreateRow(rowTemplate.gameObject));
        }

        while (rows.Count < count)
        {
            Transform column = rows.Count < RowsPerColumn ? rowTemplate.parent : secondColumn;
            GameObject clone = Instantiate(rowTemplate.gameObject, column, false);
            clone.name = $"{rowTemplate.name} ({rows.Count + 1})";
            rows.Add(CreateRow(clone));
        }
    }

    private Row CreateRow(GameObject root)
    {
        Transform checkBoxTransform = root.transform.Find(CheckBoxName);
        Transform textTransform = root.transform.Find(TextName);
        Image checkBox = checkBoxTransform != null ? checkBoxTransform.GetComponent<Image>() : null;
        TMP_Text text = textTransform != null ? textTransform.GetComponent<TMP_Text>() : null;
        if (checkBox == null || text == null)
        {
            Debug.LogWarning(
                $"{nameof(RequestMissionUI)}: 의뢰 줄 '{root.name}'에서 '{CheckBoxName}'(Image) 또는 '{TextName}'(TMP)을 찾지 못했습니다.",
                this);
        }

        if (rows.Count == 0 && checkBox != null)
        {
            uncheckedSprite = checkBox.sprite;
        }

        return new Row
        {
            Root = root,
            CheckBox = checkBox,
            Text = text
        };
    }

    private static void SetActive(GameObject target, bool active)
    {
        if (target != null && target.activeSelf != active)
        {
            target.SetActive(active);
        }
    }
}
