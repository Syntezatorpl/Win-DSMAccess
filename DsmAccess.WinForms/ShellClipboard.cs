using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using DsmAccess.Core.FileStation;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;
using ComStream = System.Runtime.InteropServices.ComTypes.IStream;

namespace DsmAccess.WinForms;

/// <summary>The clipboard formats the program offers or reads, registered once per process.</summary>
internal static class ShellFormats
{
    public static readonly short FileGroupDescriptor = Register("FileGroupDescriptorW");
    public static readonly short FileContents = Register("FileContents");
    public static readonly short PreferredDropEffect = Register("Preferred DropEffect");
    public static readonly short PerformedDropEffect = Register("Performed DropEffect");
    public static readonly short LogicalPerformedDropEffect = Register("Logical Performed DropEffect");
    public static readonly short PasteSucceeded = Register("Paste Succeeded");

    /// <summary>Clipboard history, cloud clipboard and clipboard monitors leave the content alone: it names files of the NAS, not text to keep.</summary>
    public static readonly short ExcludeFromMonitors = Register("ExcludeClipboardContentFromMonitorProcessing");
    public static readonly short CanIncludeInHistory = Register("CanIncludeInClipboardHistory");
    public static readonly short CanUploadToCloud = Register("CanUploadToCloudClipboard");

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterClipboardFormatW(string format);

    private static short Register(string name) => unchecked((short)(ushort)RegisterClipboardFormatW(name));
}

/// <summary>
/// The FILEGROUPDESCRIPTORW block that tells File Explorer which files and folders a paste creates: one FILEDESCRIPTORW of 592 bytes per
/// entry after a 4-byte count, with the path relative to the target folder, the attributes, the modification time and, for a file, its size
/// (Explorer shows its progress and the program checks every file against it).
/// </summary>
internal static class FileGroupDescriptor
{
    public const int EntrySize = 592;
    private const int NameOffset = 72;
    private const int NameChars = 260;
    private const uint FdAttributes = 0x4;
    private const uint FdWritesTime = 0x20;
    private const uint FdFileSize = 0x40;
    private const uint FdProgressUi = 0x4000;
    private const uint FdUnicode = 0x80000000;
    private const uint FileAttributeDirectory = 0x10;
    private const uint FileAttributeNormal = 0x80;

    public static byte[] Build(ExportPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var bytes = new byte[4 + (plan.Entries.Count * EntrySize)];
        BitConverter.TryWriteBytes(bytes.AsSpan(0, 4), (uint)plan.Entries.Count);
        for (var i = 0; i < plan.Entries.Count; i++)
        {
            var entry = plan.Entries[i];
            var at = bytes.AsSpan(4 + (i * EntrySize), EntrySize);
            var flags = FdAttributes | FdProgressUi | FdUnicode | (entry.IsDirectory ? 0 : FdFileSize) | (entry.Modified is null ? 0 : FdWritesTime);
            BitConverter.TryWriteBytes(at[..4], flags);
            BitConverter.TryWriteBytes(at.Slice(36, 4), entry.IsDirectory ? FileAttributeDirectory : FileAttributeNormal);
            if (entry.Modified is { } modified)
            {
                BitConverter.TryWriteBytes(at.Slice(56, 8), modified.ToFileTime());
            }

            if (!entry.IsDirectory)
            {
                BitConverter.TryWriteBytes(at.Slice(64, 4), (uint)(entry.Size >> 32));
                BitConverter.TryWriteBytes(at.Slice(68, 4), (uint)(entry.Size & 0xFFFFFFFF));
            }

            // The plan keeps every relative path within 259 characters, so the terminator always fits.
            var name = entry.RelativePath.Length < NameChars ? entry.RelativePath : entry.RelativePath[..(NameChars - 1)];
            Encoding.Unicode.GetBytes(name, at.Slice(NameOffset, NameChars * 2));
        }

        return bytes;
    }
}

/// <summary>Moveable global memory for STGMEDIUM (the receiver frees it with ReleaseStgMedium).</summary>
internal static class GlobalMemory
{
    private const uint GmemMoveable = 0x0002;
    private const uint GmemZeroInit = 0x0040;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern UIntPtr GlobalSize(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr memory);

