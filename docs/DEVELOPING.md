# Build it yourself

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

The code in `otter-kit` is shared with Dockhand and is a copy: change it in its own repository, never here. The *What's new*
list of a version comes from the *Release note* part of the pull requests in it: one sentence in English and a line
`Deutsch: …`.
