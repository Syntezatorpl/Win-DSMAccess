using System.Security.Cryptography;
using DsmAccess.Core.Operations;
using DsmAccess.Core.Transfer;

namespace DsmAccess.Core.FileStation;

/// <summary>
/// The version of a NAS file that a local copy was made from or last saved over: its size and modification time as File Station
/// reports them (the time in whole seconds). Stamps that differ prove a change; equal stamps are the best evidence the API gives that
/// nobody changed the file.
/// </summary>
public sealed record NasFileStamp(long Size, DateTimeOffset Modified)
{
    /// <summary>The stamp of a file, or null when the details name a folder, lack the size or the time, or do not say what the item is.</summary>
    public static NasFileStamp? From(FileStationDetails details) =>
        details.IsDirectory == false && details.Size is { } size && details.Modified is { } modified ? new NasFileStamp(size, modified) : null;
}

/// <summary>Length and last write time of a local file: cheap to read, so it is what the program watches.</summary>
public readonly record struct LocalFileStat(long Length, DateTime LastWriteUtc);

/// <summary>A local file's <see cref="LocalFileStat"/> and the SHA-256 (lowercase hex) of the content read with it.</summary>
public sealed record LocalFileStamp(LocalFileStat Stat, string Sha256)
{
    public bool SameContent(LocalFileStamp other) => string.Equals(Sha256, other.Sha256, StringComparison.Ordinal);
}

/// <summary>
/// A save was refused before anything was sent: the NAS file is not the version the local copy was made from (it was changed, deleted or
/// moved, is a folder now, or its version is unknown). Nothing on the NAS was changed.
/// </summary>
public sealed class NasFileChangedException(string nasPath) : IOException($"The NAS file is not the version the local copy was made from: {nasPath}")
{
    public string NasPath { get; } = nasPath;
}

/// <summary>The local copy changed while it was read: nothing was taken from it, and it is read again later.</summary>
public sealed class LocalCopyChangingException(string path) : IOException($"The file changed while it was read: {path}")
{
    public string LocalPath { get; } = path;
}

/// <summary>
/// The local copies of NAS files opened in the programs of this computer. Each copy has a folder of its own with a random name under
/// <see cref="Root"/>, so files of the same name never meet and a program that lists the folder sees only its file. The file keeps the NAS
/// name (made Windows-safe, and shortened before its extension when the path would be longer than <see cref="MaxCopyPathLength"/>), so Windows
/// picks the program by the extension and that program shows the right name. What a save sends is first copied beside the folder
/// (<see cref="StagingPath"/>), never into it.
/// </summary>
public sealed class LocalCopyStore
{
    /// <summary>The longest full path of a copy: the classic MAX_PATH less its terminator, which every program that opens files handles.</summary>
    public const int MaxCopyPathLength = 259;

    private const int TokenLength = 16;
    private const int BufferSize = 81920;

    public LocalCopyStore(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    }

    /// <summary>%TEMP%\DSMAccess\Opened: the user's own temporary folder, which Windows may also clean up.</summary>
    public static string DefaultRoot => Path.Combine(Path.GetTempPath(), "DSMAccess", "Opened");

    public string Root { get; }

