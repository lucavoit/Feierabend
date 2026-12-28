using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Feierabend.Core;
using Microsoft.Win32;
using static Feierabend.Core.TimeText;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>
/// The running time, always visible in the taskbar, left of the tray icons. A click opens the mini timer.
/// Windows 11 has no way to put something into the taskbar, so this is a small window that stays on top of it.
/// It makes room for full-screen apps, for a taskbar that hides itself, and for the buttons of open apps.
/// </summary>
internal sealed class TaskbarTimer : Window
{
    /// <summary>Linux desktops don't let an app put its own window into their panel.</summary>
    public static bool Available => OperatingSystem.IsWindows();

    private readonly Tracker _tracker;
    private readonly bool _windows; // false in tests, which have no real windows
    private readonly Native.EventHandler _raise; // Windows keeps calling it, so it must not be collected
    private TextBlock? _elapsed, _seconds;
    private int _minute = -1;
    private bool _short, _closed;

    /// <summary>Only another program asks this window to close, such as the installer before an update.</summary>
    public event Action? AskedToClose;

    public TaskbarTimer(Tracker tracker, Action click)
    {
        _tracker = tracker;
        Title = T("Feierabend in the taskbar", "Feierabend in der Taskleiste");
        SizeToContent = SizeToContent.Width;
        Height = 40;
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        var button = Look.Button("Taskbar", "", click);
        (button.VerticalAlignment, button.CornerRadius, button.Padding) = (VerticalAlignment.Stretch, new(6), new(10, 0));
        Content = button;
        _raise = (_, _, _, _, _, _, _) =>
        {
            Place();
            DispatcherTimer.RunOnce(Place, TimeSpan.FromMilliseconds(150)); // the taskbar comes to the front a moment later
        };
        Closing += (_, e) =>
        {
            if (e.CloseReason != WindowCloseReason.WindowClosing || AskedToClose is not { } quit)
                return;
            e.Cancel = true;
            Dispatcher.UIThread.Post(quit);
        };
        Closed += (_, _) => _closed = true;
        _windows = Available && TryGetPlatformHandle()?.HandleDescriptor == "HWND";
        if (!_windows)
            return;
        Opened += (_, _) =>
        {
            const int noActivate = 0x08000000, toolWindow = 0x80;
            Native.SetWindowLongPtr(Handle, -20, Native.GetWindowLongPtr(Handle, -20) | noActivate | toolWindow);
            Place();
        };
        SizeChanged += (_, _) => Place();
        Native.SetWinEventHook(3, 3, 0, _raise, 0, 0, 0); // another window comes to the front
    }

    private nint Handle => TryGetPlatformHandle()?.Handle ?? 0;

    /// <summary>Once a second.</summary>
    public void Tick()
    {
        if (_minute != _tracker.Now)
            Build();
        else
            ShowElapsed();
        Place();
    }

    public void Build()
    {
        _minute = _tracker.Now;
        RequestedThemeVariant = LightTaskbar() ? ThemeVariant.Light : ThemeVariant.Dark;
        var parts = Parts(_tracker, Layout(), out _elapsed, out _seconds);
        parts.VerticalAlignment = VerticalAlignment.Center;
        var progress = Math.Min(1, Landscape.Progress(_tracker));
        var line = new Grid { Height = 3, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(-10, 0), ColumnDefinitions = { new(progress, GridUnitType.Star), new(1 - progress, GridUnitType.Star) }, Children = { new Border { Background = Look.Sun } } };
        var button = (Button)Content!;
        button.Content = new Panel { Children = { parts, line } };
        (button.VerticalContentAlignment, button.ClipToBounds) = (VerticalAlignment.Stretch, true);
        Avalonia.Automation.AutomationProperties.SetName(button, Words.Tray(_tracker));
        var light = ActualThemeVariant == ThemeVariant.Light;
        // Nearly solid, so the text is readable on every taskbar, also a see-through one.
        foreach (var (state, color) in light ? new[] { ("", "#D8FFFFFF"), ("PointerOver", "#FFFFFF"), ("Pressed", "#B0FFFFFF") } : [("", "#E6213742"), ("PointerOver", "#2D4957"), ("Pressed", "#E6182A33")])
            button.Resources["ButtonBackground" + state] = Look.Paint(color);
        button.Background = (IBrush)button.Resources["ButtonBackground"]!;
        button.BorderThickness = new(0);
        ShowElapsed();
    }

