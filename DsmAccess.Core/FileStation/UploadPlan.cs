using System.IO.Enumeration;

namespace DsmAccess.Core.FileStation;

/// <summary>
/// A local file and the NAS folder it goes to. <see cref="Boundary"/> is the final path of the selected folder it was found in (or of
/// the selected file itself): when it is sent, the opened file must still lie inside it (<see cref="LockedUploadSource"/>).
/// </summary>
/// <remarks>
/// Memory per planned file is kept small (measured 2026-11-21): the local and NAS folder paths are strings shared by every file of a
/// folder, the file keeps only its own name; <see cref="LocalPath"/> is built when it is needed.
/// </remarks>
public sealed record UploadFile(string LocalFolder, string Name, string RemoteFolder, long Size, string? Boundary = null)
{
    public string LocalPath => System.IO.Path.Join(LocalFolder, Name);
}

/// <summary>An (empty) folder that has to be created on the NAS.</summary>
public sealed record UploadFolder(string RemoteParent, string Name);

/// <summary>A local item that is not uploaded, with the NAS path it would have had and the reason.</summary>
public sealed record UploadSkip(string LocalPath, string RemotePath, UploadSkipReason Reason);

/// <summary>
/// Bounds of one upload plan: the plan never grows without limit with the selected data. Reaching either bound
/// refuses the whole plan before anything is sent, so a part of the selected tree is never uploaded as if it were all of it.
/// </summary>
public sealed record UploadPlanOptions
{
    /// <summary>
    /// Files, folders and skipped items together. Chosen from a measurement: about 150 bytes per planned file
    /// are held for the whole session, so the bound keeps one upload near 150 MB.
    /// </summary>
    public int MaxEntries { get; init; } = 1_000_000;

    /// <summary>
    /// Folder levels below a selected folder. Not a safety bound any more (links are not followed, the walk is not recursive, memory is
    /// bounded by <see cref="MaxEntries"/>): a sanity bound far beyond real trees.
    /// </summary>
    public int MaxDepth { get; init; } = 256;

    /// <summary>Test hook: called with each folder before it is listed.</summary>
    internal Action<string>? BeforeListing { get; init; }

    public static UploadPlanOptions Default { get; } = new();
}

/// <summary>
/// Expands files and folders (e.g. from the Windows clipboard) into a flat upload plan.
/// <list type="bullet">
/// <item>Reparse points (symbolic links, junctions, mount points, cloud placeholders and any other reparse point) are never followed, at
/// any depth, selected roots included; each one is reported as <see cref="UploadSkipReason.Link"/>. Hard links are ordinary files.</item>
/// <item>Missing, unreadable and vanishing items are reported, never ignored silently.</item>
/// <item>The tree is walked iteratively (no recursion) and checks cancellation for every entry; more than
/// <see cref="UploadPlanOptions.MaxEntries"/> entries, a folder deeper than <see cref="UploadPlanOptions.MaxDepth"/> levels or a byte total
/// beyond <see cref="long"/> refuse the whole plan.</item>
/// <item>A selected folder or subfolder with nothing to upload below it (empty, or only skipped items) is created as an empty folder.</item>
/// </list>
/// </summary>
public sealed class UploadPlan
{
    private UploadPlan(List<UploadFile> files, List<UploadFolder> folders, List<UploadSkip> skipped, long totalBytes)
    {
        Files = files;
        EmptyFolders = folders;
        Skipped = skipped;
        TotalBytes = totalBytes;
    }

    public IReadOnlyList<UploadFile> Files { get; }

    public IReadOnlyList<UploadFolder> EmptyFolders { get; }

    /// <summary>Items found during planning that are not uploaded, with their reason.</summary>
    public IReadOnlyList<UploadSkip> Skipped { get; }

    public long TotalBytes { get; }

    public static string JoinRemote(string folder, string name) => folder.TrimEnd('/') + "/" + name;

    /// <summary>Adds a file size to a total; beyond <see cref="long.MaxValue"/> the plan is refused.</summary>
    internal static long AddBytes(long total, long size)
    {
        try
        {
            return checked(total + size);
        }
        catch (OverflowException)
        {
            throw new UploadPlanTooLargeException(UploadPlanLimit.TotalBytes, long.MaxValue);
        }
    }

