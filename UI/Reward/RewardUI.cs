using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;
using UnityEngine.UI;

/// <summary>
/// 클리어 보상 결과를 구독하고 정산 화면을 표시합니다.
/// </summary>
[MovedFrom(true, sourceClassName: "RewardView")]
public sealed class RewardUI : MonoBehaviour
{
    [Header("보상 화면 연결")]
    [Tooltip("체크를 해제하면 클리어 보상 계산은 유지하고 화면 표시만 건너뜁니다.")]
    [SerializeField] private bool showRewardPanel = false;

    [Tooltip("보상 화면의 최상위 UI 오브젝트입니다.")]
    [SerializeField] private GameObject rewardRoot;

    [Tooltip("정산 아이템 항목들이 생성될 Content 영역입니다.")]
    [SerializeField] private Transform rewardListContent;

    [Tooltip("아이템 목록을 스크롤하는 ScrollRect입니다.")]
    [SerializeField] private ScrollRect rewardScrollRect;

    [Tooltip("정산 아이템 한 줄을 표시할 UI 프리팹입니다.")]
    [SerializeField] private RewardElementUI rewardElementPrefab;

    [Tooltip("자동으로 축소된 항목들 사이에 추가로 둘 세로 여백입니다.")]
    [SerializeField] private float rowGap = 10f;

    [Header("배치 영역")]
    [Tooltip("보상 항목이 배치되어야 할 영역입니다. 지정하면 이 영역의 폭/높이와 항목 개수에 맞춰 자동으로 축소 배율을 계산하고, 항목들을 이 영역의 자식으로 생성합니다. 비워두면 rewardListContent를 그대로 사용합니다.")]
    [SerializeField] private RectTransform rewardListArea;

    [Tooltip("항목이 아무리 많아도 이 배율 밑으로는 줄이지 않습니다. 이보다 더 줄여야 하면 영역을 벗어날 수 있습니다.")]
    [SerializeField, Range(0.1f, 1f)] private float minElementScale = 0.5f;

    private readonly List<GameObject> spawnedRewardElements = new();
    private IClearRewardResultSource rewardSource;
    private IInputModeService inputModes;
    private IBackpackCommands backpackCommands;
    private float elementScale = 1f;

    private Transform ElementParent =>
        rewardListArea != null ? rewardListArea : rewardListContent;

    public bool HasRequiredReferences =>
        !showRewardPanel ||
        (rewardRoot != null &&
         ElementParent != null &&
         rewardElementPrefab != null);

    private void Awake()
    {
        if (rewardRoot != null)
        {
            rewardRoot.SetActive(false);
        }
    }

    private void OnDestroy()
    {
        Unbind();
    }

    public void Bind(
        IClearRewardResultSource activeRewardSource,
        LocalPlayerContext context)
    {
        Unbind();
        rewardSource = activeRewardSource;
        inputModes = context.InputModes;
        backpackCommands = context.BackpackCommands;

        if (rewardSource == null)
        {
            return;
        }

        rewardSource.ClearCompleted += HandleRewardCompleted;
        if (rewardSource.LastRewardResult != null)
        {
            HandleRewardCompleted(rewardSource.LastRewardResult);
        }
    }

    public void Unbind()
    {
        if (rewardSource != null)
        {
            rewardSource.ClearCompleted -= HandleRewardCompleted;
        }

        rewardSource = null;
        inputModes = null;
        backpackCommands = null;
        Clear();
    }

    private void HandleRewardCompleted(ClearRewardResult result)
    {
        if (result == null)
        {
            return;
        }

        backpackCommands?.RequestCloseBackpack();
        inputModes?.EnterTerminalMode(LocalInputMode.Reward);
        Render(result);
    }

