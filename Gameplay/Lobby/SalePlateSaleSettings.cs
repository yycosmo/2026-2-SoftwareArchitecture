using UnityEngine;

/// <summary>
/// 판매대 판매의 타이밍과 연출 수치를 모은 설정입니다.
/// SalePlateValueZone이 참조하고, State Authority의 LobbyPlateSaleService(아이템 회수 시점)와
/// 각 클라이언트의 SalePlateSaleFeedback(페이드·+금액 연출)이 같은 설정을 읽어 시점이 어긋나지 않게 합니다.
/// 값을 바꿀 때는 이 에셋만 수정하면 되고, 씬의 컴포넌트에는 참조만 남아 있습니다.
/// </summary>
[CreateAssetMenu(
    fileName = "SalePlateSaleSettings",
    menuName = "Game/Sale Plate Sale Settings")]
public sealed class SalePlateSaleSettings : ScriptableObject
{
    private const float MinimumSaleFadeDuration = 0.1f;
    private const float MinimumStaggerShare = 0.01f;
    private const float MinimumItemFadeFloor = 0.01f;
    private const float MinimumFloatingDuration = 0.1f;
    private const float MinimumFloatingWorldScale = 0.0001f;
    private const string DefaultFloatingValueFormat = "+{0:N0}";

    [Header("판매 진행")]
    [Tooltip("[판매대 판매] 판매가 시작된 뒤 아이템이 사라지기 시작하기까지의 지연(초)입니다. 판매 시작음은 즉시 재생되고, 이 시간이 지난 뒤 SalePlateSaleFeedback이 아이템을 차례로 사라지게 합니다. 발송 구역에서는 트럭이 멈춘 뒤 상자가 떨리는 시간입니다. LobbyPlateSaleService도 이 지연만큼 더 기다린 뒤 아이템을 회수합니다.")]
    [Min(0f)]
    [SerializeField] private float saleStartDelay = 0.5f;

    [Tooltip("[판매대 판매] 판매 시작 지연이 끝난 뒤 아이템이 사라지기까지의 시간(초)입니다. LobbyPlateSaleService가 이 시간이 지나면 아이템을 회수하고, SalePlateSaleFeedback이 이 시간 안에 아이템을 차례로 페이드 아웃합니다. 발송 구역에서는 상자가 트럭 트렁크로 빨려 들어가는 시간입니다.")]
    [Min(MinimumSaleFadeDuration)]
    [SerializeField] private float saleFadeDuration = 0.8f;

    [Tooltip("[판매대 판매] 판매 확정 알림을 받지 못했을 때 SalePlateValueZone이 판매 진행 상태를 스스로 풀기까지, 지연·페이드 시간 뒤에 추가로 기다리는 시간(초)입니다. 확정 RPC가 오지 않아도 판매 안내가 영구히 숨지 않게 합니다.")]
    [Min(0f)]
    [SerializeField] private float saleCompletionTimeout = 3f;

    [Header("아이템별 판매 연출")]
    [Tooltip("[판매대 판매 연출] 아이템마다 페이드와 +금액 연출을 시작하는 간격(초)입니다. 0이면 모든 아이템을 한꺼번에 처리합니다. '페이드 안에 모두 시작'을 켜면 아이템이 많을 때 판매 페이드 시간의 '연출 시작 비율' 안에 모두 시작되도록 자동으로 줄어듭니다.")]
    [Min(0f)]
    [SerializeField] private float itemStaggerInterval = 0.08f;

    [Tooltip("[판매대 판매 연출] 켜면 아이템이 몇 개든 판매 페이드 시간의 '연출 시작 비율' 안에 모두 팔리기 시작하도록 간격을 줄입니다. 끄면 정한 간격 그대로 하나씩 팔리고, LobbyPlateSaleService의 회수 시점과 트럭 정차 시간(LobbyTruckDispatcher)이 아이템 수만큼 늘어납니다.")]
    [SerializeField] private bool fitStaggerInFade = true;

