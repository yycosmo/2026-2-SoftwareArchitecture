/// <summary>
/// 네트워크로 전달하는 연출 식별자입니다.
/// 클립이나 연출 내용이 아니라 "무슨 일이 일어났는가"만 나타냅니다.
/// 실제 재생 내용은 각 프리팹의 MMF_Player가 정의합니다.
/// </summary>
public enum FeedbackCueId : byte
{
    None = 0,
    FlashlightOn = 1,
    FlashlightOff = 2,
    FootstepDefault = 3,
    FootstepGrass = 4,
    FootstepWood = 5,
    Damaged = 6,
    Attack = 7,
    BigDoorOpen = 8,
    InteractionOn = 9,
    InteractionOff = 10,
    LongInteraction = 11,
    Exhausted = 12,
    DoorImpact = 13,
    BackpackLift = 14,
    AttackHitObject = 15,
    ItemGrab = 16,
    ItemLand = 17,
    Died = 18,
    DoorBroken = 19,
    ItemPurchase = 20,
    PlateSaleStart = 21,
    ItemSold = 22,
    Jump = 23,
    LandGrass = 24,
    LandWood = 25,
    DoorUnlocked = 26,
    DamagedHeavy = 27,
    Awaken = 28,
    Taunt = 29,
    AttackImpact = 30,
    DoorFallen = 31,
    BodyLand = 32,
    DeliveryBoxOpened = 33,
    ItemPacked = 34,
    TruckHit = 35,
    FlashbangThrow = 36,
    FlashbangExplode = 37,
    DrinkStart = 38,
    SpeedBoost = 39
}

/// <summary>
/// 연출을 어느 클라이언트에서 재생할지 나타냅니다.
/// </summary>
public enum FeedbackAudience : byte
{
    AllClients = 0,
    OwnerOnly = 1,
    LocalOnly = 2
}
