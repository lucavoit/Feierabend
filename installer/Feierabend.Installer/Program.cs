using InstallKit;

// Installs the single Feierabend.exe for all users, with a Start menu entry. The times are in each
// user's own folder, so neither an update nor uninstalling touches them.
return InstallerHost.Run(args, plan =>
{
    plan.Msi(MsiBuilder.Create("Feierabend")
        .WithManufacturer("lucavoit")
        .WithUpgradeCode("d2c7b0e4-51f9-4a86-b3de-7e08a94c16f5") // never change this
        .WithMainExecutable("Feierabend.exe")
        .Content(c => c.Payload("Feierabend"))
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
            .RunBeforeUninstall("Feierabend.exe", "--uninstall", c => { c.Elevated = false; c.CheckExitCode = false; })));
});
