using System.Text.Json;
using System.Text.Json.Nodes;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.UsbCopy;

/// <summary>One rule list of a filter: extensions (without the dot, "*" = everything) and exact file names.</summary>
public sealed record UsbCopyRuleList(IReadOnlyList<string> Extensions, IReadOnlyList<string> Names)
{
    public static readonly UsbCopyRuleList Empty = new([], []);

    public JsonObject ToJson() => new()
    {
        ["extensions"] = new JsonArray(Extensions.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
        ["names"] = new JsonArray(Names.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()),
    };

    /// <summary>
    /// Strict, because the filter is written back whole (<c>set_filter</c>): the list must be an object with an <c>extensions</c> and a
    /// <c>names</c> array of strings (the macOS model requires both). A missing list, a missing or non-array field and an entry that is not
    /// text are a decoding error naming the field, never an empty list or a dropped entry, which a save would turn into a broader filter.
    /// </summary>
    internal static UsbCopyRuleList Parse(JsonElement filter, string listName)
    {
        if (Jx.Object(filter, listName) is not { } list)
        {
            throw Unreadable(listName);
        }

        return new UsbCopyRuleList(Texts(list, listName, "extensions"), Texts(list, listName, "names"));
    }

    private static List<string> Texts(JsonElement list, string listName, string field)
    {
        if (Jx.Prop(list, field) is not { ValueKind: JsonValueKind.Array } array)
        {
            throw Unreadable(listName + "." + field);
        }

        var result = new List<string>();
        foreach (var entry in array.EnumerateArray())
        {
            result.Add(entry.ValueKind == JsonValueKind.String ? entry.GetString()! : throw Unreadable(listName + "." + field));
        }

        return result;
    }

    private static DsmException Unreadable(string field) =>
        new(DsmErrorKind.Decoding, $"Missing or unreadable USB Copy filter field \"{field}\".") { Detail = field };
}

/// <summary>A task filter: white list, black list and customized list.</summary>
public sealed record UsbCopyFilter(UsbCopyRuleList WhiteList, UsbCopyRuleList BlackList, UsbCopyRuleList CustomizedList)
{
    public JsonObject ToJson() => new()
    {
        ["white_list"] = WhiteList.ToJson(),
        ["black_list"] = BlackList.ToJson(),
        ["customized_list"] = CustomizedList.ToJson(),
    };

    internal static UsbCopyFilter Parse(JsonElement e) =>
        new(UsbCopyRuleList.Parse(e, "white_list"), UsbCopyRuleList.Parse(e, "black_list"), UsbCopyRuleList.Parse(e, "customized_list"));

    /// <summary>Photo import: images and videos only. General import or export: every built-in extension plus all other files.</summary>
    public static UsbCopyFilter DefaultFor(string type)
    {
        var selection = type == UsbCopyTypes.ImportPhoto
            ? new UsbCopyFilterSelection(false, UsbCopyFileCategory.Image.Extensions.Union(UsbCopyFileCategory.Video.Extensions).ToHashSet(), [], [])
            : new UsbCopyFilterSelection(true, UsbCopyFileCategory.AllBuiltInExtensions.ToHashSet(), [], []);
        return selection.ToFilter();
    }
}

/// <summary>The four built-in extension sets of the filter editor (copied verbatim from the macOS app).</summary>
public sealed class UsbCopyFileCategory
{
    public static readonly UsbCopyFileCategory Audio = new("audio",
        "aac aif aifc aiff ape au cdda dff dsf eaac flac kar l16 m3u m4a m4b m4p mid midi mp1 mp2 mp3 mpc mpga ogg pcm pls ra ram snd tta vqf wav wma");

    public static readonly UsbCopyFileCategory Video = new("video",
        "3g2 3gp aaf amr ani asf asx avi dat dif divx dv dvr-ms f4v flv ifo m1v m2t m2ts m2v m4u m4v mkv mov movie mp4 mpe mpeg mpeg1 mpeg2 mpeg4 mpg mts mxf mxu ogm ogv qt qtx rec rm rmvb swf tp trp ts vob webm wmv wmv9 wmx xvid");

    public static readonly UsbCopyFileCategory Image = new("image",
        "3fr ari arw bay bmp cap cgm cr2 crw dcr dcs djv djvu dng drf eip erf fff gif ico ief iff iiq ilbm jp2 jpe jpeg jpg k25 kdc lbm mac mef mng mos mrw nef nrw obm orf pbm pct pcx pef pgm pic pict png pnm pnt pntg ppm psd ptx pxn qti qtif r3d raf ras raw rgb rw2 rwl rwz sr2 srf srw svg tga tif tiff ufo wbmp x3f xbm xpm xwd");

    public static readonly UsbCopyFileCategory Document = new("document",
        "doc docx epub htm html key mobi numbers odp ods odt pages pdf pps ppsx ppt pptx prc txt xls xlsx");

    public static readonly IReadOnlyList<UsbCopyFileCategory> All = [Audio, Video, Image, Document];

    private UsbCopyFileCategory(string id, string extensions)
    {
        Id = id;
        Extensions = extensions.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
    }

