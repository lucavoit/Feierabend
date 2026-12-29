# Install Feierabend

## Windows

Download `Feierabend-…-x64.msi` from the [releases](https://github.com/madebyotters/feierabend/releases) and
open it. Windows warns about it because the installer isn't signed: click *More info*, then *Run anyway*.

## Linux

The release has four files, pick one:

- `feierabend-…-x86_64.flatpak` (for Bazzite and other systems where you don't install packages): `flatpak install --user ./feierabend-…-x86_64.flatpak`
- `feierabend-…-x86_64.AppImage`: make it executable and run it, no install.
- `feierabend_…_amd64.deb` for Debian and Ubuntu, `feierabend-…x86_64.rpm` for Fedora and openSUSE.

The tray icon needs a desktop that shows them (KDE does; GNOME needs the AppIndicator extension).
Feierabend can start when you sign in; the switch is under **Settings, App**.

## New versions

When there is a newer version, a line at the bottom left says so. One click gets it, and Feierabend opens again
with a short list of what is new. As a Flatpak you copy one command instead, which installs it and starts
Feierabend again. A .deb or .rpm opens in your system's software app. You can also install the newer version on top yourself. Your times stay as they are, also
when you uninstall. To know about new versions, Feierabend asks GitHub once a day; the settings can turn that off.

If you download a newer Flatpak yourself, install it in a terminal with `flatpak install --user ./feierabend-…-x86_64.flatpak`.
Opening the file in Bazaar, the store on Bazzite, only says that Feierabend is already installed. If you installed it
with the store the first time, use `--system` instead of `--user`.

## The first start

Three short questions set Feierabend up:

1. **How much do you work?** Your workdays, your standard hours, and your own goal for each day if you
   want to leave earlier or later than that.
2. **Where do you stand today?** Your hour balance and the vacation days you have left.
3. **What do you work on?** Your projects and their cost centres, typed in or copied from Toggl.

Nothing is saved until the end. If you close the window, it goes on at the same step when you open it again, until
you quit Feierabend. You can skip it, change every answer in the settings, and go through it
again under **Settings, App**.

## Coming from Toggl

**Settings, App, Import from Toggl** copies your projects and entries. Days that already have times in
Feierabend are left alone.

## Your data

Your times, projects and settings are stored on your computer, with a backup copy per day. There is no account.

If the data can't be read, a window says why when Feierabend starts, and offers the newest backup that works. The
damaged file is kept beside it, with `.damaged` at the end of its name. If a backup can't be written, say on a full
disk, Feierabend says so and tries again an hour later.
