using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

/// <summary>
/// 현재 선택된 상호작용의 동작 안내 목록을 조준선 주변에 표시합니다.
/// 첫 동작은 조준선 위 칸, 나머지 동작은 조준선 아래 칸에 차례로 놓고, 줄은 동작 수만큼 줄 원본을 복제해 씁니다.
/// 상호작용을 실행하지 못한 이유는 아래 칸 밑에 잠깐 알림으로 띄웁니다.
/// </summary>
[MovedFrom(true, sourceClassName: "InteractionPromptView")]
[DisallowMultipleComponent]
public sealed class InteractionPromptUI : MonoBehaviour
{
    [Tooltip("동작 안내나 알림이 있을 때만 표시할 패널입니다.")]
    [SerializeField] private GameObject canInteractPanel;

    [Header("동작 줄")]
    [Tooltip("동작 하나를 표시할 줄 원본입니다. 동작 수만큼 복제해 위·아래 칸에 나눠 놓습니다.")]
    [SerializeField] private InteractionPromptRow rowTemplate;

    [Tooltip("첫 동작을 놓을 조준선 위 칸입니다.")]
    [SerializeField] private RectTransform aboveSlot;

    [Tooltip("두 번째 동작부터 차례로 놓을 조준선 아래 칸입니다. 비어 있어도 줄 하나 높이를 차지해 알림 위치를 고정합니다.")]
    [SerializeField] private RectTransform belowSlot;

    [Header("알림")]
    [Tooltip("상호작용을 실행하지 못한 이유를 아래 칸 밑에 잠깐 표시할 글자입니다.")]
    [SerializeField] private TMP_Text noticeText;

    [Tooltip("알림을 표시하는 시간(초)입니다.")]
    [SerializeField, Min(0f)] private float noticeDuration = 2f;

    private readonly List<InteractionPromptRow> rows = new();
    private IInteractionPromptReadModel readModel;
    private IInteractionBindingDisplay bindingDisplay;
    private bool isPromptVisible;
    private float noticeHideTime;

    public bool HasRequiredReferences =>
        canInteractPanel != null &&
        rowTemplate != null &&
        rowTemplate.HasRequiredReferences &&
        aboveSlot != null &&
        belowSlot != null &&
        noticeText != null;

    private void Awake()
    {
        rows.Add(rowTemplate);
        Hide();
    }

    private void OnDestroy()
    {
        Unbind();
    }

    private void Update()
    {
        if (bindingDisplay != null)
        {
            foreach (InteractionPromptRow row in rows)
            {
                if (row.IsHold && row.gameObject.activeSelf)
                {
                    row.SetHoldProgress(bindingDisplay.ContextHoldProgress);
                }
            }
        }

        if (noticeText.gameObject.activeSelf && Time.time >= noticeHideTime)
        {
            noticeText.gameObject.SetActive(false);
            if (!isPromptVisible)
            {
                Hide();
            }
        }
    }

    public void Bind(LocalPlayerContext context)
    {
        Unbind();
        readModel = context.InteractionPromptReadModel;
        bindingDisplay = context.InteractionBindingDisplay;
        if (readModel == null)
        {
            return;
        }

        readModel.InteractionPromptChanged += HandlePromptChanged;
        readModel.InteractionNoticeRaised += HandleNoticeRaised;
        HandlePromptChanged(readModel.InteractionPromptSnapshot);
    }

    public void Unbind()
    {
        if (readModel != null)
        {
            readModel.InteractionPromptChanged -= HandlePromptChanged;
            readModel.InteractionNoticeRaised -= HandleNoticeRaised;
        }

        readModel = null;
        bindingDisplay = null;
        Hide();
    }

    private void HandleNoticeRaised(string message)
    {
        // 출발 조건 등 영어 알림 문구("Everyone must board" 등)를 GameText 번역 표에서 현재 언어 문구로 바꿉니다.
        noticeText.text = GameText.Get(message);
        noticeText.gameObject.SetActive(true);
        noticeHideTime = Time.time + noticeDuration;
        canInteractPanel.SetActive(true);
    }

    private void HandlePromptChanged(InteractionPromptSnapshot snapshot)
    {
        isPromptVisible = snapshot.IsVisible;
        IReadOnlyList<InteractionPromptAction> actions = snapshot.Actions;
        if (!snapshot.IsVisible)
        {
            // 알림이 떠 있는 동안에는 동작 줄만 숨기고 알림은 시간이 다 될 때까지 남깁니다.
            if (noticeText.gameObject.activeSelf)
            {
                ShowRows(actions);
            }
            else
            {
                Hide();
            }

            return;
        }

        ShowRows(actions);
        canInteractPanel.SetActive(true);
    }

    private void ShowRows(IReadOnlyList<InteractionPromptAction> actions)
    {
        EnsureRows(actions.Count);
        for (int index = 0; index < rows.Count; index++)
        {
            InteractionPromptRow row = rows[index];
            bool isUsed = index < actions.Count;
            row.gameObject.SetActive(isUsed);
            if (!isUsed)
            {
                continue;
            }

            // 첫 동작은 조준선 위 칸, 나머지는 조준선 아래 칸에 목록 순서대로 놓습니다.
            Transform slot = index == 0 ? aboveSlot : belowSlot;
            if (row.transform.parent != slot)
            {
                row.transform.SetParent(slot, false);
            }

            row.transform.SetAsLastSibling();
            row.Show(GetBinding(actions[index].Slot), actions[index]);
        }
    }

    private string GetBinding(InteractionSlot slot)
    {
        string binding = bindingDisplay?.GetBindingDisplay(slot);
        return string.IsNullOrWhiteSpace(binding) ? GameText.Get("Unbound") : binding;
    }

    private void EnsureRows(int count)
    {
        while (rows.Count < count)
        {
            InteractionPromptRow clone = Instantiate(rowTemplate, rowTemplate.transform.parent, false);
            clone.name = $"{rowTemplate.name} ({rows.Count + 1})";
            rows.Add(clone);
        }
    }

    private void Hide()
    {
        if (noticeText != null)
        {
            noticeText.gameObject.SetActive(false);
        }

        if (canInteractPanel != null && canInteractPanel.activeSelf)
        {
            canInteractPanel.SetActive(false);
        }
    }
}