    public static IntPtr From(byte[] bytes)
    {
        var memory = GlobalAlloc(GmemMoveable | GmemZeroInit, (UIntPtr)Math.Max(1, bytes.Length));
        if (memory == IntPtr.Zero)
        {
            throw new OutOfMemoryException();
        }

        var pointer = GlobalLock(memory);
        if (pointer == IntPtr.Zero)
        {
            GlobalFree(memory);
            throw new OutOfMemoryException();
        }

        try
        {
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
        }
        finally
        {
            GlobalUnlock(memory);
        }

        return memory;
    }

    public static IntPtr FromDword(uint value) => From(BitConverter.GetBytes(value));

    /// <summary>The first 4 bytes of a global memory block as a DWORD; null when the block is smaller.</summary>
    public static uint? ReadDword(IntPtr memory)
    {
        if (memory == IntPtr.Zero || (ulong)GlobalSize(memory) < 4)
        {
            return null;
        }

        var pointer = GlobalLock(memory);
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return (uint)Marshal.ReadInt32(pointer);
        }
        finally
        {
            GlobalUnlock(memory);
        }
    }
}

/// <summary>IDataObjectAsyncCapability: lets File Explorer extract the files on its own background thread and report the end of the paste.</summary>
[ComImport]
[Guid("3D8B0590-F691-11d2-8EA9-006097DF5BD4")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDataObjectAsyncCapability
{
    [PreserveSig]
    int SetAsyncMode(int doOpAsync);

    [PreserveSig]
    int GetAsyncMode(out int isOpAsync);

    [PreserveSig]
    int StartOperation(IntPtr bindContext);

    [PreserveSig]
    int InOperation(out int inAsyncOp);

    [PreserveSig]
    int EndOperation(int result, IntPtr bindContext, uint effects);
}

/// <summary>
/// The clipboard content of items copied or cut in the program. For File Explorer it holds virtual files (FileGroupDescriptorW and
/// FileContents): Explorer creates the folders and reads each file through <see cref="ExportComStream"/>, which streams it from the NAS.
/// "Preferred DropEffect" says copy or move; after a move Explorer reports the completed paste ("Paste Succeeded", or the end of the
/// asynchronous extraction), and only then <see cref="ClipboardExport"/> deletes the originals that were handed over. The program itself
/// recognises its own content (<see cref="NasClipboard"/>) and pastes it on the NAS without this object.
/// </summary>
internal sealed class NasDataObject(ClipboardExport export, Action<Exception>? descriptionFailed = null, Action? movePasted = null)
    : ComDataObject, IDataObjectAsyncCapability
{
    private const int SOk = 0;
    private const int SFalse = 1;
    private const int ENotImpl = unchecked((int)0x80004001);
    private const int EFail = unchecked((int)0x80004005);
    private const int DvEFormatEtc = unchecked((int)0x80040064);
    private const int DvELindex = unchecked((int)0x80040068);
    private const int DvETymed = unchecked((int)0x80040069);
    private const int DvEDvAspect = unchecked((int)0x8004006B);
    private const int OleEAdviseNotSupported = unchecked((int)0x80040003);
    private const int DataSSameFormatEtc = 0x00040130;

    private bool _async = true;
    private bool _inOperation;

    public ClipboardExport Export { get; } = export;

    private static FORMATETC Format(short format, TYMED tymed) =>
        new() { cfFormat = format, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, ptd = IntPtr.Zero, tymed = tymed };

    private static readonly FORMATETC[] Offered =
    [
        Format(ShellFormats.FileGroupDescriptor, TYMED.TYMED_HGLOBAL),
        Format(ShellFormats.FileContents, TYMED.TYMED_ISTREAM),
        Format(ShellFormats.PreferredDropEffect, TYMED.TYMED_HGLOBAL),
        Format(ShellFormats.ExcludeFromMonitors, TYMED.TYMED_HGLOBAL),
        Format(ShellFormats.CanIncludeInHistory, TYMED.TYMED_HGLOBAL),
        Format(ShellFormats.CanUploadToCloud, TYMED.TYMED_HGLOBAL),
    ];

    private static int Check(ref FORMATETC format)
    {
        if (format.dwAspect != DVASPECT.DVASPECT_CONTENT)
        {
            return DvEDvAspect;
        }

        foreach (var offered in Offered)
        {
            if (offered.cfFormat == format.cfFormat)
            {
                return (format.tymed & offered.tymed) != 0 ? SOk : DvETymed;
            }
        }

        return DvEFormatEtc;
    }

    public void GetData(ref FORMATETC format, out STGMEDIUM medium)
    {
        medium = default;
        var check = Check(ref format);
        if (check != SOk)
        {
            throw new COMException(null, check);
        }

        if (format.cfFormat == ShellFormats.FileGroupDescriptor)
        {
            ExportPlan plan;
            try
            {
                plan = Export.WaitForPlan();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                descriptionFailed?.Invoke(ex);
                throw new COMException(null, EFail);
            }

            medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = GlobalMemory.From(FileGroupDescriptor.Build(plan)) };
            return;
        }

        if (format.cfFormat == ShellFormats.FileContents)
        {
            ExportFileReader reader;
            try
            {
                reader = Export.OpenFile(format.lindex);
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new COMException(null, DvELindex);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                throw new COMException(null, EFail);
            }

            medium = new STGMEDIUM
            {
                tymed = TYMED.TYMED_ISTREAM,
                unionmember = Marshal.GetComInterfaceForObject(new ExportComStream(reader), typeof(ComStream)),
            };
            return;
        }

        uint value = format.cfFormat == ShellFormats.PreferredDropEffect ? (uint)Export.PreferredEffect : 0;
        medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL, unionmember = GlobalMemory.FromDword(value) };
    }

    public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) => throw new COMException(null, ENotImpl);

    public int QueryGetData(ref FORMATETC format) => Check(ref format);

    public int GetCanonicalFormatEtc(ref FORMATETC formatIn, out FORMATETC formatOut)
    {
        formatOut = formatIn;
        formatOut.ptd = IntPtr.Zero;
        return DataSSameFormatEtc;
    }

    /// <summary>
    /// Windows reports what the paste did. Only these reports are kept; any other format is refused, and a refused medium stays the caller's.
    /// </summary>
    public void SetData(ref FORMATETC formatIn, ref STGMEDIUM medium, bool release)
    {
        if (medium.tymed != TYMED.TYMED_HGLOBAL
            || (formatIn.cfFormat != ShellFormats.PasteSucceeded && formatIn.cfFormat != ShellFormats.PerformedDropEffect
                && formatIn.cfFormat != ShellFormats.LogicalPerformedDropEffect))
        {
            throw new COMException(null, ENotImpl);
        }

        var effect = (PasteEffect)(GlobalMemory.ReadDword(medium.unionmember) ?? 0);
        if (release)
        {
            ReleaseStgMedium(ref medium);
        }

        if (formatIn.cfFormat == ShellFormats.PasteSucceeded)
        {
            Export.ReportPasteEnded(true, effect);
            MovePasted(true, effect);
        }
        else if (formatIn.cfFormat == ShellFormats.PerformedDropEffect)
        {
            Export.ReportPerformedEffect(effect);
        }
    }

    public IEnumFORMATETC EnumFormatEtc(DATADIR direction) =>
        direction == DATADIR.DATADIR_GET ? new FormatEnumerator(Offered) : throw new COMException(null, ENotImpl);

    public int DAdvise(ref FORMATETC pFormatetc, ADVF advf, IAdviseSink adviseSink, out int connection)
    {
        connection = 0;
        return OleEAdviseNotSupported;
    }

    public void DUnadvise(int connection) => throw new COMException(null, OleEAdviseNotSupported);

    public int EnumDAdvise(out IEnumSTATDATA enumAdvise)
    {
        enumAdvise = null!;
        return OleEAdviseNotSupported;
    }

    public int SetAsyncMode(int doOpAsync)
    {
        _async = doOpAsync != 0;
        return SOk;
    }

    public int GetAsyncMode(out int isOpAsync)
    {
        isOpAsync = _async ? 1 : 0;
        return SOk;
    }

    public int StartOperation(IntPtr bindContext)
    {
        _inOperation = true;
        Export.ReportPasteStarted();
        return SOk;
    }

    public int InOperation(out int inAsyncOp)
    {
        inAsyncOp = _inOperation ? 1 : 0;
        return SOk;
    }

    public int EndOperation(int result, IntPtr bindContext, uint effects)
    {
        _inOperation = false;
        Export.ReportPasteEnded(result >= 0, (PasteEffect)effects);
        MovePasted(result >= 0, (PasteEffect)effects);
        return SOk;
    }

    /// <summary>A cut that Windows pasted as a move leaves the clipboard, as after a cut and paste in File Explorer: it cannot be pasted twice.</summary>
    private void MovePasted(bool succeeded, PasteEffect effect)
    {
        if (succeeded && Export.Move && effect.HasFlag(PasteEffect.Move))
        {
            movePasted?.Invoke();
        }
    }

    [DllImport("ole32.dll")]
    private static extern void ReleaseStgMedium(ref STGMEDIUM medium);

    private sealed class FormatEnumerator(FORMATETC[] formats) : IEnumFORMATETC
    {
        private int _position;

        public int Next(int celt, FORMATETC[] rgelt, int[]? pceltFetched)
        {
            var fetched = 0;
            while (fetched < celt && _position < formats.Length && fetched < rgelt.Length)
            {
                rgelt[fetched++] = formats[_position++];
            }

            if (pceltFetched is { Length: > 0 })
            {
                pceltFetched[0] = fetched;
            }

            return fetched == celt ? SOk : SFalse;
        }

        public int Skip(int celt)
        {
            _position = Math.Min(formats.Length, _position + celt);
            return _position < formats.Length ? SOk : SFalse;
        }

        public int Reset()
        {
            _position = 0;
            return SOk;
        }

        public void Clone(out IEnumFORMATETC newEnum) => newEnum = new FormatEnumerator(formats) { _position = _position };
    }
}

