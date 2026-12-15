using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터 구매] 구매 사이트 오른쪽 장바구니 패널에 쌓이는 상품 한 줄입니다.
/// 아이콘·이름·담은 수량·단가를 표시하고, Remove 버튼을 누르면 ShopSitePage가 넘겨준 동작으로 그 상품을 하나 뺍니다.
/// ShopSitePage가 비활성 원본을 복제해 장바구니에 담긴 상품 수만큼 만들고, 남는 줄은 꺼 두었다가 다시 씁니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class ShopCartItemRow : MonoBehaviour
{
    [Tooltip("[로비 컴퓨터 구매] 장바구니 줄의 상품 아이콘(ItemDefinition.InventoryIcon)을 표시할 이미지입니다.")]
    [SerializeField] private Image iconImage;

    [Tooltip("[로비 컴퓨터 구매] 장바구니 줄의 상품 이름을 표시할 텍스트입니다.")]
    [SerializeField] private TMP_Text nameText;

    [Tooltip("[로비 컴퓨터 구매] 장바구니에 담은 수량(x2 등)을 표시할 텍스트입니다.")]
    [SerializeField] private TMP_Text quantityText;

    [Tooltip("[로비 컴퓨터 구매] 상품 하나의 가격(단가)을 표시할 텍스트입니다.")]
    [SerializeField] private TMP_Text priceText;

    [Tooltip("[로비 컴퓨터 구매] 누르면 장바구니에서 이 상품을 하나 빼는 버튼입니다.")]
    [SerializeField] private Button removeButton;

    [Tooltip("[로비 컴퓨터 구매] 가격 표시 형식입니다. {0} 자리에 가격이 들어갑니다.")]
    [SerializeField] private string priceFormat = "${0:N0}";

    private Action<LobbyProductId> removeRequested;

    public LobbyProductId ProductId { get; private set; }

    private void OnEnable()
    {
        if (removeButton != null)
        {
            removeButton.onClick.AddListener(HandleRemoveClicked);
        }
    }

    private void OnDisable()
    {
        if (removeButton != null)
        {
            removeButton.onClick.RemoveListener(HandleRemoveClicked);
        }
    }

    /// <summary>
    /// 장바구니에 담긴 상품 하나와 그 수량을 줄에 표시합니다. canRemove가 false면(결제 처리 중) Remove 버튼을 끕니다.
    /// </summary>
    public void Bind(LobbyProductDefinition product, int quantity, bool canRemove, Action<LobbyProductId> onRemove)
    {
        ProductId = product.ProductId;
        removeRequested = onRemove;
        if (iconImage != null)
        {
            iconImage.sprite = product.Icon;
            iconImage.enabled = product.Icon != null;
        }

        // 상품 이름은 데이터에 영어로 있으므로 상품 카드와 같이 GameText 번역 표에서 현재 언어 문구로 바꿉니다.
        if (nameText != null)
        {
            nameText.text = GameText.Get(product.DisplayName);
        }

        if (quantityText != null)
        {
            quantityText.text = $"x{quantity}";
        }

        if (priceText != null)
        {
            priceText.text = string.Format(priceFormat, product.Price);
        }

        if (removeButton != null)
        {
            removeButton.interactable = canRemove;
        }
    }

    private void HandleRemoveClicked()
    {
        removeRequested?.Invoke(ProductId);
    }
}