    /// <summary>The chosen layout, or one that fits when the taskbar is full.</summary>
    private TaskbarLayout Layout() => _short && _tracker.TaskbarLayout > TaskbarLayout.Time ? TaskbarLayout.Time : _tracker.TaskbarLayout;

    /// <summary>What a layout shows right now. The settings use it as a preview, too.</summary>
    public static StackPanel Parts(Tracker t, TaskbarLayout layout, out TextBlock? elapsed, out TextBlock? seconds)
    {
        var project = t.Running is { } id ? t.Find(id) : null;
        var live = t.Status is Status.Working or Status.OnBreak;
        var parts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        parts.Children.Add(new Border { Width = 4, Height = 28, CornerRadius = new(2), Background = project is null ? Look.Sun : Look.Paint(project.Color) });
        (elapsed, seconds) = (null, null);
        var small = layout == TaskbarLayout.Small;
        Control value;
        if (live)
        {
            elapsed = Value($"{(int)t.Elapsed.TotalHours}:{t.Elapsed.Minutes:00}");
            value = elapsed;
            if (!small)
            {
                seconds = Value($":{t.Elapsed.Seconds:00}");
                seconds.Width = 25; // so nothing moves while it counts
                value = new StackPanel { Orientation = Orientation.Horizontal, Children = { elapsed, seconds } };
            }
        }
        else
            value = Value(t.Status == Status.Done ? Duration(t.Worked(t.Today)) + (small ? "" : T(" worked", " gearbeitet")) : small ? "–" : T("Not clocked in", "Nicht eingestempelt"));
        if (small)
        {
            parts.Children.Add(value);
            return parts;
        }
        parts.Children.Add(Pair(t.Status switch { Status.Working => project!.Name, Status.OnBreak => T("On a break", "In der Pause"), Status.Done => "Feierabend!", _ => "Feierabend" }, value));
        if (live && layout >= TaskbarLayout.Full)
            parts.Children.Add(Pair("Feierabend", Value(t.Worked(t.Today) >= t.OwnOn(t.Today) ? T("now", "jetzt") : Words.Moment(t.Feierabend))));
        if (layout == TaskbarLayout.Balance)
            parts.Children.Add(Pair(T("Balance", "Saldo"), Value(Signed(t.Balance), Look.Sign(t.Balance))));
        return parts;
    }

