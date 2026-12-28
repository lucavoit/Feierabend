using OtterKit;

namespace Feierabend;

/// <summary>How this copy is started from outside, by Windows at sign-in or by a deck key.</summary>
internal static class Launch
{
    public static string TrayCommand() => AppStart.Command(Program.TrayOnly, otherwise: "feierabend", alwaysQuoted: true);

    /// <summary>In there, programs of the user can't be started.</summary>
    public static bool InFlatpak { get; } = Environment.GetEnvironmentVariable("FLATPAK_ID") is { Length: > 0 };
}
