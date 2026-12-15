using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

public readonly struct LobbyProductDefinition
{
    public LobbyProductDefinition(
        LobbyProductId productId,
        int price,
        ItemDefinition definition,
        string description = null)
    {
        ProductId = productId;
        Price = price;
        Definition = definition;
        Description = description ?? string.Empty;
    }

    public LobbyProductId ProductId { get; }
    public int Price { get; }
    public ItemDefinition Definition { get; }

    /// <summary>
    /// [로비 컴퓨터] 구매 사이트 상품 카드에 표시할 설명입니다.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// [로비 컴퓨터] 구매 사이트에 표시할 상품 이름입니다. 아이템 정의의 표시 이름을 그대로 씁니다.
    /// </summary>
    public string DisplayName => Definition != null
        ? Definition.DisplayName
        : ProductId.ToString();

    /// <summary>
    /// [로비 컴퓨터] 구매 사이트 상품 카드에 표시할 아이콘입니다. 아이템 정의의 인벤토리 아이콘을 그대로 씁니다.
    /// </summary>
    public Sprite Icon => Definition != null
        ? Definition.InventoryIcon
        : null;
    public NetworkObject Prefab => Definition != null
        ? Definition.Prefab
        : null;
}

[CreateAssetMenu(
    fileName = "LobbySessionCatalog",
    menuName = "Game/Lobby Session Catalog")]
public sealed class LobbySessionCatalog : ScriptableObject
{
    [Serializable]
    private sealed class ProductEntry
    {
        [Tooltip("상점 요청에서 사용할 상품 ID입니다.")]
        public LobbyProductId productId;

        [Tooltip("공동 자금에서 차감할 상품 가격입니다.")]
        public int price;

        [Tooltip("구매 성공 시 생성할 아이템 정의입니다.")]
        public ItemDefinition definition;

        [Tooltip("[로비 컴퓨터] 구매 사이트(ShopSitePage) 상품 카드에 표시할 설명입니다. 비워 두면 설명 없이 표시합니다.")]
        [TextArea(2, 4)]
        public string description;
    }

    [Header("초기 상태")]
    [Tooltip("새 세션이 시작될 때 제공할 공동 자금입니다.")]
    [SerializeField] private int initialPartyFunds = 300;

    [Tooltip("새 세션이 시작될 때 선택되어 있을 목적지입니다.")]
    [SerializeField] private LobbyMapId initialMap = LobbyMapId.Mansion;

    [Tooltip("[로비 컴퓨터] 시작 메뉴의 Add Funds 항목을 한 번 누를 때마다 공동 자금에 더할 금액입니다.")]
    [Min(0)]
    [SerializeField] private int addFundsAmount = 500;

    [Tooltip("[로비 컴퓨터] 시작 메뉴 Spawn Item 창에 나열하고, 누르면 배송 지점에 떨어뜨릴 아이템 목록입니다. 비어 있으면 창에 아무것도 나오지 않습니다.")]
    [SerializeField] private ItemPersistenceCatalog spawnableItems;

    [Header("상점 상품")]
    [Tooltip("로비 상점에서 구매할 수 있는 상품 목록입니다.")]
    [SerializeField] private ProductEntry[] products;

    private readonly Dictionary<LobbyProductId, LobbyProductDefinition>
        productsById = new();
    // [로비 컴퓨터] 구매 사이트가 카탈로그 순서대로 상품 카드를 그리도록 검증을 통과한 상품을 순서대로 담습니다.
    private readonly List<LobbyProductDefinition> orderedProducts = new();
    private bool isCacheReady;
    private bool isCacheValid;

    public int InitialPartyFunds => initialPartyFunds;
    public LobbyMapId InitialMap => initialMap;
    public int AddFundsAmount => addFundsAmount;

    /// <summary>
    /// [로비 컴퓨터] Spawn Item 창과 State Authority가 같은 순서로 읽는 아이템 목록입니다. 요청은 이 목록의 인덱스로 보냅니다.
    /// </summary>
    public IReadOnlyList<ItemDefinition> SpawnableItems =>
        spawnableItems != null
            ? spawnableItems.Definitions
            : Array.Empty<ItemDefinition>();