/// <summary>
/// One file of a paste in File Explorer, read forward only. A failed or cut transfer fails the read (STG_E_READFAULT), so Explorer reports
/// an error instead of keeping a shorter file.
/// </summary>
internal sealed class ExportComStream(ExportFileReader reader) : ComStream
{
    private const int StgEInvalidFunction = unchecked((int)0x80030001);
    private const int StgEReadFault = unchecked((int)0x8003001E);
    private const int StgEAccessDenied = unchecked((int)0x80030005);
    private const int SeekSet = 0;
    private const int SeekCur = 1;

    public void Read(byte[] pv, int cb, IntPtr pcbRead)
    {
        int read;
        try
        {
            read = reader.Read(pv.AsSpan(0, Math.Min(cb, pv.Length)));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new COMException(null, StgEReadFault);
        }

        if (pcbRead != IntPtr.Zero)
        {
            Marshal.WriteInt32(pcbRead, read);
        }
    }

    public void Seek(long dlibMove, int dwOrigin, IntPtr plibNewPosition)
    {
        // Only a "where am I" query or a seek to the current position: the bytes come from the network in order.
        var target = dwOrigin switch
        {
            SeekSet => dlibMove,
            SeekCur => reader.Position + dlibMove,
            _ => -1,
        };
        if (target != reader.Position)
        {
            throw new COMException(null, StgEInvalidFunction);
        }

        if (plibNewPosition != IntPtr.Zero)
        {
            Marshal.WriteInt64(plibNewPosition, reader.Position);
        }
    }

