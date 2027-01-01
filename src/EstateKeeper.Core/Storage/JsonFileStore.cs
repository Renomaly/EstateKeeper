using System.Diagnostics;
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

    /// <summary>How many files of each kind kept aside by a recovery (damaged, unopened, safety copy) stay in the folder.</summary>
    public const int KeepAside = 5;

    private const string TemporarySuffix = ".tmp";
    private const string UnfinishedKind = "unfinished-save";
    private const string FailedFileKey = "EstateKeeper.File";
    private const int OpenAttempts = 5;
    private static readonly TimeSpan OpenRetry = TimeSpan.FromMilliseconds(100);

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

    // How long the save being made has spent on its files, and how much of that was waiting for another program.
    private TimeSpan written;
    private TimeSpan waited;
    private readonly Func<IEnumerable<string>>? olderCopies;
    private JsonNode? unknownSource;

    // Set when the file couldn't be opened at load: where to keep it before the first save replaces it.
    private string? keepBeforeSaving;

    /// <summary>Initializes a new instance of the <see cref="JsonFileStore{T}"/> class.</summary>
    /// <param name="path">The file to read and write.</param>
    /// <param name="time">Clock used to name backups of unreadable files.</param>
    /// <param name="compact">Write without indentation (for large files nobody edits by hand).</param>
    /// <param name="keepUnknown">Keep properties this build doesn't know (written by a newer version) when saving.</param>
    /// <param name="safetyCopy">A second file written at every save, used to restore what an older version dropped.</param>
    /// <param name="savedBy">The version written into the file as <see cref="SavedByProperty"/>.</param>
    /// <param name="olderCopies">Lists older copies of the file, best first, to load when the file and its safety copy are both damaged.</param>
    public JsonFileStore(string path, TimeProvider? time = null, bool compact = false, bool keepUnknown = false, string? safetyCopy = null, string? savedBy = null, Func<IEnumerable<string>>? olderCopies = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = path;
        this.time = time ?? TimeProvider.System;
        options = compact ? Compact : Indented;
        this.keepUnknown = keepUnknown;
        SafetyCopy = safetyCopy;
        this.savedBy = savedBy;
        this.olderCopies = olderCopies;
    }

    /// <summary>Gets the file path.</summary>
    public string Path { get; }

    /// <summary>Gets the safety copy's path, if this file has one.</summary>
    public string? SafetyCopy { get; }

    /// <summary>Gets a value indicating whether the loaded file held properties this build doesn't know, which saving keeps.</summary>
    public bool KeepsUnknown => unknownSource is not null;

    /// <summary>
    /// Loads the document. When the file is damaged, or missing although its safety copy is there, the safety copy is
    /// used instead, then the newest older copy that can be read; only then is a new document returned
    /// (<see cref="LoadResult.Source"/> says which). The damaged file and the safety copy are kept aside first, so the
    /// next save can't lose either. A file another program holds open is read from its safety copy and kept aside before
    /// the first save over it.
    /// </summary>
    /// <exception cref="IOException">The file can't be opened and has no safety copy to use. Nothing was changed.</exception>
    /// <exception cref="UnauthorizedAccessException">As above.</exception>
    public LoadResult Load()
    {
        keepBeforeSaving = null;
        unknownSource = null;
        JsonNode? node = null;
        Exception? blocked = null;
        if (UnfinishedSave() is { } last && Read(last) is { } lastValue)
        {
            var held = !PutLastSaveInPlace();
            return new LoadResult(lastValue, null) { FinishedLastSave = true, StillHeld = held, SavedBy = SavedByIn(last) };
        }

        if (File.Exists(Path))
        {
            try
            {
                node = ReadNode(Path);
            }
            catch (Exception ex) when (SafetyCopy is not null && ex is IOException or UnauthorizedAccessException)
            {
                blocked = ex;
            }

            if (node is not null)
            {
                var savedByOnDisk = SavedByIn(node);
                var restored = RestoreFromSafetyCopy(node, out var restoreBackup);
                if (Read(node) is { } value)
                {
                    return new LoadResult(value, null) { Restored = restored, RestoreBackup = restoreBackup, SavedBy = savedByOnDisk };
                }
            }
        }
        else if (SafetyCopy is null || !File.Exists(SafetyCopy))
        {
            return new LoadResult(new T(), null);
        }

        return LoadCopy(blocked);
    }

    // When another program still held the file as the game closed, the last save never took its place: it is complete in
    // the temporary file, and in the safety copy (DalamudQA's in-game check of PR 158). Only a temporary file that is the
    // same as the safety copy, and newer than a file with another stamp, is such a save. A file without a stamp was saved
    // by an older EstateKeeper since, so it stays. Only the save itself is built into a tree: the plugin loads in a frame.
    private JsonNode? UnfinishedSave()
    {
        var temp = Path + TemporarySuffix;
        if (SafetyCopy is null || !File.Exists(temp) || !File.Exists(Path) || !File.Exists(SafetyCopy))
        {
            return null;
        }

        try
        {
            if (File.GetLastWriteTimeUtc(temp) < File.GetLastWriteTimeUtc(Path))
            {
                return null;
            }

            var last = File.ReadAllBytes(temp);
            return last.AsSpan().SequenceEqual(File.ReadAllBytes(SafetyCopy))
                && StampIn(last) is { } lastStamp
                && StampIn(File.ReadAllBytes(Path)) is { } stamp
                && stamp != lastStamp
                    ? JsonNode.Parse(last)
                    : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // The usual load deals with a file that is damaged or can't be opened.
            return null;
        }
    }

    // Two renames, so nothing is copied. If the game stops between them the file is missing, and the safety copy, which
    // is the same save, is loaded. While the file is still held neither works: the next save replaces it and keeps it,
    // and this returns false.
    private bool PutLastSaveInPlace()
    {
        var kept = $"{Path}.{UnfinishedKind}-{Now()}";
        try
        {
            File.Move(Path, kept, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            keepBeforeSaving = kept;
            return false;
        }

        PruneAside(UnfinishedKind, kept);
        try
        {
            File.Move(Path + TemporarySuffix, Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The safety copy holds the same save, and the next save writes the file.
        }

        return true;
    }

    // The stamp of a saved document, without building its tree.
    private static string? StampIn(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            return null;
        }

        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var isStamp = reader.ValueTextEquals(StampProperty);
            reader.Read();
            if (isStamp)
            {
                return reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
            }

            reader.Skip();
        }

        return null;
    }

    // The file itself can't be used: find the best copy, keep everything that would be saved over, then put the copy in
    // the file's place, so whatever happens next (a version backup, a migration, a crash) finds good data there.
    private LoadResult LoadCopy(Exception? blocked)
    {
        var (value, node, source, path) = BestCopy(safetyCopyOnly: blocked is not null);
        if (blocked is not null && value is null)
        {
            // The file may be perfectly good. Starting empty, or from something older, would save over it.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(blocked);
        }

        string? keptSafetyCopy = null;
        if (SafetyCopy is not null && File.Exists(SafetyCopy))
        {
            // A damaged one is kept too, since it may still hold something, but its name says it isn't a good copy.
            var kind = source == LoadSource.SafetyCopy ? "safety-copy" : "damaged-safety-copy";
            keptSafetyCopy = $"{Path}.{kind}-{Now()}";
            File.Copy(SafetyCopy, keptSafetyCopy, overwrite: true);
            PruneAside(kind, keptSafetyCopy);
        }

        string? aside = null;
        if (blocked is not null)
        {
            keepBeforeSaving = $"{Path}.unopened-{Now()}";
        }
        else
        {
            aside = File.Exists(Path) ? MoveAside() : null;
            if (path is not null)
            {
                var bytes = File.ReadAllBytes(path);
                WriteAtomically(Path, BusyFile.Attempts, stream => stream.Write(bytes));
            }
        }

        return new LoadResult(value ?? new T(), aside)
        {
            Source = source,
            SourcePath = path,
            KeptSafetyCopy = keptSafetyCopy,
            CouldNotOpen = blocked is not null,
            SavedBy = node is null ? null : SavedByIn(node),
        };
    }

    private (T? Value, JsonNode? Node, LoadSource Source, string? Path) BestCopy(bool safetyCopyOnly)
    {
        // A safety copy that can't be opened stops the load, because the next save would replace it unseen.
        if (SafetyCopy is not null && File.Exists(SafetyCopy) && ReadNode(SafetyCopy) is { } safe && Read(safe) is { } fromSafe)
        {
            return (fromSafe, safe, LoadSource.SafetyCopy, SafetyCopy);
        }

        foreach (var older in safetyCopyOnly ? [] : olderCopies?.Invoke() ?? [])
        {
            try
            {
                if (ReadNode(older) is { } node && Read(node) is { } value)
                {
                    return (value, node, LoadSource.OlderCopy, older);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Try the next one.
            }
        }

        return (null, null, LoadSource.New, null);
    }

    // Reads the document, and remembers what this build doesn't know in it. Null when it isn't one.
    private T? Read(JsonNode node)
    {
        T? value;
        try
        {
            value = node.Deserialize<T>(options);
        }
        catch (JsonException)
        {
            return null;
        }

        if (value is not null && keepUnknown)
        {
            var written = JsonSerializer.SerializeToNode(value, options)!;
            unknownSource = JsonMerge.FillMissing(written, node, typeof(T), SavedModel.Current, StampProperty, SavedByProperty).Count > 0 ? node : null;
        }

        return value;
    }

    // Null when the file isn't JSON. An antivirus scan or cloud sync holds a file for a moment, so opening is tried a
    // few times before giving up.
    private static JsonNode? ReadNode(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var stream = File.OpenRead(path);
                return JsonNode.Parse(stream);
            }
            catch (JsonException)
            {
                return null;
            }
            catch (Exception ex) when (attempt < OpenAttempts && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(OpenRetry);
            }
        }
    }

    private static string? SavedByIn(JsonNode node) =>
        node is JsonObject root && root[SavedByProperty] is JsonValue v && v.TryGetValue<string>(out var version) ? version : null;

    private string Now() => $"{time.GetUtcNow():yyyyMMddTHHmmssZ}";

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

    /// <summary>Describes a failed save for the log: the kind of error and the file's bare name. Messages can hold full paths with the local user name.</summary>
    public static string Describe(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return ex.Data[FailedFileKey] is string file ? $"{ex.GetType().Name} ({file})" : ex.GetType().Name;
    }

    /// <summary>Gets where the time of the last save went, whether it worked or not.</summary>
    public SaveTimes LastSave { get; private set; }

    /// <summary>Saves the document by writing a temporary file and replacing the original (the safety copy first, when there is one).</summary>
    /// <param name="value">The document.</param>
    /// <param name="patient">Wait a moment, up to about a tenth of a second, for a file another program holds.</param>
    public void Save(T value, bool patient = true)
    {
        ArgumentNullException.ThrowIfNull(value);
        var attempts = patient ? BusyFile.Attempts : 1;
        var started = Stopwatch.GetTimestamp();
        (written, waited) = (TimeSpan.Zero, TimeSpan.Zero);
        try
        {
            SaveNow(value, attempts);
        }
        finally
        {
            LastSave = new SaveTimes(Stopwatch.GetElapsedTime(started) - written, written - waited, waited);
        }
    }

    private void SaveNow(T value, int attempts)
    {
        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (unknownSource is null && SafetyCopy is null && savedBy is null)
        {
            WriteAtomically(Path, attempts, stream => JsonSerializer.Serialize(stream, value, options));
            return;
        }

        var stamp = SafetyCopy is null ? null : Guid.NewGuid().ToString("N");
        if (unknownSource is null && Stamped(JsonSerializer.SerializeToUtf8Bytes(value, options), stamp) is { } bytes)
        {
            // The usual case, without building a JSON tree: as fast as a plain save.
            if (SafetyCopy is not null)
            {
                WriteAtomically(SafetyCopy, attempts, stream => stream.Write(bytes));
            }

            KeepUnopenedFile();
            WriteAtomically(Path, attempts, stream => stream.Write(bytes));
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
            WriteAtomically(SafetyCopy, attempts, stream => Write(stream, node));
        }

        KeepUnopenedFile();
        WriteAtomically(Path, attempts, stream => Write(stream, node));
    }

    // While another program still holds the file this throws, so the save fails (and is tried again) rather than
    // replacing a file nobody has read. The safety copy is already written by then.
    private void KeepUnopenedFile()
    {
        if (keepBeforeSaving is { } aside)
        {
            if (File.Exists(Path))
            {
                File.Copy(Path, aside, overwrite: true);
                PruneAside(aside.Contains($".{UnfinishedKind}-", StringComparison.Ordinal) ? UnfinishedKind : "unopened", aside);
            }

            keepBeforeSaving = null;
        }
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

    private void WriteAtomically(string path, int attempts, Action<Stream> write)
    {
        var temp = path + TemporarySuffix;
        var started = Stopwatch.GetTimestamp();
        try
        {
            BusyFile.Retry(() =>
            {
                using var stream = File.Create(temp);
                write(stream);

                // On the disk before the rename: a power cut in between could otherwise leave a file of zeros.
                stream.Flush(flushToDisk: true);
            }, Wait, attempts);

            BusyFile.Retry(() => File.Move(temp, path, overwrite: true), Wait, attempts);
        }
        catch (Exception ex)
        {
            // A temporary file left behind is harmless: the next save writes it again, or the next load finishes it.
            ex.Data[FailedFileKey] = System.IO.Path.GetFileName(path);
            throw;
        }
        finally
        {
            written += Stopwatch.GetElapsedTime(started);
        }
    }

    private void Wait(TimeSpan wait)
    {
        var started = Stopwatch.GetTimestamp();
        Thread.Sleep(wait);
        waited += Stopwatch.GetElapsedTime(started);
    }

    private string MoveAside()
    {
        var backup = $"{Path}.unreadable-{Now()}";
        File.Move(Path, backup, overwrite: true);
        PruneAside("unreadable", backup);
        return backup;
    }

    // Removes the oldest files of one kind kept aside, so they don't pile up (in-game check of PR 83, 2026-12-22). The
    // names end in the time, so they sort by it. One that can't be removed is left for next time.
    private void PruneAside(string kind, string justKept)
    {
        try
        {
            var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!;
            var old = Directory.GetFiles(folder, $"{System.IO.Path.GetFileName(Path)}.{kind}-*")
                .Where(f => System.IO.Path.GetFileName(f) != System.IO.Path.GetFileName(justKept))
                .OrderByDescending(f => f, StringComparer.Ordinal)
                .Skip(KeepAside - 1);
            foreach (var file in old)
            {
                File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tidying up never stops a load or a save.
        }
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

        if (ReadNode(SafetyCopy) is not JsonObject copyRoot || !copyRoot.ContainsKey(StampProperty))
        {
            return [];
        }

        var restored = JsonMerge.FillMissing(root, copyRoot, typeof(T), SavedModel.Release12, StampProperty, SavedByProperty);
        if (restored.Count > 0)
        {
            backup = $"{Path}.before-restore-{Now()}";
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
        /// <summary>Gets where the document came from.</summary>
        public LoadSource Source { get; init; } = LoadSource.File;

        /// <summary>Gets the copy that was loaded in place of the file, when one was.</summary>
        public string? SourcePath { get; init; }

        /// <summary>Gets where the safety copy was kept as it was, when the file itself couldn't be used.</summary>
        public string? KeptSafetyCopy { get; init; }

        /// <summary>Gets a value indicating whether the file couldn't be opened, for example because another program held it.</summary>
        public bool CouldNotOpen { get; init; }

        /// <summary>Gets a value indicating whether the last save had not taken the file's place, and was finished by this load.</summary>
        public bool FinishedLastSave { get; init; }

        /// <summary>Gets a value indicating whether another program still holds the file, so the finished save isn't in place yet.</summary>
        public bool StillHeld { get; init; }

        /// <summary>Gets the JSON paths filled back in from the safety copy after an older version saved the file.</summary>
        public IReadOnlyList<string> Restored { get; init; } = [];

        /// <summary>Gets the copy of the file as it was before anything was restored into it, when something was.</summary>
        public string? RestoreBackup { get; init; }

        /// <summary>Gets the EstateKeeper version that last saved the file, or null when it didn't say (0.1.0.349 and earlier).</summary>
        public string? SavedBy { get; init; }
    }
}

/// <summary>Where a loaded document came from.</summary>
public enum LoadSource
{
    /// <summary>The file itself, or a new document when nothing was saved yet.</summary>
    File,

    /// <summary>The safety copy written with the last save.</summary>
    SafetyCopy,

    /// <summary>An older copy, such as a version backup: changes made since then are missing.</summary>
    OlderCopy,

    /// <summary>A new document, because the file was damaged and no copy could be read.</summary>
    New,
}