    private void Render(ClearRewardResult result)
    {
        if (!showRewardPanel)
        {
            return;
        }

        if (rewardRoot == null ||
            ElementParent == null ||
            rewardElementPrefab == null)
        {
            Debug.LogWarning(
                $"{nameof(RewardUI)}: 보상 UI 표시를 위한 연결이 부족합니다.",
                this);
            return;
        }

        ClearRewardElements();
        rewardRoot.SetActive(true);
        int totalElementCount = result.RewardItems.Count + 1;
        CalculateElementScale(totalElementCount);

        for (int i = 0; i < result.RewardItems.Count; i++)
        {
            CreateRewardElement(i, result.RewardItems[i]);
        }

        CreateTotalValueElement(result.TotalValue);
        RefreshRewardListLayout();
    }

    private void Clear()
    {
        ClearRewardElements();
        if (rewardRoot != null)
        {
            rewardRoot.SetActive(false);
        }
    }

    private void CreateRewardElement(
        int index,
        ClearRewardItemData rewardItem)
    {
        RewardElementUI elementUI =
            Instantiate(rewardElementPrefab, ElementParent);
        GameObject element = elementUI.gameObject;
        element.SetActive(true);
        PositionAndScaleElement(element, spawnedRewardElements.Count);
        spawnedRewardElements.Add(element);
        // 아이템 표시 이름은 데이터에 영어로 있으므로 번역 표에서 현재 언어 문구로 바꿉니다.
        elementUI.SetText(
            $"{index + 1}. {GameText.Get(rewardItem.ItemName)} : {rewardItem.Value}");
    }

    private void CreateTotalValueElement(int totalValue)
    {
        RewardElementUI elementUI =
            Instantiate(rewardElementPrefab, ElementParent);
        GameObject element = elementUI.gameObject;
        element.SetActive(true);
        PositionAndScaleElement(element, spawnedRewardElements.Count);
        spawnedRewardElements.Add(element);
        elementUI.SetText($"{GameText.Get("Total")} : {totalValue}");
    }

    private void CalculateElementScale(int totalElementCount)
    {
        elementScale = 1f;
        if (rewardElementPrefab.transform is not RectTransform prefabRect ||
            ElementParent is not RectTransform areaRect ||
            totalElementCount <= 0)
        {
            return;
        }

        float prefabWidth = prefabRect.rect.width;
        float prefabHeight = prefabRect.rect.height;
        float availableWidth = areaRect.rect.width;
        float availableHeight = areaRect.rect.height;
        float widthScale = prefabWidth > 0f
            ? availableWidth / prefabWidth
            : 1f;
        float heightBudgetPerRow =
            availableHeight / totalElementCount - rowGap;
        float heightScale = prefabHeight > 0f
            ? heightBudgetPerRow / prefabHeight
            : 1f;

        elementScale = Mathf.Clamp(
            Mathf.Min(widthScale, heightScale),
            minElementScale,
            1f);
    }

    private void PositionAndScaleElement(
        GameObject element,
        int slotIndex)
    {
        if (element.transform is not RectTransform rect ||
            ElementParent is not RectTransform areaRect)
        {
            return;
        }

        rect.localScale = Vector3.one * elementScale;
        float scaledHeight = rect.rect.height * elementScale;
        float rowHeight = scaledHeight + rowGap;
        float startY =
            areaRect.rect.height * 0.5f - scaledHeight * 0.5f;
        rect.anchoredPosition =
            new Vector2(0f, startY - slotIndex * rowHeight);
    }

    private void RefreshRewardListLayout()
    {
        if (ElementParent is RectTransform contentRect)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);
        }

        if (rewardScrollRect != null)
        {
            rewardScrollRect.verticalNormalizedPosition = 1f;
        }
    }

    private void ClearRewardElements()
    {
        for (int i = 0; i < spawnedRewardElements.Count; i++)
        {
            if (spawnedRewardElements[i] != null)
            {
                Destroy(spawnedRewardElements[i]);
            }
        }

        spawnedRewardElements.Clear();
    }
}
