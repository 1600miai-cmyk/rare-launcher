using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;

/// <summary>The black window frame shared by the launcher and its installer, in place of Windows' title bar.</summary>
static class Chrome {
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public static void Apply(Window window, UIElement buttons, double captionHeight, double resizeBorder) {
        var chrome = new WindowChrome {
            CaptionHeight = captionHeight, ResizeBorderThickness = new Thickness(resizeBorder), GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(8), UseAeroCaptionButtons = false
        };
        WindowChrome.SetWindowChrome(window, chrome);
        WindowChrome.SetIsHitTestVisibleInChrome(buttons, true);
        window.SourceInitialized += delegate {
            const int cornerPreference = 33, borderColor = 34;
            int round = 2, edge = 0x00292929;
            var handle = new WindowInteropHelper(window).Handle;
            if (DwmSetWindowAttribute(handle, cornerPreference, ref round, sizeof(int)) < 0) return;
            chrome.GlassFrameThickness = new Thickness(1);   // lets Windows 11 round the window itself
            DwmSetWindowAttribute(handle, borderColor, ref edge, sizeof(int));
        };
    }
}