    private static StackPanel Pair(string caption, Control value)
    {
        var name = Look.Label(caption, 12, color: "Ink");
        (name.TextWrapping, name.TextTrimming, name.MaxWidth) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, 130);
        name.HorizontalAlignment = HorizontalAlignment.Left;
        var pair = Look.Stack(0, name, value);
        pair.VerticalAlignment = VerticalAlignment.Center;
        return pair;
    }

    private static TextBlock Value(string text, string color = "Ink") => Look.Label(text, 14, FontWeight.Medium, color);

    private void ShowElapsed()
    {
        if (_elapsed is null)
            return;
        var e = _tracker.Elapsed;
        _elapsed.Text = $"{(int)e.TotalHours}:{e.Minutes:00}";
        if (_seconds is not null)
            _seconds.Text = $":{e.Seconds:00}";
    }

    /// <summary>Shows the timer in its place, or hides it when there is none.</summary>
    private void Place()
    {
        if (!_windows || _closed)
            return;
        if (!_tracker.TaskbarOn || Room() is not { } room)
        {
            if (IsVisible)
                Hide();
            return;
        }
        if (_minute < 0)
            Build();
        if (!IsVisible)
            Show();
        var size = PixelSize.FromSize(Bounds.Size, RenderScaling);
        if (size.Width > room.Width && !_short && _tracker.TaskbarLayout > TaskbarLayout.Time)
        {
            _short = true; // only the project and its time
            Build();
        }
        else if (_short && room.Width > size.Width + 250)
        {
            _short = false;
            Build();
        }
        const uint noSize = 1, noActivate = 0x10;
        const nint topMost = -1;
        Native.SetWindowPos(Handle, topMost, room.Right - size.Width, room.Y + (room.Height - size.Height) / 2, 0, 0, noSize | noActivate);
    }

    /// <summary>The free part of the taskbar left of the tray icons, in pixels.</summary>
    private static PixelRect? Room()
    {
        var bar = Native.FindWindow("Shell_TrayWnd", null);
        if (bar == 0 || !Native.IsWindowVisible(bar) || Screen(bar) is not { } b || b.Width < b.Height)
            return null;
        var monitor = new Native.MonitorInfo { Size = Marshal.SizeOf<Native.MonitorInfo>() };
        Native.GetMonitorInfo(Native.MonitorFromWindow(bar, 2), ref monitor);
        var screen = monitor.Bounds.ToPixels();
        if (b.Intersect(screen).Height < b.Height / 2 || FullScreen(screen))
            return null;
        var right = Screen(Native.FindWindowEx(bar, 0, "TrayNotifyWnd", null)) is { Width: > 0 } tray ? tray.X : b.Right - 200;
        var left = Screen(Native.FindWindowEx(Native.FindWindowEx(bar, 0, "ReBarWindow32", null), 0, "MSTaskSwWClass", null)) is { } apps && apps.Right < right ? apps.Right : b.X;
        return new(left, b.Y, right - left, b.Height);
    }

    /// <summary>A film or a presentation covers the main screen. Always false where that can't be asked.</summary>
    internal static bool FullScreenApp(PixelRect? screen) => OperatingSystem.IsWindows() && screen is { } s && FullScreen(s);

    private static bool FullScreen(PixelRect screen)
    {
        var front = Native.GetForegroundWindow();
        var name = new StringBuilder(64);
        Native.GetClassName(front, name, name.Capacity);
        return name.ToString() is not ("" or "Progman" or "WorkerW" or "Shell_TrayWnd") && Screen(front) is { } r && r.Contains(screen);
    }

    private static PixelRect? Screen(nint window) => window != 0 && Native.GetWindowRect(window, out var r) ? r.ToPixels() : null;

    /// <summary>The taskbar has its own light or dark setting, apart from the one for apps.</summary>
    private static bool LightTaskbar()
    {
        if (!OperatingSystem.IsWindows())
            return true;
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("SystemUsesLightTheme") is 1;
    }

    private static class Native
    {
        public delegate void EventHandler(nint hook, uint kind, nint window, int obj, int child, uint thread, uint time);

        [StructLayout(LayoutKind.Sequential)]
        public struct Rect
        {
            public int Left, Top, Right, Bottom;
            public readonly PixelRect ToPixels() => new(Left, Top, Right - Left, Bottom - Top);
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MonitorInfo
        {
            public int Size;
            public Rect Bounds, WorkingArea;
            public uint Flags;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowW")] public static extern nint FindWindow(string name, string? title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")] public static extern nint FindWindowEx(nint parent, nint after, string name, string? title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")] public static extern int GetClassName(nint window, StringBuilder name, int length);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint window);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(nint window, out Rect rect);
        [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
        [DllImport("user32.dll")] public static extern nint MonitorFromWindow(nint window, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] public static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern nint GetWindowLongPtr(nint window, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern nint SetWindowLongPtr(nint window, int index, nint value);
        [DllImport("user32.dll")] public static extern nint SetWinEventHook(uint first, uint last, nint module, EventHandler handler, uint process, uint thread, uint flags);
    }
}