    /// <summary>Creates a new, empty folder for a copy and returns the path of the copy in it; the file itself is not created.</summary>
    public string CreateCopyPath(string nasName)
    {
        var folder = Path.Combine(Root, Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(TokenLength / 2)));
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, FitName(WindowsFileNames.Suggest(nasName, "file"), MaxCopyPathLength - folder.Length - 1));
    }

    /// <summary>A name shortened before its extension to at most <paramref name="room"/> characters; a name that fits, or no usable room, keeps it.</summary>
    internal static string FitName(string name, int room)
    {
        const int MinimumRoom = 16;
        if (name.Length <= room || room < MinimumRoom)
        {
            return name;
        }

        var extension = Path.GetExtension(name);
        if (extension.Length > room / 2)
        {
            extension = string.Empty;
        }

        var stem = WindowsFileNames.TakeTextElements(name[..^extension.Length], room - extension.Length).TrimEnd(' ', '.');
        return (stem.Length == 0 ? "file" : stem) + extension;
    }

    /// <summary>Where a save puts the snapshot it sends: beside the copy's folder, so the program that edits the copy never sees it.</summary>
    public static string StagingPath(string copyPath) => Path.GetDirectoryName(Path.GetFullPath(copyPath))! + ".save";

    /// <summary>True when <paramref name="copyPath"/> names a file directly inside a folder of the shape this store creates under <see cref="Root"/>.</summary>
    public bool Owns(string copyPath)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(copyPath));
        return folder is not null
            && string.Equals(Path.GetDirectoryName(folder), Root, StringComparison.OrdinalIgnoreCase)
            && IsToken(Path.GetFileName(folder));
    }

    /// <summary>
    /// Deletes the folder of a copy and its staging file. Nothing outside <see cref="Root"/> is touched; a link inside the folder is removed as a
    /// link, never followed; a file that another program holds open stays. True when nothing is left.
    /// </summary>
    public bool Delete(string copyPath)
    {
        if (!Owns(copyPath))
        {
            return false;
        }

        var folder = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(copyPath))!);
        TryDeleteFile(StagingPath(copyPath));
        try
        {
            if (!folder.Exists)
            {
                return true;
            }

            if ((folder.Attributes & FileAttributes.ReparsePoint) == 0)
            {
                foreach (var entry in folder.EnumerateFileSystemInfos())
                {
                    // A copy of a file the account may not change is read-only (and so may be what the other program left behind).
                    entry.Attributes &= ~FileAttributes.ReadOnly;
                    if (entry is DirectoryInfo directory && (directory.Attributes & FileAttributes.ReparsePoint) == 0)
                    {
                        directory.Delete(recursive: true);
                    }
                    else
                    {
                        entry.Delete();
                    }
                }
            }

            folder.Delete();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The length and last write time of the regular file at <paramref name="path"/>, or null when there is none (or no link is followed to one).</summary>
    public static LocalFileStat? Stat(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists && (info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0
                ? new LocalFileStat(info.Length, info.LastWriteTimeUtc)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Reads the whole file once and returns its stamp; see <see cref="Snapshot"/> for when the read is accepted.</summary>
    public static LocalFileStamp Fingerprint(string path, CancellationToken cancellationToken = default) => Read(path, null, cancellationToken);

    /// <summary>
    /// Copies <paramref name="source"/> to <paramref name="target"/> (replaced if it exists) and returns the stamp of what was copied. The
    /// program editing the source may keep it open, even for writing; the copy is accepted only when the source has the same length and last write
    /// time after the copy as before it. Otherwise <see cref="LocalCopyChangingException"/>, and the target is deleted.
    /// </summary>
    public static LocalFileStamp Snapshot(string source, string target, CancellationToken cancellationToken = default) =>
        Read(source, target, cancellationToken);

    private static LocalFileStamp Read(string source, string? target, CancellationToken cancellationToken)
    {
        var before = Stat(source) ?? throw new FileNotFoundException("The local copy does not exist.", source);
        var accepted = false;
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, BufferSize, FileOptions.SequentialScan))
            using (var output = target is null ? null : new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    hash.AppendData(buffer, 0, read);
                    output?.Write(buffer, 0, read);
                    total += read;
                }
            }

            if (total != before.Length || Stat(source) != before)
            {
                throw new LocalCopyChangingException(source);
            }

            accepted = true;
            return new LocalFileStamp(before, Convert.ToHexStringLower(hash.GetHashAndReset()));
        }
        finally
        {
            if (!accepted && target is not null)
            {
                TryDeleteFile(target);
            }
        }
    }

    internal static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static bool IsToken(string name) =>
        name.Length == TokenLength && name.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}

/// <summary>Where a local copy stands against the NAS file it was opened from.</summary>
public enum OpenedFileState
{
    /// <summary>The copy holds what the NAS file held when it was downloaded or last saved.</summary>
    Unchanged,

    /// <summary>The copy changed; it is saved once it has stayed the same for a moment and no other File Station operation runs.</summary>
    Changed,

    /// <summary>The copy is being saved to the NAS.</summary>
    Saving,

    /// <summary>
    /// Not saved: the NAS file changed, disappeared or has an unconfirmed version since the copy was made, so nothing is sent until the user
    /// decides. Nothing was overwritten.
    /// </summary>
    Conflict,