    [Tooltip("[판매대 판매 연출] 아이템별 연출 시작 간격에 더하거나 빼는 무작위 변동 폭(초)입니다. 0이면 모든 아이템이 같은 간격으로 팔리고, 값이 클수록 아이템마다 팔리는 타이밍이 더 들쭉날쭉해집니다. 각 기기의 로컬 연출에만 쓰이며 State Authority의 회수 시점에는 영향을 주지 않습니다.")]
    [Min(0f)]
    [SerializeField] private float itemStaggerJitter = 0.05f;

    [Tooltip("[판매대 판매 연출] 아이템별 연출을 판매 페이드 시간의 이 비율 안에 모두 시작합니다. 아이템이 많아도 늦게 시작한 아이템이 페이드할 시간이 남도록 합니다.")]
    [Range(MinimumStaggerShare, 1f)]
    [SerializeField] private float maxStaggerShare = 0.5f;

    [Tooltip("[판매대 판매 연출] 늦게 시작한 아이템이라도 이 시간(초)보다 짧게는 페이드하지 않습니다. 판매 페이드 시간보다 길게는 설정되지 않습니다.")]
    [Min(MinimumItemFadeFloor)]
    [SerializeField] private float minimumItemFadeDuration = 0.1f;

    [Tooltip("[판매대 판매 연출] 아이템별 +금액 텍스트가 나타나는 높이(m)입니다. 아이템 외형의 윗면에서 잽니다.")]
    [SerializeField] private float itemFloatingHeight = 0.15f;

    [Header("+금액 연출")]
    [Tooltip("[판매대 판매 연출] SalePlateSaleFeedback이 판매 금액을 텍스트로 바꿀 때 쓰는 형식입니다. {0} 자리에 판매 금액이 들어갑니다. 형식이 잘못되면 실행 중 기본 표기(+금액)로 대체합니다.")]
    [SerializeField] private string floatingValueFormat = DefaultFloatingValueFormat;

    [Tooltip("[판매대 판매 연출] +금액 텍스트가 사라질 때까지 떠오르는 거리(m)입니다.")]
    [SerializeField] private float floatingRiseDistance = 1f;

    [Tooltip("[판매대 판매 연출] +금액 텍스트가 떠올라 사라지기까지의 시간(초)입니다.")]
    [Min(MinimumFloatingDuration)]
    [SerializeField] private float floatingDuration = 1.2f;

    [Tooltip("[판매대 판매 연출] +금액 텍스트의 월드 배율입니다. 월드 Canvas 1단위가 몇 m인지 정합니다.")]
    [Min(MinimumFloatingWorldScale)]
    [SerializeField] private float floatingWorldScale = 0.01f;

    [Header("+금액 크기")]
    [Tooltip("[판매대 판매 연출] 켜면 SalePlateSaleFeedback이 금액이 클수록 +금액 글자를 크게 띄우고, 큰 금액은 나타날 때 살짝 튀어 오르게 합니다. 끄면 모든 금액이 같은 크기입니다.")]
    [SerializeField] private bool floatingSizeByValue = true;

    [Tooltip("[판매대 판매 연출] 이 금액 이하는 +금액 글자를 '최소 배율'로 띄웁니다.")]
    [Min(0)]
    [SerializeField] private int floatingSizeMinValue = 5;

    [Tooltip("[판매대 판매 연출] 이 금액 이상은 +금액 글자를 '최대 배율'로 띄웁니다. 그 사이 금액은 로그 곡선으로 커져서, 작은 금액끼리도 크기 차이가 보이고 큰 금액은 완만하게 커집니다.")]
    [Min(1)]
    [SerializeField] private int floatingSizeMaxValue = 100;

    [Tooltip("[판매대 판매 연출] 가장 작은 금액의 +금액 글자 배율입니다. 월드 배율에 곱합니다.")]
    [Min(0.01f)]
    [SerializeField] private float floatingSizeMinScale = 0.8f;

