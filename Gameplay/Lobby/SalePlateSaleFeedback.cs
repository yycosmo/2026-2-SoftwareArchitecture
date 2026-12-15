using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터 발송] 발송 구역 판매 연출을 이 기기에서 재생합니다.
/// 트럭이 멈춰 판매가 시작되면 판매 시작음을 즉시 재생하고, 판매 시작 지연 동안 판매 상자를 떨다가
/// 차례로 멈춘 트럭의 트렁크로 빨아들이면서(SalePackagePickupView) 각 상자 위로 판매 금액(+금액)을 띄웁니다.
/// 의뢰 납품 상자는 판매 금액을 띄운 뒤 잠시 뒤에 원래 판매가보다 더 받는 추가보수(+금액)를 한 번 더 띄웁니다. 둘의 합이 실제로 받는 의뢰 보수입니다.
/// 추가보수 금액에는 금액 뒤에 엄지척 아이콘(TMP 스프라이트)을 붙여 함께 떠오르고 함께 사라지게 합니다.
/// 판매 시작은 RPC를 받은 ShippingDropZone이 SalePlateValueZone의 SaleStarted 이벤트로 알려 줍니다.
/// 지연·빨려 들어가는 시간·간격·+금액 연출 수치는 SalePlateValueZone에 연결된 SalePlateSaleSettings에서 읽어
/// State Authority의 상자 회수 시점과 어긋나지 않게 합니다.
/// 판매 시작음(PlateSaleStart)과 상자별 가격음(ItemSold)은 연결된 FeedbackPlayer의 Cue로 재생하며,
/// 실제 클립은 FeedbackPlayer에 바인딩된 MMF_Player가 정의합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(ShippingDropZone))]
public sealed class SalePlateSaleFeedback : MonoBehaviour
{
    [Header("연결")]
    [Tooltip("[발송 구역 판매 연출] 판매 시작 알림을 받고 트렁크로 빨아들일 판매 상자를 찾을 발송 구역 영역입니다. 지연·빨려 들어가는 시간·+금액 연출 수치(SalePlateSaleSettings)도 이 영역에 연결된 설정에서 읽습니다.")]
    [SerializeField] private SalePlateValueZone valueZone;

    [Tooltip("[발송 구역 판매 연출] 상자별 판매 금액을 띄울 때 복제하는 +금액 텍스트입니다. 비활성 상태로 둔 월드 Canvas 텍스트를 연결합니다.")]
    [SerializeField] private TMP_Text floatingValueTemplate;

    [Tooltip("[발송 구역 판매 연출] 켜면 SalePlateSaleFeedback이 띄우는 +금액 글자를 언어와 관계없이 템플릿 폰트(MedievalSharp)로 둡니다. 복제본의 LanguageFontSwitcher를 꺼서 한국어에서도 DNF로 바꾸지 않습니다. 숫자와 +만 쓰므로 어느 언어에서도 글자가 깨지지 않습니다.")]
    [SerializeField] private bool keepTemplateFont = true;

    [Tooltip("[발송 구역 판매 연출] SalePlateSaleFeedback이 판매가 +금액 글자에 두를 외곽선 색입니다. 글자색은 +금액 텍스트 템플릿 색을 그대로 씁니다.")]
    [SerializeField] private Color saleOutlineColor = Color.black;

    [Tooltip("[발송 구역 판매 연출] 판매가 +금액 글자 외곽선 두께입니다. 미리보기 페이지와 같은 단위로, 폰트(언어)마다 TMP 값으로 환산해 같은 굵기로 보이게 합니다. 약 0.3을 넘으면 더 굵어지지 않고, 0이면 외곽선을 두르지 않습니다.")]
    [Range(0f, 0.5f)]
    [SerializeField] private float saleOutlineWidth = 0.1f;

    [Header("판매 연출음")]
    [Tooltip("[발송 구역 판매 연출] 판매 시작음(PlateSaleStart)과 상자별 가격음(ItemSold) Cue를 재생할 FeedbackPlayer입니다. 비워 두면 소리 없이 연출만 재생합니다.")]
    [SerializeField] private FeedbackPlayer feedbackPlayer;

    [Header("의뢰 추가보수 연출")]
    [Tooltip("[의뢰] 의뢰 납품 상자의 판매 금액을 띄운 뒤, 추가보수(+금액)를 한 번 더 띄우기까지 기다리는 시간(초)입니다.")]
    [Min(0f)]
    [SerializeField] private float bonusFloatingDelay = 0.25f;