    public void Stat(out STATSTG pstatstg, int grfStatFlag)
    {
        var modified = reader.Entry.Modified is { } m ? m.ToFileTime() : 0;
        pstatstg = new STATSTG
        {
            type = 2, // STGTY_STREAM
            cbSize = reader.Entry.Size,
            grfMode = 0, // STGM_READ
            pwcsName = (grfStatFlag & 1) != 0 ? null! : reader.Entry.Name, // STATFLAG_NONAME
            mtime = new System.Runtime.InteropServices.ComTypes.FILETIME { dwLowDateTime = (int)(modified & 0xFFFFFFFF), dwHighDateTime = (int)(modified >> 32) },
        };
    }

    public void Write(byte[] pv, int cb, IntPtr pcbWritten) => throw new COMException(null, StgEAccessDenied);

    public void SetSize(long libNewSize) => throw new COMException(null, StgEAccessDenied);

    public void CopyTo(ComStream pstm, long cb, IntPtr pcbRead, IntPtr pcbWritten) => throw new COMException(null, StgEInvalidFunction);

    public void Commit(int grfCommitFlags)
    {
    }

    public void Revert()
    {
    }

    public void LockRegion(long libOffset, long cb, int dwLockType) => throw new COMException(null, StgEInvalidFunction);

    public void UnlockRegion(long libOffset, long cb, int dwLockType) => throw new COMException(null, StgEInvalidFunction);

