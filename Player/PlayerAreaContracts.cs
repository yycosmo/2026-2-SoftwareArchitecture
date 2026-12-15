using System;

public enum PlayerArea
{
    Garden,
    Mansion1F,
    Mansion2F
}

public static class PlayerAreaExtensions
{
    public static bool IsGarden(this PlayerArea area)
    {
        return area == PlayerArea.Garden;
    }

    public static bool IsMansionInterior(this PlayerArea area)
    {
        return area == PlayerArea.Mansion1F ||
               area == PlayerArea.Mansion2F;
    }
}

public interface IPlayerAreaReadModel
{
    PlayerArea CurrentArea { get; }

    event Action<PlayerArea> AreaChanged;
}
