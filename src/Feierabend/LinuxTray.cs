using System.Buffers.Binary;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;
using Tmds.DBus.Protocol;

namespace Feierabend;

/// <summary>One line of the tray menu. Without a text it is a separator.</summary>
internal sealed record TrayLine(string? Text = null, bool Enabled = false, Action? Click = null);

/// <summary>What the desktop shows. The app replaces the whole thing, so the bus can read it from its own thread.</summary>
internal sealed record TrayContent(bool AtWork, string Tooltip, string Label, IReadOnlyList<TrayLine> Menu);

/// <summary>
/// The tray icon on Linux, as a StatusNotifierItem with a dbusmenu. KDE shows it by itself, GNOME with its AppIndicator
/// extension. Avalonia has one too, but GNOME also shows a text next to the icon, and Avalonia has no way to set it.
/// </summary>
internal sealed class LinuxTray(Action activate, Func<Task<DBusConnection?>>? connect = null) : IDisposable
{
    private const string Watcher = "org.kde.StatusNotifierWatcher", Item = "org.kde.StatusNotifierItem", Menu = "com.canonical.dbusmenu", Properties = "org.freedesktop.DBus.Properties", Bus = "org.freedesktop.DBus";
    private const string ItemPath = "/StatusNotifierItem", MenuPath = "/MenuBar";

    private delegate void WriteBody(ref MessageWriter writer);

    private DBusConnection? _bus;
    private IDisposable? _watch;
    private uint _revision = 1;
    private volatile int _repeat; // how many more times to send the text
    private volatile TrayContent _shown = new(false, "Feierabend", "", []);

    /// <summary>Only GNOME shows a text next to the icon.</summary>
    public static bool ShowsText { get; internal set; } = OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP")?.Contains("GNOME", StringComparison.OrdinalIgnoreCase) == true;

    public async Task Start()
    {
        try
        {
            _bus = await (connect ?? Session)().ConfigureAwait(false);
            if (_bus is null)
                return;
            _bus.AddMethodHandler(new Handler(ItemPath, OnItem));
            _bus.AddMethodHandler(new Handler(MenuPath, OnMenu));
            // Also when the desktop's panel starts later, or again after a crash.
            _watch = await _bus.AddMatchAsync(new MatchRule { Type = MessageType.Signal, Sender = Bus, Interface = Bus, Member = "NameOwnerChanged", Arg0 = Watcher },
                static (m, _) =>
                {
                    var reader = m.GetBodyReader();
                    reader.ReadString();
                    reader.ReadString();
                    return reader.ReadString().Length > 0;
                },
                (Notification<bool> n) =>
                {
                    if (n.HasValue && n.Value)
                        _ = Register();
                }, emitOnCapturedContext: false).ConfigureAwait(false);
            await Register().ConfigureAwait(false);
        }
        catch (Exception e) when (e is DBusExceptionBase or InvalidOperationException)
        {
            // No desktop session, so no icon.
        }
    }

    internal static async Task<DBusConnection?> Session()
    {
        if (DBusAddress.Session is not { Length: > 0 } address)
            return null;
        var bus = new DBusConnection(address);
        await bus.ConnectAsync().ConfigureAwait(false);
        return bus;
    }

    private async Task Register()
    {
        try
        {
            await _bus!.CallMethodAsync(Message()).ConfigureAwait(false);
            _repeat = 6;
        }
        catch (Exception e) when (e is DBusExceptionBase or InvalidOperationException)
        {
            // This desktop shows no tray icons at the moment.
        }

        MessageBuffer Message()
        {
            using var writer = _bus!.GetMessageWriter();
            writer.WriteMethodCallHeader(Watcher, "/StatusNotifierWatcher", Watcher, "RegisterStatusNotifierItem", "s", MessageFlags.None);
            writer.WriteString(ItemPath);
            return writer.CreateMessage();
        }
    }

    /// <summary>Once a second. Tells the desktop only what is different, because it reads each of these again.</summary>
    public void Show(TrayContent now)
    {
        var before = _shown;
        _shown = now;
        if (_bus is not { } bus)
            return;
        try
        {
            if (now.AtWork != before.AtWork)
                Signal(bus, ItemPath, Item, "NewIcon");
            if (now.Tooltip != before.Tooltip)
                Signal(bus, ItemPath, Item, "NewToolTip");
            // GNOME can miss the text while it sets up the icon, also after unlocking the screen, and then ignores the same text.
            // So for a moment every other one has a space at the end. The last one has none.
            if (now.Label != before.Label || _repeat > 0)
            {
                _repeat = Math.Max(0, _repeat - 1);
                var text = _repeat % 2 == 1 && now.Label.Length > 0 ? now.Label + " " : now.Label;
                Signal(bus, ItemPath, Item, "XAyatanaNewLabel", "ss", (ref MessageWriter w) => { w.WriteString(text); w.WriteString(""); });
            }
            if (!now.Menu.Select(l => (l.Text, l.Enabled)).SequenceEqual(before.Menu.Select(l => (l.Text, l.Enabled))))
                Signal(bus, MenuPath, Menu, "LayoutUpdated", "ui", (ref MessageWriter w) => { w.WriteUInt32(Interlocked.Increment(ref _revision)); w.WriteInt32(0); });
        }
        catch (Exception e) when (e is DBusExceptionBase or InvalidOperationException)
        {
            // signed out
        }
    }