    public void Clone(out ComStream ppstm) => throw new COMException(null, StgEInvalidFunction);
}

/// <summary>
/// A thread that owns the program's clipboard content. File Explorer calls the data object on the thread that put it on the clipboard and
/// waits there while each file streams from the NAS; on its own thread that wait never freezes the program's windows.
/// </summary>
internal sealed class ClipboardOwnerThread : IDisposable
{
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private Control? _invoker;

    public ClipboardOwnerThread()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "DSM Access clipboard" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait();
    }

    private void Run()
    {
        Application.OleRequired();
        _invoker = new Control();
        _invoker.CreateControl();
        _ = _invoker.Handle;
        _ready.Set();
        Application.Run();
        _invoker.Dispose();
    }

    /// <summary>Runs <paramref name="action"/> on the clipboard thread; the caller does not wait.</summary>
    public void Post(Action action) => _invoker!.BeginInvoke(action);

    /// <summary>Runs <paramref name="action"/> on the clipboard thread and waits at most <paramref name="timeout"/>; false when it did not finish.</summary>
    public bool Run(Action action, TimeSpan timeout)
    {
        // Not a disposable event: after a timeout the action may still finish and signal it.
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _invoker!.BeginInvoke(() =>
        {
            try
            {
                action();
            }
            finally
            {
                done.TrySetResult();
            }
        });
        return done.Task.Wait(timeout);
    }

    public void Dispose()
    {
        try
        {
            _invoker?.BeginInvoke(Application.ExitThread);
        }
        catch (InvalidOperationException)
        {
            // the thread has ended already
        }

        _ready.Dispose();
    }
}

