namespace DsmAccess.WinForms;

/// <summary>
/// "Administracja NAS": accounts, groups, shared folders and permissions, file services, logs, IP blocking and DSM update.
/// A ComboBox selects the section; panels are created on first use and kept alive.
/// The hub has exactly one entry for this window; the sections are chosen here (<see cref="AvailableSections"/> is also the hub's
/// gate), and the window reopens at the section shown last in this session.
/// </summary>
internal sealed class AdministrationForm : Form
{
    public enum SectionId { Users, Groups, Shares, FileServices, Logs, Block, Update }

    private readonly AppSession _session;
    private readonly ComboBox _selector = new();
    private readonly Panel _host = new() { Dock = DockStyle.Fill, TabStop = false };
    private readonly List<(SectionId Id, string Title)> _sections = [];
    private readonly Dictionary<SectionId, AdminPanel> _panels = [];
    private AdminPanel? _current;

    /// <summary>The sections this NAS offers, in window order; the hub lists the window only when there is at least one.</summary>
    public static IReadOnlyList<(SectionId Id, string Title)> AvailableSections(Core.Networking.DsmCapabilities caps)
    {
        var sections = new List<(SectionId, string)>();
        void Add(bool supported, SectionId id, string title)
        {
            if (supported)
            {
                sections.Add((id, title));
            }
        }

        Add(caps.Supports("SYNO.Core.User") && caps.Supports("SYNO.Core.Group"), SectionId.Users, Strings.AdminSecUsers);
        Add(caps.Supports("SYNO.Core.Group"), SectionId.Groups, Strings.AdminSecGroups);
        Add(caps.Supports("SYNO.Core.Share"), SectionId.Shares, Strings.AdminSecShares);
        Add(caps.SupportsPrefix("SYNO.Core.FileServ") || caps.Supports("SYNO.Backup.Service.NetworkBackup"), SectionId.FileServices, Strings.AdminSecFileServices);
        Add(caps.Supports("SYNO.Core.SyslogClient.Log"), SectionId.Logs, Strings.AdminSecLogs);
        Add(caps.Supports("SYNO.Core.Security.AutoBlock.Rules"), SectionId.Block, Strings.AdminSecBlock);
        Add(caps.Supports("SYNO.Core.Upgrade"), SectionId.Update, Strings.AdminSecUpdate);
        return sections;
    }

    /// <summary>The section the window opens at: <c>initial</c> when this NAS offers it, else the first section (null when there is none).</summary>
    public SectionId? InitialSection { get; }

    /// <summary>The section titles of the selector, in order (tests compare them with the hub's list).</summary>
    internal IReadOnlyList<string> SectionTitles => _sections.Select(s => s.Title).ToList();

    public AdministrationForm(AppSession session, SectionId initial)
    {
        _session = session;
        DialogUi.Setup(this, Strings.AdminTitle, new Size(980, 700));
        _sections.AddRange(AvailableSections(session.Capabilities));

        var label = DialogUi.Caption(Strings.AdminSectionLabel);
        _selector.DropDownStyle = ComboBoxStyle.DropDownList;
        _selector.Dock = DockStyle.Fill;
        _selector.AccessibleName = Strings.AdminSectionName;
        _selector.AccessibleDescription = Strings.AdminSectionDescription;
        _selector.TabStop = true;
        foreach (var (_, title) in _sections)
        {
            _selector.Items.Add(title);
        }

        var refresh = DialogUi.Action(Strings.SysRefresh, Strings.SysRefreshName);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);
        refresh.Click += (_, _) => _ = _current?.LoadAsync();
        close.Click += (_, _) => Close();
        _selector.SelectedIndexChanged += async (_, _) => await ShowSectionAsync();

        DialogUi.Stack(this, _host, label, _selector, _host, DialogUi.ButtonRow(refresh, close));
        // Enter refreshes the current section (harmless); Esc closes. Lists keep Enter for themselves.
        AcceptButton = refresh;
        CancelButton = close;
        ActiveControl = _selector;

        var start = Math.Max(0, _sections.FindIndex(s => s.Id == initial));
        InitialSection = _sections.Count == 0 ? null : _sections[start].Id;
        Shown += (_, _) =>
        {
            if (_sections.Count == 0)
            {
                MessageBox.Show(this, Strings.AdminNothingAvailable, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
                return;
            }

            _selector.SelectedIndex = start;
        };
        FormClosing += (_, e) =>
        {
            if (_panels.Values.Any(p => p.IsBusyWithLongOperation)
                && !ConfirmDialog.YesNo(this, Text, Strings.AdminCloseBusy))
            {
                e.Cancel = true;
                return;
            }

            // The DSM update belongs to the session; closing this window does not stop following it. Said once, where to find it.
            if (_session.UpgradeTracking.IsActive && !SessionUi.Ended && e.CloseReason == CloseReason.UserClosing)
            {
                MessageBox.Show(this, Strings.UpgWindowClosedNotice, Strings.UpgTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        };
        FormClosed += (_, _) =>
        {
            foreach (var panel in _panels.Values)
            {
                panel.Dispose();
            }
        };
    }

    private AdminPanel Create(SectionId id) => id switch
    {
        SectionId.Users => new UsersPanel(_session),
        SectionId.Groups => new GroupsPanel(_session),
        SectionId.Shares => new SharesPanel(_session),
        SectionId.FileServices => new FileServicesPanel(_session),
        SectionId.Logs => new LogsPanel(_session),
        SectionId.Block => new BlockListPanel(_session),
        _ => new UpdatePanel(_session),
    };

    private async Task ShowSectionAsync()
    {
        if (_selector.SelectedIndex < 0)
        {
            return;
        }

        var id = _sections[_selector.SelectedIndex].Id;
        _session.Navigation.AdministrationSection = id; // reopening the window in this session starts here
        var (panel, firstTime) = AttachSection(id);
        if (firstTime)
        {
            await panel.LoadAsync();
        }
    }

    /// <summary>Creates (once) and shows the panel of a section, without loading its data; the access keys are resolved with the window's own.</summary>
    private (AdminPanel Panel, bool FirstTime) AttachSection(SectionId id)
    {
        var firstTime = !_panels.TryGetValue(id, out var panel);
        if (firstTime)
        {
            panel = Create(id);
            _panels[id] = panel;
            _host.Controls.Add(panel);
        }

        foreach (var other in _panels.Values)
        {
            other.Visible = other == panel;
        }

        _current = panel;
        panel!.BringToFront();
        AccessKeys.Resolve(this);
        return (panel, firstTime);
    }

    /// <summary>The panel of a section shown without loading its data (tests check the window with one section at a time).</summary>
    internal AdminPanel ShowSectionWithoutLoading(SectionId id) => AttachSection(id).Panel;
}
