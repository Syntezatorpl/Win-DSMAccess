using DsmAccess.Core.Containers;

namespace DsmAccess.WinForms;

/// <summary>
/// "Container Manager": a TabControl with Containers, Compose projects, Images, Registries, Networks and the event Log, each tab gated by its
/// own API. Panels are created once and kept; a tab loads on first use and its refresh timer runs only while it is
/// the selected tab. Ctrl+Tab switches tabs, F5 refreshes the current one.
/// </summary>
internal sealed class ContainerManagerForm : Form
{
    private readonly TabControl _tabs = new();
    private readonly List<ContainerPanel> _panels = [];
    private readonly HashSet<ContainerPanel> _loaded = [];

    public ContainerManagerForm(AppSession session)
    {
        DialogUi.Setup(this, Strings.CtTitle, new Size(1040, 700));
        KeyPreview = true;

        var caps = new ContainerService(session.Transport).GetCapabilities();
        _tabs.AccessibleName = Strings.CtTabsName;
        _tabs.Dock = DockStyle.Fill;
        _tabs.TabStop = true;

        void AddTab(bool supported, string title, Func<ContainerPanel> create)
        {
            if (!supported)
            {
                return;
            }

            var panel = create();
            var page = new TabPage(title) { AccessibleName = title, UseVisualStyleBackColor = true };
            page.Controls.Add(panel);
            _tabs.TabPages.Add(page);
            _panels.Add(panel);
        }

        AddTab(caps.Terminal, Strings.CtTabContainers, () => new ContainersPanel(session));
        AddTab(caps.Projects, Strings.CtTabProjects, () => new ProjectsPanel(session));
        AddTab(caps.Images, Strings.CtTabImages, () => new ImagesPanel(session));
        AddTab(caps.Registries, Strings.CtTabRegistries, () => new RegistriesPanel(session));
        AddTab(caps.Networks, Strings.CtTabNetworks, () => new NetworksPanel(session));
        AddTab(caps.Log, Strings.CtTabLog, () => new DockerLogPanel(session));

        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);
        close.Click += (_, _) => Close();
        _tabs.SelectedIndexChanged += async (_, _) => await ActivateCurrentAsync();
        KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.F5 && Current() is { } panel)
            {
                e.Handled = true;
                await panel.LoadAsync();
            }
        };

        DialogUi.Stack(this, _tabs, _tabs, DialogUi.ButtonRow(close));
        AcceptButton = close;
        CancelButton = close;
        ActiveControl = _tabs;

        Shown += async (_, _) =>
        {
            if (_panels.Count == 0)
            {
                MessageBox.Show(this, Strings.AdminNothingAvailable, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
                return;
            }

            await ActivateCurrentAsync();
        };
        FormClosed += (_, _) =>
        {
            foreach (var panel in _panels)
            {
                panel.Dispose();
            }
        };
    }

    private ContainerPanel? Current() => _tabs.SelectedIndex >= 0 && _tabs.SelectedIndex < _panels.Count ? _panels[_tabs.SelectedIndex] : null;

    private async Task ActivateCurrentAsync()
    {
        var current = Current();
        foreach (var panel in _panels)
        {
            panel.SetActive(panel == current);
        }

        if (current is not null && (_loaded.Add(current) || current.ReloadOnActivate))
        {
            await current.LoadAsync();
            if (!IsDisposed && _tabs.SelectedIndex == _panels.IndexOf(current))
            {
                current.FocusMain();
            }
        }
    }
}
