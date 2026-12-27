using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Feierabend;

/// <summary>
/// The app's own title bar, in the colour of the menu below it. Avalonia draws the buttons on top and does the moving,
/// resizing and snapping. Where a system can't do that, its normal title bar stays and this one is hidden.
/// </summary>
internal static class TitleBar
{
    private const double BarHeight = 38;

    /// <summary>Puts the title bar above the content of the window.</summary>
    public static void Add(Window window, Control content)
    {
        window.ExtendClientAreaToDecorationsHint = true;
        window.ExtendClientAreaTitleBarHeightHint = BarHeight;
        WindowDrawnDecorations.SetTitleBarDecorations(window, TitleBarDecorations.MinimizeButton | TitleBarDecorations.MaximizeButton | TitleBarDecorations.CloseButton);

        var mark = new Image { Source = new Bitmap(AssetLoader.Open(new("avares://Feierabend/Assets/tray-on.png"))), Width = 20, Height = 20 };
        var name = Look.Heading("Feierabend", 14, "White");
        name.VerticalAlignment = VerticalAlignment.Center;
        var bar = new Border
        {
            Name = "TitleBar",
            Height = BarHeight,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, Margin = new(18, 0), IsHitTestVisible = false, Children = { mark, name } },
        }.Paint(Border.BackgroundProperty, "Nav");
        bar[!Visual.IsVisibleProperty] = window[!Window.IsExtendedIntoWindowDecorationsProperty];
        DockPanel.SetDock(bar, Dock.Top);
        var inside = new DockPanel { Children = { bar, content } }.Paint(Panel.BackgroundProperty, "Bg");
        window.Content = inside;

        if (OperatingSystem.IsWindows())
        {
            // Windows treats it as its own: double click, dragging to an edge, right click for the window menu.
            WindowDecorationProperties.SetElementRole(bar, WindowDecorationsElementRole.TitleBar);
            return; // it also draws the edge and the shadow
        }
        // The desktop takes the mouse over as soon as moving starts, so that waits for the mouse to move. Otherwise the
        // second click of a double click would never arrive.
        PointerPressedEventArgs? pressed = null;
        bar.PointerPressed += (_, e) =>
        {
            pressed = null;
            if (!e.GetCurrentPoint(bar).Properties.IsLeftButtonPressed)
                return;
            if (e.ClickCount == 2)
                window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else
                pressed = e;
        };
        bar.PointerMoved += (_, e) =>
        {
            if (pressed is not { } start || Point.Distance(start.GetPosition(bar), e.GetPosition(bar)) < 4)
                return;
            pressed = null;
            window.BeginMoveDrag(start);
        };
        bar.PointerReleased += (_, _) => pressed = null;
        // On Linux the shadow is part of the window, and its edge is where the mouse resizes it.
        window.TransparencyLevelHint = [WindowTransparencyLevel.Transparent, WindowTransparencyLevel.None];
        window.Background = Brushes.Transparent;
        void Inset()
        {
            var m = window.WindowDecorationMargin;
            inside.Margin = m.Top > 0 ? new(m.Left, m.Top - BarHeight, m.Right, m.Bottom) : default;
            if (window.TryGetPlatformHandle() is { HandleDescriptor: "XID" } handle)
                Shadow.Tell(handle.Handle, (int)Math.Round(Math.Max(0, m.Left - 1) * window.RenderScaling));
        }
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowDecorationMarginProperty)
                Inset();
        };
        Inset();
    }

    /// <summary>
    /// Tells the desktop how much of the window is only shadow. Otherwise a gap stays next to a window at the edge of the
    /// screen. Avalonia doesn't do this yet.
    /// </summary>
    private static class Shadow
    {
        public static void Tell(nint window, int width)
        {
            var display = XOpenDisplay(0);
            if (display == 0)
                return;
            const nint Cardinal = 6;
            nint[] edges = [width, width, width, width];
            XChangeProperty(display, window, XInternAtom(display, "_GTK_FRAME_EXTENTS", 0), Cardinal, 32, 0, edges, edges.Length);
            XCloseDisplay(display);
        }

        [DllImport("libX11.so.6")] private static extern nint XOpenDisplay(nint name);
        [DllImport("libX11.so.6")] private static extern nint XInternAtom(nint display, [MarshalAs(UnmanagedType.LPStr)] string name, int onlyIfExists);
        [DllImport("libX11.so.6")] private static extern int XChangeProperty(nint display, nint window, nint property, nint type, int format, int mode, nint[] data, int count);
        [DllImport("libX11.so.6")] private static extern int XCloseDisplay(nint display);
    }

    /// <summary>The colours of the buttons. Only the main window has any, so they are set for the whole app.</summary>
    public static void Style(Application app)
    {
        app.Resources["CaptionButtonHeight"] = BarHeight;
        app.Resources["CaptionButtonForeground"] = Look.White;
        app.Resources["CaptionButtonBackground"] = Look.Paint("#2CFFFFFF");
        app.Resources["CaptionButtonBorderBrush"] = Look.Paint("#1CFFFFFF");
    }
}