    [Tooltip("[의뢰 추가보수 연출] SalePlateSaleFeedback이 추가보수 +금액 뒤에 붙일 엄지척 아이콘이 든 TMP 스프라이트 묶음입니다. Tools/Sale/1 메뉴가 만들고 연결합니다. 비워 두면 아이콘 없이 금액만 띄웁니다.")]
    [SerializeField] private TMP_SpriteAsset bonusIconSpriteAsset;

    [Tooltip("[의뢰 추가보수 연출] 스프라이트 묶음 안에서 쓸 아이콘 이름입니다. 그림 파일 이름(ThumbsUp)이 그대로 아이콘 이름이 됩니다.")]
    [SerializeField] private string bonusIconName = "ThumbsUp";

    [Tooltip("[의뢰 추가보수 연출] SalePlateSaleFeedback이 추가보수 +금액 글자에 두를 외곽선 색입니다. 판매가 +금액 외곽선과 다른 색으로 두어 구분되게 합니다.")]
    [SerializeField] private Color bonusOutlineColor = Color.white;

    [Tooltip("[의뢰 추가보수 연출] 추가보수 +금액 글자 외곽선 두께입니다. 미리보기 페이지와 같은 단위로, 폰트(언어)마다 TMP 값으로 환산해 같은 굵기로 보이게 합니다. 약 0.3을 넘으면 더 굵어지지 않고, 0이면 외곽선을 두르지 않습니다.")]
    [Range(0f, 0.5f)]
    [SerializeField] private float bonusOutlineWidth = 0.16f;

    // 판매가·추가보수 글자에 각각 함께 쓰는 외곽선 머티리얼입니다. 처음 쓸 때 글꼴 기본 머티리얼을 복제해 만들고 OnDestroy에서 지웁니다.
    // 외곽선 두께 1이 글자 바깥으로 넓히는 거리(글자 크기 대비)입니다. 미리보기 페이지(글자 테두리 0.55em, 바깥 절반만 보임)와 같은 기준입니다.
    private const float PreviewOutlineEmPerWidth = 0.275f;

    // 템플릿 폰트 유지를 끄면 언어마다 폰트가 달라지므로(English → MedievalSharp, 한국어 → DNF) 폰트별로 하나씩 둡니다.
    private readonly Dictionary<TMP_FontAsset, Material> saleOutlineMaterials = new();
    private readonly Dictionary<TMP_FontAsset, Material> bonusOutlineMaterials = new();

    // 연출 도중 이 컴포넌트가 꺼지면 띄운 텍스트가 남지 않도록 지우기 위한 목록입니다.
    private readonly List<GameObject> activeFloatingTexts = new();
    private bool hasWarnedInvalidFormat;

    // 판매가 시작될 때 멈춘 트럭의 트렁크 위치를 읽을 발송 구역입니다.
    private ShippingDropZone shippingZone;

    private void Reset()
    {
        valueZone = GetComponent<SalePlateValueZone>();
    }

    private void Awake()
    {
        shippingZone = GetComponent<ShippingDropZone>();
    }

    private void OnEnable()
    {
        if (valueZone == null)
        {
            Debug.LogWarning(
                $"{nameof(SalePlateSaleFeedback)}: 발송 구역 영역이 연결되지 않아 판매 연출을 재생하지 않습니다.",
                this);
            return;
        }

        valueZone.SaleStarted += HandleSaleStarted;
    }

    private void OnDisable()
    {
        if (valueZone != null)
        {
            valueZone.SaleStarted -= HandleSaleStarted;
        }

        // 꺼지면 코루틴이 멈추므로, 떠오르던 텍스트를 함께 지웁니다.
        StopAllCoroutines();
        foreach (GameObject floatingText in activeFloatingTexts)
        {
            if (floatingText != null)
            {
                Destroy(floatingText);
            }
        }

        activeFloatingTexts.Clear();
    }

    private void OnDestroy()
    {
        // 직접 만든 외곽선 머티리얼은 Unity가 자동으로 지우지 않으므로 함께 지웁니다.
        DestroyMaterials(saleOutlineMaterials);
        DestroyMaterials(bonusOutlineMaterials);
    }