    [Tooltip("[판매대 판매 연출] 가장 큰 금액의 +금액 글자 배율입니다. 월드 배율에 곱합니다.")]
    [Min(0.01f)]
    [SerializeField] private float floatingSizeMaxScale = 1.6f;

    [Tooltip("[판매대 판매 연출] 가장 큰 금액이 나타나는 순간 제 크기보다 더 커지는 비율입니다. 0.35면 35% 커졌다가 돌아오고, 작은 금액일수록 덜 튑니다. 0이면 튀지 않습니다.")]
    [Min(0f)]
    [SerializeField] private float floatingPopScale = 0.35f;

    [Tooltip("[판매대 판매 연출] 튀어 오름이 끝나는 시점을 +금액 연출 시간에 대한 비율로 정합니다. 0.18이면 연출 시간의 앞 18% 동안 튑니다.")]
    [Range(0.01f, 1f)]
    [SerializeField] private float floatingPopShare = 0.18f;

    public float SaleStartDelay => saleStartDelay;
    public float SaleFadeDuration => saleFadeDuration;
    public float SaleCompletionTimeout => saleCompletionTimeout;

    /// <summary>
    /// 아이템 itemCount개를 팔 때 판매 시작부터 State Authority가 아이템을 회수하기까지의 시간(초)입니다.
    /// 판매 시작 지연과 페이드 시간을 더하고, '페이드 안에 모두 시작'이 꺼져 있으면 마지막 아이템이 팔리기 시작하기까지의 간격도 더합니다.
    /// LobbyPlateSaleService의 확정 타이머, LobbyTruckDispatcher의 트럭 정차 시간, SalePlateValueZone의 안전 해제가 이 값을 씁니다.
    /// </summary>
    public float GetSaleCompletionDelay(int itemCount)
    {
        float staggerTail = fitStaggerInFade ? 0f : GetStaggerSpan(itemCount);
        return saleStartDelay + staggerTail + saleFadeDuration;
    }

    /// <summary>
    /// 아이템 itemCount개를 팔 때 아이템 사이 기본 간격(초)입니다. 한 개 이하면 0입니다.
    /// '페이드 안에 모두 시작'이 켜져 있으면 모든 아이템이 시작 예산(페이드 × 연출 시작 비율) 안에 들어가도록 줄입니다.
    /// </summary>
    public float GetItemStaggerInterval(int itemCount)
    {
        if (itemCount <= 1)
        {
            return 0f;
        }

        return fitStaggerInFade
            ? Mathf.Min(itemStaggerInterval, StaggerBudget / (itemCount - 1))
            : itemStaggerInterval;
    }

    /// <summary>
    /// 첫 아이템부터 마지막 아이템이 팔리기 시작하기까지 가장 오래 걸리는 시간(초)입니다. SalePlateSaleFeedback이 이 시간을 넘겨 기다리지 않습니다.
    /// '페이드 안에 모두 시작'이 켜져 있으면 시작 예산, 꺼져 있으면 (간격 + 무작위 변동 폭) × (아이템 수 - 1)입니다.
    /// </summary>
    public float GetStaggerSpan(int itemCount)
    {
        if (itemCount <= 1)
        {
            return 0f;
        }

        return fitStaggerInFade
            ? StaggerBudget
            : (itemStaggerInterval + itemStaggerJitter) * (itemCount - 1);
    }

    /// <summary>
    /// 금액이 '최소 크기 금액'과 '최대 크기 금액' 사이 어디쯤인지 0~1로 돌려줍니다. 로그 곡선이라 작은 금액끼리도 차이가 납니다.
    /// 금액별 크기가 꺼져 있으면 0입니다.
    /// </summary>
    public float GetFloatingSizeRatio(int value)
    {
        if (!floatingSizeByValue)
        {
            return 0f;
        }

        float minValue = Mathf.Max(0, floatingSizeMinValue);
        float maxValue = Mathf.Max(minValue + 1f, floatingSizeMaxValue);
        float clamped = Mathf.Clamp(value, minValue, maxValue);
        return Mathf.InverseLerp(
            Mathf.Log(minValue + 1f),
            Mathf.Log(maxValue + 1f),
            Mathf.Log(clamped + 1f));
    }

