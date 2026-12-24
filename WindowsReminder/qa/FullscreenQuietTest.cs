using System;

internal static class FullscreenQuietTest
{
    private static int checks;
    private static void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; }
    public static void Main()
    {
        var policy = new FullscreenQuiet(); DateTime t = new DateTime(2026, 9, 21, 9, 0, 0, DateTimeKind.Utc);
        policy.Update(t, true, false); Check(!policy.Active, "normal desktop remains audible");
        policy.Update(t, true, true); Check(policy.Active && policy.Fullscreen, "fullscreen suppresses immediately");
        policy.Update(t.AddMinutes(2), true, true); Check(policy.Active, "fullscreen duration is unlimited");
        policy.Update(t.AddMinutes(2), true, false); Check(policy.Active && !policy.Fullscreen, "exit starts grace period");
        policy.Update(t.AddMinutes(2).AddSeconds(9), true, false); Check(policy.Active, "no reminder during exit grace");
        policy.Update(t.AddMinutes(2).AddSeconds(10), true, false); Check(!policy.Active, "grace expires exactly once at ten seconds");
        policy.Update(t.AddMinutes(2).AddSeconds(11), true, false); Check(!policy.Active, "normal polling does not extend grace");
        policy.Update(t, true, true); policy.Update(t.AddSeconds(1), true, false); policy.Update(t.AddSeconds(2), true, true);
        Check(policy.Active && policy.Fullscreen, "reentry cancels old exit deadline");
        policy.Update(t.AddSeconds(3), false, true); Check(!policy.Active, "disabled option clears full and grace");
        Check(WindowsFullscreenSource.Covers(0, 0, 1920, 1080, 0, 0, 1920, 1080), "full monitor covered");
        Check(!WindowsFullscreenSource.Covers(0, 0, 1920, 1040, 0, 0, 1920, 1080), "ordinary maximized work area excluded");
        Check(WindowsFullscreenSource.Covers(-1920, 0, 0, 1080, -1920, 0, 0, 1080), "negative-coordinate second monitor");
        Check(!WindowsFullscreenSource.Covers(0, 0, 1920, 1080, -1920, 0, 0, 1080), "different monitor excluded");
        Check(WindowsFullscreenSource.IsCaptureOverlay("Weixin", "Qt51514QWindowToolSaveBits", 0x80), "Weixin Qt capture tool excluded");
        Check(WindowsFullscreenSource.IsCaptureOverlay("weixin", "Qt51514QWindowIcon", 0x80), "Qt capture tool style recognized independently of suffix");
        Check(WindowsFullscreenSource.IsCaptureOverlay("WeChat", "ScreenCaptureWnd", 0), "classic WeChat capture excluded");
        Check(WindowsFullscreenSource.IsCaptureOverlay("ScreenClippingHost", "Windows.UI.Core.CoreWindow", 0), "Windows capture selector excluded");
        Check(WindowsFullscreenSource.IsCaptureOverlay("SnippingTool", "WinUIDesktopWin32WindowClass", 0), "Windows snipping tool excluded");
        Check(!WindowsFullscreenSource.IsCaptureOverlay("Weixin", "Qt51514QWindowIcon", 0), "Weixin ordinary fullscreen video retains quiet mode");
        Check(!WindowsFullscreenSource.IsCaptureOverlay("game", "Qt51514QWindowToolSaveBits", 0x80), "Qt games are not mistaken for Weixin capture");
        Check(!WindowsFullscreenSource.IsCaptureOverlay("game", "ScreenCaptureWnd", 0), "class alone cannot exempt another application");
        Console.WriteLine("PASS: " + checks + " automatic quiet policy and monitor geometry checks.");
    }
}
