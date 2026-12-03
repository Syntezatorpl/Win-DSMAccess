namespace DsmAccess.WinForms;

/// <summary>Whether an action works on the selected rows or on the window as a whole (add, global settings, refresh).</summary>
internal enum ActionScope
{
    Selection,
    Window,
}

/// <summary>
/// One command of a module window: a single handler and a single availability rule behind its button (primary actions only), its
/// item in the window's Actions menu and its item in the list's context menu, so the three can never disagree. A disabled action
/// stays visible in both menus and carries the reason in its accessible description and tooltip; invoking it does nothing.
/// </summary>
internal sealed class ModuleAction
{
    private readonly Func<Task> _run;
    private readonly List<ToolStripMenuItem> _items = [];
    private Button? _button;

    public ModuleAction(string text, string accessibleName, Func<Task> run, string? description = null, ActionScope scope = ActionScope.Selection,
        string? shortcut = null)
    {
        Text = text;
        AccessibleName = accessibleName;
        _run = run;
        Description = description;
        Scope = scope;
        Shortcut = shortcut;
    }

    public ModuleAction(string text, string accessibleName, Action run, string? description = null, ActionScope scope = ActionScope.Selection,
        string? shortcut = null)
        : this(text, accessibleName, () =>
        {
            run();
            return Task.CompletedTask;
        }, description, scope, shortcut)
    {
    }

    /// <summary>The visible text with its mnemonic (the button's text; menus assign their own unique mnemonics).</summary>
    public string Text { get; private set; }

    public string AccessibleName { get; private set; }

    public string? Description { get; }

    public ActionScope Scope { get; }

    /// <summary>The key shown next to the menu item (display only: the key itself is handled by the window or the list).</summary>
    public string? Shortcut { get; }

    public bool Enabled { get; private set; } = true;

    /// <summary>Why the action is unavailable now (null while it is available).</summary>
    public string? DisabledReason { get; private set; }

    public Button? Button => _button;

    public IReadOnlyList<ToolStripMenuItem> MenuItems => _items;

    /// <summary>The accessible description: what the action does, then why it is unavailable (A11Y: disabled controls keep a reason).</summary>
    public string? FullDescription => DisabledReason is { } reason
        ? string.IsNullOrEmpty(Description) ? Strings.ActionUnavailable(reason) : Description + " " + Strings.ActionUnavailable(reason)
        : Description;

    public void Set(bool enabled, string? reasonWhenDisabled = null)
    {
        Enabled = enabled;
        DisabledReason = enabled ? null : reasonWhenDisabled ?? Strings.ActionUnavailableNow;
        Apply();
    }

    /// <summary>Changes the text (a toggle such as "Wstrzymaj odświeżanie" / "Wznów odświeżanie").</summary>
    public void Rename(string text, string accessibleName)
    {
        Text = text;
        AccessibleName = accessibleName;
        if (_button is not null)
        {
            _button.Text = text;
        }

        foreach (var item in _items)
        {
            item.Text = Mnemonics.Keep(item.Text ?? string.Empty, text);
        }

        Apply();
    }

    /// <summary>Runs the handler when the action is available; otherwise nothing happens (the caller's UI already says why).</summary>
    public Task InvokeAsync() => Enabled ? _run() : Task.CompletedTask;

    public Button CreateButton()
    {
        if (_button is not null)
        {
            throw new InvalidOperationException("An action has at most one button.");
        }

        _button = DialogUi.Action(Text, AccessibleName, Description);
        _button.Click += async (_, _) => await InvokeAsync();
        Apply();
        return _button;
    }

    public ToolStripMenuItem CreateMenuItem()
    {
        var item = new ToolStripMenuItem(Strings.Plain(Text));
        if (Shortcut is { Length: > 0 } keys)
        {
            item.ShortcutKeyDisplayString = keys;
        }

        item.Click += async (_, _) => await InvokeAsync();
        _items.Add(item);
        Apply();
        return item;
    }

    private void Apply()
    {
        if (_button is not null)
        {
            _button.Enabled = Enabled;
            _button.AccessibleName = AccessibleName;
            _button.AccessibleDescription = FullDescription;
        }

        foreach (var item in _items)
        {
            item.Enabled = Enabled;
            item.AccessibleName = AccessibleName;
            item.AccessibleDescription = FullDescription;
            item.ToolTipText = DisabledReason is { } reason ? Strings.ActionUnavailable(reason) : Description;
        }
    }
}

