using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Feierabend.Core;

/// <summary>What to do when the data can't be read: the file is put aside, never deleted, and a backup takes its place.</summary>
public static class DamagedData
{
    private static readonly string[] Parts = ["", "-wal", "-shm"];

    /// <summary>True when the data comes from a newer version of the app. That is what <see cref="Store"/> throws for it.</summary>
    public static bool IsNewer(Exception e) => e.GetType() == typeof(InvalidOperationException);

    /// <summary>True when the contents are wrong. Anything else, such as a full disk, can pass without a repair.</summary>
    public static bool IsDamage(Exception e) => e switch
    {
        SqliteException s => s.SqliteErrorCode is 1 or 11 or 26, // a missing table, damaged pages, not a database
        FormatException or ArgumentException or InvalidCastException or OverflowException or JsonException or KeyNotFoundException => true,
        _ => false,
    };

    /// <summary>The newest backup that can be opened, and its day.</summary>
    public static (string File, DateOnly Day)? NewestBackup(string folder)
    {
        if (!Directory.Exists(folder))
            return null;
        foreach (var file in Directory.GetFiles(folder, "feierabend-????-??-??.db").OrderDescending(StringComparer.Ordinal))
            if (DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(file)[^10..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && Opens(file))
                return (file, day);
        return null;
    }

    /// <summary>Tried on a copy, so the backup stays as it is.</summary>
    private static bool Opens(string backup)
    {
        var folder = Directory.CreateTempSubdirectory("feierabend-");
        try
        {
            var copy = Path.Combine(folder.FullName, "copy.db");
            File.Copy(backup, copy);
            using var store = new Store(copy);
            store.Check();
            _ = new Tracker(store);
            return true;
        }
        catch (Exception e) when (IsDamage(e) || e is SqliteException or IOException or UnauthorizedAccessException || IsNewer(e))
        {
            return false;
        }
        finally
        {
            folder.Delete(true);
        }
    }

    /// <summary>Puts the damaged file aside and the backup in its place, or nothing, for a fresh start. Gives the file's new name.</summary>
    public static string Replace(string database, string? backup, DateTime now)
    {
        var aside = $"{database}.{now:yyyyMMdd-HHmmss}.damaged";
        // The copy first, so that a full disk is noticed before anything is moved.
        var fresh = database + ".new";
        if (backup is not null)
            File.Copy(backup, fresh, true);
        foreach (var part in Parts)
            if (File.Exists(database + part))
                File.Move(database + part, aside + part);
        if (backup is not null)
            File.Move(fresh, database);
        return aside;
    }
}
