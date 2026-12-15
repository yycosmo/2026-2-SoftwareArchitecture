/// <summary>
/// [로비 컴퓨터] 로비 명령 결과 코드를 사이트 메시지 상자와 로그에 쓸 문구로 바꿉니다.
/// 모니터 화면 폰트가 한글을 지원하지 않아도 깨지지 않도록 영어로 씁니다.
/// </summary>
public static class LobbyMarketMessages
{
    public static string GetFailureReason(LobbyCommandResultCode resultCode)
    {
        return resultCode switch
        {
            LobbyCommandResultCode.Success => "Done.",
            LobbyCommandResultCode.InvalidSession => "Not connected to the server.",
            LobbyCommandResultCode.InvalidPlayer => "Could not find your player.",
            LobbyCommandResultCode.InvalidProduct => "Your cart has an unavailable product.",
            LobbyCommandResultCode.InsufficientFunds => "Not enough money.",
            LobbyCommandResultCode.NoEmptyCarrySlot => "Your hands are full.",
            LobbyCommandResultCode.MissingPurchasePrefab => "This product is misconfigured.",
            LobbyCommandResultCode.PurchaseSpawnFailed => "Could not prepare the product.",
            LobbyCommandResultCode.EmptyActiveSlot => "You are not holding anything.",
            LobbyCommandResultCode.UnsellableItem => "This item cannot be sold.",
            LobbyCommandResultCode.SaleDespawnFailed => "Could not collect the item.",
            LobbyCommandResultCode.NotStateAuthority => "The server could not process the request.",
            LobbyCommandResultCode.InvalidMap => "Unknown destination.",
            LobbyCommandResultCode.EmptySalePlate => "There is nothing to sell.",
            LobbyCommandResultCode.SaleInProgress => "A sale is already in progress.",
            LobbyCommandResultCode.CartEmpty => "Your cart is empty.",
            LobbyCommandResultCode.CartTooLarge => "Too many items in one order.",
            LobbyCommandResultCode.OrderQueueFull => "Too many deliveries on the way. Try again after the truck comes by.",
            LobbyCommandResultCode.TerminalOutOfRange => "You are too far from the computer.",
            LobbyCommandResultCode.NothingToPack => "No items on the packing table.",
            LobbyCommandResultCode.PackingInProgress => "Packing is already in progress.",
            LobbyCommandResultCode.PackageSpawnFailed => "Could not create the sale package.",
            _ => "An unknown error occurred."
        };
    }
}
