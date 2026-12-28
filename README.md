<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/meadow-dark.svg">
  <img alt="Feierabend. Helpmut, a pixel otter with a red scarf, sits on a meadow in front of a small village" src="docs/images/meadow-light.svg" width="100%">
</picture>

# Feierabend

A small work time tracker for Windows and Linux. *Feierabend* is the German word for the moment work is over
for the day.

**Helpmut**, Heli for short, is the otter who [lives on the meadow of your day](#heli). He also visits
[Dockhand](https://github.com/lucavoit/dockhand), which runs a stream deck without the maker's software. With both
running, you can [clock in from a key](#control-it-from-a-deck) and see your ride home under your day.

## Install it

Download `Feierabend-…-x64.msi` from the [releases](https://github.com/lucavoit/feierabend/releases) and
open it. Windows warns about it because the installer isn't signed: click *More info*, then *Run anyway*.

When there is a newer version, a line at the bottom left says so. One click gets it, and Feierabend opens again
with a short list of what is new. As a Flatpak you copy one command instead, and a .deb or .rpm opens in your
system's software app. You can also install the newer version on top yourself. Your times stay as they are, also
when you uninstall. To know about new versions, Feierabend asks GitHub once a day; the settings can turn that off.

On Linux the release has four files, pick one:

- `feierabend-…-x86_64.flatpak` (for Bazzite and other systems where you don't install packages): `flatpak install --user ./feierabend-…-x86_64.flatpak`
- `feierabend-…-x86_64.AppImage`: make it executable and run it, no install.
- `feierabend_…_amd64.deb` for Debian and Ubuntu, `feierabend-…x86_64.rpm` for Fedora and openSUSE.

The tray icon needs a desktop that shows them (KDE does; GNOME needs the AppIndicator extension).
Starting with the computer is only built for Windows so far.

## The first start

Three short questions set Feierabend up:

1. **How much do you work?** Your workdays, your standard hours, and your own goal for each day if you
   want to leave earlier or later than that.
2. **Where do you stand today?** Your hour balance and the vacation days you have left.
3. **What do you work on?** Your projects and their cost centres, typed in or copied from Toggl.

Nothing is saved until the end. You can skip it, change every answer in the settings, and go through it
again under **Settings, App**.

## How to use it

On Windows, Feierabend shows the running time in the taskbar, next to the clock. Click it to open the
small timer, or right-click the tray icon for the menu. On Linux, click the tray icon for the
small timer (in GNOME, double-click or middle-click it), or choose **Show mini timer** in its menu.
GNOME also shows the running time next to the icon.
In the settings you choose how much space both take up, or switch them off.

1. **Clock in** when you start, and **clock out** when you leave.
2. **Take a break** with one click. The project you were working on continues afterwards.
3. **Pick a project** while you work. Time without a project counts as *General*.
4. **Set your goals** in the settings, one per weekday if you like. The app then shows when it is time
   for Feierabend, including the break you still have to take.

When you clock out, a small sunset shows what you worked and what it did to your balance. It appears next
to the taskbar, also when you clock out from the tray or a deck. Reaching your goal, getting your balance
back into the plus, the first clock-in and a finished break get a short note. You can make all of it
calmer, livelier or switch it off.

Forgot something? Open the week and draw it in: drag on a free spot to add time, drag a block to move
it, drag its edge to change its length, and click it to edit it. Point at a
block to see its times. A day that lacks a break says so next to its hours. `Ctrl+Z` takes back the last change.

The pin in the small timer keeps it open on top of other windows.

## When you come back

Feierabend notices when the screen is locked and asks about what you may have forgotten. It asks in the
corner of the screen, each answer says when your Feierabend would be, and no time changes by itself.

| When | The question |
| --- | --- |
| You were away for 10 minutes or more while a project was running | Was it a break, or were you still working? |
| Your break still runs when you are back | Is your break over? |
| You have been at the computer for a while on a workday without clocking in | Clock in from when you started? |
| You didn't clock out on an earlier day | Did you leave when the screen was locked for the last time? |

*Later* leaves the time away open on the page of today until you answer it. All of this can be changed or
switched off under **Settings, Reminders**. Feierabend keeps the time you left and the first time you were
there today, only on your computer. It doesn't see what you do or which apps you use.

## Balance and days off

Your hour balance and your free vacation days are visible on every page, and the balance moves while
you work. The numbers you start with are asked for at the first start and can be changed in the settings:
the day counting starts, your balance and the vacation days you had left. Your standard hours decide the balance, your own goals decide when it
is time for Feierabend.

The calendar page has three views: *Week*, *Month* and *Year*. In the month, click a day to mark it as vacation, sick or time off,
or add several days at once. When overtime is paid out, use *Correct balance*.

Switch to *Year* to plan your vacation. Each day is a dot, and the list next to it has the breaks that a
holiday makes longer, such as four days off for one vacation day. Click one to plan it, or drag across days
yourself. Dragging across planned vacation removes it again.

## Settings

Most rules can be changed in the settings:

- **Work hours:** your workdays, the standard hours and your own goal for each of them, the break you need,
  when you usually start, and the day counting starts.
- **Days off:** vacation days per year, the month they are added in, and which holidays are free. The 13
  public holidays of Austria are ticked at first. Choose your state to see its own day, and tick it if
  your employer gives it, just like Karfreitag, Heiliger Abend or Silvester. Holidays and states keep their
  German names in both languages.
- **Reminders:** the break that is due, what to ask when you come back, and how lively the small rewards are.
- **Display:** English or German, light or dark, the timers, the hours a day shows and what drawing snaps to.
- **App:** starting with Windows, your deck, the import from Toggl and where your data is.

The holidays come with the app, and those around Easter are calculated. Nothing is looked up online.

## Try out a week

*What if* is a copy of your week that you can draw in, also on days that are still to come. Next to it
you see how much work is left this week and this month, and where your balance would end up. The break
you need on a long day is added for you. Your real times stay as they are, and the copy is gone when
you close the app.

## Control it from a deck

With [Dockhand](https://github.com/lucavoit/dockhand) you can use Feierabend from a stream deck. Turn on
*Control Feierabend from my deck* under **Settings, App** and choose *Yes* when Dockhand asks.
Then drag the keys from *Feierabend* in Dockhand's editor onto your deck:

| Key | Shows | Press |
| --- | --- | --- |
| Clock in or out | What a press does next | Clocks in or out |
| Break | Minutes of the running break | Starts or ends the break |
| Project | Today's time on the project you chose | Starts the project, or goes back to *General* |
| Today | When Feierabend is, hours worked or hours to go | Opens Feierabend |
| Balance | Your hour balance, live | Opens Feierabend |
| Vacation | Vacation days you have left | Opens Feierabend |

Your projects are also there as a menu that you can put on a knob. A press starts Feierabend when it
isn't running. Switching the setting off removes the keys' connection again.

While both apps run, they also share a few things. The three switches for it are under **Settings, App,
Together with Dockhand**, and the same three are in Dockhand:

- **When your workday ends:** Dockhand's *Way home* and *Right now* keys plan with it.
- **Your ride home:** the train or bus that fits the end of your day is shown under it.
- **Heli walks between them:** see below. When it is off, each app has its own Heli.

While Dockhand isn't running, the switches are grey and nothing is shared.

## Heli

Helpmut, Heli for short, is an otter who lives on the meadow of your day. He says hello at the first start.
His eyes follow your mouse, he naps when the day is over and he has a coffee in your break. When you clock out he is
in the small reward: he jumps when you reached your goal, stretches after a long day and waves after a short one. After a
full week his whole tribe comes along. He cheers when you reach your goal at work, dresses for your days off and tells
you what comes next on a page that is still empty. He never needs anything from you, and he is drawn only while you can see him. To send him away, untick him under **Settings, App**.

## Get your hours out

On the export page you add a connector for every place your hours go. It has a name and a format: *API* for
your own program, *Excel/CSV* or *JSON* for a file. Two short questions set it up: on which days you export,
and a few details. You can have as many as you like, also with the same format. Each has its own days and
remembers what it was given.

- **Days:** every week, every second week, the first or last workday of the month, a fixed day of the
  month or every workday, also combined. When such a day is a holiday or a day off, it moves to the
  workday before or after, or is skipped.
- **Before you send:** the page shows what is missing, such as a clock-out, a break or a cost centre,
  and you can fix it right there. A day you change later shows up again.
- **Reminders:** a small sun next to *Export* says that something is due. When you clock out on an export
  day, the page opens by itself. You can switch that off under **Settings, Reminders**.

*Just export once* saves any week or month without setting anything up.

Everything stays on your computer. [docs/EXPORT.md](docs/EXPORT.md) explains the connectors in depth, with a
complete example in C#.

## Coming from Toggl

**Settings, App, Import from Toggl** copies your projects and entries. Days that already have times in
Feierabend are left alone.

## Your data

Everything is stored on your own computer, with a backup copy per day. There is no account.

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet run --project src/Feierabend
dotnet test --solution Feierabend.slnx
```

The installers are made with [InstallKit](https://github.com/lucavoit/InstallKit) 2.0, once on each system:

```
dotnet tool restore
dotnet build installer/Feierabend.Installer -c Release -p:Version=0.1.0 -p:InstallKitBuildOnBuild=true
```

On Windows that gives the `.msi`. On Linux it gives a `.deb`, an `.rpm`, an AppImage and a Flatpak
(the Flatpak also needs `flatpak` and `flatpak-builder` with the freedesktop 26.08 runtime and SDK).

It is written in C# with [Avalonia](https://avaloniaui.net) and keeps its data in SQLite. The font
Figtree is included under the SIL Open Font License.