    private void HandleSaleStarted()
    {
        // 판매 버튼이 눌려 판매가 시작된 순간, 아이템 수와 관계없이 판매 시작음을 먼저 재생합니다.
        PlayCue(FeedbackCueId.PlateSaleStart);

        // 설정이 없으면 SalePlateValueZone이 Awake에서 오류를 알리고 판매 가능 아이템도 비우므로 여기서는 조용히 넘어갑니다.
        SalePlateSaleSettings settings = valueZone.Settings;
        if (settings == null)
        {
            return;
        }

        // State Authority(LobbyPlateSaleService)의 pendingItems와 같은 시점·기준으로 지금 목록을 확정합니다.
        // 판매 시작 지연 동안 다른 플레이어가 주운 아이템은 코루틴에서 걸러집니다.
        var items = new List<InventoryItem>();
        valueZone.CollectSalePackages(items);
        if (items.Count == 0)
        {
            return;
        }

        // 판매 시작 지연 동안 상자들이 떨다가 차례가 오면 트렁크로 빨려 들어갑니다.
        foreach (InventoryItem item in items)
        {
            if (item.TryGetComponent(out SalePackagePickupView pickupView))
            {
                pickupView.BeginShake();
            }
        }

        StartCoroutine(PlayItemSales(items, settings));
    }

    private IEnumerator PlayItemSales(List<InventoryItem> items, SalePlateSaleSettings settings)
    {
        // [의뢰] 의뢰 납품이 든 상자가 팔리면 판매 금액 뒤에 추가보수를 한 번 더 띄웁니다.
        // 의뢰 상태는 모든 클라이언트에 복제되므로 각 기기가 State Authority와 같은 기준(CollectMatches)으로 보수를 계산합니다.
        // 지연 동안 상자가 회수될 수 있으므로 아직 유효한 지금 Runner를 통해 의뢰 상태를 찾아 둡니다.
        LobbyRequestBoard requestBoard = items[0] != null
            ? LobbyRequestBoard.Resolve(items[0].Runner)
            : null;
        var matchedRequestIds = new List<int>();

        // State Authority가 상자를 모두 회수할 것으로 보는 시각입니다. 먼저 빨려 들어간 상자는 이때까지 숨겨 둬야
        // 마지막 상자를 기다리는 동안 원래 자리에 다시 나타나지 않습니다.
        float expectedCollectTime = Time.time + settings.GetSaleCompletionDelay(items.Count);

        // 판매 시작음과 아이템 연출 사이에 설정한 지연을 둡니다. 0이면 한 프레임도 기다리지 않습니다.
        // State Authority(LobbyPlateSaleService)도 같은 지연만큼 더 기다린 뒤 아이템을 회수합니다.
        if (settings.SaleStartDelay > 0f)
        {
            yield return new WaitForSeconds(settings.SaleStartDelay);
        }

        // 아이템 사이 간격과, 마지막 아이템이 시작하기까지 넘기지 않을 시간입니다.
        // '페이드 안에 모두 시작'이 꺼져 있으면 간격이 그대로 쓰이고, State Authority도 그만큼 늦게 회수합니다(GetSaleCompletionDelay).
        float fadeDuration = settings.SaleFadeDuration;
        float staggerBudget = settings.GetStaggerSpan(items.Count);
        float interval = settings.GetItemStaggerInterval(items.Count);

        // 아이템마다 페이드를 끝낼 시점(시작 기준)입니다. 간격이 페이드 안에 묶이면 모두 페이드 시간 안에,
        // 아니면 마지막 아이템의 시작 + 페이드 시간 안에 끝내 회수 시점을 넘지 않게 합니다.
        float fadeDeadline = settings.FitStaggerInFade
            ? fadeDuration
            : staggerBudget + fadeDuration;

        // 지연이 끝난 시점부터 페이드 시간을 셉니다.
        float startTime = Time.time;

        for (int index = 0; index < items.Count; index++)
        {
            if (index > 0 && (interval > 0f || settings.ItemStaggerJitter > 0f))
            {
                // 아이템마다 팔리는 타이밍이 조금씩 다르게 보이고 들리도록 간격에 무작위 변동을 더합니다.
                // 늦게 시작한 아이템도 회수 전에 페이드할 시간이 남도록 전체 지연은 staggerBudget(GetStaggerSpan)을 넘지 않습니다.
                // 이 변동은 각 기기의 로컬 연출에만 쓰이며, State Authority의 회수 시점은 최대 지연을 기준으로 정해져 있습니다.
                float wait = UnityEngine.Random.Range(
                    Mathf.Max(0f, interval - settings.ItemStaggerJitter),
                    interval + settings.ItemStaggerJitter);
                wait = Mathf.Min(wait, startTime + staggerBudget - Time.time);
                if (wait > 0f)
                {
                    yield return new WaitForSeconds(wait);
                }
            }

            // 기다리는 사이 회수된 아이템은 네트워크 상태를 읽지 않고 건너뜁니다.
            // 차례가 오기 전에 다른 플레이어가 주운 아이템은 판매되지 않으므로 연출도 하지 않습니다.
            InventoryItem item = items[index];
            if (item == null ||
                item.Object == null ||
                !item.Object.IsValid ||
                !item.IsWorldItemReadyAndFree)
            {
                continue;
            }

            // 늦게 시작한 상자도 State Authority가 회수하는 시점까지 트렁크에 다 들어가도록 남은 시간 동안 빨려 들어갑니다.
            // 페이드 시간보다 길게는 빨려 들어가지 않습니다.
            float remaining = Mathf.Max(
                settings.MinimumItemFadeDuration,
                Mathf.Min(fadeDuration, fadeDeadline - (Time.time - startTime)));
            if (item.TryGetComponent(out SalePackagePickupView pickupView))
            {
                pickupView.BeginSuck(
                    shippingZone.PickupTrunkPosition,
                    shippingZone.PickupTruckForward,
                    remaining,
                    expectedCollectTime);
            }

            // [의뢰] 아이템이 사라지기 전에 판매가와 의뢰 보수를 읽어 둡니다.
            int requestReward = requestBoard != null
                ? requestBoard.CollectMatches(item, matchedRequestIds)
                : 0;
            int saleValue = item.TryGetComponent(out IRewardableItem rewardableItem)
                ? rewardableItem.Value
                : 0;
            Vector3 floatingStart = GetVisualTop(item) + Vector3.up * settings.ItemFloatingHeight;
            PlaySoldValue(saleValue, floatingStart, settings, 0f, false);

            // [의뢰] 의뢰 납품은 판매가 대신 보수를 받으므로, 판매가 다음에 원래 판매가보다 더 받는 금액을 엄지척 아이콘과 함께 띄웁니다.
            if (requestReward > 0)
            {
                PlaySoldValue(requestReward - saleValue, floatingStart, settings, bonusFloatingDelay, true);
            }
        }
    }

