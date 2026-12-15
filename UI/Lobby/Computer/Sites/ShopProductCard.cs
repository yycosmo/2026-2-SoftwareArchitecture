using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터 구매] 구매 사이트의 상품 카드 하나입니다. 아이콘·이름·가격·설명과 장바구니 수량을 표시하고,
/// 담기·빼기 버튼을 누르면 ShopSitePage가 넘겨준 동작을 실행합니다.
/// 장바구니 패널(ShopCartItemRow)에 줄마다 Remove 버튼이 생긴 뒤로 카드의 빼기 버튼은 비워 두어도 됩니다(연결돼 있을 때만 씁니다).
/// </summary>
[DisallowMultipleComponent]
public sealed class ShopProductCard : MonoBehaviour
{
    [Tooltip("[로비 컴퓨터 구매] 상품 아이콘(ItemDefinition.InventoryIcon)을 표시할 이미지입니다.")]
    [SerializeField] private Image iconImage;

    [Tooltip("[로비 컴퓨터 구매] 상품 이름을 표시할 텍스트입니다.")]
    [SerializeField] private TMP_Text nameText;

    [Tooltip("[로비 컴퓨터 구매] 상품 가격을 표시할 텍스트입니다.")]
    [SerializeField] private TMP_Text priceText;

    [Tooltip("[로비 컴퓨터 구매] 상품 설명(LobbySessionCatalog의 description)을 표시할 텍스트입니다.")]
    [SerializeField] private TMP_Text descriptionText;

    [Tooltip("[로비 컴퓨터 구매] 장바구니에 담긴 수량을 표시할 텍스트입니다.")]
    [SerializeField] private TMP_Text quantityText;

    [Tooltip("[로비 컴퓨터 구매] 누르면 장바구니에 하나 담는 버튼입니다.")]
    [SerializeField] private Button addButton;

    [Tooltip("[로비 컴퓨터 구매] 누르면 장바구니에서 하나 빼는 버튼입니다. 장바구니 패널의 Remove 버튼을 쓰면 비워 둡니다.")]
    [SerializeField] private Button removeButton;

    [Tooltip("[로비 컴퓨터 구매] 가격 표시 형식입니다. {0} 자리에 가격이 들어갑니다.")]
    [SerializeField] private string priceFormat = "${0:N0}";

    private Action<LobbyProductId> addRequested;
    private Action<LobbyProductId> removeRequested;

    public LobbyProductId ProductId { get; private set; }

    private void OnEnable()
    {
        if (addButton != null)
        {
            addButton.onClick.AddListener(HandleAddClicked);
        }

        if (removeButton != null)
        {
            removeButton.onClick.AddListener(HandleRemoveClicked);
        }
    }

    private void OnDisable()
    {
        if (addButton != null)
        {
            addButton.onClick.RemoveListener(HandleAddClicked);
        }

        if (removeButton != null)
        {
            removeButton.onClick.RemoveListener(HandleRemoveClicked);
        }
    }

    public void Bind(
        LobbyProductDefinition product,
        Action<LobbyProductId> onAdd,
        Action<LobbyProductId> onRemove)
    {
        ProductId = product.ProductId;
        addRequested = onAdd;
        removeRequested = onRemove;
        if (iconImage != null)
        {
            iconImage.sprite = product.Icon;
            iconImage.enabled = product.Icon != null;
        }

        // 상품 이름(아이템 표시 이름)과 설명은 데이터에 영어로 있으므로 GameText 번역 표에서 현재 언어 문구로 바꿉니다.
        if (nameText != null)
        {
            nameText.text = GameText.Get(product.DisplayName);
        }

        if (priceText != null)
        {
            priceText.text = string.Format(priceFormat, product.Price);
        }

        if (descriptionText != null)
        {
            descriptionText.text = GameText.Get(product.Description);
        }
    }

    /// <summary>
    /// 장바구니 수량과 담기 가능 여부를 표시에 반영합니다.
    /// </summary>
    public void SetCartState(int quantity, bool canAdd)
    {
        if (quantityText != null)
        {
            quantityText.text = quantity > 0 ? $"x{quantity}" : string.Empty;
        }

        if (addButton != null)
        {
            addButton.interactable = canAdd;
        }

        if (removeButton != null)
        {
            removeButton.interactable = quantity > 0;
        }
    }

    private void HandleAddClicked()
    {
        addRequested?.Invoke(ProductId);
    }

    private void HandleRemoveClicked()
    {
        removeRequested?.Invoke(ProductId);
    }
}
