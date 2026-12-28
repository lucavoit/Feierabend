using OtterKit;

namespace Feierabend;

/// <summary>How this copy is started from outside, by Windows at sign-in or by a deck key.</summary>
internal static class Launch
{
    public static string TrayCommand() => AppStart.Command(Program.TrayOnly, otherwise: "feierabend", alwaysQuoted: true);
}