    /// <summary>The last save failed; the next change of the copy tries again.</summary>
    Failed,

    /// <summary>The outcome of the last save is unknown (the NAS may have stored it); nothing is sent again automatically.</summary>
    Uncertain,

    /// <summary>The local copy no longer exists.</summary>
    Missing,
}

/// <summary>
/// A NAS file opened in a program of this computer through a local copy. Read and changed on the thread that uses its
/// <see cref="OpenedFileTracker"/> (the UI thread).
/// </summary>
public sealed class OpenedFile
{
    internal OpenedFile(string nasPath, string localPath, NasFileStamp? nasVersion, LocalFileStamp content, bool readOnlyOnNas, DateTimeOffset openedAt)
    {
        NasPath = nasPath;
        LocalPath = localPath;
        NasVersion = nasVersion;
        Synced = content;
        ReadOnlyOnNas = readOnlyOnNas;
        OpenedAt = openedAt;
    }

    public string NasPath { get; }

    public string Name => NasPath[(NasPath.TrimEnd('/').LastIndexOf('/') + 1)..];

    /// <summary>The copy the other program opens.</summary>
    public string LocalPath { get; }

    public OpenedFileState State { get; internal set; }

    /// <summary>The NAS version the copy is based on: downloaded, or written by the last save. Null when the NAS did not report it.</summary>
    public NasFileStamp? NasVersion { get; internal set; }

    /// <summary>The content known to be on the NAS: the downloaded copy, or the last saved snapshot.</summary>
    public LocalFileStamp Synced { get; internal set; }

    /// <summary>When the file was opened the NAS said this account may not write it; the copy was made read-only.</summary>
    public bool ReadOnlyOnNas { get; }

    public DateTimeOffset OpenedAt { get; }

    /// <summary>When a save last succeeded in this session.</summary>
    public DateTimeOffset? SavedAt { get; internal set; }

    /// <summary>The final snapshot of the last save operation, for its outcome text.</summary>
    public OperationSnapshot? LastSave { get; internal set; }

    /// <summary>Why the copy is <see cref="OpenedFileState.Failed"/>, when the save did not even start (the copy could not be read).</summary>
    public Exception? LocalError { get; internal set; }

    /// <summary>True when the NAS may lack what the copy holds (as far as the program has seen it).</summary>
    public bool HasUnsavedChanges => State is OpenedFileState.Changed or OpenedFileState.Saving or OpenedFileState.Conflict
        or OpenedFileState.Failed or OpenedFileState.Uncertain;

    /// <summary>A save of this copy (reading it, or the operation) is in progress; it cannot be removed meanwhile.</summary>
    public bool InSave { get; internal set; }

    /// <summary>The changed stat seen last and since when, to save only a copy that stays the same for <see cref="OpenedFileTracker.SettleTime"/>.</summary>
    internal LocalFileStat? Pending { get; set; }

    internal long PendingSince { get; set; }

    /// <summary>The stat of the version whose save failed or was cancelled: it is not sent again until the copy changes once more.</summary>
    internal LocalFileStat? Declined { get; set; }
}

/// <summary>What a save asked for by the user came to.</summary>
public enum SaveRequestOutcome
{
    /// <summary>An operation ran; its final snapshot says how it ended.</summary>
    Ran,

    /// <summary>The copy holds what the NAS already has: nothing was sent.</summary>
    NothingToSave,

    /// <summary>Another File Station operation holds the gate: nothing was sent.</summary>
    Busy,

    /// <summary>An operation on the same file is running or has an unknown outcome: nothing was sent.</summary>
    Conflict,

    /// <summary>The copy could not be read (gone, changing, unreadable): nothing was sent.</summary>
    LocalProblem,

    /// <summary>A save of this copy is already in progress, or the tracking has ended.</summary>
    NotNow,
}

public sealed record SaveRequestResult(SaveRequestOutcome Outcome, OperationSnapshot? Final = null, TrackedOperation? Other = null, Exception? Error = null);

