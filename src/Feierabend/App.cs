using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Feierabend.Core;
using static Feierabend.Core.Texts;
using Feierabend.Core.Dockhand;

namespace Feierabend;

/// <summary>Lives in the tray. The window and the mini timer come and go.</summary>
internal sealed class App : Application
{
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly OtterKit.App.ClockSignal _atWork = new();
    private Store _store = null!;
    private Tracker _tracker = null!;
    private Exporter _exporter = null!;
    private ApiServer _api = null!;
    private DeckLink _deck = null!;
    private MiniTimer _mini = null!;
    private TaskbarTimer _taskbar = null!;
    private Presence _presence = null!;
    private ScreenLock _lock = null!;
    private QuestionPopup? _question;
    private Question? _waiting; // until nothing covers the whole screen
    private Rewards _rewards = null!;
    private RewardPopup? _reward;
    private MainWindow? _window;
    private TrayIcon? _tray; // Windows
    private LinuxTray? _linuxTray;
    private PosixSignalRegistration? _signedOut;
    private NativeMenu _menu = null!;
    private readonly Dictionary<NativeMenuItemBase, Action> _clicks = [];
    private WindowIcon _iconOn = null!, _iconOff = null!;
    private Updates _updates = null!;
    private NativeMenuItem _newVersion = null!;
    private readonly CancellationTokenSource _ends = new();
    private NativeMenuItem _clock = null!, _break = null!, _open = null!, _quit = null!, _showMini = null!;
    private int _minute = -1;
    private DateOnly _reminded, _backedUp;
    private DateTime _backupAgain;
    private bool _tellBackup;
    private RescueWindow? _rescue;
    /// <summary>Why there is no backup of today, or null. The settings show it.</summary>
    internal static string? BackupProblem { get; private set; }
    private Status _status;

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Look.Apply(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Start(desktop);
            _ = Program.ListenForSecondStart(ShowWindow, () => desktop.Shutdown());
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Opens the data. If that fails, a window says why and what to do, and this returns false.</summary>
    private bool Open(IClassicDesktopStyleApplicationLifetime desktop, string database)
    {
        Store? store = null;
        try
        {
            store = new(database);
            store.Check();
            (_tracker, _store) = (new(store, Program.Clock), store);
            return true;
        }
        catch (Exception e)
        {
            store?.Dispose();
            Program.Log(e);
            var old = _rescue;
            var rescue = _rescue = new(e, database, () => Start(desktop)) { Icon = new(AssetLoader.Open(new("avares://Feierabend/Assets/tray-off.png"))) };
            rescue.Closed += (_, _) =>
            {
                if (_rescue != rescue)
                    return;
                _rescue = null;
                if (_tracker is null) // closed without a way on
                    desktop.Shutdown();
            };
            // After the framework is up, or its first window can't be shown yet.
            Dispatcher.UIThread.Post(() => { rescue.Show(); old?.Close(); });
            return false;
        }
    }

    private bool Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var database = Path.Combine(Program.DataFolder, "feierabend.db");
        var known = File.Exists(database);
        if (!Open(desktop, database))
            return false;
        _updates = new("otterwerk/feierabend", Program.Version, Program.DataFolder, known: known);
        _updates.Leave += () => Dispatcher.UIThread.Post(() => desktop.Shutdown());
        _updates.Changed += () => Dispatcher.UIThread.Post(Refresh);
        _exporter = new(_tracker, _store);
        _api = new(_tracker, _exporter, async work => await Dispatcher.UIThread.InvokeAsync(work));
        _api.Follow();
        _tracker.Changed += _ => _api.Follow();
        _deck = new(_tracker, _store, work => Dispatcher.UIThread.Post(work), ShowWindow, Launch.TrayCommand());
        _deck.Start();
        _mini = new(_tracker, ShowWindow);
        _taskbar = new(_tracker, OpenMini);
        _taskbar.AskedToClose += () => desktop.Shutdown();
        _iconOn = new(AssetLoader.Open(new("avares://Feierabend/Assets/tray-on.png")));
        _iconOff = new(AssetLoader.Open(new("avares://Feierabend/Assets/tray-off.png")));

        _clock = Item("", () => { if (_tracker.Status is Status.NotIn or Status.Done) _tracker.ClockIn(); else _tracker.ClockOut(); });
        _break = Item("", () => { if (_tracker.Status == Status.OnBreak) _tracker.EndBreak(); else _tracker.StartBreak(); });
        _menu = [_open = Item("", ShowWindow), _showMini = Item("", _mini.ShowTimer), new NativeMenuItemSeparator(), _clock, _break, new NativeMenuItemSeparator(), _quit = Item("", () => desktop.Shutdown()), new NativeMenuItemSeparator(), _newVersion = Item("", () => { ShowWindow(); Dispatcher.UIThread.Post(() => _window?.ShowUpdate(), DispatcherPriority.Background); }), new NativeMenuItem($"Feierabend {Program.Version.ToString(3)}") { IsEnabled = false }];
        if (OperatingSystem.IsLinux())
            _linuxTray = new(OpenMini);
        else
        {
            _tray = new() { Menu = _menu };
            _tray.Clicked += (_, _) => OpenMini();
            TrayIcon.SetIcons(this, [_tray]);
        }

        _status = _tracker.Status;
        _rewards = new(_tracker);
        _rewards.Earned += Celebrate;
        _tracker.Changed += _ => { if (_reward is { Reward.EndsDay: true } && _tracker.Status != Status.Done) _reward.Close(); }; // clocked in again, or taken back
        _tracker.Changed += _ => Refresh();
        _tracker.Changed += _ => OfferExport();
        _presence = new(_tracker, _store);
        _presence.Asked += q =>
        {
            if (_waiting is { } other)
                _presence.PutOff(other);
            _waiting = q;
            Dispatcher.UIThread.Post(ShowQuestion);
        };
        _lock = new(locked => Dispatcher.UIThread.Post(() => { if (locked) _presence.Leave(); else _presence.Return(); }));
        _tick.Tick += (_, _) => Tick();
        _tick.Start();
        Refresh();
        _presence.Return();
        _ = _lock.Start();
        _ = _linuxTray?.Start();
        _ = _updates.KeepLookingAsync(_ends.Token);
        // Linux ends apps with this signal when someone signs out. Then too the time is kept.
        if (OperatingSystem.IsLinux())
            _signedOut = PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal => { signal.Cancel = true; Dispatcher.UIThread.Post(() => desktop.Shutdown()); });
        desktop.Exit += (_, _) => { _signedOut?.Dispose(); _ends.Cancel(); _presence.Leave(); _lock.Dispose(); _atWork.Remove(); _linuxTray?.Dispose(); _deck.Dispose(); _api.Dispose(); _store.Dispose(); };
        // The installer starts only the tray icon, but whoever updated from the window gets it back.
        if (_updates.OpensWindow() || desktop.Args?.Contains(Program.TrayOnly) != true)
            ShowWindow();
        return true;
    }

    private void OpenMini()
    {
        if (_tracker.MiniOn)
            _mini.Toggle();
        else
            ShowWindow();
    }

    /// <summary>Shows a reward in the corner by the tray, also when the window is closed or minimized.</summary>
    private void Celebrate(Reward reward)
    {
        if (_question is not null) // it has the same place, and says what it did
            return;
        // The end of the day was asked for. Anything else must not turn up in a presentation.
        if (!reward.EndsDay && TaskbarTimer.FullScreenApp(_taskbar.Screens.Primary?.Bounds))
            return;
        _reward?.Close();
        _reward = RewardPopup.For(reward, _tracker, _deck);
        _reward.Closed += (popup, _) => { if (_reward == popup) _reward = null; };
        // After the click that led here is done. It could be in the mini timer, which has the same place.
        Dispatcher.UIThread.Post(() => { _mini.GiveWay(); _reward?.Show(); });
        if (_tracker.HeliOn && RewardPopup.Win(reward.Kind) is { } win)
        {
            var calm = _tracker.Preferences.Liveliness == Liveliness.Calm;
            _window?.Cheer(win, !calm);
            _deck.SetCheer(win, calm);
            DispatcherTimer.RunOnce(() => _deck.SetCheer(null), TimeSpan.FromMilliseconds(Moves.WinMs));
        }
        if (_tracker.Celebrating)
            DispatcherTimer.RunOnce(_deck.Refresh, Tracker.Celebration + TimeSpan.FromSeconds(.5));
    }

    private void ShowQuestion()
    {
        if (_waiting is not { } question || TaskbarTimer.FullScreenApp(_taskbar.Screens.Primary?.Bounds))
            return;
        _waiting = null;
        if (!_presence.Applies(question))
            return;
        _question?.Close();
        _reward?.Close();
        _question = new(_tracker, _presence, question);
        _question.Closed += (popup, _) => { if (_question == popup) _question = null; };
        _mini.GiveWay();
        _question.Show();
    }

    /// <summary>Right after clocking out on an export day, the days are complete and can be handed over.</summary>
    private void OfferExport()
    {
        var before = _status;
        _status = _tracker.Status;
        if (_status != Status.Done || before is not (Status.Working or Status.OnBreak) || !_tracker.RemindOfExport)
            return;
        // Later, because the export page clocks out itself before it hands over.
        Dispatcher.UIThread.Post(() =>
        {
            if (!_exporter.AnyDue || _window?.IsOn("Export") == true)
                return;
            ShowWindow();
            _window!.Go("Export");
        }, DispatcherPriority.Background);
    }

    private NativeMenuItem Item(string text, Action click)
    {
        var item = new NativeMenuItem(text);
        _clicks[item] = click;
        item.Click += (_, _) => click();
        return item;
    }

    private void ShowWindow()
    {
        if (_tracker is null) // its data can't be read
        {
            _rescue?.Activate();
            return;
        }
        if (_window is null)
        {
            _window = new(_tracker, _exporter, _api, _deck, _presence, _updates) { Icon = _iconOn };
            _window.Closed += (_, _) => _window = null;
        }
        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
            _window.WindowState = WindowState.Normal;
        _window.Activate();
        if (_tellBackup && BackupProblem is not null && !_tracker.NeedsSetup)
        {
            _tellBackup = false;
            _window.Tell(T("The backup of today didn’t work. Feierabend tries again in an hour.", "Die heutige Sicherung hat nicht geklappt. Feierabend versucht es in einer Stunde noch einmal."));
        }
    }

    /// <summary>Every second for the timers that are visible, everything else once a minute.</summary>
    private void Tick()
    {
        if (_mini.IsVisible)
            _mini.Tick();
        _taskbar.Tick();
        ShowLinuxTray(); // the minute of the running time is not the minute of the clock
        if (_minute == _tracker.Now)
            return;
        _window?.Tick();
        _deck.Refresh();
        _rewards.Tick();
        _presence.Tick();
        _question?.Tick();
        ShowQuestion();
        Refresh();
        if (_tracker.RemindOfBreak && _tracker.Status == Status.Working && _reminded != _tracker.Today && _tracker.LacksBreak(_tracker.Today))
        {
            _reminded = _tracker.Today;
            if (_tracker.MiniOn)
                _mini.ShowTimer();
            else
            {
                ShowWindow();
                _window!.Tell(Words.BreakNeeded(_tracker));
            }
        }
    }

    private void ShowLinuxTray() => _linuxTray?.Show(new(_tracker.Status is Status.Working or Status.OnBreak, Words.Tray(_tracker), LinuxTray.ShowsText && _tracker.TaskbarOn ? Words.Panel(_tracker) : "",
        [.. _menu.Items.Where(i => i is not NativeMenuItem { IsVisible: false }).Select(i => i is NativeMenuItem m and not NativeMenuItemSeparator ? new TrayLine(m.Header, m.IsEnabled, _clicks.GetValueOrDefault(i)) : new())]));

    private void Refresh()
    {
        _atWork.Write(_tracker.Signal(DateTimeOffset.Now));
        _minute = _tracker.Now;
        RequestedThemeVariant = _tracker.Preferences.Theme switch { Theme.Light => ThemeVariant.Light, Theme.Dark => ThemeVariant.Dark, _ => ThemeVariant.Default };
        var atWork = _tracker.Status is Status.Working or Status.OnBreak;
        if (_tray is not null)
            (_tray.Icon, _tray.ToolTipText) = (atWork ? _iconOn : _iconOff, Words.Tray(_tracker));
        _taskbar.Build();
        (_open.Header, _quit.Header) = (T("Open Feierabend", "Feierabend öffnen"), T("Quit", "Beenden"));
        // Some Linux desktops, such as GNOME, open this menu on a click and the mini timer only on a double click.
        (_showMini.Header, _showMini.IsVisible) = (T("Show mini timer", "Mini-Timer zeigen"), !TaskbarTimer.Available && _tracker.MiniOn);
        _clock.Header = atWork ? T("Clock out", "Ausstempeln") : T("Clock in", "Einstempeln");
        _break.Header = _tracker.Status == Status.OnBreak ? T("End break", "Pause beenden") : T("Take a break", "Pause machen");
        _break.IsEnabled = atWork;
        (_newVersion.Header, _newVersion.IsVisible) = (_updates.Line(T) ?? "", _updates.Line(T) is not null);
        ShowLinuxTray();
        Backup();
    }

    /// <summary>Once a day. A backup that fails must not stop the app, so it is tried again an hour later.</summary>
    private void Backup()
    {
        if (_backedUp == _tracker.Today || _tracker.Clock < _backupAgain)
            return;
        try
        {
            _store.Backup(Path.Combine(Program.DataFolder, "backups"), _tracker.Today);
            (_backedUp, BackupProblem) = (_tracker.Today, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            Program.Log(e);
            _tellBackup = BackupProblem is null;
            (_backupAgain, BackupProblem) = (_tracker.Clock.AddHours(1), e.Message);
        }
    }
}
