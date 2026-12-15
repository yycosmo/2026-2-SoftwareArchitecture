using System;
using TMPro;
using UnityEngine;

/// <summary>
/// 로비 구매 버튼 글자에 상품 가격을 "가격$[BUY]" 형태로 표시합니다.
/// 가격의 기준은 LobbySessionCatalog 하나뿐이며, 이 컴포넌트는 같은 오브젝트의 구매 버튼(LobbyWorldButton)이
/// 가리키는 상품의 가격을 카탈로그에서 읽어 텍스트만 갱신합니다. 구매 처리는 LobbyShopService가 담당합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class LobbyProductPriceLabel : MonoBehaviour
{
    [Tooltip("[로비 구매 가격 표시] LobbyProductPriceLabel이 상품 가격을 읽어 올 카탈로그입니다. LobbySessionGateway와 같은 LobbySessionCatalog 에셋을 연결합니다.")]
    [SerializeField] private LobbySessionCatalog catalog;

    [Tooltip("[로비 구매 가격 표시] LobbyProductPriceLabel이 표시할 상품을 정하는 구매 버튼입니다. 같은 오브젝트의 LobbyWorldButton(Buy)을 연결합니다.")]
    [SerializeField] private LobbyWorldButton buyButton;

    [Tooltip("[로비 구매 가격 표시] LobbyProductPriceLabel이 가격을 써 넣을 텍스트입니다. 같은 오브젝트의 TextMeshPro를 연결합니다.")]
    [SerializeField] private TMP_Text priceText;

    [Tooltip("[로비 구매 가격 표시] LobbyProductPriceLabel이 가격을 텍스트로 바꿀 때 쓰는 형식입니다. {0} 자리에 카탈로그의 상품 가격이 들어갑니다.")]
    [SerializeField] private string priceFormat = "{0:N0}$[BUY]";

    private void Reset()
    {
        // 구매 버튼 오브젝트에 처음 붙일 때 같은 오브젝트의 텍스트와 버튼을 자동으로 연결합니다.
        priceText = GetComponent<TMP_Text>();
        buyButton = GetComponent<LobbyWorldButton>();
    }

    private void OnEnable()
    {
        // 카탈로그 가격은 플레이 중에 바뀌지 않으므로 켜질 때 표시하고, "[BUY]" 같은 글자만 언어가 바뀔 때 다시 씁니다.
        GameText.AddLanguageChangedListener(HandleLanguageChanged);
        ShowPrice();
    }

    private void OnDisable()
    {
        GameText.RemoveLanguageChangedListener(HandleLanguageChanged);
    }

    private void HandleLanguageChanged(string language)
    {
        ShowPrice();
    }

    private void ShowPrice()
    {
        if (catalog == null || buyButton == null || priceText == null)
        {
            Debug.LogWarning(
                $"{nameof(LobbyProductPriceLabel)}: 카탈로그, 구매 버튼 또는 텍스트가 연결되지 않아 가격을 표시하지 않습니다.",
                this);
            return;
        }

        if (buyButton.Action != LobbyWorldButtonAction.Buy)
        {
            Debug.LogWarning(
                $"{nameof(LobbyProductPriceLabel)}: 연결된 버튼이 구매(Buy) 버튼이 아니어서 가격을 표시하지 않습니다.",
                this);
            return;
        }

        // 카탈로그 검증에 실패했거나 상품이 없으면 TryGetProduct가 false를 돌려주고, 오류 로그는 카탈로그가 남깁니다.
        if (!catalog.TryGetProduct(buyButton.ProductId, out LobbyProductDefinition product))
        {
            return;
        }

        try
        {
            // "[BUY]" 같은 글자가 든 형식은 GameText 번역 표의 현재 언어 형식으로 채웁니다.
            priceText.text = GameText.Format(priceFormat, product.Price);
        }
        catch (FormatException)
        {
            // Inspector에서 형식을 잘못 입력해도 가격은 보이도록 기본 표기로 대체합니다.
            priceText.text = GameText.Format("{0:N0}$[BUY]", product.Price);
            Debug.LogWarning(
                $"{nameof(LobbyProductPriceLabel)}: 표시 형식 '{priceFormat}'이 올바르지 않아 기본 형식으로 표시합니다.",
                this);
        }
    }
}
