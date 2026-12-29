<h1 align="right">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/meadow-dark.svg">
    <img alt="Feierabend. Helpmut, a pixel otter with a cardigan, red scarf and slippers, sits on a meadow in front of a small village" src="docs/images/meadow-light.svg" width="100%">
  </picture>
  <br>
  <a href="https://github.com/otterwerk"><picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/otterwerk-line-dark.svg">
    <img alt="An Otterwerk app. Made by otters, with love." src="docs/brand/otterwerk-line-light.svg" height="42">
  </picture></a>
</h1>

A small work time tracker for Windows and Linux. *Feierabend* is the German word for the moment work is over
for the day.

**Helpmut**, Heli for short, is the otter who lives on the meadow of your day. His eyes follow your mouse, he has a coffee in
your break, and he celebrates with you when you reach your goal. His friend Dockmar lives in
[Dockhand](https://github.com/otterwerk/dockhand), which puts your everyday things on the keys of a stream deck or on your screen.
With both apps running the two visit each other: Dockmar brings your ride home, and Helpmut tells him when your day ends.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/today-dark.png">
  <img alt="The page of today: Feierabend at 16:20, Heli on the meadow, and the projects of the day" src="docs/images/today-light.png">
</picture>

## Install it

Get the newest version from the [releases](https://github.com/otterwerk/feierabend/releases): the `.msi` for Windows, or a
Flatpak, AppImage, `.deb` or `.rpm` for Linux. The Windows installer isn't signed, so Windows warns about it: click
*More info*, then *Run anyway*. [All steps](docs/INSTALL.md)

Three short questions set it up, and you can copy your projects and times from Toggl. Later, Feierabend tells you when there is
a newer version and can install it.

## What it does

**Clock in, pick a project, clock out.** The app shows when it is time for Feierabend, including the break you still have to
take. The running time is in the taskbar on Windows and next to the icon in GNOME. [Your day](docs/DAY.md)

**It helps when you forget.** Come back to the computer and it asks whether you had a break. No time changes by itself, and you
can draw everything in the week.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/question-dark.png">
  <img alt="The question after 30 minutes away" src="docs/images/question-light.png">
</picture>

**It keeps your balance.** Overtime and vacation days are on every page. The year shows which few vacation days give you a long
break. [Calendar, balance and days off](docs/CALENDAR.md)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/year-dark.png">
  <img alt="The year, with days off and good breaks" src="docs/images/year-light.png">
</picture>

**You can try out a week.** *What if* is a copy of your week to draw in: leave early on Friday and see where your balance ends up.
[Try out a week](docs/DAY.md#try-out-a-week)

**Your hours get to where they have to go.** As an Excel, CSV or JSON file, or into your own program, on the days you choose.
[Export](docs/EXPORT.md)

**It works from a stream deck.** With Dockhand you clock in from a key and see your ride home under your day.
[With Dockhand](docs/DOCKHAND.md)

It speaks English and German and has a light and a dark look. Everything stays on your own computer, and there is no account.

[Build it yourself](docs/DEVELOPING.md)