/// <summary>
/// The NAS files opened in programs of this computer during one session, and the saving of their changes. A copy that changed and then stayed
/// the same for <see cref="SettleTime"/> is saved over its NAS file as an operation of the session, but only when the NAS file is still the
/// version the copy was based on: otherwise nothing is sent and the copy waits for the user (<see cref="OpenedFileState.Conflict"/>). A save
/// whose outcome is unknown, or that failed, is not repeated by itself; a failed one is tried again when the copy changes once more.
/// <para>
/// Not thread-safe: <see cref="PollAsync"/>, <see cref="SaveNowAsync"/> and the rest are called on one thread, and continuations keep the
/// caller's context (no ConfigureAwait(false)), so on the UI thread every change of an entry and every <see cref="Changed"/> happen there.
/// </para>
/// </summary>
public sealed class OpenedFileTracker
{
    /// <summary>How long a changed copy must stay the same before it is saved: an editor may write a file in several steps.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(2);

    private readonly FileStationService _service;
    private readonly OperationRegistry _registry;
    private readonly FileOperationGate _gate;
    private readonly TimeProvider _time;
    private readonly List<OpenedFile> _files = [];
    private readonly List<Task> _saves = [];
    private bool _ended;

    public OpenedFileTracker(FileStationService service, OperationRegistry registry, FileOperationGate gate, LocalCopyStore store, TimeProvider? time = null)
    {
        _service = service;
        _registry = registry;
        _gate = gate;
        Store = store;
        _time = time ?? registry.Time;
    }

    public LocalCopyStore Store { get; }

    public IReadOnlyList<OpenedFile> Files => _files.ToArray();

    public bool IsEnded => _ended;

    /// <summary>An entry was added, removed or changed its state.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// The newest entry of a NAS path, if that file was opened in this session. A file opened again after it changed on the NAS has an entry per
    /// copy: an older copy stays watched, since a program may still show it, and its later changes then meet the newer version as a conflict.
    /// </summary>
    public OpenedFile? Find(string nasPath) => _files.LastOrDefault(f => string.Equals(f.NasPath, nasPath, StringComparison.Ordinal));

    /// <summary>Starts watching a copy just downloaded from <paramref name="nasPath"/>; <paramref name="content"/> is its stamp as downloaded.</summary>
    public OpenedFile Add(string nasPath, string localPath, NasFileStamp? nasVersion, LocalFileStamp content, bool readOnlyOnNas)
    {
        ObjectDisposedException.ThrowIf(_ended, this);
        var file = new OpenedFile(nasPath, localPath, nasVersion, content, readOnlyOnNas, _time.GetUtcNow());
        _files.Add(file);
        RaiseChanged();
        return file;
    }

    /// <summary>Stops watching a copy and, with <paramref name="deleteCopy"/>, deletes it (see <see cref="LocalCopyStore.Delete"/>). False while it is being saved.</summary>
    public bool Remove(OpenedFile file, bool deleteCopy)
    {
        if (file.InSave || !_files.Remove(file))
        {
            return false;
        }

        if (deleteCopy)
        {
            Store.Delete(file.LocalPath);
        }

        RaiseChanged();
        return true;
    }

    /// <summary>
    /// Looks at every copy once: a copy whose length or time changed is noted, and one that has stayed so for <see cref="SettleTime"/> is read
    /// and, if its content differs from what the NAS has, saved. A copy in <see cref="OpenedFileState.Conflict"/> or
    /// <see cref="OpenedFileState.Uncertain"/> waits for the user. Saves run on after this returns.
    /// </summary>
    public void Poll()
    {
        if (_ended)
        {
            return;
        }

        var changed = false;
        foreach (var file in _files.ToList())
        {
            if (file.InSave)
            {
                continue;
            }

            var stat = LocalCopyStore.Stat(file.LocalPath);
            if (stat is null)
            {
                changed |= Set(file, OpenedFileState.Missing);
                file.Pending = null;
                continue;
            }

            if (file.State == OpenedFileState.Missing)
            {
                // An editor that saves by replacing the file can leave a moment without it.
                changed |= Set(file, OpenedFileState.Unchanged);
            }

            if (stat == file.Synced.Stat || stat == file.Declined)
            {
                if (stat == file.Synced.Stat && file.State == OpenedFileState.Changed)
                {
                    changed |= Set(file, OpenedFileState.Unchanged);
                }

                file.Pending = null;
                continue;
            }

            if (file.Pending != stat)
            {
                file.Pending = stat;
                file.PendingSince = _time.GetTimestamp();
                if (file.State is OpenedFileState.Unchanged or OpenedFileState.Failed)
                {
                    file.LocalError = null;
                    changed |= Set(file, OpenedFileState.Changed);
                }

                continue;
            }

            if (_time.GetElapsedTime(file.PendingSince) >= SettleTime && file.State is not (OpenedFileState.Conflict or OpenedFileState.Uncertain))
            {
                Track(SaveAsync(file, replace: false, automatic: true));
            }
        }

        if (changed)
        {
            RaiseChanged();
        }
    }