    // 금액이 떠오르는 순간마다 판매 가격음(구매음과 같은 클립)을 재생하고 +금액을 띄웁니다. 0 이하면 아무것도 하지 않습니다.
    // isBonus면 의뢰 추가보수라 금액 뒤에 엄지척 아이콘을 붙입니다.
    private void PlaySoldValue(int value, Vector3 startPosition, SalePlateSaleSettings settings, float delay, bool isBonus)
    {
        if (value > 0)
        {
            StartCoroutine(PlayFloatingValue(value, startPosition, settings, delay, isBonus));
        }
    }

    private IEnumerator PlayFloatingValue(
        int value,
        Vector3 startPosition,
        SalePlateSaleSettings settings,
        float delay,
        bool isBonus)
    {
        if (delay > 0f)
        {
            yield return new WaitForSeconds(delay);
        }

        PlayCue(FeedbackCueId.ItemSold);
        if (floatingValueTemplate == null)
        {
            yield break;
        }

        // 템플릿은 비활성 상태로 두고, 연출마다 복제해 부모 없이 월드에 띄웁니다.
        TMP_Text floatingText = Instantiate(floatingValueTemplate);
        Transform floatingTransform = floatingText.transform;
        floatingTransform.SetParent(null, false);

        // 복제본은 아직 꺼져 있으므로 켜기 전에 폰트 전환을 끄면 OnEnable이 불리지 않아 템플릿 폰트가 그대로 남습니다.
        // 템플릿 자체의 컴포넌트는 그대로 두어, 언어 설정 도구(Tools/Settings Language)를 다시 돌려도 이 동작이 유지됩니다.
        if (keepTemplateFont && floatingText.TryGetComponent(out LanguageFontSwitcher fontSwitcher))
        {
            fontSwitcher.enabled = false;
        }
        // 금액이 클수록 글자를 크게 띄웁니다(금액별 크기가 꺼져 있으면 배율 1).
        float baseScale = settings.FloatingWorldScale * settings.GetFloatingSizeScale(value);
        floatingTransform.localScale = Vector3.one * baseScale;
        floatingText.text = FormatValue(value, settings.FloatingValueFormat);
        if (isBonus && bonusIconSpriteAsset != null && !string.IsNullOrEmpty(bonusIconName))
        {
            // 아이콘을 글자 안의 스프라이트로 넣어, 금액과 한 줄로 붙어 같이 떠오르고 아래의 alpha 페이드도 함께 받게 합니다.
            floatingText.spriteAsset = bonusIconSpriteAsset;
            floatingText.richText = true;
            floatingText.text += $" <sprite name=\"{bonusIconName}\">";
        }

        floatingText.alpha = 1f;
        floatingText.gameObject.SetActive(true);
        activeFloatingTexts.Add(floatingText.gameObject);

        // 외곽선은 켠 뒤에 입힙니다. 템플릿 폰트 유지가 꺼져 있으면 LanguageFontSwitcher가 켜질 때 언어에 맞는 폰트(한국어 → DNF)로 바꾸면
        // TMP가 그 폰트의 기본 머티리얼로 되돌리므로, 바뀐 뒤의 폰트를 기준으로 외곽선 머티리얼을 골라야 남습니다.
        Material outlineMaterial = isBonus
            ? GetOutlineMaterial(bonusOutlineMaterials, floatingText.font, bonusOutlineColor, bonusOutlineWidth, "Bonus")
            : GetOutlineMaterial(saleOutlineMaterials, floatingText.font, saleOutlineColor, saleOutlineWidth, "Sale");
        if (outlineMaterial != null)
        {
            floatingText.fontSharedMaterial = outlineMaterial;
        }

        float duration = settings.FloatingDuration;
        float riseDistance = settings.FloatingRiseDistance;
        float elapsed = 0f;
        while (elapsed < duration && floatingText != null)
        {
            float progress = elapsed / duration;

            // 빠르게 떠오르다 천천히 멈추고, 후반부에 서서히 투명해집니다.
            float rise = 1f - (1f - progress) * (1f - progress);
            floatingTransform.position = startPosition + Vector3.up * (riseDistance * rise);

            // 큰 금액은 나타나는 순간 살짝 커졌다가 제 크기로 돌아옵니다.
            floatingTransform.localScale = Vector3.one * (baseScale * settings.GetFloatingPopScale(value, progress));
            floatingText.alpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.4f, 1f, progress));
            FaceCamera(floatingTransform);

