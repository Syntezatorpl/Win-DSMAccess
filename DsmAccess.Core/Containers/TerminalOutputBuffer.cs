using System.Text;

namespace DsmAccess.Core.Containers;

/// <summary>Bounds of the terminal history. Every limit is in UTF-16 code units (.NET chars).</summary>
public sealed record TerminalOutputLimits
{
    public static readonly TerminalOutputLimits Default = new();

    /// <summary>Completed lines kept; older lines are removed (and the history then starts with the truncation marker).</summary>
    public int MaximumLines { get; init; } = 2000;

    /// <summary>Characters kept in the document (lines plus their CRLF line ends); older lines are removed beyond it.</summary>
    public int MaximumCharacters { get; init; } = 500_000;

    /// <summary>A line longer than this continues on the next line (the line is never truncated, only wrapped).</summary>
    public int MaximumLineLength { get; init; } = 16_384;

    /// <summary>An escape sequence (CSI/OSC) not terminated within this many characters is abandoned and text is shown again.</summary>
    public int MaximumEscapeLength { get; init; } = 4096;
}

/// <summary>Position of a reader (the history box) in the buffer's document, for <see cref="TerminalOutputBuffer.GetChanges"/>.</summary>
public readonly record struct TerminalOutputCursor(long Epoch, long Revision, long FirstLine, long LineCount, long RemovedCharacters, bool Trimmed);

/// <summary>
/// What a reader must change to show the current document. <see cref="Reset"/>: replace everything with <see cref="Appended"/> +
/// <see cref="Current"/>. Otherwise: remove <see cref="RemovedCharacters"/> (whole lines) right after the marker line, insert the marker
/// line at the top when <see cref="MarkerAdded"/>, and replace the previously shown current line at the end with <see cref="Appended"/>
/// + <see cref="Current"/>. All text uses CRLF line ends. The size is bounded by the history limits.
/// </summary>
public sealed record TerminalOutputChanges(
    TerminalOutputCursor Cursor,
    bool Reset,
    bool Empty,
    string Marker,
    int RemovedLines,
    int RemovedCharacters,
    bool MarkerAdded,
    string Appended,
    string Current);

/// <summary>
/// Turns raw terminal output into plain text lines: ANSI/OSC sequences are dropped, a lone carriage return rewrites the current
/// line and backspace erases one Unicode scalar (a surrogate pair as a whole; a combining mark separately, as the shell erases it).
/// There is deliberately no cursor emulation, so a screen reader can read the result line by line. State
/// persists across chunks, so a sequence split over two frames is still removed.
/// <para>
/// Memory is bounded by <see cref="TerminalOutputLimits"/>: lines and characters of the history, the length of one line (it
/// wraps) and of an unterminated escape sequence. When old lines are removed the document starts with <see cref="TrimMarker"/>. Readers
/// follow the document incrementally with <see cref="GetChanges"/>, so no full history string is built per output chunk.
/// </para>
/// </summary>
public sealed class TerminalOutputBuffer
{
    /// <summary>Line end of the document handed to readers (the Windows edit control format).</summary>
    public const string DocumentNewline = "\r\n";

    private enum Mode { Text, Escape, Csi, Osc, OscEscape }

    private readonly List<string> _lines = [];
    private readonly StringBuilder _current = new();
    private Mode _mode = Mode.Text;
    private int _escapeLength;
    private bool _carriageReturnPending;
    private long _epoch;
    private long _revision;
    private long _firstLine;
    private long _removedCharacters;
    private long _documentCharacters;
    private bool _trimmed;

    public TerminalOutputBuffer(int maximumLines = 2000)
        : this(TerminalOutputLimits.Default with { MaximumLines = Math.Max(1, maximumLines) })
    {
    }

    public TerminalOutputBuffer(TerminalOutputLimits limits)
    {
        Limits = limits ?? throw new ArgumentNullException(nameof(limits));
    }

    public TerminalOutputLimits Limits { get; }

    public int MaximumLines => Limits.MaximumLines;

    /// <summary>First line of the document once older lines were removed.</summary>
    public string TrimMarker { get; set; } = "[…]";

    public IReadOnlyList<string> Lines => _lines;

    public string CurrentLine => _current.ToString();

