using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터] 시작 메뉴 Spawn Item 창의 아이템 목록입니다. LobbySessionCatalog.SpawnableItems를 사용·무기·판매·기타 묶음으로 나눠
/// 묶음마다 제목과 아이콘 버튼 격자를 만들고, 버튼을 누르면 그 아이템을, Spawn All을 누르면 모든 아이템을
/// 배송 지점에 떨어뜨리도록 ILobbyMarketCommands에 요청합니다. 창은 닫지 않아 연달아 누를 수 있습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class ItemSpawnPage : MonoBehaviour
{
    // 목록 묶음입니다. 이 순서대로 위에서부터 표시합니다.
    private enum Group
    {
        Usable,
        Weapon,
        Sellable,
        Other
    }

    // 묶음 제목(번역 키)입니다. Group 순서와 같습니다.
    private static readonly string[] GroupTitles = { "Usable Items", "Weapons", "Sellable Items", "Other" };

    [Tooltip("[로비 컴퓨터] 묶음 제목과 버튼 격자를 쌓을 부모(세로 목록)입니다.")]
    [SerializeField] private RectTransform sectionContainer;

    [Tooltip("[로비 컴퓨터] 묶음마다 복제할 제목 원본입니다. 비활성 상태로 둡니다.")]
    [SerializeField] private TMP_Text sectionTitleTemplate;

    [Tooltip("[로비 컴퓨터] 묶음마다 복제할 버튼 격자 원본입니다. 비활성 상태로 둡니다.")]
    [SerializeField] private RectTransform sectionGridTemplate;

    [Tooltip("[로비 컴퓨터] 아이템마다 복제할 버튼 원본입니다. 'Icon' 자식에 인벤토리 아이콘을, 글자에 이름을 넣습니다. 비활성 상태로 둡니다.")]
    [SerializeField] private Button itemButtonTemplate;

    [Tooltip("[로비 컴퓨터] 누르면 목록의 모든 아이템을 배송 지점에 떨어뜨리는 버튼입니다.")]
    [SerializeField] private Button spawnAllButton;

    // 만든 묶음 제목·버튼 글자와 번역 키입니다. 켜질 때와 언어가 바뀔 때 현재 언어로 다시 씁니다. Suffix는 제목 뒤의 개수입니다.
    private readonly List<(TMP_Text Label, string Term, string Suffix)> labels = new();

    private RetroDesktop desktop;
    private bool isBuilt;

    private ILobbyMarketCommands Market =>
        desktop != null && desktop.Services != null ? desktop.Services.Market : null;

    private void Awake()
    {
        desktop = GetComponentInParent<RetroDesktop>(true);
        sectionTitleTemplate.gameObject.SetActive(false);
        sectionGridTemplate.gameObject.SetActive(false);
        itemButtonTemplate.gameObject.SetActive(false);
    }

    private void OnEnable()
    {
        spawnAllButton.onClick.AddListener(HandleSpawnAllClicked);
        GameText.AddLanguageChangedListener(HandleLanguageChanged);
        BuildOnce();
        ApplyLabels();
    }

    private void OnDisable()
    {
        spawnAllButton.onClick.RemoveListener(HandleSpawnAllClicked);
        GameText.RemoveLanguageChangedListener(HandleLanguageChanged);
    }

    private void HandleLanguageChanged(string language)
    {
        ApplyLabels();
    }

    private void ApplyLabels()
    {
        foreach ((TMP_Text label, string term, string suffix) in labels)
        {
            label.text = GameText.Get(term) + suffix;
        }
    }

    private void HandleSpawnAllClicked()
    {
        Market?.RequestSpawnAllItems();
    }

    // 창은 컴퓨터를 켠 뒤(세션 연결 뒤)에만 열리므로, 처음 열릴 때 목록을 한 번 만듭니다.
    private void BuildOnce()
    {
        LobbySessionCatalog catalog = desktop != null && desktop.Services != null
            ? desktop.Services.Catalog
            : null;
        if (isBuilt || catalog == null)
        {
            return;
        }

        IReadOnlyList<ItemDefinition> items = catalog.SpawnableItems;
        for (int group = 0; group < GroupTitles.Length; group++)
        {
            TMP_Text title = null;
            RectTransform grid = null;
            int count = 0;
            for (int index = 0; index < items.Count; index++)
            {
                if (items[index] == null || (int)GetGroup(items[index]) != group)
                {
                    continue;
                }

                if (grid == null)
                {
                    title = Instantiate(sectionTitleTemplate, sectionContainer);
                    title.gameObject.SetActive(true);
                    grid = Instantiate(sectionGridTemplate, sectionContainer);
                    grid.gameObject.SetActive(true);
                }

                CreateItemButton(grid, items[index], index);
                count++;
            }

            if (title != null)
            {
                labels.Add((title, GroupTitles[group], $" ({count})"));
            }
        }

        isBuilt = true;
    }

    private void CreateItemButton(RectTransform grid, ItemDefinition item, int itemIndex)
    {
        Button button = Instantiate(itemButtonTemplate, grid);
        button.name = $"Item_{item.Id}";
        // 가방처럼 인벤토리 아이콘이 없는 아이템은 흰 네모가 보이지 않게 아이콘 칸을 끕니다.
        Image icon = button.transform.Find("Icon").GetComponent<Image>();
        icon.sprite = item.InventoryIcon;
        icon.enabled = item.InventoryIcon != null;
        labels.Add((button.GetComponentInChildren<TMP_Text>(), item.DisplayName, string.Empty));
        button.onClick.AddListener(() => Market?.RequestSpawnItem(itemIndex));
        button.gameObject.SetActive(true);
    }

    private static Group GetGroup(ItemDefinition item)
    {
        return item switch
        {
            ValuableItemDefinition => Group.Sellable,
            WeaponItemDefinition => Group.Weapon,
            SalePackageItemDefinition => Group.Other,
            _ => Group.Usable
        };
    }
}
