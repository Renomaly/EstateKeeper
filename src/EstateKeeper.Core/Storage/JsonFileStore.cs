using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace EstateKeeper.Core.Storage;

/// <summary>Loads and saves one JSON document, writing atomically so a crash never leaves a half-written file.</summary>
/// <typeparam name="T">The document type.</typeparam>
/// <remarks>
/// Two optional safeguards protect data across versions. <c>keepUnknown</c> keeps properties written by a newer
/// EstateKeeper that this build doesn't know, so going back to an older version and saving loses nothing. A
/// <c>safetyCopy</c> is a second copy written at every save, stamped; stable 0.1.0.349 and earlier drop what they don't
/// know and drop the stamp, so a file without the stamp has been saved by such a build, and what it dropped is filled
/// back in from the safety copy at the next load.
/// </remarks>
public sealed class JsonFileStore<T>
    where T : class, new()
{
    /// <summary>The property that stamps each save of a file that has a safety copy.</summary>
    public const string StampProperty = "saveStamp";

    /// <summary>The property naming the EstateKeeper version that saved the file.</summary>
    public const string SavedByProperty = "savedBy";

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions Compact = new(Indented) { WriteIndented = false };

    private readonly TimeProvider time;
    private readonly JsonSerializerOptions options;
    private readonly bool keepUnknown;
    private readonly string? savedBy;
    private JsonNode? unknownSource;

    /// <summary>Initializes a new instance of the <see cref="JsonFileStore{T}"/> class.</summary>
    /// <param name="path">The file to read and write.</param>
    /// <param name="time">Clock used to name backups of unreadable files.</param>
    /// <param name="compact">Write without indentation (for large files nobody edits by hand).</param>
    /// <param name="keepUnknown">Keep properties this build doesn't know (written by a newer version) when saving.</param>
    /// <param name="safetyCopy">A second file written at every save, used to restore what an older version dropped.</param>
    /// <param name="savedBy">The version written into the file as <see cref="SavedByProperty"/>.</param>
    public JsonFileStore(string path, TimeProvider? time = null, bool compact = false, bool keepUnknown = false, string? safetyCopy = null, string? savedBy = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = path;
        this.time = time ?? TimeProvider.System;
        options = compact ? Compact : Indented;
        this.keepUnknown = keepUnknown;
        SafetyCopy = safetyCopy;
        this.savedBy = savedBy;
    }

    /// <summary>Gets the file path.</summary>
    public string Path { get; }

    /// <summary>Gets the safety copy's path, if this file has one.</summary>
    public string? SafetyCopy { get; }

    /// <summary>Gets a value indicating whether the loaded file held properties this build doesn't know, which saving keeps.</summary>
    public bool KeepsUnknown => unknownSource is not null;

    /// <summary>
    /// Loads the document. A missing file gives a new document. An unreadable file is renamed aside (so nothing is
    /// lost) and a new document is returned; <see cref="LoadResult.RecoveredFrom"/> names the backup. Nothing is ever
    /// written over the stored file here.
    /// </summary>
    public LoadResult Load()
    {
        if (!File.Exists(Path))
        {
            return new LoadResult(new T(), null);
        }

        JsonNode? node;
        try
        {
            using (var stream = File.OpenRead(Path))
            {
                node = JsonNode.Parse(stream);
            }
        }
        catch (JsonException)
        {
            node = null;
        }

        if (node is null)
        {
            return new LoadResult(new T(), MoveAside());
        }

        var savedByOnDisk = node is JsonObject root && root[SavedByProperty] is JsonValue v && v.TryGetValue<string>(out var version) ? version : null;
        var restored = RestoreFromSafetyCopy(node, out var restoreBackup);

        T? value;
        try
        {
            value = node.Deserialize<T>(options);
        }
        catch (JsonException)
        {
            value = null;
        }

        if (value is null)
        {
            return new LoadResult(new T(), MoveAside());
        }

        unknownSource = null;
        if (keepUnknown)
        {
            var written = JsonSerializer.SerializeToNode(value, options)!;
            if (JsonMerge.FillMissing(written, node, typeof(T), SavedModel.Current, StampProperty, SavedByProperty).Count > 0)
            {
                unknownSource = node;
            }
        }

        return new LoadResult(value, null) { Restored = restored, RestoreBackup = restoreBackup, SavedBy = savedByOnDisk };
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

    /// <summary>Saves the document by writing a temporary file and replacing the original (the safety copy first, when there is one).</summary>
    public void Save(T value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (unknownSource is null && SafetyCopy is null && savedBy is null)
        {
            WriteAtomically(Path, stream => JsonSerializer.Serialize(stream, value, options));
            return;
        }

        var stamp = SafetyCopy is null ? null : Guid.NewGuid().ToString("N");
        if (unknownSource is null && Stamped(JsonSerializer.SerializeToUtf8Bytes(value, options), stamp) is { } bytes)
        {
            // The usual case, without building a JSON tree: as fast as a plain save.
            if (SafetyCopy is not null)
            {
                WriteAtomically(SafetyCopy, stream => stream.Write(bytes));
            }

            WriteAtomically(Path, stream => stream.Write(bytes));
            return;
        }

        var node = JsonSerializer.SerializeToNode(value, options)!;
        if (unknownSource is not null)
        {
            JsonMerge.FillMissing(node, unknownSource, typeof(T), SavedModel.Current, StampProperty, SavedByProperty);
        }

        if (node is JsonObject root)
        {
            if (savedBy is not null)
            {
                root[SavedByProperty] = savedBy;
            }

            if (stamp is not null)
            {
                root[StampProperty] = stamp;
            }
        }

        if (SafetyCopy is not null)
        {
            WriteAtomically(SafetyCopy, stream => Write(stream, node));
        }

        WriteAtomically(Path, stream => Write(stream, node));
    }

    // Puts the stamp and version first in an object already written, or returns null when it isn't a non-empty object.
    private byte[]? Stamped(byte[] json, string? stamp)
    {
        var start = Array.IndexOf(json, (byte)'{');
        if (start != 0)
        {
            return null;
        }

        var next = start + 1;
        while (next < json.Length && json[next] is (byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t')
        {
            next++;
        }

        if (next >= json.Length || json[next] == (byte)'}')
        {
            return null;
        }

        var head = new System.Text.StringBuilder("{");
        foreach (var (name, text) in new[] { (StampProperty, stamp), (SavedByProperty, savedBy) })
        {
            if (text is not null)
            {
                head.Append(options.WriteIndented ? options.NewLine + "  " : string.Empty)
                    .Append('"').Append(name).Append(options.WriteIndented ? "\": " : "\":")
                    .Append(JsonSerializer.Serialize(text)).Append(',');
            }
        }

        var prefix = System.Text.Encoding.UTF8.GetBytes(head.ToString());
        var result = new byte[prefix.Length + json.Length - 1];
        prefix.CopyTo(result, 0);
        Array.Copy(json, 1, result, prefix.Length, json.Length - 1);
        return result;
    }

    private void Write(Stream stream, JsonNode node)
    {
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = options.WriteIndented });
        node.WriteTo(writer);
    }

    private static void WriteAtomically(string path, Action<Stream> write)
    {
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
        {
            write(stream);
        }

        File.Move(temp, path, overwrite: true);
    }

    private string MoveAside()
    {
        var backup = $"{Path}.unreadable-{time.GetUtcNow():yyyyMMddTHHmmssZ}";
        File.Move(Path, backup, overwrite: true);
        return backup;
    }

    // A file without the save stamp was last saved by an older EstateKeeper (0.1.0.349 or earlier), which drops what it
    // doesn't know. Fill that back in from the safety copy, which this build or a newer one wrote. Both files are copied
    // aside first, so a wrong restore can always be undone by hand.
    private IReadOnlyList<string> RestoreFromSafetyCopy(JsonNode node, out string? backup)
    {
        backup = null;
        if (SafetyCopy is null || node is not JsonObject root || root.ContainsKey(StampProperty) || !File.Exists(SafetyCopy))
        {
            return [];
        }

        JsonNode? copy;
        try
        {
            using var stream = File.OpenRead(SafetyCopy);
            copy = JsonNode.Parse(stream);
        }
        catch (JsonException)
        {
            return [];
        }

        if (copy is not JsonObject copyRoot || !copyRoot.ContainsKey(StampProperty))
        {
            return [];
        }

        var restored = JsonMerge.FillMissing(root, copyRoot, typeof(T), SavedModel.Release12, StampProperty, SavedByProperty);
        if (restored.Count > 0)
        {
            backup = $"{Path}.before-restore-{time.GetUtcNow():yyyyMMddTHHmmssZ}";
            File.Copy(Path, backup, overwrite: true);
            File.Copy(SafetyCopy, backup + ".safety-copy", overwrite: true);
        }

        return restored;
    }

    /// <summary>The outcome of <see cref="Load"/>.</summary>
    /// <param name="Value">The loaded or new document.</param>
    /// <param name="RecoveredFrom">The backup path when the stored file could not be read; otherwise null.</param>
    public sealed record LoadResult(T Value, string? RecoveredFrom)
    {
        /// <summary>Gets the JSON paths filled back in from the safety copy after an older version saved the file.</summary>
        public IReadOnlyList<string> Restored { get; init; } = [];

        /// <summary>Gets the copy of the file as it was before anything was restored into it, when something was.</summary>
        public string? RestoreBackup { get; init; }

        /// <summary>Gets the EstateKeeper version that last saved the file, or null when it didn't say (0.1.0.349 and earlier).</summary>
        public string? SavedBy { get; init; }
    }
}