    /// <summary>Characters in the document (lines with their line ends, current line, marker): the measured memory bound.</summary>
    public long DocumentLength => _documentCharacters + _current.Length + (_trimmed ? TrimMarker.Length + DocumentNewline.Length : 0);

    /// <summary>True when older lines were removed since the last <see cref="RemoveAll"/>.</summary>
    public bool Trimmed => _trimmed;

    public bool IsEmpty => _lines.Count == 0 && _current.Length == 0 && !_trimmed;

    /// <summary>
    /// Completed lines joined by LF, plus the unfinished line when it is not empty; starts with <see cref="TrimMarker"/> when older lines
    /// were removed. Builds the whole string: for copying, not for every update.
    /// </summary>
    public string Text
    {
        get
        {
            IEnumerable<string> lines = _trimmed ? _lines.Prepend(TrimMarker) : _lines;
            return _current.Length == 0 ? string.Join('\n', lines) : string.Join('\n', lines.Append(_current.ToString()));
        }
    }

    /// <summary>Feeds a chunk and returns only the lines it completed (including lines ended by wrapping).</summary>
    public IReadOnlyList<string> Append(string chunk)
    {
        var completed = new List<string>();
        foreach (var c in chunk)
        {
            switch (_mode)
            {
                case Mode.Text:
                    Text_(c, completed);
                    break;
                case Mode.Escape:
                    _mode = c == '[' ? Mode.Csi : c == ']' ? Mode.Osc : Mode.Text;
                    _escapeLength = 0;
                    break;
                case Mode.Csi:
                    if (c is >= '@' and <= '~')
                    {
                        _mode = Mode.Text;
                    }
                    else
                    {
                        AbandonLongSequence();
                    }

                    break;
                case Mode.Osc:
                    _mode = c == '\a' ? Mode.Text : c == '\u001B' ? Mode.OscEscape : Mode.Osc;
                    if (_mode == Mode.Osc)
                    {
                        AbandonLongSequence();
                    }

                    break;
                case Mode.OscEscape:
                    _mode = c == '\\' ? Mode.Text : Mode.Osc;
                    break;
            }
        }

        _revision++;
        return completed;
    }

    /// <summary>A sequence that never ends must not hide every later character: after the limit, text is shown again.</summary>
    private void AbandonLongSequence()
    {
        if (++_escapeLength > Limits.MaximumEscapeLength)
        {
            _mode = Mode.Text;
            _escapeLength = 0;
        }
    }

    private void Text_(char c, List<string> completed)
    {
        if (_carriageReturnPending)
        {
            _carriageReturnPending = false;
            if (c != '\n')
            {
                _current.Clear();
            }
        }

        switch (c)
        {
            case '\u001B':
                _mode = Mode.Escape;
                _escapeLength = 0;
                break;
            case '\r':
                _carriageReturnPending = true;
                break;
            case '\n':
                completed.Add(CommitCurrent());
                break;
            case '\b':
                RemoveLastScalar();
                break;
            case '\a':
            case '\0':
                break;
            default:
                if (_current.Length >= Limits.MaximumLineLength)
                {
                    completed.Add(WrapCurrent());
                }

                _current.Append(c);
                break;
        }
    }

    /// <summary>Backspace erases one Unicode scalar: a surrogate pair together, never half of it.</summary>
    private void RemoveLastScalar()
    {
        var length = _current.Length;
        if (length == 0)
        {
            return;
        }

        var remove = length >= 2 && char.IsLowSurrogate(_current[length - 1]) && char.IsHighSurrogate(_current[length - 2]) ? 2 : 1;
        _current.Length = length - remove;
    }

    /// <summary>Ends the current line at the length limit; a high surrogate at the end moves to the next line with its pair.</summary>
    private string WrapCurrent()
    {
        char? carried = null;
        if (_current.Length > 0 && char.IsHighSurrogate(_current[^1]))
        {
            carried = _current[^1];
            _current.Length--;
        }

        var line = CommitCurrent();
        if (carried is { } high)
        {
            _current.Append(high);
        }

        return line;
    }

    private string CommitCurrent()
    {
        var line = _current.ToString();
        _current.Clear();
        AddLine(line);
        return line;
    }