    /// <exception cref="OperationCanceledException">Cancelled while listing; nothing was sent.</exception>
    /// <exception cref="UploadPlanTooLargeException">More entries than allowed, or an impossible byte total.</exception>
    public static UploadPlan Build(IEnumerable<string> localPaths, string remoteFolder, UploadPlanOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= UploadPlanOptions.Default;
        var builder = new Builder(options, cancellationToken);
        foreach (var path in localPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            builder.AddRoot(path, remoteFolder);
        }

        builder.Walk();
        return builder.Finish();
    }

    private sealed class Builder(UploadPlanOptions options, CancellationToken cancellationToken)
    {
        private static readonly EnumerationOptions Listing = new()
        {
            AttributesToSkip = 0, // hidden and system files are part of the selected tree
            IgnoreInaccessible = false,
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
            MatchType = MatchType.Win32,
        };

        private readonly List<UploadFile> _files = [];
        private readonly List<UploadSkip> _skipped = [];
        private readonly List<Node> _folders = [];
        private readonly Stack<int> _pending = new();
        private long _total;
        private int _entries;

        /// <summary>A listed folder: its NAS place, its parent node and whether anything below it is uploaded.</summary>
        private sealed class Node(string localPath, string remoteParent, string name, int parent, int depth, string boundary)
        {
            public string LocalPath { get; } = localPath;
            public string RemoteParent { get; } = remoteParent;
            public string Name { get; } = name;

            /// <summary>Built once: every file and subfolder of this folder shares this one string (memory per planned file).</summary>
            public string Remote { get; } = JoinRemote(remoteParent, name);
            public int Parent { get; } = parent;
            public int Depth { get; } = depth;
            public string Boundary { get; } = boundary;
            public bool Listed { get; set; }
            public bool HasContent { get; set; }
            public bool HasListedChild { get; set; }
        }

        public void AddRoot(string path, string remoteFolder)
        {
            string full;
            try
            {
                full = Path.GetFullPath(path);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                Skip(path, JoinRemote(remoteFolder, path), UploadSkipReason.Missing);
                return;
            }

            var trimmed = full.Length > 3 ? full.TrimEnd('\\', '/') : full;
            var name = Path.GetFileName(trimmed);
            if (name.Length == 0)
            {
                name = trimmed.TrimEnd('\\', '/', ':'); // a drive root ("C:\") becomes "C"
            }

            var remote = JoinRemote(remoteFolder, name);
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(trimmed);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                Skip(trimmed, remote, UploadSkipReason.Missing);
                return;
            }
            catch (UnauthorizedAccessException)
            {
                Skip(trimmed, remote, UploadSkipReason.AccessDenied);
                return;
            }
            catch (IOException)
            {
                Skip(trimmed, remote, UploadSkipReason.Unreadable);
                return;
            }

            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                Skip(trimmed, remote, UploadSkipReason.Link); // a selected link is not followed either
                return;
            }

            var directory = (attributes & FileAttributes.Directory) != 0;
            string? boundary;
            try
            {
                boundary = LockedUploadSource.BoundaryOf(trimmed, directory);
            }
            catch (UploadSourceException ex)
            {
                Skip(trimmed, remote, ex.Reason == UploadSkipReason.Disappeared ? UploadSkipReason.Missing : ex.Reason);
                return;
            }

            if (boundary is null)
            {
                Skip(trimmed, remote, UploadSkipReason.Link); // became a link after its attributes were read
                return;
            }

