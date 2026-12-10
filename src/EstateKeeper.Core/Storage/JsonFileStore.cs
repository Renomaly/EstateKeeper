using System.Text.Json;
using System.Text.Json.Serialization;

namespace EstateKeeper.Core.Storage;

/// <summary>Loads and saves one JSON document, writing atomically so a crash never leaves a half-written file.</summary>
/// <typeparam name="T">The document type.</typeparam>
public sealed class JsonFileStore<T>
    where T : class, new()
{
    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions Compact = new(Indented) { WriteIndented = false };

    private readonly TimeProvider time;
    private readonly JsonSerializerOptions options;

    /// <summary>Initializes a new instance of the <see cref="JsonFileStore{T}"/> class.</summary>
    /// <param name="path">The file to read and write.</param>
    /// <param name="time">Clock used to name backups of unreadable files.</param>
    /// <param name="compact">Write without indentation (for large files nobody edits by hand).</param>
    public JsonFileStore(string path, TimeProvider? time = null, bool compact = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = path;
        this.time = time ?? TimeProvider.System;
        options = compact ? Compact : Indented;
    }

    /// <summary>Gets the file path.</summary>
    public string Path { get; }

    /// <summary>
    /// Loads the document. A missing file gives a new document. An unreadable file is renamed
    /// aside (so nothing is lost) and a new document is returned; <see cref="LoadResult.RecoveredFrom"/> names the backup.
    /// </summary>
    public LoadResult Load()
    {
        if (!File.Exists(Path))
        {
            return new LoadResult(new T(), null);
        }

        try
        {
            using var stream = File.OpenRead(Path);
            var value = JsonSerializer.Deserialize<T>(stream, options);
            if (value is not null)
            {
                return new LoadResult(value, null);
            }
        }
        catch (JsonException)
        {
            // Fall through to the backup below.
        }

        var backup = $"{Path}.unreadable-{time.GetUtcNow():yyyyMMddTHHmmssZ}";
        File.Move(Path, backup, overwrite: true);
        return new LoadResult(new T(), backup);
    }

    /// <summary>Copies the stored file aside as "&lt;file&gt;.&lt;label&gt;.bak", once per label. Does nothing when there is no file.</summary>
    public string? Backup(string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (!File.Exists(Path))
        {
            return null;
        }

        var backup = $"{Path}.{label}.bak";
        if (!File.Exists(backup))
        {
            File.Copy(Path, backup);
        }

        return backup;
    }

    /// <summary>Saves the document by writing a temporary file and replacing the original.</summary>
    public void Save(T value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temp = Path + ".tmp";
        using (var stream = File.Create(temp))
        {
            JsonSerializer.Serialize(stream, value, options);
        }

        File.Move(temp, Path, overwrite: true);
    }

    /// <summary>The outcome of <see cref="Load"/>.</summary>
    /// <param name="Value">The loaded or new document.</param>
    /// <param name="RecoveredFrom">The backup path when the stored file could not be read; otherwise null.</param>
    public sealed record LoadResult(T Value, string? RecoveredFrom);
}