    private void AddLine(string line)
    {
        _lines.Add(line);
        _documentCharacters += line.Length + DocumentNewline.Length;
        Trim();
    }

    public void RemoveAll()
    {
        _lines.Clear();
        _current.Clear();
        _mode = Mode.Text;
        _escapeLength = 0;
        _carriageReturnPending = false;
        _firstLine = 0;
        _removedCharacters = 0;
        _documentCharacters = 0;
        _trimmed = false;
        _epoch++;
        _revision++;
    }

    /// <summary>Closes an unfinished prompt line, then adds a line written by the application itself (wrapped at the length limit).</summary>
    public void AppendOwnLine(string line)
    {
        if (_current.Length > 0)
        {
            CommitCurrent();
        }

        var max = Limits.MaximumLineLength;
        var start = 0;
        while (line.Length - start > max)
        {
            var take = char.IsHighSurrogate(line[start + max - 1]) ? max - 1 : max;
            AddLine(line.Substring(start, take));
            start += take;
        }

        AddLine(start == 0 ? line : line[start..]);
        _revision++;
    }

    /// <summary>One blank separator line before a new block; never two, and none on an empty buffer.</summary>
    public void StartNewBlock()
    {
        if (_lines.Count == 0 && _current.Length == 0)
        {
            return;
        }

        if (_current.Length == 0 && _lines.Count > 0 && _lines[^1].Length == 0)
        {
            return;
        }

        AppendOwnLine(string.Empty);
    }

    private void Trim()
    {
        var remove = 0;
        long characters = 0;
        while (_lines.Count - remove > Limits.MaximumLines
            || (_documentCharacters - characters > Limits.MaximumCharacters && _lines.Count - remove > 1))
        {
            characters += _lines[remove].Length + DocumentNewline.Length;
            remove++;
        }

        if (remove == 0)
        {
            return;
        }

        _lines.RemoveRange(0, remove);
        _firstLine += remove;
        _removedCharacters += characters;
        _documentCharacters -= characters;
        _trimmed = true;
    }

    // ---------------------------------------------------------------- incremental readers

    private long LineCount => _firstLine + _lines.Count;

    private TerminalOutputCursor CursorNow => new(_epoch, _revision, _firstLine, LineCount, _removedCharacters, _trimmed);

    /// <summary>
    /// The edits that bring a reader at <paramref name="since"/> to the current document (null: a reader that shows nothing yet). A
    /// reader of an earlier epoch (after <see cref="RemoveAll"/>), or one that missed lines that were already removed again, gets a reset.
    /// Work and size are bounded by the retained history, not by the amount of output seen.
    /// </summary>
    public TerminalOutputChanges GetChanges(TerminalOutputCursor? since)
    {
        var now = CursorNow;
        var marker = TrimMarker;
        if (IsEmpty)
        {
            return new TerminalOutputChanges(now, Reset: true, Empty: true, marker, 0, 0, false, string.Empty, string.Empty);
        }

        if (since is not { } cursor || cursor.Epoch != _epoch || cursor.LineCount < _firstLine || cursor.FirstLine > _firstLine
            || cursor.LineCount > LineCount)
        {
            var all = new StringBuilder(checked((int)Math.Min(int.MaxValue, _documentCharacters + marker.Length + 2)));
            if (_trimmed)
            {
                all.Append(marker).Append(DocumentNewline);
            }

            foreach (var line in _lines)
            {
                all.Append(line).Append(DocumentNewline);
            }

            return new TerminalOutputChanges(now, Reset: true, Empty: false, marker, 0, 0, false, all.ToString(), _current.ToString());
        }

        var appended = new StringBuilder();
        for (var index = cursor.LineCount; index < LineCount; index++)
        {
            appended.Append(_lines[(int)(index - _firstLine)]).Append(DocumentNewline);
        }

        return new TerminalOutputChanges(
            now,
            Reset: false,
            Empty: false,
            marker,
            RemovedLines: (int)(_firstLine - cursor.FirstLine),
            RemovedCharacters: (int)(_removedCharacters - cursor.RemovedCharacters),
            MarkerAdded: _trimmed && !cursor.Trimmed,
            appended.ToString(),
            _current.ToString());
    }
}