            if (directory)
            {
                AddFolder(new Node(trimmed, remoteFolder, name, -1, 0, boundary));
            }
            else
            {
                long size;
                try
                {
                    size = new FileInfo(trimmed).Length;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Skip(trimmed, remote, ex is UnauthorizedAccessException ? UploadSkipReason.AccessDenied : UploadSkipReason.Disappeared);
                    return;
                }

                AddFile(new UploadFile(Path.GetDirectoryName(trimmed) ?? trimmed, Path.GetFileName(trimmed), remoteFolder, size, boundary), -1);
            }
        }

        /// <summary>Lists the folders depth-first with an explicit stack: the depth of the tree cannot exhaust the call stack.</summary>
        public void Walk()
        {
            while (_pending.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var index = _pending.Pop();
                var folder = _folders[index];
                options.BeforeListing?.Invoke(folder.LocalPath);

                // Read the whole listing first; a folder that fails half-way contributes nothing but its skip. Only the name, size and
                // kind of each entry are kept (no FileInfo objects), so even a folder with very many files costs little while listed.
                var entries = new List<Entry>();
                try
                {
                    var listing = new FileSystemEnumerable<Entry>(
                        folder.LocalPath,
                        (ref FileSystemEntry e) => new Entry(
                            e.FileName.ToString(), e.Length, e.IsDirectory, (e.Attributes & FileAttributes.ReparsePoint) != 0),
                        Listing);
                    foreach (var entry in listing)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        Count();
                        entries.Add(entry);
                    }
                }
                catch (DirectoryNotFoundException)
                {
                    Unlist(index, UploadSkipReason.Disappeared);
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    Unlist(index, UploadSkipReason.AccessDenied);
                    continue;
                }
                catch (IOException ex) when (ex is not UploadPlanTooLargeException)
                {
                    Unlist(index, UploadSkipReason.Unreadable);
                    continue;
                }

                folder.Listed = true;
                if (folder.Parent >= 0)
                {
                    _folders[folder.Parent].HasListedChild = true;
                }

                foreach (var entry in entries)
                {
                    if (entry.IsReparsePoint)
                    {
                        Skip(Path.Join(folder.LocalPath, entry.Name), JoinRemote(folder.Remote, entry.Name), UploadSkipReason.Link, counted: true);
                    }
                    else if (entry.IsDirectory)
                    {
                        var local = Path.Join(folder.LocalPath, entry.Name);
                        if (folder.Depth + 1 > options.MaxDepth)
                        {
                            // The whole plan is refused, as for too many entries: never a part of the tree.
                            throw new UploadPlanTooLargeException(UploadPlanLimit.Depth, options.MaxDepth, local);
                        }

                        AddFolder(new Node(local, folder.Remote, entry.Name, index, folder.Depth + 1, folder.Boundary), counted: true);
                    }
                    else
                    {
                        AddFile(new UploadFile(folder.LocalPath, entry.Name, folder.Remote, entry.Length, folder.Boundary), index, counted: true);
                    }
                }
            }
        }

        /// <summary>What the plan needs of one listed entry.</summary>
        private readonly record struct Entry(string Name, long Length, bool IsDirectory, bool IsReparsePoint);
        public UploadPlan Finish()
        {
            // A listed folder with nothing uploaded below it and no listed subfolder is created explicitly (its subfolder, if any, was
            // skipped). Creating these leaves with force_parent also creates every empty ancestor.
            var empty = _folders
                .Where(f => f.Listed && !f.HasContent && !f.HasListedChild)
                .Select(f => new UploadFolder(f.RemoteParent, f.Name))
                .ToList();
            return new UploadPlan(_files, empty, _skipped, _total);
        }

        private void AddFolder(Node node, bool counted = false)
        {
            if (!counted)
            {
                Count();
            }

            _folders.Add(node);
            _pending.Push(_folders.Count - 1);
        }

        private void AddFile(UploadFile file, int folder, bool counted = false)
        {
            if (!counted)
            {
                Count();
            }

            _total = AddBytes(_total, file.Size);
            _files.Add(file);
            for (var i = folder; i >= 0 && !_folders[i].HasContent; i = _folders[i].Parent)
            {
                _folders[i].HasContent = true;
            }
        }

        private void Skip(string localPath, string remotePath, UploadSkipReason reason, bool counted = false)
        {
            if (!counted)
            {
                Count();
            }

            _skipped.Add(new UploadSkip(localPath, remotePath, reason));
        }

        /// <summary>A folder whose listing failed: reported, and not created (its content is unknown).</summary>
        private void Unlist(int index, UploadSkipReason reason)
        {
            var folder = _folders[index];
            _skipped.Add(new UploadSkip(folder.LocalPath, folder.Remote, reason));
        }

        private void Count()
        {
            if (++_entries > options.MaxEntries)
            {
                throw new UploadPlanTooLargeException(UploadPlanLimit.Entries, options.MaxEntries);
            }
        }
    }
}