    /// <summary>
    /// [로비 컴퓨터] 구매 사이트에 표시할 상품 목록입니다. 카탈로그 검증에 실패하면 빈 목록입니다.
    /// </summary>
    public IReadOnlyList<LobbyProductDefinition> Products =>
        EnsureCache()
            ? orderedProducts
            : (IReadOnlyList<LobbyProductDefinition>)Array.Empty<LobbyProductDefinition>();

    public bool TryGetProduct(
        LobbyProductId productId,
        out LobbyProductDefinition product)
    {
        if (!EnsureCache())
        {
            product = default;
            return false;
        }

        return productsById.TryGetValue(productId, out product);
    }

    public bool TryValidateCatalog(out string errorMessage)
    {
        ClearCache();
        return BuildCache(out errorMessage);
    }

    public void ClearCache()
    {
        productsById.Clear();
        orderedProducts.Clear();
        isCacheReady = false;
        isCacheValid = false;
    }

    private bool EnsureCache()
    {
        if (isCacheReady)
        {
            return isCacheValid;
        }

        bool isValid = BuildCache(out string errorMessage);
        if (!isValid)
        {
            Debug.LogError(errorMessage, this);
        }

        return isValid;
    }

    private bool BuildCache(out string errorMessage)
    {
        isCacheReady = true;
        isCacheValid = true;
        productsById.Clear();
        orderedProducts.Clear();
        List<string> errors = new();

        if (initialPartyFunds < 0)
        {
            errors.Add("초기 공동 자금은 0 이상이어야 합니다.");
        }

        if (initialMap != LobbyMapId.Mansion)
        {
            errors.Add("현재 지원하는 초기 지도는 Mansion뿐입니다.");
        }

        if (products == null || products.Length == 0)
        {
            errors.Add("상점 상품 목록이 비어 있습니다.");
        }
        else
        {
            foreach (ProductEntry entry in products)
            {
                ValidateAndAddProduct(entry, errors);
            }
        }

        foreach (LobbyProductId requiredProduct in Enum.GetValues(typeof(LobbyProductId)))
        {
            if (!productsById.ContainsKey(requiredProduct))
            {
                errors.Add($"필수 상품 '{requiredProduct}'이 없습니다.");
            }
        }

        isCacheValid = errors.Count == 0;
        errorMessage = isCacheValid
            ? string.Empty
            : $"{name}: 로비 세션 카탈로그 검증에 실패했습니다.\n- " +
              string.Join("\n- ", errors);
        return isCacheValid;
    }

    private void ValidateAndAddProduct(
        ProductEntry entry,
        List<string> errors)
    {
        if (entry == null)
        {
            errors.Add("비어 있는 상품 항목이 있습니다.");
            return;
        }

        if (!Enum.IsDefined(typeof(LobbyProductId), entry.productId))
        {
            errors.Add($"지원하지 않는 상품 ID 값 '{(byte)entry.productId}'이 있습니다.");
            return;
        }

        if (productsById.ContainsKey(entry.productId))
        {
            errors.Add($"중복 상품 ID '{entry.productId}'가 있습니다.");
            return;
        }

        if (entry.price < 0)
        {
            errors.Add($"'{entry.productId}' 상품 가격은 0 이상이어야 합니다.");
            return;
        }

        if (entry.definition == null)
        {
            errors.Add($"'{entry.productId}' 상품에 아이템 정의가 없습니다.");
            return;
        }

        if (!entry.definition.TryValidate(out string validationError))
        {
            errors.Add(
                $"'{entry.productId}' 상품 정의가 유효하지 않습니다. {validationError}");
            return;
        }

        LobbyProductDefinition product = new(
            entry.productId,
            entry.price,
            entry.definition,
            entry.description);
        productsById.Add(entry.productId, product);
        orderedProducts.Add(product);
    }

    private void OnValidate()
    {
        ClearCache();
    }

    [ContextMenu("카탈로그 검증")]
    private void ValidateCatalogFromContextMenu()
    {
        if (!TryValidateCatalog(out string errorMessage))
        {
            Debug.LogError(errorMessage, this);
        }
    }
}
