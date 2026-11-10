using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace DotnetAPI.Database;

/// <summary>
/// Automatic pre-migration backups, stored in a "backups" folder next to the database file and
/// named {db}-pre-v{target:D3}-{yyyyMMdd-HHmmss}.db (local time), e.g. expenses-pre-v003-20261110-213000.db.
/// Only files matching that pattern are ever pruned; manual backups are never touched.
/// </summary>
public static class DatabaseBackups
{
    public const int AutomaticBackupsToKeep = 10;
    private const string TimestampFormat = "yyyyMMdd-HHmmss";

    public static string BackupDirectoryFor(string databaseFilePath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databaseFilePath))!, "backups");

    /// <summary>
    /// Writes a consistent copy of the open database using SQLite's online backup API.
    /// The copy is written to a .tmp file and renamed only once complete.
    /// </summary>
    /// <returns>Full path of the backup file.</returns>
    public static string Create(SqliteConnection source, string databaseFilePath, int targetVersion, DateTime localNow)
    {
        var directory = BackupDirectoryFor(databaseFilePath);
        Directory.CreateDirectory(directory);

        var (stem, extension) = NameParts(databaseFilePath);
        var baseName = $"{stem}-pre-v{targetVersion:D3}-{localNow.ToString(TimestampFormat, CultureInfo.InvariantCulture)}";

        var path = Path.Combine(directory, baseName + extension);
        for (var n = 2; File.Exists(path); n++)   // two backups within the same second
            path = Path.Combine(directory, $"{baseName}_{n}{extension}");

        var tempPath = path + ".tmp";
        try
        {
            // Pooling off so the file handle is released as soon as the backup is done.
            var destinationConnectionString = new SqliteConnectionStringBuilder { DataSource = tempPath, Pooling = false }.ToString();
            using (var destination = new SqliteConnection(destinationConnectionString))
            {
                destination.Open();
                source.BackupDatabase(destination);
            }

            File.Move(tempPath, path);
            return path;
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    /// <summary>
    /// Deletes all but the <paramref name="keep"/> most recent automatic backups of this database.
    /// Files that don't match the automatic naming pattern are ignored.
    /// </summary>
    /// <returns>Paths that were deleted.</returns>
    public static IReadOnlyList<string> Prune(string databaseFilePath, int keep, ILogger? logger = null)
    {
        var directory = BackupDirectoryFor(databaseFilePath);
        if (!Directory.Exists(directory))
            return [];

        var pattern = AutomaticNamePattern(databaseFilePath);

        var toDelete = Directory.EnumerateFiles(directory)
            .Select(path => (Path: path, Match: pattern.Match(Path.GetFileName(path))))
            .Where(f => f.Match.Success)
            .OrderByDescending(f => f.Match.Groups["timestamp"].Value, StringComparer.Ordinal)
            .ThenByDescending(f => f.Match.Groups["n"].Success ? int.Parse(f.Match.Groups["n"].Value) : 1)
            .Skip(keep)
            .Select(f => f.Path)
            .ToList();

        var deleted = new List<string>();
        foreach (var path in toDelete)
        {
            try
            {
                File.Delete(path);
                deleted.Add(path);
                logger?.LogInformation("Pruned old automatic backup {BackupPath}", path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger?.LogWarning(ex, "Could not prune old backup {BackupPath}", path);
            }
        }

        return deleted;
    }

    public static bool IsAutomaticBackupName(string databaseFilePath, string fileName) =>
        AutomaticNamePattern(databaseFilePath).IsMatch(fileName);

    private static Regex AutomaticNamePattern(string databaseFilePath)
    {
        var (stem, extension) = NameParts(databaseFilePath);
        return new Regex(
            $@"^{Regex.Escape(stem)}-pre-v\d{{3,}}-(?<timestamp>\d{{8}}-\d{{6}})(?:_(?<n>\d+))?{Regex.Escape(extension)}$",
            RegexOptions.CultureInvariant);
    }

    private static (string Stem, string Extension) NameParts(string databaseFilePath)
    {
        var extension = Path.GetExtension(databaseFilePath);
        return (Path.GetFileNameWithoutExtension(databaseFilePath), extension.Length > 0 ? extension : ".db");
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* best effort */ }
    }
}
