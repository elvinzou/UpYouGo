using System;

// Optional host capability; no Windows API or window handles in the contract.
internal interface IFullscreenSource
{
    bool IsFullscreenAt(int x, int y);
}

internal sealed class FullscreenQuiet
{
    private bool previousFullscreen;
    private DateTime? resumeAt;
    public bool Active { get; private set; }
    public bool Fullscreen { get; private set; }
    public void Update(DateTime utcNow, bool enabled, bool fullscreen)
    {
        if (!enabled) { previousFullscreen = false; resumeAt = null; Fullscreen = false; Active = false; return; }
        Fullscreen = fullscreen;
        if (fullscreen) resumeAt = null;
        else if (previousFullscreen) resumeAt = utcNow.AddSeconds(10);
        previousFullscreen = fullscreen;
        Active = fullscreen || (resumeAt.HasValue && utcNow < resumeAt.Value);
        if (!Active) resumeAt = null;
    }
}
