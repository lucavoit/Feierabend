using System.Diagnostics;
using Tmds.DBus.Protocol;

namespace Feierabend.Tests;

/// <summary>The tray icon on a D-Bus of its own, with this test in the place of the desktop.</summary>
public sealed class LinuxTrayTests : IDisposable
{
    private const string Watcher = "org.kde.StatusNotifierWatcher", Item = "org.kde.StatusNotifierItem", Menu = "com.canonical.dbusmenu";
    private readonly Process? _daemon;
    private readonly string _address = "";

    public LinuxTrayTests()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/dbus-daemon"))
            return;
        _daemon = Process.Start(new ProcessStartInfo("/usr/bin/dbus-daemon", ["--session", "--nofork", "--print-address=1"]) { RedirectStandardOutput = true })!;
        _address = _daemon.StandardOutput.ReadLine()!;
    }

    public void Dispose()
    {
        _daemon?.Kill();
        _daemon?.Dispose();
    }

    private async Task<DBusConnection?> Connect()
    {
        var bus = new DBusConnection(_address);
        await bus.ConnectAsync();
        return bus;
    }

    [Fact]
    public async Task The_desktop_gets_the_icon_the_text_and_the_menu()
    {
        Assert.SkipWhen(_daemon is null, "needs dbus-daemon");
        await WindowTests.Session.Dispatch(async () =>
        {
            int activated = 0, clicked = 0;
            using var tray = new LinuxTray(() => activated++, Connect);
            await tray.Start(); // before there is a panel
            var registered = new TaskCompletionSource<string>();
            using var panel = (await Connect())!;
            panel.AddMethodHandler(new Panel(registered));
            await panel.RequestNameAsync(Watcher);
            var icon = await registered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var label = new TaskCompletionSource<string>();
            using var _ = await panel.AddMatchAsync(new MatchRule { Type = MessageType.Signal, Interface = Item, Member = "XAyatanaNewLabel" }, static (m, _) => m.GetBodyReader().ReadString(),
                (Notification<string> n) => { if (n.HasValue) label.TrySetResult(n.Value); }, emitOnCapturedContext: false);
            var content = new TrayContent(true, "Webshop 1:15\nFeierabend at 16:20", "Webshop 1:15", [new("Open_it", true, () => clicked++), new(), new("Not now")]);
            tray.Show(content);
            Assert.Equal("Webshop 1:15", (await label.Task.WaitAsync(TimeSpan.FromSeconds(5))).TrimEnd());

            var facts = await panel.CallMethodAsync(Call(panel, icon, "/StatusNotifierItem", "org.freedesktop.DBus.Properties", "GetAll", "s", (ref MessageWriter w) => w.WriteString(Item)), static (m, _) => m.GetBodyReader().ReadDictionaryOfStringToVariantValue(), null);
            Assert.Equal("Webshop 1:15", facts["XAyatanaLabel"].GetString());
            Assert.Equal("Feierabend at 16:20", facts["ToolTip"].GetItem(3).GetString());
            Assert.Equal(22 * 22 * 4, facts["IconPixmap"].GetItem(0).GetItem(2).GetArray<byte>().Length);

            var lines = await panel.CallMethodAsync(Call(panel, icon, "/MenuBar", Menu, "GetLayout", "iias", (ref MessageWriter w) => { w.WriteInt32(0); w.WriteInt32(-1); w.WriteArray(Array.Empty<string>()); }), static (m, _) =>
            {
                var reader = m.GetBodyReader();
                reader.ReadUInt32();
                reader.AlignStruct();
                reader.ReadInt32();
                reader.ReadDictionaryOfStringToVariantValue();
                return reader.ReadArrayOfVariantValue();
            }, null);
            Assert.Equal(["Open__it", "", "Not now"], lines.Select(l => l.GetItem(1).GetDictionary<string, VariantValue>().TryGetValue("label", out var text) ? text.GetString() : ""));

            await panel.CallMethodAsync(Call(panel, icon, "/MenuBar", Menu, "Event", "isvu", (ref MessageWriter w) => { w.WriteInt32(1); w.WriteString("clicked"); w.WriteVariant(0); w.WriteUInt32(0); }));
            await panel.CallMethodAsync(Call(panel, icon, "/StatusNotifierItem", Item, "Activate", "ii", (ref MessageWriter w) => { w.WriteInt32(0); w.WriteInt32(0); }));
            for (var i = 0; i < 100 && (activated, clicked) != (1, 1); i++)
                await Task.Delay(20);
            Assert.Equal((1, 1), (activated, clicked));
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Locking_the_screen_is_noticed()
    {
        Assert.SkipWhen(_daemon is null, "needs dbus-daemon");
        var news = System.Threading.Channels.Channel.CreateUnbounded<bool>();
        using var screen = new ScreenLock(locked => news.Writer.TryWrite(locked), Connect);
        await screen.Start();
        using var desktop = (await Connect())!;
        foreach (var name in ScreenLock.Names)
        {
            await desktop.RequestNameAsync(name);
            foreach (var locked in new[] { true, false })
            {
                Assert.True(desktop.TrySendMessage(Changed(name, locked)));
                Assert.Equal(locked, await news.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
            }
        }

        MessageBuffer Changed(string on, bool locked)
        {
            using var writer = desktop.GetMessageWriter();
            writer.WriteSignalHeader(null, "/" + on.Replace('.', '/'), on, "ActiveChanged", "b");
            writer.WriteBool(locked);
            return writer.CreateMessage();
        }
    }

    private delegate void WriteBody(ref MessageWriter writer);

    private static MessageBuffer Call(DBusConnection bus, string to, string path, string on, string member, string signature, WriteBody body)
    {
        var writer = bus.GetMessageWriter();
        writer.WriteMethodCallHeader(to, path, on, member, signature, MessageFlags.None);
        body(ref writer);
        var message = writer.CreateMessage();
        writer.Dispose();
        return message;
    }

    private sealed class Panel(TaskCompletionSource<string> registered) : IPathMethodHandler
    {
        public string Path => "/StatusNotifierWatcher";
        public bool HandlesChildPaths => false;

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            registered.TrySetResult(context.Request.SenderAsString!);
            using var writer = context.CreateReplyWriter(null);
            context.Reply(writer.CreateMessage());
            return default;
        }
    }
}
