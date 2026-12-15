/// <summary>
/// 로컬 플레이어가 준비된 동안 씬별 기능이 사용할 연결 정보입니다.
/// </summary>
public readonly struct LocalPlayerContext
{
    public LocalPlayerContext(
        IPlayerStatusReadModel statusReadModel,
        IInteractionPromptReadModel interactionPromptReadModel,
        IInventoryReadModel inventoryReadModel,
        IBackpackReadModel backpackReadModel,
        IPlayerCommands commands,
        IBackpackCommands backpackCommands,
        ISessionCommands sessionCommands,
        ILocalInputEvents inputEvents,
        IInputModeService inputModes,
        ILocalCameraPort camera,
        ISpectatorTargetReadModel spectatorTargets)
    {
        StatusReadModel = statusReadModel;
        InteractionPromptReadModel = interactionPromptReadModel;
        InventoryReadModel = inventoryReadModel;
        BackpackReadModel = backpackReadModel;
        Commands = commands;
        BackpackCommands = backpackCommands;
        SessionCommands = sessionCommands;
        InputEvents = inputEvents;
        InputModes = inputModes;
        Camera = camera;
        SpectatorTargets = spectatorTargets;
        InteractionBindingDisplay = inputEvents as IInteractionBindingDisplay;
    }

    public IPlayerStatusReadModel StatusReadModel { get; }
    public IInteractionPromptReadModel InteractionPromptReadModel { get; }
    public IInventoryReadModel InventoryReadModel { get; }
    public IBackpackReadModel BackpackReadModel { get; }
    public IPlayerCommands Commands { get; }
    public IBackpackCommands BackpackCommands { get; }
    public ISessionCommands SessionCommands { get; }
    public ILocalInputEvents InputEvents { get; }
    public IInputModeService InputModes { get; }
    public ILocalCameraPort Camera { get; }
    public ISpectatorTargetReadModel SpectatorTargets { get; }
    public IInteractionBindingDisplay InteractionBindingDisplay { get; }
}
