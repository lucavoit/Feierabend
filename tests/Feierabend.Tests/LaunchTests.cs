namespace Feierabend.Tests;

public sealed class LaunchTests
{
    private static Func<string, string?> Env(params (string, string)[] values) => name => values.FirstOrDefault(v => v.Item1 == name).Item2;

    [Fact]
    public void A_Flatpak_is_started_through_flatpak()
        => Assert.Equal("flatpak run io.github.lucavoit.Feierabend --tray", Launch.Command("--tray", Env(("FLATPAK_ID", "io.github.lucavoit.Feierabend"), ("APPIMAGE", "/x.AppImage")), "/app/bin/Feierabend"));

    [Fact]
    public void An_AppImage_is_started_through_its_own_file()
        => Assert.Equal("\"/home/me/Feierabend.AppImage\" --tray", Launch.Command("--tray", Env(("APPIMAGE", "/home/me/Feierabend.AppImage")), "/tmp/.mount_x/usr/bin/Feierabend"));

    [Fact]
    public void Anything_else_uses_the_process_path()
        => Assert.Equal("\"/usr/bin/feierabend\" --tray", Launch.Command("--tray", Env(), "/usr/bin/feierabend"));

    [Fact]
    public void The_autostart_entry_is_in_the_home_folder_and_starts_the_tray()
    {
        Assert.Equal(Path.Combine("/h", ".config", "autostart", "feierabend.desktop"), Autostart.EntryPath("/h"));
        var entry = Autostart.Entry("flatpak run a.b --tray");
        Assert.Contains("Exec=flatpak run a.b --tray", entry);
        Assert.StartsWith("[Desktop Entry]", entry);
    }
}
