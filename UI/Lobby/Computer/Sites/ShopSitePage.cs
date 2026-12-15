using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터 구매] 구매 사이트 페이지입니다. 왼쪽에 카탈로그 상품 카드를, 오른쪽 장바구니 패널에
/// 담은 상품 줄(ShopCartItemRow)·합계·결제(Purchase) 버튼을 표시합니다. 장바구니 줄은 처음 담은 순서대로 쌓입니다.
/// 결제는 ILobbyComputerServices.Market으로 요청하고, 결과는 CommandCompleted로 받아 메시지 상자로 알립니다.
/// 주문은 결제로 끝나므로 사이트는 배송을 보여 주지 않습니다. 아이템은 로비 트럭이 배송 지점에 던집니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class ShopSitePage : MonoBehaviour
{
    // 메시지 상자 제목에 쓰는 사이트 이름(번역 키)입니다. RetroMessageBox가 현재 언어 이름으로 바꿔 표시합니다.
    private const string SiteName = "GhostMart";

    [Header("상품")]
    [Tooltip("[로비 컴퓨터 구매] 상품 카드를 늘어놓을 부모입니다.")]
    [SerializeField] private RectTransform productContainer;

    [Tooltip("[로비 컴퓨터 구매] 상품마다 복제할 카드 원본입니다. 비활성 상태로 둡니다.")]
    [SerializeField] private ShopProductCard productCardTemplate;

    [Header("장바구니")]
    [Tooltip("[로비 컴퓨터 구매] 장바구니 패널 제목(Cart 3 처럼 담은 총 개수)을 표시할 텍스트입니다. ShopSitePage가 GameText 'Cart {0}' 형식으로 씁니다.")]
    [SerializeField] private TMP_Text cartSummaryText;

    [Tooltip("[로비 컴퓨터 구매] 장바구니 상품 줄(ShopCartItemRow)을 쌓을 부모입니다. VerticalLayoutGroup이 있는 스크롤 Content를 연결합니다.")]
    [SerializeField] private RectTransform cartItemContainer;

    [Tooltip("[로비 컴퓨터 구매] 장바구니 상품마다 복제할 줄 원본입니다. 비활성 상태로 둡니다.")]
    [SerializeField] private ShopCartItemRow cartItemTemplate;

    [Tooltip("[로비 컴퓨터 구매] 장바구니 합계 금액을 표시할 텍스트입니다. moneyFormat 형식으로 씁니다.")]
    [SerializeField] private TMP_Text cartTotalText;

    [Tooltip("[로비 컴퓨터 구매] 누르면 장바구니를 결제하는 버튼(Purchase)입니다.")]
    [SerializeField] private Button checkoutButton;

    [Tooltip("[로비 컴퓨터 구매] 누르면 장바구니를 모두 비우는 버튼(Remove all)입니다.")]
    [SerializeField] private Button clearCartButton;

    [Tooltip("[로비 컴퓨터 구매] 가격 표시 형식입니다. {0} 자리에 금액이 들어갑니다.")]
    [SerializeField] private string moneyFormat = "${0:N0}";

    [Header("효과음")]
    [Tooltip("[로비 컴퓨터 구매 효과음] ShopSitePage가 결제가 완료돼 'Payment complete!' 메시지 상자를 띄울 때 UISoundPlayback으로 재생하는 클립입니다.")]
    [SerializeField] private AudioClip checkoutSucceededClip;

    private readonly List<ShopProductCard> cards = new();
    private readonly List<ShopCartItemRow> cartRows = new();
    private readonly Dictionary<LobbyProductId, int> cart = new();
    // Dictionary는 순서를 보장하지 않으므로 장바구니 줄을 처음 담은 순서대로 보여 주기 위해 상품 순서를 따로 기록합니다.
    private readonly List<LobbyProductId> cartOrder = new();

    private RetroDesktop desktop;
    private LobbySessionCatalog boundCatalog;
    private ILobbyMarketCommands boundMarket;
    private bool isAwaitingCheckout;

    private ILobbyComputerServices Services => desktop != null ? desktop.Services : null;

    private void Awake()
    {
        desktop = GetComponentInParent<RetroDesktop>(true);
        if (productCardTemplate != null)
        {
            productCardTemplate.gameObject.SetActive(false);
        }

        if (cartItemTemplate != null)
        {
            cartItemTemplate.gameObject.SetActive(false);
        }
    }

    private void OnEnable()
    {
        if (desktop != null)
        {
            desktop.ServicesChanged += HandleServicesChanged;
        }

        if (checkoutButton != null)
        {
            checkoutButton.onClick.AddListener(HandleCheckoutClicked);
        }

        if (clearCartButton != null)
        {
            clearCartButton.onClick.AddListener(HandleClearCartClicked);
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

        if (checkoutButton != null)
        {
            checkoutButton.onClick.RemoveListener(HandleCheckoutClicked);
        }

        if (clearCartButton != null)
        {
            clearCartButton.onClick.RemoveListener(HandleClearCartClicked);
        }

        GameText.RemoveLanguageChangedListener(HandleLanguageChanged);
        BindMarket(null);
    }

    private void HandleServicesChanged()
    {
        ILobbyComputerServices services = Services;
        LobbySessionCatalog catalog = services != null ? services.Catalog : null;
        if (catalog != boundCatalog)
        {
            boundCatalog = catalog;
            // 카탈로그가 바뀌면 이전 카탈로그에 없던 상품이 장바구니에 남지 않게 비웁니다.
            ClearCart();
        }

        // 창이 닫혀 있는 동안 언어가 바뀌었을 수 있으므로 켜질 때마다 카드 이름·설명을 다시 씁니다.
        RebuildProductCards();
        BindMarket(services != null ? services.Market : null);
        RefreshCart();
    }

    private void HandleLanguageChanged(string language)
    {
        // 카드 이름·설명과 장바구니 줄·제목은 GameText로 써 넣은 글자라 현재 언어로 다시 씁니다.
        RebuildProductCards();
        RefreshCart();
    }

    private void BindMarket(ILobbyMarketCommands market)
    {
        if (boundMarket != market)
        {
            if (boundMarket != null)
            {
                boundMarket.CommandCompleted -= HandleCommandCompleted;
            }

            boundMarket = market;
            isAwaitingCheckout = false;
            if (boundMarket != null)
            {
                boundMarket.CommandCompleted += HandleCommandCompleted;
            }
        }
    }

    private void RebuildProductCards()
    {
        IReadOnlyList<LobbyProductDefinition> products = boundCatalog != null
            ? boundCatalog.Products
            : System.Array.Empty<LobbyProductDefinition>();
        if (productCardTemplate == null || productContainer == null)
        {
            return;
        }

        for (int index = 0; index < products.Count; index++)
        {
            while (cards.Count <= index)
            {
                ShopProductCard created = Instantiate(productCardTemplate, productContainer);
                created.name = $"ProductCard_{cards.Count}";
                cards.Add(created);
            }

            cards[index].gameObject.SetActive(true);
            cards[index].Bind(products[index], AddToCart, RemoveFromCart);
        }

        for (int index = products.Count; index < cards.Count; index++)
        {
            cards[index].gameObject.SetActive(false);
        }
    }

    private void AddToCart(LobbyProductId productId)
    {
        // 상품당 수량은 장바구니 인코딩 한도(LobbyCartCodec)까지만 담습니다. 한도에서는 카드의 Add 버튼도 꺼집니다.
        if (!cart.TryGetValue(productId, out int quantity))
        {
            cartOrder.Add(productId);
        }

        cart[productId] = Mathf.Min(quantity + 1, LobbyCartCodec.MaxQuantityPerProduct);
        RefreshCart();
    }

    private void RemoveFromCart(LobbyProductId productId)
    {
        if (!cart.TryGetValue(productId, out int quantity))
        {
            return;
        }

        if (quantity <= 1)
        {
            cart.Remove(productId);
            cartOrder.Remove(productId);
        }
        else
        {
            cart[productId] = quantity - 1;
        }

        RefreshCart();
    }

    private void HandleClearCartClicked()
    {
        ClearCart();
        RefreshCart();
    }

    // 수량과 담은 순서를 함께 비웁니다. 둘 중 하나만 비우면 장바구니 줄 순서가 어긋납니다.
    private void ClearCart()
    {
        cart.Clear();
        cartOrder.Clear();
    }

    private void HandleCheckoutClicked()
    {
        if (isAwaitingCheckout)
        {
            return;
        }

        if (boundMarket == null)
        {
            desktop?.ShowMessage(SiteName, LobbyMarketMessages.GetFailureReason(LobbyCommandResultCode.InvalidSession), RetroMessageIcon.Error);
            return;
        }

        if (cart.Count == 0)
        {
            desktop?.ShowMessage(SiteName, LobbyMarketMessages.GetFailureReason(LobbyCommandResultCode.CartEmpty), RetroMessageIcon.Warning);
            return;
        }

        if (!LobbyCartCodec.TryEncode(cart, out ulong packedCart))
        {
            desktop?.ShowMessage(SiteName, LobbyMarketMessages.GetFailureReason(LobbyCommandResultCode.CartTooLarge), RetroMessageIcon.Warning);
            return;
        }

        isAwaitingCheckout = true;
        RefreshCart();
        boundMarket.RequestCheckout(packedCart);
    }

    private void HandleCommandCompleted(LobbyCommandResult result)
    {
        if (result.CommandType != LobbyCommandType.Checkout)
        {
            return;
        }

        isAwaitingCheckout = false;
        if (result.ResultCode == LobbyCommandResultCode.Success)
        {
            ClearCart();
            desktop?.ShowMessage(
                SiteName,
                "Payment complete!\nThe truck will drop your items at the delivery point.",
                RetroMessageIcon.Info);
            // 결제 결과는 결제한 클라이언트에서만 오므로, 완료 팝업과 함께 본인 컴퓨터에서만 소리가 납니다.
            UISoundPlayback.Play(checkoutSucceededClip);
        }
        else
        {
            desktop?.ShowMessage(
                SiteName,
                LobbyMarketMessages.GetFailureReason(result.ResultCode),
                RetroMessageIcon.Error);
        }

        RefreshCart();
    }

    private void RefreshCart()
    {
        int count = GetCartCount();
        long total = 0;
        foreach (ShopProductCard card in cards)
        {
            if (!card.gameObject.activeSelf)
            {
                continue;
            }

            cart.TryGetValue(card.ProductId, out int quantity);
            card.SetCartState(quantity, quantity < LobbyCartCodec.MaxQuantityPerProduct && !isAwaitingCheckout);
            if (quantity > 0 &&
                boundCatalog != null &&
                boundCatalog.TryGetProduct(card.ProductId, out LobbyProductDefinition product))
            {
                total += (long)product.Price * quantity;
            }
        }

        if (cartSummaryText != null)
        {
            // 담은 총 개수({0}) 앞뒤 글자는 GameText 번역 표의 현재 언어 형식을 따릅니다. 예: "Cart 3" / "장바구니 3".
            cartSummaryText.text = GameText.Format("Cart {0}", count);
        }

        if (cartTotalText != null)
        {
            cartTotalText.text = string.Format(moneyFormat, total);
        }

        RefreshCartRows();

        if (checkoutButton != null)
        {
            checkoutButton.interactable = count > 0 && !isAwaitingCheckout && boundMarket != null;
        }

        if (clearCartButton != null)
        {
            clearCartButton.interactable = count > 0 && !isAwaitingCheckout;
        }
    }

    /// <summary>
    /// 장바구니에 담긴 상품마다 줄(ShopCartItemRow)을 하나씩, 처음 담은 순서대로 표시합니다.
    /// 줄은 필요한 만큼만 원본에서 복제하고 남는 줄은 꺼 두었다가 다음에 다시 씁니다.
    /// </summary>
    private void RefreshCartRows()
    {
        if (cartItemTemplate == null || cartItemContainer == null)
        {
            return;
        }

        int rowIndex = 0;
        foreach (LobbyProductId productId in cartOrder)
        {
            // 카탈로그에서 찾지 못한 상품은 표시할 이름·가격이 없으므로 줄을 만들지 않습니다.
            if (!cart.TryGetValue(productId, out int quantity) ||
                boundCatalog == null ||
                !boundCatalog.TryGetProduct(productId, out LobbyProductDefinition product))
            {
                continue;
            }

            while (cartRows.Count <= rowIndex)
            {
                ShopCartItemRow created = Instantiate(cartItemTemplate, cartItemContainer);
                created.name = $"CartItem_{cartRows.Count}";
                cartRows.Add(created);
            }

            ShopCartItemRow row = cartRows[rowIndex];
            row.gameObject.SetActive(true);
            // 담은 순서대로 위에서부터 쌓이도록 VerticalLayoutGroup 안의 형제 순서를 맞춥니다.
            row.transform.SetSiblingIndex(rowIndex);
            row.Bind(product, quantity, !isAwaitingCheckout, RemoveFromCart);
            rowIndex++;
        }

        for (int index = rowIndex; index < cartRows.Count; index++)
        {
            cartRows[index].gameObject.SetActive(false);
        }
    }

    private int GetCartCount()
    {
        int count = 0;
        foreach (int quantity in cart.Values)
        {
            count += quantity;
        }

        return count;
    }
}