/// <summary>Builds the Actions menu and the context menu of a module window from the same actions.</summary>
internal static class ActionMenus
{
    /// <summary>
    /// Items for <paramref name="groups"/> (each group separated by a line), with unique mnemonics inside the menu (<see cref="Mnemonics.Assign"/>).
    /// </summary>
    public static ToolStripItem[] Items(params IReadOnlyList<ModuleAction>[] groups)
    {
        var actions = groups.Where(g => g.Count > 0).ToList();
        var texts = Mnemonics.Assign(actions.SelectMany(g => g).Select(a => a.Text).ToList());
        var result = new List<ToolStripItem>();
        var index = 0;
        foreach (var group in actions)
        {
            if (result.Count > 0)
            {
                result.Add(new ToolStripSeparator());
            }

            foreach (var action in group)
            {
                var item = action.CreateMenuItem();
                item.Text = texts[index++];
                result.Add(item);
            }
        }

        return [.. result];
    }

    /// <summary>The window's "Akcje" menu: the module's actions first, then the window commands.</summary>
    public static MenuStrip MenuBar(string accessibleName, IReadOnlyList<ModuleAction> moduleActions, IReadOnlyList<ModuleAction> windowActions)
    {
        var menu = new MenuStrip { AccessibleName = accessibleName, TabStop = false };
        var actions = new ToolStripMenuItem(Strings.ModuleActionsMenu) { AccessibleName = Strings.Plain(Strings.ModuleActionsMenu) };
        actions.DropDownItems.AddRange(Items(moduleActions, windowActions));
        menu.Items.Add(actions);
        return menu;
    }

    /// <summary>The list's context menu (Shift+F10, the Applications key, right click): the same module actions, same order, same state.</summary>
    public static ContextMenuStrip ContextMenu(string accessibleName, IReadOnlyList<ModuleAction> moduleActions)
    {
        var menu = new ListContextMenu { AccessibleName = accessibleName };
        menu.Items.AddRange(Items(moduleActions));
        return menu;
    }
}

/// <summary>Access keys that are unique inside one menu (duplicates make Alt+letter cycle instead of choosing, A11Y).</summary>
internal static class Mnemonics
{
    /// <summary>The letter after the first single '&amp;' (upper case), or null.</summary>
    public static char? Of(string text) => Mark(text) is var mark and >= 0 ? char.ToUpperInvariant(text[mark + 1]) : null;

    /// <summary>The index of the first single '&amp;' that marks a mnemonic, or -1.</summary>
    private static int Mark(string text)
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

    /// <summary>
    /// Gives every text a mnemonic that no earlier text of the list has: the authored one when it is still free, else the first free letter
    /// that starts a word, else the first free letter anywhere; a text with no free letter gets none. Deterministic, order-preserving.
    /// </summary>
    public static IReadOnlyList<string> Assign(IReadOnlyList<string> texts)
    {
        var used = new HashSet<char>();
        var result = new List<string>(texts.Count);
        foreach (var text in texts)
        {
            var plain = Strings.Plain(text);
            var authored = Of(text);
            int position;
            if (authored is { } a && !used.Contains(a))
            {
                var mark = Mark(text);
                position = mark - text[..mark].Count(ch => ch == '&');
            }
            else
            {
                position = Candidate(plain, used, wordStart: true);
                if (position < 0)
                {
                    position = Candidate(plain, used, wordStart: false);
                }
            }

            if (position < 0)
            {
                result.Add(plain);
                continue;
            }

            used.Add(char.ToUpperInvariant(plain[position]));
            result.Add(plain[..position] + "&" + plain[position..]);
        }

        return result;
    }

    /// <summary>
    /// <paramref name="text"/> with the access key that <paramref name="current"/> uses inside its menu (a renamed item keeps its letter, so it
    /// stays unique); without that letter the text has no access key.
    /// </summary>
    public static string Keep(string current, string text)
    {
        var plain = Strings.Plain(text);
        if (Of(current) is not { } letter)
        {
            return plain;
        }

        var used = new HashSet<char>(plain.Select(char.ToUpperInvariant).Where(c => c != letter).Distinct());
        var position = Candidate(plain, used, wordStart: true);
        if (position < 0 || char.ToUpperInvariant(plain[position]) != letter)
        {
            position = plain.ToUpperInvariant().IndexOf(letter);
        }

        return position < 0 ? plain : plain[..position] + "&" + plain[position..];
    }

    private static int Candidate(string plain, HashSet<char> used, bool wordStart)
    {
        for (var i = 0; i < plain.Length; i++)
        {
            var c = plain[i];
            if (!char.IsLetterOrDigit(c) || used.Contains(char.ToUpperInvariant(c)))
            {
                continue;
            }

            if (!wordStart || i == 0 || !char.IsLetterOrDigit(plain[i - 1]))
            {
                return i;
            }
        }

        return -1;
    }
}
