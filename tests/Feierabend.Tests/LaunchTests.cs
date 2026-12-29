namespace Feierabend.Tests;

public sealed class LaunchTests
{
    [Fact]
    public void The_autostart_entry_is_in_the_home_folder_and_starts_the_tray()
    {
        Assert.Equal(Path.Combine("/h", ".config", "autostart", "feierabend.desktop"), Autostart.Linux.EntryPath("/h"));
        Assert.EndsWith(" --tray", Launch.TrayCommand());
        Assert.Contains($"Name=Feierabend\nExec={Launch.TrayCommand()}\nIcon=io.github.madebyotters.Feierabend\n", Autostart.Linux.Entry());
    }
}