    /// <summary>
    /// 금액에 맞춘 +금액 글자 배율입니다. 월드 배율에 곱해 씁니다. 금액별 크기가 꺼져 있으면 1입니다.
    /// </summary>
    public float GetFloatingSizeScale(int value)
    {
        return floatingSizeByValue
            ? Mathf.Lerp(floatingSizeMinScale, floatingSizeMaxScale, GetFloatingSizeRatio(value))
            : 1f;
    }

    /// <summary>
    /// 연출 진행도(0~1)에서 +금액 글자가 제 크기보다 더 커지는 배율입니다. 큰 금액일수록 세게, 연출 앞부분에만 튑니다.
    /// </summary>
    public float GetFloatingPopScale(int value, float progress)
    {
        float strength = GetFloatingSizeRatio(value) * floatingPopScale;
        if (strength <= 0f)
        {
            return 1f;
        }

        // 앞부분에서 sin 곡선으로 커졌다가 돌아오고, 돌아오는 쪽을 조금 약하게 해 툭 튀는 느낌을 줍니다.
        float popProgress = Mathf.Clamp01(progress / floatingPopShare);
        if (popProgress >= 1f)
        {
            return 1f;
        }

        return 1f + strength * Mathf.Sin(Mathf.PI * popProgress) * (1f - popProgress * 0.3f);
    }

    public float ItemStaggerJitter => itemStaggerJitter;
    public bool FitStaggerInFade => fitStaggerInFade;
    public float MinimumItemFadeDuration => minimumItemFadeDuration;

    // 아이템이 많을 때 '페이드 안에 모두 시작'이 모든 아이템의 시작을 넣는 시간(초)입니다.
    private float StaggerBudget => saleFadeDuration * maxStaggerShare;
    public float ItemFloatingHeight => itemFloatingHeight;
    public string FloatingValueFormat => floatingValueFormat;
    public float FloatingRiseDistance => floatingRiseDistance;
    public float FloatingDuration => floatingDuration;
    public float FloatingWorldScale => floatingWorldScale;

    private void OnValidate()
    {
        // Inspector 속성은 편집 중에만 막으므로, 불러오기나 되돌리기 뒤에도 안전한 범위를 유지하도록 다시 잘라 냅니다.
        saleStartDelay = Mathf.Max(0f, saleStartDelay);
        saleFadeDuration = Mathf.Max(MinimumSaleFadeDuration, saleFadeDuration);
        saleCompletionTimeout = Mathf.Max(0f, saleCompletionTimeout);
        itemStaggerInterval = Mathf.Max(0f, itemStaggerInterval);
        itemStaggerJitter = Mathf.Max(0f, itemStaggerJitter);
        maxStaggerShare = Mathf.Clamp(maxStaggerShare, MinimumStaggerShare, 1f);

        // 늦게 시작한 아이템의 최소 페이드가 State Authority의 회수 시점을 넘지 않게 페이드 시간 이하로 묶습니다.
        minimumItemFadeDuration = Mathf.Clamp(
            minimumItemFadeDuration,
            MinimumItemFadeFloor,
            saleFadeDuration);
        floatingDuration = Mathf.Max(MinimumFloatingDuration, floatingDuration);
        floatingWorldScale = Mathf.Max(MinimumFloatingWorldScale, floatingWorldScale);
        floatingSizeMinValue = Mathf.Max(0, floatingSizeMinValue);
        floatingSizeMaxValue = Mathf.Max(floatingSizeMinValue + 1, floatingSizeMaxValue);
        floatingSizeMinScale = Mathf.Max(0.01f, floatingSizeMinScale);
        floatingSizeMaxScale = Mathf.Max(0.01f, floatingSizeMaxScale);
        floatingPopScale = Mathf.Max(0f, floatingPopScale);
        if (string.IsNullOrEmpty(floatingValueFormat))
        {
            floatingValueFormat = DefaultFloatingValueFormat;
        }
    }
}
