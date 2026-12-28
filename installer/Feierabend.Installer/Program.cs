using InstallKit;

// One definition for every system. Windows gets the MSI, Linux gets .deb, .rpm, AppImage and Flatpak.
// The times are in each user's own folder, so neither an update nor uninstalling touches them.
return InstallerHost.Run(args, plan =>
    plan.App(AppBuilder.Create("Feierabend")
        .WithPublisher("lucavoit", "57569295+lucavoit@users.noreply.github.com")
        .WithDescription("Tracks your work time and tells you when it is Feierabend.")
        .WithAppId("io.github.lucavoit.Feierabend") // never change this: Flatpak would see another app
        .WithMainExecutable("Feierabend")
        .WithIcon("icon.png")
        .Content(c => c.Payload("Feierabend"))
        .Windows(w => w
            .WithUpgradeCode("d2c7b0e4-51f9-4a86-b3de-7e08a94c16f5") // never change this
            // Windows would look for programs that hold the exe and end them itself. RunningApp has closed it by then.
            // In CI the test machine stopped in some of the updates while Windows did that.
            .Settings(s => s.Property("MSIRESTARTMANAGERCONTROL", "Disable"))
            .Appearance(a => a.Modern().AccentColor("#F0603F"))
            .Lifecycle(l => l
                // It keeps running in the tray and holds its exe. Every change is saved at once, so ending it is safe.
                .OnLoad(RunningApp.Close)
                .CloseApplication("Feierabend.exe", true, 3)
                // As the user who installs it, not as administrator.
                .RunAfterInstall("Feierabend.exe", "--installed", c => { c.Elevated = false; c.CheckExitCode = false; })
                .RunBeforeUninstall("Feierabend.exe", "--uninstall", c => { c.Elevated = false; c.CheckExitCode = false; })))
        .Linux(l => l
            .WithCategory("Office")
            // The sandbox of a Flatpak allows nothing but a window. Toggl and Dockhand need the network
            // (Dockhand is on this computer), and the tray icon is shown by the desktop over D-Bus.
            .WithFlatpakPermission("--share=network")
            .WithFlatpakPermission("--talk-name=org.kde.StatusNotifierWatcher")
            // Starting with the desktop is an entry in ~/.config/autostart, which is outside the sandbox.
            .WithFlatpakPermission("--filesystem=xdg-config/autostart:create")
            // Without a name of its own on D-Bus the tray icon never shows up. Avalonia builds the name from the process
            // number, which is always 2 in the sandbox, and counts up when a name is refused.
            .WithFlatpakPermission("--own-name=org.kde.StatusNotifierItem-2-0")
            .WithFlatpakPermission("--own-name=org.kde.StatusNotifierItem-2-1"))));
