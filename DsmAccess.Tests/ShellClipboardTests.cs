using System.Text;
using DsmAccess.Core.FileStation;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// The description File Explorer reads when it pastes items copied or cut in the program (FILEGROUPDESCRIPTORW): its layout byte by byte,
/// as documented for FILEDESCRIPTORW. The clipboard itself is not touched.
/// </summary>
public sealed class ShellClipboardTests
{
    private const uint FdAttributes = 0x4;
    private const uint FdWritesTime = 0x20;
    private const uint FdFileSize = 0x40;
    private const uint FdProgressUi = 0x4000;
    private const uint FdUnicode = 0x80000000;

    private static string NameAt(byte[] bytes, int entry)
    {
        var name = Encoding.Unicode.GetString(bytes, 4 + (entry * FileGroupDescriptor.EntrySize) + 72, 520);
        return name[..name.IndexOf('\0', StringComparison.Ordinal)];
    }

    private static uint DwordAt(byte[] bytes, int entry, int offset) => BitConverter.ToUInt32(bytes, 4 + (entry * FileGroupDescriptor.EntrySize) + offset);

    [Fact]
    public async Task Each_item_is_one_592_byte_entry_with_its_relative_path_kind_size_and_time()
    {
        var modified = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var plan = await ExportPlan.BuildAsync(
            [new FileStationItem("d", "/s/d", true, null, null)],
            (folder, offset, _, _) => Task.FromResult(folder == "/s/d"
                ? new FileStationPage([new FileStationItem("big.bin", "/s/d/big.bin", false, 5_000_000_000, modified)], 1, offset)
                : new FileStationPage([], 0, offset)));

        var bytes = FileGroupDescriptor.Build(plan);

        Assert.Equal(592, FileGroupDescriptor.EntrySize);
        Assert.Equal(4 + (2 * 592), bytes.Length);
        Assert.Equal(2u, BitConverter.ToUInt32(bytes, 0));

        Assert.Equal("d", NameAt(bytes, 0));
        Assert.Equal(FdAttributes | FdProgressUi | FdUnicode, DwordAt(bytes, 0, 0)); // a folder: no size, and no time was listed
        Assert.Equal(0x10u, DwordAt(bytes, 0, 36)); // FILE_ATTRIBUTE_DIRECTORY

        Assert.Equal("d\\big.bin", NameAt(bytes, 1));
        Assert.Equal(FdAttributes | FdProgressUi | FdUnicode | FdFileSize | FdWritesTime, DwordAt(bytes, 1, 0));
        Assert.Equal(0x80u, DwordAt(bytes, 1, 36)); // FILE_ATTRIBUTE_NORMAL
        Assert.Equal(modified.ToFileTime(), BitConverter.ToInt64(bytes, 4 + 592 + 56)); // ftLastWriteTime
        Assert.Equal(1u, DwordAt(bytes, 1, 64)); // nFileSizeHigh: 5 000 000 000 does not fit in 32 bits
        Assert.Equal((uint)(5_000_000_000 & 0xFFFFFFFF), DwordAt(bytes, 1, 68));
    }
}
