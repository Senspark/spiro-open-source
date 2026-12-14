using System;

[Serializable]
public class CheatMeditation
{
    public bool cheatBackground;
    public bool cheatPedestal;
    public bool cheatTimeMeditation;
    public bool cheatDecor;
    public bool cheatScaleFish;
    public bool cheatShuffle;
    public int cheatNotificationOffsetSeconds;
}

public static class CheatManager
{
    public static bool IsProd;
    public static bool CheatBackground;
    public static bool CheatPedestal;
    public static bool CheatTimeMeditation;
    public static bool CheatDecor;
    public static bool CheatScaleFish;
    public static bool CheatShuffle;
    public static int NotificationOffsetSeconds;

    /// <summary>
    /// Session-only: when true the app pretends it is offline so the no-connection UI can be
    /// tested with a real network. Not persisted — resets to false on launch and on kick/logout.
    /// </summary>
    public static bool ForceNoConnection;

    public static void SetCheatData(CheatMeditation data)
    {
        CheatBackground = data.cheatBackground;
        CheatPedestal = data.cheatPedestal;
        CheatTimeMeditation = data.cheatTimeMeditation;
        CheatDecor = data.cheatDecor;
        CheatScaleFish = data.cheatScaleFish;
        CheatShuffle = data.cheatShuffle;
        NotificationOffsetSeconds = data.cheatNotificationOffsetSeconds;
    }

    public static bool IsCheatBackground()
    {
        if (IsProd) return false;
        return CheatBackground;
    }

    public static bool IsCheatPedestal()
    {
        if (IsProd) return false;
        return CheatPedestal;
    }

    public static bool IsCheatTimeMeditation()
    {
        if (IsProd) return false;
        return CheatTimeMeditation;
    }

    public static bool IsCheatDecor()
    {
        if (IsProd) return false;
        return CheatDecor;
    }
    
    public static bool IsCheatScaleFish()
    {
        if (IsProd) return false;
        return CheatScaleFish;
    }
    
    public static bool IsCheatShuffle()
    {
        if (IsProd) return false;
        return CheatShuffle;
    }

    public static bool IsForceNoConnection()
    {
        if (IsProd) return false;
        return ForceNoConnection;
    }
}
