using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터 구매] 구매 사이트(GhostMart)의 오른쪽 장바구니 패널과 상품 카드 배치를 만듭니다.
/// 장바구니 패널: 위쪽 'Cart N' 제목과 Remove all 버튼, 가운데 담은 상품 줄(ShopCartItemRow) 스크롤 목록,
/// 아래쪽 구분선·Total 합계·Purchase 버튼 순서입니다. 상품 카드는 빼기 버튼 없이 오른쪽 위 수량(x2)과 오른쪽 아래 Add 버튼을 둡니다.
/// 프리팹을 새로 만들 때(BuildShopPage)와 기존 프리팹을 바꿀 때(ShopCartPanelInstaller) 함께 씁니다. 호출 전에 PrepareResources가 필요합니다.
/// </summary>
public static partial class RetroDesktopPrefabBuilder
{
    // 장바구니 패널 폭과 사이트 머리글 아래로 띄울 거리입니다. 상품 스크롤 영역은 오른쪽을 (패널 폭 + 8)만큼 비워 둡니다.
    private const float CartPanelWidth = 236f;
    private const float CartPanelTopOffset = 70f;

    // 장바구니 패널 아래쪽 고정 영역(Purchase 버튼·합계·구분선)의 높이입니다. 상품 줄 목록은 이 위까지 씁니다.
    private const float CartFooterHeight = 124f;
    private const float CartItemRowHeight = 76f;

    private static readonly Color PriceRed = new(0.75f, 0f, 0f, 1f);
    private static readonly Color TotalRed = new(0.55f, 0f, 0f, 1f);
    // Purchase 버튼 바탕색입니다(#BEBEBE).
    private static readonly Color PurchaseFace = new(190f / 255f, 190f / 255f, 190f / 255f, 1f);

    /// <summary>
    /// [로비 컴퓨터 구매] 페이지 오른쪽에 장바구니 패널(Sidebar)을 만들고 ShopSitePage의 장바구니 필드
    /// (cartSummaryText·cartItemContainer·cartItemTemplate·cartTotalText·checkoutButton·clearCartButton)를 연결합니다.
    /// </summary>
    internal static RectTransform BuildCartSidebar(RectTransform page, ShopSitePage shopPage)
    {
        RectTransform sidebar = NewRect("Sidebar", page);
        sidebar.anchorMin = new Vector2(1f, 0f);
        sidebar.anchorMax = new Vector2(1f, 1f);
        sidebar.pivot = new Vector2(1f, 0.5f);
        sidebar.offsetMin = new Vector2(-CartPanelWidth, 0f);
        sidebar.offsetMax = new Vector2(0f, -CartPanelTopOffset);
        AddImage(sidebar.gameObject, sprites.Raised, Color.white);

        // ---- 위쪽: 'Cart N' 제목과 Remove all 버튼 ----
        RectTransform titleRect = NewRect("CartTitle", sidebar);
        Place(titleRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(10f, -8f), new Vector2(-100f, 28f));
        TextMeshProUGUI cartTitle = AddText(titleRect, "Cart 0", 17f, TextBlack, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

        Button clearButton = AddButton(sidebar, "ClearCartButton", "Remove all", 11f);
        Place((RectTransform)clearButton.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-8f, -10f), new Vector2(76f, 22f));

        // ---- 가운데: 담은 상품 줄 스크롤 목록 ----
        RectTransform cartItems = BuildCartItemList(sidebar);
        ShopCartItemRow rowTemplate = BuildCartItemTemplate(cartItems);

        // ---- 아래쪽: 구분선, Total 합계, Purchase 버튼 ----
        RectTransform separator = NewRect("Separator", sidebar);
        Place(separator, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, CartFooterHeight - 10f), new Vector2(-16f, 2f));
        AddImage(separator.gameObject, null, new Color(0.5f, 0.5f, 0.5f, 1f), false);

        RectTransform totalLabelRect = NewRect("TotalLabel", sidebar);
        Place(totalLabelRect, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(10f, 72f), new Vector2(80f, 34f));
        AddText(totalLabelRect, "Total", 14f, TextBlack, TextAlignmentOptions.MidlineLeft);

