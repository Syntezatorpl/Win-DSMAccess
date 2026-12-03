using System.Runtime.CompilerServices;

namespace DsmAccess.WinForms;

/// <summary>
/// Marks a child control that is one of several alternative views of a window (an administration section): its access keys only have to be
/// unique together with the window's own controls, not with those of the other views (<see cref="AccessKeys"/>).
/// </summary>
internal interface IAccessKeyScope
{
}

/// <summary>
/// One access key (Alt+letter) per scope. A scope is a window with its menu bar, the controls outside any tab
/// control and the controls of one tab page or one <see cref="IAccessKeyScope"/> panel at a time. Inside a scope the control that comes first in
/// the tab order keeps the letter its text marks with '&amp;'; a later control that marks a letter that is taken moves its mark to the first free
/// letter at the start of a word, else to any free letter, else it has no access key. Texts without a mark never get one, other characters and
/// the escaped '&amp;&amp;' are never changed, and neither is any AccessibleName (names are the text without the mark). The text of a button or label
/// that changes later (a pause toggle) is resolved again, so the rule holds for the state the control is in.
/// <para>
/// Only the ASCII letters and digits are access keys (checked with NVDA). A letter with a diacritic (ó, ś, ż, ń)
/// needs AltGr on the Polish keyboard and cannot be pressed together with Alt, and a punctuation mark is no key either, so such a mark is moved
/// like a taken one. Every pass starts from the text the program gave the control (not from the text an earlier pass rewrote), so the keys
/// are the same for the same set of controls however often rows are added and removed. The window's default and cancel buttons
/// (<see cref="Form.AcceptButton"/>, <see cref="Form.CancelButton"/>) claim their letters right after the menu bar, before the controls
/// in tab order, so rows added above them never take their keys.
/// </para>
/// </summary>
internal static class AccessKeys
{
    private static readonly ConditionalWeakTable<object, object> Hooked = new();

    /// <summary>The text the program gave each control or menu item (its marks as authored), by control.</summary>
    private static readonly ConditionalWeakTable<object, StrongBox<string>> Authored = new();

    [ThreadStatic]
    private static bool _resolving;

    /// <summary>Resolves the access keys of <paramref name="form"/> when its handle is created and again when it loads and is shown (idempotent).</summary>
    public static void Watch(Form form)
    {
        form.HandleCreated += (_, _) => Resolve(form);
        form.Load += (_, _) => Resolve(form);
        form.Shown += (_, _) => Resolve(form);
    }

    /// <summary>Makes the access keys of every scope below <paramref name="root"/> unique. Safe to call repeatedly and while a text changes.</summary>
    public static void Resolve(Control root)
    {
        if (_resolving)
        {
            return;
        }

        _resolving = true;
        try
        {
            ResolveScope(root, []);
        }
        finally
        {
            _resolving = false;
        }
    }

    /// <summary>The text of a control or menu item with its access key moved to a letter that is not in <paramref name="used"/> (which gets the letter).</summary>
    internal static string Claim(string text, HashSet<char> used)
    {
        var mark = MarkIndex(text);
        if (mark < 0)
        {
            return text;
        }

        if (char.IsWhiteSpace(text[mark + 1]))
        {
            return text; // "a & b" marks no key: the text stays as it is
        }

        var authored = char.ToUpperInvariant(text[mark + 1]);
        if (IsKey(authored) && used.Add(authored))
        {
            return text;
        }

        var bare = text.Remove(mark, 1);
        var position = Candidate(bare, used, wordStart: true);
        if (position < 0)
        {
            position = Candidate(bare, used, wordStart: false);
        }

        if (position < 0)
        {
            return bare;
        }

        used.Add(char.ToUpperInvariant(bare[position]));
        return bare.Insert(position, "&");
    }

