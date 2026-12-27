<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/feierabend-logo-dark.svg">
    <img alt="Feierabend" src="docs/brand/feierabend-logo-light.svg" height="72">
  </picture>
</p>

# Feierabend

A small work time tracker for Windows. *Feierabend* is the German word for the moment work is over
for the day.

> **Status: first test version.** Tracking works. The hour balance is still being built, and
> there is no installer yet.

## How to use it

Feierabend shows the running time in the taskbar, next to the clock. Click it to open the small timer,
or right-click the tray icon for the menu. The settings say what the taskbar shows.

1. **Clock in** when you start, and **clock out** when you leave.
2. **Take a break** with one click. The project you were working on continues afterwards.
3. **Pick a project** while you work. Time without a project counts as *General*.
4. **Set your goals** in the settings, one per weekday if you like. The app then shows when it is time
   for Feierabend, including the break you still have to take.

Forgot something? Open the week and draw it in: drag on a free spot to add time, drag a block to move
it, drag its edge to change its length, and click it to edit it. `Ctrl+Z` takes back the last change.

The pin in the small timer keeps it open on top of other windows.

## Get your hours out

The export page shows your finished days per cost centre. Save them for Excel or as JSON, and mark
them as sent. If you change a day afterwards, the page tells you.

Other programs on your computer can read the same days directly: see [docs/EXPORT.md](docs/EXPORT.md).

## Coming from Toggl

**Settings, Import from Toggl** copies your projects and entries. Days that already have times in
Feierabend are left alone.

## Your data

Everything is stored on your own computer, with a backup copy per day. There is no account.

## Build it yourself

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet run --project src/Feierabend
dotnet test --solution Feierabend.slnx
```

It is written in C# with [Avalonia](https://avaloniaui.net) and keeps its data in SQLite. The fonts
Figtree and Sora are included under the SIL Open Font License.