/// <summary>
/// The NAS items on the Windows clipboard, one set per session. Copy and Cut in the Files window put them there; Paste in a NAS folder
/// takes them from here while the clipboard still holds them, and File Explorer pastes them as files. When the clipboard gets other
/// content, the set stays alive until its running paste in Explorer ends. The end of the session empties the clipboard if it still holds
/// the set, because NAS items cannot be pasted without the session.
/// </summary>
internal sealed class NasClipboard(IExportSource source, Core.Operations.OperationRegistry operations, Action<ClipboardExport, Exception>? descriptionFailed = null)
    : IDisposable
{
    private static readonly TimeSpan EndWait = TimeSpan.FromSeconds(2);
    private readonly object _lock = new();
    private readonly List<ClipboardExport> _retired = [];
    private ClipboardOwnerThread? _thread;
    private ClipboardExport? _current;
    private NasDataObject? _object;
    private IntPtr _owner;
    private bool _pending;
    private bool _disposed;

    /// <summary>
    /// Puts <paramref name="items"/> on the clipboard (copy, or cut when <paramref name="move"/>). Completes with true once Windows holds them,
    /// false when the clipboard stayed with another program.
    /// </summary>
    public Task<bool> PlaceAsync(IReadOnlyList<FileStationItem> items, bool move, out ClipboardExport export)
    {
        export = new ClipboardExport(source, operations, items, move);
        var placed = export;
        var data = new NasDataObject(placed, ex => descriptionFailed?.Invoke(placed, ex), () => Clear(placed));
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ClipboardOwnerThread thread;
        ClipboardExport? previous;
        lock (_lock)
        {
            if (_disposed)
            {
                placed.Dispose();
                return Task.FromResult(false);
            }

            thread = _thread ??= new ClipboardOwnerThread();
            previous = _current;
            _current = placed;
            _object = data;
            _pending = true;
            _owner = IntPtr.Zero;
        }

        Retire(previous);
        thread.Post(() =>
        {
            var hr = -1;
            for (var attempt = 0; attempt < 10 && hr != 0; attempt++)
            {
                hr = OleSetClipboard(data);
                if (hr != 0)
                {
                    Thread.Sleep(100); // another program holds the clipboard open for a moment
                }
            }

            var owner = hr == 0 ? GetClipboardOwner() : IntPtr.Zero;
            lock (_lock)
            {
                if (ReferenceEquals(_object, data))
                {
                    _pending = false;
                    _owner = owner;
                    if (hr != 0)
                    {
                        _current = null;
                        _object = null;
                    }
                }
            }

            if (hr != 0)
            {
                placed.Dispose();
            }

            result.TrySetResult(hr == 0);
        });
        return result.Task;
    }

    /// <summary>
    /// The items while the clipboard still holds them (or is about to); null after another program put something there. Items that left
    /// the clipboard are let go here: their listing stops, and a paste in File Explorer still using them ends first.
    /// </summary>
    public ClipboardExport? Current
    {
        get
        {
            ClipboardExport gone;
            lock (_lock)
            {
                if (_current is not { } current)
                {
                    return null;
                }

                if (_pending || (_owner != IntPtr.Zero && GetClipboardOwner() == _owner))
                {
                    return current;
                }

                gone = current;
                _current = null;
                _object = null;
            }

            Retire(gone);
            return null;
        }
    }

    /// <summary>Empties the clipboard if it still holds <paramref name="export"/> (a cut that was pasted on the NAS cannot be pasted again).</summary>
    public void Clear(ClipboardExport export)
    {
        NasDataObject? data;
        ClipboardOwnerThread? thread;
        lock (_lock)
        {
            if (!ReferenceEquals(_current, export))
            {
                return;
            }

            data = _object;
            thread = _thread;
            _current = null;
            _object = null;
            _pending = false;
        }

        if (thread is not null && data is not null)
        {
            thread.Post(() => EmptyIfOurs(data));
        }

        Retire(export);
    }

    private static void EmptyIfOurs(NasDataObject data)
    {
        if (OleIsCurrentClipboard(data) == 0)
        {
            _ = OleSetClipboard(null);
        }
    }

    /// <summary>The set leaves the clipboard: it ends now, or when the paste in Explorer that is still using it ends.</summary>
    private void Retire(ClipboardExport? export)
    {
        if (export is null)
        {
            return;
        }

        if (export.CurrentOperation is { Snapshot.IsActive: true } running)
        {
            lock (_lock)
            {
                _retired.Add(export);
            }

            _ = running.WhenSettledAsync().ContinueWith(_ =>
            {
                lock (_lock)
                {
                    _retired.Remove(export);
                }

                export.Dispose();
            }, TaskScheduler.Default);
            return;
        }

        export.Dispose();
    }

    public void Dispose()
    {
        NasDataObject? data;
        ClipboardOwnerThread? thread;
        List<ClipboardExport> ending;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            data = _object;
            thread = _thread;
            ending = [.. _retired];
            if (_current is { } current)
            {
                ending.Add(current);
            }

            _current = null;
            _object = null;
            _retired.Clear();
        }

        foreach (var export in ending)
        {
            export.Dispose();
        }

        if (thread is not null)
        {
            if (data is not null)
            {
                thread.Run(() => EmptyIfOurs(data), EndWait);
            }

            thread.Dispose();
        }
    }

    [DllImport("ole32.dll")]
    private static extern int OleSetClipboard(ComDataObject? dataObject);

    [DllImport("ole32.dll")]
    private static extern int OleIsCurrentClipboard(ComDataObject dataObject);

    [DllImport("user32.dll")]
    private static extern IntPtr GetClipboardOwner();
}
