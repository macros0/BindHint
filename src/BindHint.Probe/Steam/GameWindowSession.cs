namespace BindHint.Steam;

public enum GameWindowChange
{
    None,
    Open,
    Close
}

public sealed class GameWindowSession
{
    private long? activeApp;

    public GameWindowChange Observe(SteamProfile profile)
    {
        if (profile.ExitedAppId is long exited && exited == activeApp)
        {
            activeApp = null;
            return GameWindowChange.Close;
        }

        if (profile.AppId is long running && running != activeApp)
        {
            activeApp = running;
            return GameWindowChange.Open;
        }

        return GameWindowChange.None;
    }
}
