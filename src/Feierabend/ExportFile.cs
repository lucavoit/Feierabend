using System.Text;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using static Feierabend.Core.Texts;

namespace Feierabend;

/// <summary>Writes hours into files.</summary>
internal static class ExportFile
{
    private static UTF8Encoding Encoding(bool forExcel) => new(forExcel); // Excel needs the mark at the start to read umlauts

    /// <summary>Never replaces a file that is there. Returns the path, or null when the folder can't be written to.</summary>
    public static string? Save(string folder, string name, string text, bool forExcel)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, name);
            for (var i = 2; File.Exists(path); i++)
                path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
            File.WriteAllText(path, text, Encoding(forExcel));
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Asks where to save. True once the file is written.</summary>
    public static async Task<bool> Ask(TopLevel top, string name, string text, bool forExcel)
    {
        var file = await top.StorageProvider.SaveFilePickerAsync(new() { SuggestedFileName = name, FileTypeChoices = [new(forExcel ? T("Table", "Tabelle") : "JSON") { Patterns = ["*" + Path.GetExtension(name)] }] });
        if (file is null)
            return false;
        try
        {
            await using var stream = await file.OpenWriteAsync();
            stream.SetLength(0);
            await using var writer = new StreamWriter(stream, Encoding(forExcel));
            await writer.WriteAsync(text);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            (top as MainWindow)?.Tell(T("The file can't be saved. Is it open in another program?", "Die Datei kann nicht gespeichert werden. Ist sie in einem anderen Programm offen?"));
            return false;
        }
    }
}