            elapsed += Time.deltaTime;
            yield return null;
        }

        if (floatingText != null)
        {
            activeFloatingTexts.Remove(floatingText.gameObject);
            Destroy(floatingText.gameObject);
        }
    }

    /// <summary>
    /// +금액 글자에 쓸 외곽선 머티리얼을 돌려줍니다. 폰트마다 처음 부를 때 그 폰트의 기본 머티리얼을 복제해 cache에 담고
    /// 외곽선 색·두께를 넣으며, 외곽선만큼 글자 면이 얇아지지 않도록 면을 절반만큼 두껍게 합니다.
    /// 언어에 따라 폰트가 달라지므로 폰트별로 따로 만듭니다. 두께가 0이거나 폰트가 없으면 null을 돌려주어 지금 머티리얼을 그대로 쓰게 합니다.
    /// </summary>
    private static Material GetOutlineMaterial(
        Dictionary<TMP_FontAsset, Material> cache,
        TMP_FontAsset font,
        Color color,
        float width,
        string label)
    {
        if (width <= 0f || font == null || font.material == null)
        {
            return null;
        }

        if (cache.TryGetValue(font, out Material cached) && cached != null)
        {
            return cached;
        }

        // 폰트 기본 머티리얼을 바탕으로 해야 폰트 아틀라스와 맞습니다(템플릿에 다른 폰트의 머티리얼이 남아 있어도 안전).
        var material = new Material(font.material)
        {
            name = $"{font.material.name} ({label} Outline)"
        };

        // TMP 외곽선은 글자 테두리를 기준으로 안쪽 절반·바깥쪽 절반에 그려져 그대로 두면 금색 면이 얇아집니다.
        // 면을 외곽선 두께만큼 부풀려(FaceDilate = 외곽선) 면 크기는 그대로 두고 외곽선이 모두 바깥에 보이게 합니다.
        float shaderWidth = ToShaderOutlineWidth(font, width);
        material.EnableKeyword(ShaderUtilities.Keyword_Outline);
        material.SetColor(ShaderUtilities.ID_OutlineColor, color);
        material.SetFloat(ShaderUtilities.ID_OutlineWidth, shaderWidth);
        material.SetFloat(ShaderUtilities.ID_FaceDilate, shaderWidth);
        cache[font] = material;
        return material;
    }

    /// <summary>
    /// Inspector의 외곽선 두께(미리보기와 같은 단위: 두께 1 = 글자 크기의 0.275배만큼 바깥 테두리)를 TMP 셰이더 값으로 바꿉니다.
    /// 폰트마다 거리장 범위(Gradient Scale)와 샘플링 크기가 달라, 같은 셰이더 값이라도 보이는 굵기가 달라지기 때문에 폰트 기준으로 환산합니다.
    /// </summary>
    private static float ToShaderOutlineWidth(TMP_FontAsset font, float width)
    {
        float gradientScale = font.material.HasProperty(ShaderUtilities.ID_GradientScale)
            ? font.material.GetFloat(ShaderUtilities.ID_GradientScale)
            : 0f;
        float pointSize = font.faceInfo.pointSize;
        if (gradientScale <= 1f || pointSize <= 0f)
        {
            return width;
        }

        // 셰이더 값 1이 바깥으로 넓히는 거리(글자 크기 대비)입니다. 거리장 1단위 = 아틀라스 2 × Gradient Scale 픽셀이고,
        // TMP가 머티리얼에 곱하는 _ScaleRatioA((Gradient Scale - 1) / Gradient Scale)만큼 줄어듭니다.
        float scaleRatio = (gradientScale - 1f) / gradientScale;
        float emPerShaderUnit = 2f * gradientScale * scaleRatio / pointSize;

        // 굵기 + 부풀림 합이 1을 넘으면 TMP가 _ScaleRatioA를 더 줄여 계산이 어긋나므로 0.4에서 자릅니다.
        return Mathf.Clamp(width * PreviewOutlineEmPerWidth / emPerShaderUnit, 0f, 0.4f);
    }

    // 직접 만든 외곽선 머티리얼을 모두 지우고 목록을 비웁니다.
    private static void DestroyMaterials(Dictionary<TMP_FontAsset, Material> cache)
    {
        foreach (Material material in cache.Values)
        {
            if (material != null)
            {
                Destroy(material);
            }
        }

        cache.Clear();
    }

    /// <summary>
    /// 연결된 FeedbackPlayer로 판매 연출음 Cue를 재생합니다. FeedbackPlayer가 없으면 소리 없이 넘어갑니다.
    /// </summary>
    private void PlayCue(FeedbackCueId cueId)
    {
        if (feedbackPlayer != null)
        {
            feedbackPlayer.Play(cueId);
        }
    }

    private static Vector3 GetVisualTop(InventoryItem item)
    {
        // 아이템 크기가 제각각이라, 보이는 메시의 윗면 위에서 금액이 떠오르게 합니다.
        bool hasBounds = false;
        Bounds bounds = default;
        foreach (Renderer itemRenderer in item.GetComponentsInChildren<Renderer>())
        {
            if (!itemRenderer.enabled ||
                !InventoryItemVisual.IsItemModelRenderer(itemRenderer) ||
                (itemRenderer is not MeshRenderer && itemRenderer is not SkinnedMeshRenderer))
            {
                continue;
            }

            if (hasBounds)
            {
                bounds.Encapsulate(itemRenderer.bounds);
            }
            else
            {
                bounds = itemRenderer.bounds;
                hasBounds = true;
            }
        }

        return hasBounds
            ? new Vector3(bounds.center.x, bounds.max.y, bounds.center.z)
            : item.WorldPosition;
    }

    private static void FaceCamera(Transform target)
    {
        // 판매대 주변 어느 쪽에서 봐도 읽히도록 수평 방향으로만 카메라를 향하게 합니다.
        Camera eye = Camera.main;
        if (eye == null)
        {
            return;
        }

        Vector3 direction = target.position - eye.transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude > 0.0001f)
        {
            target.rotation = Quaternion.LookRotation(direction, Vector3.up);
        }
    }

    private string FormatValue(int value, string format)
    {
        try
        {
            // 형식에 글자가 들어 있으면 GameText 번역 표의 현재 언어 형식으로 채웁니다.
            return GameText.Format(format, value);
        }
        catch (FormatException)
        {
            // SalePlateSaleSettings에서 형식을 잘못 입력해도 금액은 보이도록 기본 표기로 대체합니다.
            if (!hasWarnedInvalidFormat)
            {
                hasWarnedInvalidFormat = true;
                Debug.LogWarning(
                    $"{nameof(SalePlateSaleFeedback)}: +금액 형식 '{format}'이 올바르지 않아 기본 표기로 표시합니다.",
                    this);
            }

            return $"+{value}";
        }
    }
}