    public void Dispose()
    {
        _watch?.Dispose();
        _bus?.Dispose(); // the desktop removes the icon with the connection
    }

    private static void Signal(DBusConnection bus, string path, string on, string name, string? signature = null, WriteBody? body = null)
    {
        var writer = bus.GetMessageWriter();
        try
        {
            writer.WriteSignalHeader(null, path, on, name, signature);
            body?.Invoke(ref writer);
            bus.TrySendMessage(writer.CreateMessage());
        }
        finally
        {
            writer.Dispose();
        }
    }

    private static void Reply(MethodContext context, string? signature = null, WriteBody? body = null)
    {
        if (context.NoReplyExpected)
            return;
        var writer = context.CreateReplyWriter(signature);
        try
        {
            body?.Invoke(ref writer);
            context.Reply(writer.CreateMessage());
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>Get and GetAll, for the icon and for its menu.</summary>
    private static void ReplyProperties(MethodContext context, Dictionary<string, VariantValue> all)
    {
        if (context.Request.MemberAsString == "GetAll")
        {
            Reply(context, "a{sv}", (ref MessageWriter w) => w.WriteDictionary(all));
            return;
        }
        var reader = context.Request.GetBodyReader();
        reader.ReadString();
        if (all.TryGetValue(reader.ReadString(), out var value))
            Reply(context, "v", (ref MessageWriter w) => w.WriteVariant(value));
        else
            context.ReplyError("org.freedesktop.DBus.Error.UnknownProperty", "No such property");
    }

    // The icon

    private void OnItem(MethodContext context)
    {
        switch (context.Request.InterfaceAsString, context.Request.MemberAsString)
        {
            case (Properties, "Get" or "GetAll"):
                ReplyProperties(context, Describe(_shown));
                break;
            case (Item, "Activate" or "SecondaryActivate"): // in GNOME a double click and a middle click
                Dispatcher.UIThread.Post(activate);
                Reply(context);
                break;
            case (Item, "ContextMenu" or "Scroll" or "ProvideXdgActivationToken"):
                Reply(context);
                break;
        }
    }

    private static Dictionary<string, VariantValue> Describe(TrayContent shown) => new()
    {
        ["Category"] = "ApplicationStatus",
        ["Id"] = "feierabend",
        ["Title"] = "Feierabend",
        ["Status"] = "Active",
        ["WindowId"] = 0,
        ["IconName"] = "",
        ["IconPixmap"] = (shown.AtWork ? IconOn : IconOff).Value,
        ["OverlayIconName"] = "",
        ["AttentionIconName"] = "",
        ["ToolTip"] = VariantValue.Struct("", Pixmaps([]), shown.Tooltip.Split('\n')[0], string.Join('\n', shown.Tooltip.Split('\n').Skip(1))),
        ["ItemIsMenu"] = false,
        ["Menu"] = new ObjectPath(MenuPath),
        ["XAyatanaLabel"] = shown.Label,
        ["XAyatanaLabelGuide"] = "",
    };

    private static readonly Lazy<VariantValue> IconOn = new(() => Icon("tray-on")), IconOff = new(() => Icon("tray-off"));

    private static VariantValue Icon(string name)
    {
        using var stream = AssetLoader.Open(new($"avares://Feierabend/Assets/{name}.png"));
        using var picture = SKBitmap.Decode(stream);
        return Pixmaps([.. new[] { 22, 32, 48, 64 }.Select(size => Pixmap(picture, size))]);
    }

    /// <summary>a(iiay): width, height, and the pixels as big-endian ARGB.</summary>
    private static VariantValue Pixmaps(IReadOnlyList<(int Size, byte[] Pixels)> pictures)
    {
        var array = new Array<Struct<int, int, Array<byte>>>();
        foreach (var (size, pixels) in pictures)
            array.Add(Struct.Create(size, size, new Array<byte>(pixels)));
        return array.AsVariantValue();
    }

    private static (int, byte[]) Pixmap(SKBitmap picture, int size)
    {
        using var small = picture.Resize(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Unpremul), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var bytes = small.Bytes;
        for (var i = 0; i < bytes.Length; i += 4)
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(i), BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i)));
        return (size, bytes);
    }

    // Its menu. The root has the number 0, the lines count from 1.

    private void OnMenu(MethodContext context)
    {
        var lines = _shown.Menu;
        var reader = context.Request.GetBodyReader();
        switch (context.Request.InterfaceAsString, context.Request.MemberAsString)
        {
            case (Menu, "GetLayout"):
                var parent = reader.ReadInt32();
                var depth = reader.ReadInt32();
                if (parent < 0 || parent > lines.Count)
                {
                    context.ReplyError("org.freedesktop.DBus.Error.InvalidArgs", "No such entry");
                    break;
                }
                VariantValue[] children = parent != 0 || depth == 0 ? [] : [.. lines.Select((_, i) => VariantValue.Struct(i + 1, new Dict<string, VariantValue>(Describe(lines, i + 1)).AsVariantValue(), VariantValue.ArrayOfVariant(Array.Empty<VariantValue>())))];
                Reply(context, "u(ia{sv}av)", (ref MessageWriter w) =>
                {
                    w.WriteUInt32(Volatile.Read(ref _revision));
                    w.WriteStructureStart();
                    w.WriteInt32(parent);
                    w.WriteDictionary(Describe(lines, parent));
                    w.WriteArray(children);
                });
                break;
            case (Menu, "GetGroupProperties"):
                var ids = reader.ReadArrayOfInt32();
                Reply(context, "a(ia{sv})", (ref MessageWriter w) =>
                {
                    var array = w.WriteArrayStart(DBusType.Struct);
                    foreach (var id in Enumerable.Range(0, lines.Count + 1).Where(id => ids.Length == 0 || ids.Contains(id)))
                    {
                        w.WriteStructureStart();
                        w.WriteInt32(id);
                        w.WriteDictionary(Describe(lines, id));
                    }
                    w.WriteArrayEnd(array);
                });
                break;
            case (Menu, "GetProperty"):
                var of = reader.ReadInt32();
                if (of >= 0 && of <= lines.Count && Describe(lines, of).TryGetValue(reader.ReadString(), out var fact))
                    Reply(context, "v", (ref MessageWriter w) => w.WriteVariant(fact));
                else
                    context.ReplyError("org.freedesktop.DBus.Error.InvalidArgs", "No such property");
                break;
            case (Menu, "Event"):
                Click(lines, reader.ReadInt32(), reader.ReadString());
                Reply(context);
                break;
            case (Menu, "EventGroup"):
                var end = reader.ReadArrayStart(DBusType.Struct);
                while (reader.HasNext(end))
                {
                    reader.AlignStruct();
                    Click(lines, reader.ReadInt32(), reader.ReadString());
                    reader.ReadVariantValue();
                    reader.ReadUInt32();
                }
                Reply(context, "ai", (ref MessageWriter w) => w.WriteArray(Array.Empty<int>()));
                break;
            case (Menu, "AboutToShow"):
                Reply(context, "b", (ref MessageWriter w) => w.WriteBool(false)); // LayoutUpdated has told of every change
                break;
            case (Menu, "AboutToShowGroup"):
                Reply(context, "aiai", (ref MessageWriter w) => { w.WriteArray(Array.Empty<int>()); w.WriteArray(Array.Empty<int>()); });
                break;
            case (Properties, "Get" or "GetAll"):
                ReplyProperties(context, new() { ["Version"] = 3u, ["TextDirection"] = "ltr", ["Status"] = "normal", ["IconThemePath"] = VariantValue.Array(Array.Empty<string>()) });
                break;
        }
    }

    private static void Click(IReadOnlyList<TrayLine> lines, int id, string what)
    {
        if (what == "clicked" && id > 0 && id <= lines.Count && lines[id - 1].Click is { } click)
            Dispatcher.UIThread.Post(click);
    }

    private static Dictionary<string, VariantValue> Describe(IReadOnlyList<TrayLine> lines, int id)
    {
        if (id == 0)
            return new() { ["children-display"] = "submenu" };
        return lines[id - 1] is { Text: { } text } line
            ? new() { ["label"] = text.Replace("_", "__"), ["enabled"] = line.Enabled } // one _ alone marks the letter for the keyboard
            : new() { ["type"] = "separator" };
    }

    private sealed class Handler(string path, Action<MethodContext> handle) : IPathMethodHandler
    {
        public string Path => path;
        public bool HandlesChildPaths => false;

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            handle(context); // what isn't answered here gets "unknown method" from the library
            return default;
        }
    }
}