    public string Id { get; }

    public IReadOnlySet<string> Extensions { get; }

    public static IReadOnlySet<string> AllBuiltInExtensions { get; } = All.SelectMany(c => c.Extensions).ToHashSet(StringComparer.Ordinal);
}

/// <summary>
/// The editable view of a filter. Rules the editor does not manage are kept unchanged (<see cref="FromFilter"/> remembers them) so that a
/// save never drops what DSM or another client configured.
/// </summary>
public sealed class UsbCopyFilterSelection(
    bool includesOtherFiles,
    HashSet<string> selectedExtensions,
    List<string> customExtensions,
    List<string> customNames)
{
    public const string ConfigFileName = ".SynologyUSBCopy.config";

    public bool IncludesOtherFiles { get; set; } = includesOtherFiles;

    public HashSet<string> SelectedExtensions { get; } = selectedExtensions;

    public List<string> CustomExtensions { get; } = customExtensions;

    public List<string> CustomNames { get; } = customNames;

    private IReadOnlyList<string> _keepWhiteExtensions = [];
    private IReadOnlyList<string> _keepWhiteNames = [];
    private IReadOnlyList<string> _keepBlackExtensions = [];
    private IReadOnlyList<string> _keepBlackNames = [];

    public static UsbCopyFilterSelection FromFilter(UsbCopyFilter filter)
    {
        var builtIn = UsbCopyFileCategory.AllBuiltInExtensions;
        var includesOther = filter.WhiteList.Extensions.Contains("*");
        var selected = includesOther
            ? builtIn.Except(filter.BlackList.Extensions).ToHashSet()
            : filter.WhiteList.Extensions.Where(builtIn.Contains).ToHashSet();
        var custom = filter.CustomizedList;
        return new UsbCopyFilterSelection(includesOther, selected, [.. custom.Extensions], [.. custom.Names])
        {
            _keepWhiteExtensions = filter.WhiteList.Extensions.Where(x => !builtIn.Contains(x) && x != "*" && !custom.Extensions.Contains(x)).ToList(),
            _keepWhiteNames = filter.WhiteList.Names.Where(x => x != "*" && !custom.Names.Contains(x)).ToList(),
            _keepBlackExtensions = filter.BlackList.Extensions.Where(x => !builtIn.Contains(x)).ToList(),
            _keepBlackNames = filter.BlackList.Names.Where(x => x != ConfigFileName).ToList(),
        };
    }

    public UsbCopyFilter ToFilter()
    {
        var whiteExtensions = new HashSet<string>(_keepWhiteExtensions, StringComparer.Ordinal);
        var whiteNames = new HashSet<string>(_keepWhiteNames, StringComparer.Ordinal);
        var blackExtensions = new HashSet<string>(_keepBlackExtensions, StringComparer.Ordinal);
        var blackNames = new HashSet<string>(_keepBlackNames, StringComparer.Ordinal) { ConfigFileName };

        if (IncludesOtherFiles)
        {
            whiteExtensions.Add("*");
            whiteNames.Add("*");
            blackExtensions.UnionWith(UsbCopyFileCategory.AllBuiltInExtensions.Except(SelectedExtensions));
        }
        else
        {
            whiteExtensions.UnionWith(SelectedExtensions);
        }

        whiteExtensions.UnionWith(CustomExtensions);
        whiteNames.UnionWith(CustomNames);

        static List<string> Sorted(IEnumerable<string> items) => items.OrderBy(i => i, StringComparer.Ordinal).ToList();
        return new UsbCopyFilter(
            new UsbCopyRuleList(Sorted(whiteExtensions), Sorted(whiteNames)),
            new UsbCopyRuleList(Sorted(blackExtensions), Sorted(blackNames)),
            new UsbCopyRuleList([.. CustomExtensions], [.. CustomNames]));
    }

    /// <summary>
    /// Adds a custom rule ("*.ext" for an extension, anything else is an exact file name). Returns null on success or a problem code:
    /// <c>character</c> (a forbidden character), <c>extension</c> (nothing after "*."), <c>name</c> (a "*" inside a name).
    /// </summary>
    public string? AddRule(string text)
    {
        var rule = text.Trim();
        if (rule.IndexOfAny([':', '?', '"', '<', '>', '|', '\\', '/']) >= 0)
        {
            return "character";
        }

        if (rule.StartsWith("*.", StringComparison.Ordinal))
        {
            var extension = rule[2..].ToLowerInvariant();
            if (extension.Length == 0 || extension.Contains('*', StringComparison.Ordinal))
            {
                return "extension";
            }

            if (!CustomExtensions.Contains(extension))
            {
                CustomExtensions.Add(extension);
                CustomExtensions.Sort(StringComparer.Ordinal);
            }

            return null;
        }

        if (rule.Length == 0 || rule.Contains('*', StringComparison.Ordinal))
        {
            return "name";
        }

        if (!CustomNames.Contains(rule))
        {
            CustomNames.Add(rule);
            CustomNames.Sort(StringComparer.Ordinal);
        }

        return null;
    }
}
