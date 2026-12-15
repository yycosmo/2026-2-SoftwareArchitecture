using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// [로비 포장] 포장대 포장 연출을 이 기기에서 재생합니다.
/// 포장이 시작되면 포장대 위 아이템을 State Authority(LobbyPackingService)와 같은 순서(NetworkId 순)로 정하고,
/// 간격마다 아이템을 하나씩 부풀며 떨게 합니다(ItemPackWindupView). 떨림이 끝나는 순간 State Authority가 그 아이템을 판매 상자로 바꾸고,
/// 상자는 SalePackagePopInView가 연기와 함께 튀어나오게 보여 줍니다.
/// 포장 시작은 LobbySessionGateway의 RPC를 받은 SalePlateValueZone이 PackingStarted 이벤트로 알려 줍니다. 포장대와 SELL 발송 구역에 둡니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class PackingTableFeedback : MonoBehaviour
{
    [Tooltip("[로비 포장] 포장 시작 알림을 받고 떨게 할 아이템을 찾을 포장대 영역입니다.")]
    [SerializeField] private SalePlateValueZone valueZone;

    [Tooltip("[로비 포장] 떨림 시간과 아이템 간격을 읽을 마켓 설정입니다. State Authority의 LobbyMarketGateway와 같은 에셋을 연결해 상자로 바뀌는 시점과 어긋나지 않게 합니다.")]
    [SerializeField] private LobbyMarketSettings settings;

    private void Reset()
    {
        valueZone = GetComponent<SalePlateValueZone>();
    }

    private void OnEnable()
    {
        if (valueZone == null || settings == null)
        {
            Debug.LogWarning(
                $"{nameof(PackingTableFeedback)}: 포장대 영역이나 마켓 설정이 연결되지 않아 포장 연출을 재생하지 않습니다.",
                this);
            return;
        }

        valueZone.PackingStarted += HandlePackingStarted;
    }

    private void OnDisable()
    {
        if (valueZone != null)
        {
            valueZone.PackingStarted -= HandlePackingStarted;
        }

        StopAllCoroutines();
    }

    private void HandlePackingStarted()
    {
        var items = new List<InventoryItem>();
        LobbyPackingService.CollectPackOrder(valueZone, items);
        if (items.Count > 0)
        {
            StartCoroutine(PlayWindups(items));
        }
    }

    private IEnumerator PlayWindups(List<InventoryItem> items)
    {
        float startTime = Time.time;
        for (int index = 0; index < items.Count; index++)
        {
            float wait = startTime + index * settings.PackItemIntervalSeconds - Time.time;
            if (wait > 0f)
            {
                yield return new WaitForSeconds(wait);
            }

            // 차례가 오기 전에 누가 주웠거나 회수된 아이템은 상자로 바뀌지 않으므로 떨게 하지 않습니다.
            InventoryItem item = items[index];
            if (item == null ||
                item.Object == null ||
                !item.Object.IsValid ||
                !item.IsWorldItemReadyAndFree)
            {
                continue;
            }

            ItemPackWindupView.Play(item, settings.PackWindupSeconds);
        }
    }
}