    private static void ResolveScope(Control scope, HashSet<char> reserved)
    {
        var entries = new List<Entry>();
        var inner = new List<Control>();
        if (scope is Form { MainMenuStrip: { } strip })
        {
            foreach (ToolStripItem item in strip.Items)
            {
                entries.Add(new Entry(null, item));
            }
        }

        var menuCount = entries.Count;
        Gather(scope, entries, inner);
        if (scope is Form form)
        {
            // The default and cancel buttons come first after the menu bar: their keys do not depend on the rows above them.
            var first = entries.Skip(menuCount).Where(e => e.Control is { } c && (ReferenceEquals(c, form.AcceptButton) || ReferenceEquals(c, form.CancelButton))).ToList();
            foreach (var entry in first)
            {
                entries.Remove(entry);
            }

            entries.InsertRange(menuCount, first);
        }

        var used = new HashSet<char>(reserved);
        foreach (var entry in entries)
        {
            Hook(entry);
            var text = entry.Text;
            var claimed = Claim(AuthoredText(entry), used);
            if (!string.Equals(claimed, text, StringComparison.Ordinal))
            {
                entry.Text = claimed;
            }
        }

        foreach (var child in inner)
        {
            ResolveScope(child, used);
        }
    }

    private static void Gather(Control parent, List<Entry> entries, List<Control> inner)
    {
        foreach (var child in parent.Controls.Cast<Control>().OrderBy(c => c.TabIndex))
        {
            if (child is TabControl tabs)
            {
                inner.AddRange(tabs.TabPages.Cast<TabPage>());
                continue;
            }

            if (child is IAccessKeyScope)
            {
                inner.Add(child);
                continue;
            }

            if (child is Label { UseMnemonic: true } or ButtonBase { UseMnemonic: true })
            {
                entries.Add(new Entry(child, null));
            }

            Gather(child, entries, inner);
        }
    }

    private static void Hook(Entry entry)
    {
        object key = (object?)entry.Control ?? entry.Item!;
        if (Hooked.TryGetValue(key, out _))
        {
            return;
        }

        Hooked.Add(key, key);
        void Changed(object? sender, EventArgs e)
        {
            if (_resolving)
            {
                return;
            }

            // The program set a new text (a toggle caption): that is the authored text from now on.
            Authored.AddOrUpdate(key, new StrongBox<string>(entry.Text));
            if (entry.Text.IndexOf('&') < 0)
            {
                return;
            }

            var top = entry.Control is { } c ? Top(c) : entry.Item?.Owner is { } owner ? Top(owner) : null;
            if (top is not null)
            {
                Resolve(top);
            }
        }

        if (entry.Control is { } control)
        {
            control.TextChanged += Changed;
        }
        else
        {
            entry.Item!.TextChanged += Changed;
        }
    }

    /// <summary>The text the program gave the control: remembered the first time a pass sees it and replaced when the program sets a new one.</summary>
    private static string AuthoredText(Entry entry)
    {
        object key = (object?)entry.Control ?? entry.Item!;
        return Authored.GetValue(key, _ => new StrongBox<string>(entry.Text)).Value!;
    }

    /// <summary>A character that can be an access key: an ASCII letter or digit.</summary>
    internal static bool IsKey(char c) => char.IsAsciiLetterOrDigit(c);

    private static Control Top(Control control)
    {
        var form = control.FindForm();
        if (form is not null)
        {
            return form;
        }

        while (control.Parent is { } parent)
        {
            control = parent;
        }

        return control;
    }

    private static int MarkIndex(string text)
    {
        for (var i = 0; i < text.Length - 1; i++)
        {
            if (text[i] != '&')
            {
                continue;
            }

            if (text[i + 1] == '&')
            {
                i++;
                continue;
            }

            return i;
        }

        return -1;
    }

    private static int Candidate(string bare, HashSet<char> used, bool wordStart)
    {
        for (var i = 0; i < bare.Length; i++)
        {
            var c = bare[i];
            if (c == '&')
            {
                i++; // an escaped ampersand is text, and the character after it is its second half
                continue;
            }

            if (!IsKey(c) || used.Contains(char.ToUpperInvariant(c)))
            {
                continue;
            }

            if (!wordStart || i == 0 || !char.IsLetterOrDigit(bare[i - 1]))
            {
                return i;
            }
        }

        return -1;
    }

    private sealed class Entry(Control? control, ToolStripItem? item)
    {
        public Control? Control { get; } = control;

        public ToolStripItem? Item { get; } = item;

        public string Text
        {
            get => Control?.Text ?? Item?.Text ?? string.Empty;
            set
            {
                if (Control is not null)
                {
                    Control.Text = value;
                }
                else
                {
                    Item!.Text = value;
                }
            }
        }
    }
}
