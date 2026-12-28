using System.Runtime.InteropServices;
using Avalonia.Controls;
using Tmds.DBus.Protocol;

namespace Feierabend;

/// <summary>Tells when the screen is locked and unlocked. Nothing else about what happens on the computer.</summary>
internal sealed class ScreenLock(Action<bool> locked, Func<Task<DBusConnection?>>? connect = null) : IDisposable
{
    /// <summary>GNOME has the first name, KDE and others the second. Some have both, and then the same news comes twice.</summary>
    internal static readonly string[] Names = ["org.gnome.ScreenSaver", "org.freedesktop.ScreenSaver"];
    private const uint SessionChange = 0x02B1;
    private const int Logoff = 6, Lock = 7, Unlock = 8;
    private readonly List<IDisposable> _watches = [];
    private DBusConnection? _bus;
    private Window? _window; // Windows sends its messages to a window. This one is never shown.
    private nint _handle;

    public async Task Start()
    {
        if (OperatingSystem.IsWindows())
        {
            _window = new();
            if (_window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND", Handle: var handle })
                return;
            Win32Properties.AddWndProcHookCallback(_window, OnMessage);
            if (WTSRegisterSessionNotification(handle, 0))
                _handle = handle;
            return;
        }
        if (!OperatingSystem.IsLinux())
            return;
        try
        {
            _bus = await (connect ?? LinuxTray.Session)().ConfigureAwait(false);
            foreach (var name in _bus is null ? [] : Names)
                _watches.Add(await _bus!.AddMatchAsync(new MatchRule { Type = MessageType.Signal, Interface = name, Member = "ActiveChanged" }, static (m, _) => m.GetBodyReader().ReadBool(),
                    (Notification<bool> n) => { if (n.HasValue) locked(n.Value); }, emitOnCapturedContext: false).ConfigureAwait(false));
        }
        catch (Exception e) when (e is DBusExceptionBase or InvalidOperationException)
        {
            // No desktop session, so nothing is ever locked.
        }
    }

    private nint OnMessage(nint window, uint message, nint what, nint session, ref bool handled)
    {
        if (message == SessionChange && (int)what is Logoff or Lock or Unlock)
            locked((int)what != Unlock);
        return 0;
    }

    public void Dispose()
    {
        if (_handle != 0)
            WTSUnRegisterSessionNotification(_handle);
        _watches.ForEach(w => w.Dispose());
        _bus?.Dispose();
    }

    [DllImport("wtsapi32.dll")] private static extern bool WTSRegisterSessionNotification(nint window, uint flags);
    [DllImport("wtsapi32.dll")] private static extern bool WTSUnRegisterSessionNotification(nint window);
}
