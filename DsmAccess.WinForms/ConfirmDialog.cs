namespace DsmAccess.WinForms;

/// <summary>
/// Accessible confirmation: the message sits in a focusable read-only multi-line box (arrow keys, copy), followed by the action buttons.
/// For destructive questions <c>Enter</c> is bound to Cancel so a stray key press can never confirm; otherwise Enter takes the first
/// action. Esc always cancels.
/// <para>
/// Size: the window is as large as the message and the list need, scaled to the display, and never larger than the working
/// area of its monitor. A message or a list that does not fit scrolls inside its own box (the message first gets what it needs, the list the
/// rest, each at least a few lines); the buttons sit outside every scrolling area and are always reachable.
/// </para>
/// </summary>
internal sealed class ConfirmDialog : Form
{
    private const int ContentWidthDesign = 480;

    private readonly Panel _content;
    private readonly TableLayoutPanel _layout;
    private readonly Label _messageLabel;
    private readonly TextBox _message;
    private readonly Label? _listLabel;
    private readonly ListView? _list;
    private readonly FlowLayoutPanel _row;
    private readonly Size _chrome;
    private readonly int _listCount;
    private readonly int _widestItem;

    private ConfirmDialog(string title, string messageLabel, string messageName, string message, string[] actions, string cancelText, bool destructive, string? listLabel, string? listName, IReadOnlyList<string>? listItems)
    {
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        Padding = new Padding(LogicalToDeviceUnits(12));
        ClientSize = new Size(LogicalToDeviceUnits(300), LogicalToDeviceUnits(200));
        _chrome = DialogSizing.Chrome(this);

        _layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        var index = 0;
        void Add(Control control)
        {
            control.TabIndex = index++;
            _layout.Controls.Add(control);
        }

        _messageLabel = new Label { Text = messageLabel, UseMnemonic = true, AutoSize = true, TabStop = false };
        Add(_messageLabel);
        _message = DialogUi.ReadOnlyText(messageName, true, LogicalToDeviceUnits(110));
        _message.Dock = DockStyle.None;
        _message.WordWrap = true;
        _message.Text = message;
        Add(_message);

        if (listItems is { Count: > 0 })
        {
            _listLabel = new Label { Text = listLabel, UseMnemonic = true, AutoSize = true, TabStop = false, Margin = new Padding(3, 8, 3, 2) };
            Add(_listLabel);
            // The order of the list is the order of what will happen (plan steps, write steps): never sorted.
            _list = DialogUi.Table(listName ?? string.Empty, null, false, sortable: false, (listName ?? string.Empty, LogicalToDeviceUnits(460)));
            _list.Dock = DockStyle.None;
            _list.HeaderStyle = ColumnHeaderStyle.None;
            foreach (var item in listItems)
            {
                _list.Items.Add(item);
            }

            _listCount = listItems.Count;
            _widestItem = listItems.Max(item => TextRenderer.MeasureText(item, _list.Font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width);
            Add(_list);
        }

        var buttons = new List<Button>();
        for (var i = 0; i < actions.Length; i++)
        {
            var action = actions[i];
            var button = new Button { Text = action, AccessibleName = Strings.Plain(action), AutoSize = true, UseMnemonic = true, TabStop = true };
            var result = i;
            button.Click += (_, _) =>
            {
                Choice = result;
                DialogResult = DialogResult.OK;
            };
            buttons.Add(button);
        }

        var cancel = new Button { Text = cancelText, AccessibleName = Strings.Plain(cancelText), AutoSize = true, UseMnemonic = true, TabStop = true, DialogResult = DialogResult.Cancel };
        buttons.Add(cancel);
        _row = DialogUi.ButtonRow([.. buttons]);
        _row.Dock = DockStyle.Bottom;
        _row.Margin = new Padding(3, 12, 3, 0);
        _row.Padding = new Padding(0, LogicalToDeviceUnits(8), 0, 0);

        _content = new Panel { Dock = DockStyle.Fill, AutoScroll = true, TabStop = false, TabIndex = 0 };
        _content.Controls.Add(_layout);
        _row.TabIndex = 1;
        Controls.Add(_content);
        Controls.Add(_row);

        AcceptButton = destructive ? cancel : buttons[0];
        CancelButton = cancel;
        ActiveControl = destructive ? cancel : _message;
        FitToContent(DialogSizing.WorkingAreaFor(Form.ActiveForm));
        // Two actions could mark the same letter (Download Station: "&Usuń" and "Usuń i oznacz jako &ukończone"); one key per window.
        AccessKeys.Watch(this);
    }

    /// <summary>Index of the chosen action; -1 for cancel.</summary>
    public int Choice { get; private set; } = -1;

    /// <summary>The scrolling content (message, list); the action buttons are outside it.</summary>
    internal Panel ContentPanel => _content;

    /// <summary>The row of action buttons, docked at the bottom.</summary>
    internal FlowLayoutPanel ButtonRowPanel => _row;

    /// <summary>The read-only message box.</summary>
    internal TextBox MessageText => _message;

    /// <summary>The list below the message, or null.</summary>
    internal ListView? ListControl => _list;

    /// <summary>
    /// Sizes the window and its boxes to what the content needs inside <paramref name="area"/> (the working area of the monitor): the message
    /// box gets the height of its text, the list the height of its rows, both limited so that the whole window, frame included, fits; the
    /// buttons keep their row. Called while the window is built and again just before it is shown.
    /// </summary>
    internal void FitToContent(Rectangle area)
    {
        var maximum = DialogSizing.MaximumClient(area, _chrome);
        var scrollBar = SystemInformation.VerticalScrollBarWidth;
        var inner = maximum.Width - Padding.Horizontal;
        var contentWidth = Math.Min(LogicalToDeviceUnits(ContentWidthDesign), Math.Max(40, inner - scrollBar - 8));
        _message.Width = contentWidth;

        // What is above and below the two boxes.
        var rowHeight = _row.GetPreferredSize(new Size(contentWidth + scrollBar, 0)).Height;
        var labels = _messageLabel.GetPreferredSize(Size.Empty).Height + _messageLabel.Margin.Vertical
            + (_listLabel is null ? 0 : _listLabel.GetPreferredSize(Size.Empty).Height + _listLabel.Margin.Vertical);
        var boxMargins = _message.Margin.Vertical + (_list?.Margin.Vertical ?? 0);
        var room = Math.Max(0, maximum.Height - Padding.Vertical - rowHeight - labels - boxMargins - 8);

        var messageNeed = DialogSizing.TextBoxHeight(_message, _message.Text, contentWidth, 3, 500);
        var messageMinimum = DialogSizing.TextBoxHeight(_message, string.Empty, contentWidth, 3, 3);
        int messageHeight, listHeight;
        if (_list is null)
        {
            messageHeight = Math.Min(messageNeed, Math.Max(messageMinimum, room));
        }
        else
        {
            // A two-step install plan with long lines would show about one row, because the horizontal scroll bar that the long lines
            // bring takes a row's height. The rows are measured when the list exists, and that bar's height is added when the column is wider.
            var rowPixels = RowPixels(_list);
            var columnWidth = Math.Max(contentWidth - scrollBar - 6, Math.Min(_widestItem + 16, LogicalToDeviceUnits(2400)));
            var horizontalBar = columnWidth > contentWidth - scrollBar - 6 ? SystemInformation.HorizontalScrollBarHeight : 0;
            var frame = 2 * SystemInformation.BorderSize.Height + 4 + horizontalBar;
            var listNeed = _listCount * rowPixels + frame;
            var listMinimum = Math.Min(listNeed, 3 * rowPixels + frame);
            if (messageNeed + listNeed <= room)
            {
                messageHeight = messageNeed;
                listHeight = listNeed;
            }
            else
            {
                // The message first gets what it needs but leaves the list at least a few rows; the list takes what is left.
                messageHeight = Math.Clamp(messageNeed, messageMinimum, Math.Max(messageMinimum, room - listMinimum));
                listHeight = Math.Max(listMinimum, Math.Min(listNeed, room - messageHeight));
            }

            _list.Width = contentWidth;
            _list.Height = listHeight;
            _list.Columns[0].Width = columnWidth;
        }

        _message.Height = messageHeight;
        _layout.PerformLayout();
        var layoutSize = _layout.GetPreferredSize(Size.Empty);
        var height = Math.Min(maximum.Height, layoutSize.Height + rowHeight + Padding.Vertical + 8);
        var needsScroll = layoutSize.Height + rowHeight + Padding.Vertical + 8 > maximum.Height;
        var width = Math.Min(maximum.Width, Math.Max(layoutSize.Width + (needsScroll ? scrollBar : 0) + Padding.Horizontal + 8, _row.GetPreferredSize(Size.Empty).Width + Padding.Horizontal));
        ClientSize = new Size(width, height);
    }

    /// <summary>The height of one row: measured once the list exists, else the font height plus the row padding of a details list.</summary>
    private static int RowPixels(ListView list)
    {
        if (list.IsHandleCreated && list.Items.Count > 0 && list.GetItemRect(0).Height is > 0 and var measured)
        {
            return measured;
        }

        return list.Font.Height + 5;
    }

    protected override void OnLoad(EventArgs e)
    {
        var area = DialogSizing.WorkingAreaFor(Owner);
        FitToContent(area);
        base.OnLoad(e);
        Location = DialogSizing.Place(Size, area, Owner?.Bounds);
    }

    /// <summary>The dialog for <paramref name="spec"/>, not shown (tests read its buttons and defaults; <see cref="Ask(IWin32Window, ConfirmSpec)"/> shows it).</summary>
    internal static ConfirmDialog Create(ConfirmSpec spec) => Create(spec, null);

    /// <summary>
    /// As <see cref="Create(ConfirmSpec)"/>; a destructive question (<see cref="ConfirmSpec.CancelIsDefault"/>) asked from a window of a session also
    /// names the NAS, the account and the route it acts on (<see cref="SessionWindows.WithTarget"/>).
    /// </summary>
    internal static ConfirmDialog Create(ConfirmSpec spec, IWin32Window? owner) =>
        new(spec.Title, Strings.PkgMessageLabel, Strings.PkgMessageName, Target(owner, spec.Message, spec.CancelIsDefault), spec.Actions, Strings.PkgCancel,
            spec.CancelIsDefault, spec.ListLabel, spec.ListName, spec.ListItems);

    /// <summary>Shows the dialog for <paramref name="spec"/>; returns the index of the chosen action or -1 when cancelled.</summary>
    public static int Ask(IWin32Window owner, ConfirmSpec spec)
    {
        using var dialog = Create(spec, owner);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Choice : -1;
    }

    private static string Target(IWin32Window? owner, string message, bool destructive) => destructive ? SessionWindows.WithTarget(owner, message) : message;

    /// <summary>Shows the dialog; returns the index of the chosen action or -1 when cancelled.</summary>
    public static int Ask(
        IWin32Window owner,
        string title,
        string message,
        string[] actions,
        bool destructive = false,
        string? cancelText = null,
        string? listLabel = null,
        string? listName = null,
        IReadOnlyList<string>? listItems = null)
    {
        using var dialog = new ConfirmDialog(title, Strings.PkgMessageLabel, Strings.PkgMessageName, Target(owner, message, destructive), actions, cancelText ?? Strings.PkgCancel, destructive, listLabel, listName, listItems);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.Choice : -1;
    }

    /// <summary>One action plus Cancel. Returns true when the action was chosen.</summary>
    public static bool Confirm(IWin32Window owner, string title, string message, string actionText, bool destructive = false) =>
        Ask(owner, title, message, [actionText], destructive) == 0;

    /// <summary>
    /// A Yes/No question with the program's own "Tak"/"Nie" ("Yes"/"No") buttons in the interface language; the system message box shows them in the
    /// language of Windows. With <paramref name="defaultNo"/> Enter answers No and No has the focus; Esc always answers No.
    /// The message is shown as given (a caller that acts on a NAS adds the target itself).
    /// </summary>
    internal static ConfirmDialog CreateYesNo(string title, string message, bool defaultNo) =>
        new(title, Strings.PkgMessageLabel, Strings.PkgMessageName, message, [Strings.YesAction], Strings.NoAction, defaultNo, null, null, null);

    /// <summary>Shows <see cref="CreateYesNo"/>; true only for an explicit Yes.</summary>
    public static bool YesNo(IWin32Window? owner, string title, string message, bool defaultNo = true)
    {
        using var dialog = CreateYesNo(title, message, defaultNo);
        var result = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        return result == DialogResult.OK && dialog.Choice == 0;
    }
}