        RectTransform totalRect = NewRect("TotalText", sidebar);
        Place(totalRect, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-10f, 72f), new Vector2(140f, 34f));
        TextMeshProUGUI totalText = AddText(totalRect, "$0", 26f, TotalRed, TextAlignmentOptions.MidlineRight, FontStyles.Bold);

        Button purchaseButton = BuildPurchaseButton(sidebar);

        LobbyComputerEditorUtility.SetRef(shopPage, "cartSummaryText", cartTitle);
        LobbyComputerEditorUtility.SetRef(shopPage, "cartItemContainer", cartItems);
        LobbyComputerEditorUtility.SetRef(shopPage, "cartItemTemplate", rowTemplate);
        LobbyComputerEditorUtility.SetRef(shopPage, "cartTotalText", totalText);
        LobbyComputerEditorUtility.SetRef(shopPage, "checkoutButton", purchaseButton);
        LobbyComputerEditorUtility.SetRef(shopPage, "clearCartButton", clearButton);
        return sidebar;
    }

    /// <summary>
    /// [로비 컴퓨터 구매] 기존 상품 카드의 자식(Icon·Name·Price·Description·Quantity·AddButton)을 새 배치로 옮기고,
    /// 장바구니 패널로 역할이 옮겨 간 카드의 빼기 버튼(RemoveButton)과 그 연결을 지웁니다.
    /// 오브젝트를 새로 만들지 않고 자리만 옮기므로 카드 글자에 붙은 번역(LocalizeTMPro)·언어별 폰트는 그대로 남습니다.
    /// </summary>
    internal static void ApplyProductCardLayout(ShopProductCard card)
    {
        RectTransform cardRect = (RectTransform)card.transform;

        if (cardRect.Find("Icon") is RectTransform icon)
        {
            Place(icon, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(10f, -10f), new Vector2(56f, 56f));
        }

        // 이름은 오른쪽 위 수량(x2) 칸과 겹치지 않도록 수량 칸 앞에서 끝냅니다.
        if (cardRect.Find("Name") is RectTransform nameRect)
        {
            Place(nameRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(76f, -10f), new Vector2(-76f - 66f, 24f));
        }

        if (cardRect.Find("Price") is RectTransform priceRect)
        {
            Place(priceRect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(76f, -36f), new Vector2(180f, 22f));
        }

        if (cardRect.Find("Description") is RectTransform descriptionRect)
        {
            Place(descriptionRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(10f, -78f), new Vector2(-20f, 44f));
        }

        // 수량(x2)은 카드 오른쪽 위에 오른쪽 정렬로 둡니다.
        if (cardRect.Find("Quantity") is RectTransform quantityRect)
        {
            Place(quantityRect, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-10f, -10f), new Vector2(56f, 24f));
            if (quantityRect.TryGetComponent(out TMP_Text quantityText))
            {
                quantityText.alignment = TextAlignmentOptions.MidlineRight;
                quantityText.color = TextBlack;
                quantityText.fontSize = 14f;
                quantityText.fontStyle = FontStyles.Bold;
            }
        }

        if (cardRect.Find("AddButton") is RectTransform addRect)
        {
            Place(addRect, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-10f, 10f), new Vector2(128f, 26f));
        }

        // 하나 빼기는 이제 장바구니 줄의 Remove 버튼이 맡으므로 카드의 빼기 버튼은 지우고 연결도 비웁니다.
        LobbyComputerEditorUtility.SetRef(card, "removeButton", null);
        if (cardRect.Find("RemoveButton") is Transform removeButton)
        {
            Object.DestroyImmediate(removeButton.gameObject);
        }
    }

    // 장바구니 패널 가운데의 세로 스크롤 목록을 만들고, 상품 줄이 쌓일 Content(CartItems)를 돌려줍니다.
    // 상품 줄이 목록 높이를 넘을 때만 오른쪽에 스크롤바가 나타납니다.
    private static RectTransform BuildCartItemList(RectTransform sidebar)
    {
        const float ScrollbarWidth = 12f;

        RectTransform scroll = NewRect("CartScroll", sidebar);
        Stretch(scroll, 8f, CartFooterHeight, 8f, 42f);

        // 줄 사이 빈 곳에서도 휠·드래그를 받도록 투명한 이미지를 깔고, 밖으로 나간 줄은 RectMask2D로 잘라 냅니다.
        RectTransform viewport = NewRect("Viewport", scroll);
        Stretch(viewport, 0f, 0f, 0f, 0f);
        viewport.pivot = new Vector2(0f, 1f);
        AddImage(viewport.gameObject, null, new Color(1f, 1f, 1f, 0f));
        viewport.gameObject.AddComponent<RectMask2D>();

        // 줄은 폭을 목록에 맞추고 높이는 줄 원본 높이(CartItemRowHeight) 그대로 위에서부터 쌓습니다.
        RectTransform content = NewRect("CartItems", viewport);
        Place(content, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, Vector2.zero);
        VerticalLayoutGroup layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 6f;
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // 상품 목록과 같은 레트로 스크롤바입니다(오목한 홈 + 어둡게 물들인 볼록 손잡이).
        RectTransform bar = NewRect("Scrollbar", scroll);
        Place(bar, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(ScrollbarWidth, 0f));
        AddImage(bar.gameObject, sprites.Sunken, Color.white);
        RectTransform slidingArea = NewRect("SlidingArea", bar);
        Stretch(slidingArea, 0f, 0f, 0f, 0f);
        RectTransform handle = NewRect("Handle", slidingArea);
        Stretch(handle, 0f, 0f, 0f, 0f);
        Image handleImage = AddImage(handle.gameObject, sprites.Raised, new Color(0.75f, 0.75f, 0.75f, 1f));
        Scrollbar scrollbar = bar.gameObject.AddComponent<Scrollbar>();
        scrollbar.handleRect = handle;
        scrollbar.targetGraphic = handleImage;
        scrollbar.direction = Scrollbar.Direction.BottomToTop;

        ScrollRect scrollRect = scroll.gameObject.AddComponent<ScrollRect>();
        scrollRect.content = content;
        scrollRect.viewport = viewport;
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;
        // 휠 한 칸에 줄 반 개쯤 내려가게 합니다.
        scrollRect.scrollSensitivity = 40f;
        scrollRect.verticalScrollbar = scrollbar;
        scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
        scrollRect.verticalScrollbarSpacing = 3f;
        return content;
    }

    // 장바구니 상품 줄 원본입니다. 왼쪽 오목 액자 안 아이콘, 이름·단가, 오른쪽 위 수량, 오른쪽 아래 Remove 버튼을 둡니다.
    private static ShopCartItemRow BuildCartItemTemplate(RectTransform parent)
    {
        RectTransform row = NewRect("CartItemTemplate", parent);
        row.sizeDelta = new Vector2(0f, CartItemRowHeight);
        AddImage(row.gameObject, sprites.Raised, Color.white);

        RectTransform frame = NewRect("IconFrame", row);
        Place(frame, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(8f, 0f), new Vector2(58f, 58f));
        AddImage(frame.gameObject, sprites.Sunken, Color.white, false);
        RectTransform iconRect = NewRect("Icon", frame);
        Stretch(iconRect, 3f, 3f, 3f, 3f);
        Image icon = AddImage(iconRect.gameObject, null, Color.white, false);
        icon.preserveAspect = true;

        RectTransform nameRect = NewRect("Name", row);
        Place(nameRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(74f, -8f), new Vector2(-74f - 46f, 20f));
        TextMeshProUGUI nameText = AddText(nameRect, "Product", 12f, TextBlack, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

        RectTransform quantityRect = NewRect("Quantity", row);
        Place(quantityRect, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-8f, -8f), new Vector2(36f, 20f));
        TextMeshProUGUI quantityText = AddText(quantityRect, "x1", 14f, TextBlack, TextAlignmentOptions.MidlineRight, FontStyles.Bold);

        TextMeshProUGUI priceText = AddText(Anchored(row, "Price", new Vector2(74f, -30f), new Vector2(80f, 22f)), "$0", 14f, PriceRed, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

        Button removeButton = AddButton(row, "RemoveButton", "Remove", 12f);
        Place((RectTransform)removeButton.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-6f, 6f), new Vector2(66f, 26f));

        ShopCartItemRow cartRow = row.gameObject.AddComponent<ShopCartItemRow>();
        LobbyComputerEditorUtility.SetRef(cartRow, "iconImage", icon);
        LobbyComputerEditorUtility.SetRef(cartRow, "nameText", nameText);
        LobbyComputerEditorUtility.SetRef(cartRow, "quantityText", quantityText);
        LobbyComputerEditorUtility.SetRef(cartRow, "priceText", priceText);
        LobbyComputerEditorUtility.SetRef(cartRow, "removeButton", removeButton);
        LobbyComputerEditorUtility.SetString(cartRow, "priceFormat", MoneyFormat);
        row.gameObject.SetActive(false);
        return cartRow;
    }

    // 패널 맨 아래의 큰 Purchase 버튼입니다. 레트로 기본 버튼처럼 검은 테두리(PurchaseButtonBorder) 안에 어두운 볼록 버튼을 넣습니다.
    private static Button BuildPurchaseButton(RectTransform sidebar)
    {
        RectTransform border = NewRect("PurchaseButtonBorder", sidebar);
        Place(border, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 10f), new Vector2(-16f, 52f));
        AddImage(border.gameObject, null, Color.black, false);

        Button button = AddButton(border, "CheckoutButton", "Purchase", 20f);
        Stretch((RectTransform)button.transform, 2f, 2f, 2f, 2f);
        button.targetGraphic.color = PurchaseFace;
        TMP_Text label = button.GetComponentInChildren<TMP_Text>();
        label.color = Color.white;
        label.fontStyle = FontStyles.Bold;
        return button;
    }
}