    /// <summary>
    /// Saves a copy now, at the user's request. With <paramref name="replace"/> the NAS file is overwritten whatever version it has (the answer to
    /// <see cref="OpenedFileState.Conflict"/> or <see cref="OpenedFileState.Uncertain"/>); without it the version is checked as for an automatic save.
    /// </summary>
    public Task<SaveRequestResult> SaveNowAsync(OpenedFile file, bool replace)
    {
        var save = SaveAsync(file, replace, automatic: false);
        Track(save);
        return save;
    }

    /// <summary>Completes when every save started so far has ended (tests; the UI never waits for it).</summary>
    internal Task WhenSavesEndedAsync()
    {
        Task[] running;
        lock (_saves)
        {
            running = [.. _saves];
        }

        return Task.WhenAll(running);
    }

    /// <summary>
    /// The copies whose content the NAS may lack, looked at now: an entry already known to have changes, or a copy whose content differs from the
    /// one last synced although no poll has seen it yet (an editor saved a moment ago). A copy that cannot be read counts as changed.
    /// </summary>
    public IReadOnlyList<OpenedFile> Unsaved() => _files.Where(Unsaved).ToList();

    private static bool Unsaved(OpenedFile file)
    {
        if (file.HasUnsavedChanges)
        {
            return true;
        }

        var stat = LocalCopyStore.Stat(file.LocalPath);
        if (stat is null || stat == file.Synced.Stat)
        {
            return false;
        }

        try
        {
            return !LocalCopyStore.Fingerprint(file.LocalPath).SameContent(file.Synced);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// Ends the tracking with the session: nothing is looked at or saved any more. Copies without unsaved changes are deleted (a file another program
    /// holds open stays); copies the NAS may lack are kept and returned, so the user can be told where they are.
    /// </summary>
    public IReadOnlyList<OpenedFile> End()
    {
        if (_ended)
        {
            return [];
        }

        var kept = Unsaved();
        _ended = true;
        foreach (var file in _files.Except(kept))
        {
            Store.Delete(file.LocalPath);
        }

        _files.Clear();
        return kept;
    }

    private void Track(Task save)
    {
        lock (_saves)
        {
            _saves.RemoveAll(t => t.IsCompleted);
            _saves.Add(save);
        }
    }

    /// <summary>One save: snapshot, check against what the NAS has, the operation, and the new state. Never throws.</summary>
    private async Task<SaveRequestResult> SaveAsync(OpenedFile file, bool replace, bool automatic)
    {
        if (_ended || file.InSave || !_files.Contains(file))
        {
            return new SaveRequestResult(SaveRequestOutcome.NotNow);
        }

        file.InSave = true;
        var staging = LocalCopyStore.StagingPath(file.LocalPath);
        var stagingUsed = false;
        try
        {
            LocalFileStamp content;
            try
            {
                content = await Task.Run(() => LocalCopyStore.Snapshot(file.LocalPath, staging));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (_ended)
                {
                    return new SaveRequestResult(SaveRequestOutcome.NotNow);
                }

                if (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    Set(file, OpenedFileState.Missing);
                }
                else if (!automatic)
                {
                    // An automatic save of a copy that is being written or locked waits for the next poll; the user's request is answered now.
                    file.LocalError = ex;
                }

                RaiseChanged();
                return new SaveRequestResult(SaveRequestOutcome.LocalProblem, Error: ex);
            }

            stagingUsed = true;
            if (_ended)
            {
                return new SaveRequestResult(SaveRequestOutcome.NotNow);
            }

            file.Pending = null;
            if (content.SameContent(file.Synced) && (!replace || file.State is OpenedFileState.Unchanged))
            {
                // The same bytes as on the NAS (an editor that only touched the file, or changes that were undone).
                file.Synced = content;
                file.Declined = null;
                if (file.State is OpenedFileState.Changed or OpenedFileState.Failed or OpenedFileState.Conflict)
                {
                    file.LocalError = null;
                    Set(file, OpenedFileState.Unchanged);
                }

                RaiseChanged();
                return new SaveRequestResult(SaveRequestOutcome.NothingToSave);
            }

            if (automatic && file.State is OpenedFileState.Conflict or OpenedFileState.Uncertain)
            {
                return new SaveRequestResult(SaveRequestOutcome.NotNow);
            }

            var lease = _gate.TryEnter("save");
            if (lease is null)
            {
                // The change waits: the next poll that finds the gate free saves it, without waiting for the copy to settle again.
                file.Pending = content.Stat;
                if (file.State is OpenedFileState.Unchanged or OpenedFileState.Failed)
                {
                    Set(file, OpenedFileState.Changed);
                }

                RaiseChanged();

                return new SaveRequestResult(SaveRequestOutcome.Busy);
            }

            using (lease)
            {
                var receipt = new SaveCopyReceipt();
                var start = _registry.TryStart(_service.SaveCopyOperation(staging, file.NasPath, file.NasVersion, replace, receipt));
                if (start.Operation is not { } operation)
                {
                    if (start.Refusal == OperationStartRefusal.ConflictUncertain)
                    {
                        // An earlier operation on this file may or may not have taken effect: the user decides.
                        Set(file, OpenedFileState.Uncertain);
                        RaiseChanged();
                    }

                    return new SaveRequestResult(SaveRequestOutcome.Conflict, Other: start.Conflict);
                }

                var previous = file.State;
                file.LocalError = null;
                Set(file, OpenedFileState.Saving);
                RaiseChanged();
                var final = await operation.WhenSettledAsync();
                if (_ended)
                {
                    return new SaveRequestResult(SaveRequestOutcome.Ran, final);
                }

                file.LastSave = final;
                switch (final.State)
                {
                    case OperationState.Succeeded:
                        file.Synced = content;
                        file.NasVersion = receipt.NewVersion;
                        file.SavedAt = _time.GetUtcNow();
                        file.Declined = null;
                        Set(file, OpenedFileState.Unchanged);
                        break;
                    case OperationState.Failed when final.Error is NasFileChangedException:
                        Set(file, OpenedFileState.Conflict);
                        break;
                    case OperationState.Failed:
                        file.Declined = content.Stat;
                        Set(file, OpenedFileState.Failed);
                        break;
                    case OperationState.CancelledConfirmed:
                        // Nothing or an interrupted part was sent and the NAS file is as it was: this version waits for the next change or the user.
                        file.Declined = content.Stat;
                        Set(file, previous is OpenedFileState.Conflict or OpenedFileState.Uncertain ? previous : OpenedFileState.Failed);
                        break;
                    default:
                        Set(file, OpenedFileState.Uncertain);
                        break;
                }

                RaiseChanged();
                return new SaveRequestResult(SaveRequestOutcome.Ran, final);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // An unexpected failure of the program: the copy keeps its changes and is shown as failed.
            if (!_ended)
            {
                file.LocalError = ex;
                Set(file, OpenedFileState.Failed);
                RaiseChanged();
            }

            return new SaveRequestResult(SaveRequestOutcome.LocalProblem, Error: ex);
        }
        finally
        {
            file.InSave = false;
            if (stagingUsed)
            {
                LocalCopyStore.TryDeleteFile(staging);
            }
        }
    }

    private static bool Set(OpenedFile file, OpenedFileState state)
    {
        if (file.State == state)
        {
            return false;
        }

        file.State = state;
        return true;
    }

    private void RaiseChanged()
    {
        if (!_ended)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}

/// <summary>What a finished save learned: the NAS version it wrote, for the version check of the next save.</summary>
public sealed class SaveCopyReceipt
{
    /// <summary>The stamp read right after the upload; null when it could not be read (the next save then cannot confirm the version and asks).</summary>
    public NasFileStamp? NewVersion { get; internal set; }
}
