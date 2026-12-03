using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

internal enum ModuleSection { Overview, Files, Administration, Applications }

/// <summary>
/// One entry of the module hub = one window. Windows with several sections (System and storage, NAS administration) have exactly one
/// entry; their sections are chosen inside the window.
/// </summary>
internal enum HubEntry
{
    SystemStorage, Files, Downloads, Administration, Packages, UsbCopy, HyperBackup, Containers, VirtualMachines, Surveillance,
}

/// <summary>A listed hub entry: its group and, for a window with sections, the titles of the sections this NAS offers (in window order).</summary>
internal sealed record HubItem(HubEntry Entry, ModuleSection Group, IReadOnlyList<string> Sections);

/// <summary>
/// The hub catalogue in display order. An entry is listed only when the window it opens has something to show on this NAS:
/// a window with sections uses exactly the section gates of that window (<see cref="SystemStorageForm.AvailableSections"/>,
/// <see cref="AdministrationForm.AvailableSections"/>), so the hub can never promise a section the window does not offer.
/// </summary>
internal static class HubCatalog
{
    public static IReadOnlyList<HubItem> Available(DsmCapabilities capabilities)
    {
        var items = new List<HubItem>();
        void Add(HubEntry entry, ModuleSection group, bool available, IReadOnlyList<string>? sections = null)
        {
            if (available)
            {
                items.Add(new HubItem(entry, group, sections ?? []));
            }
        }

        var system = SystemStorageForm.AvailableSections(capabilities);
        Add(HubEntry.SystemStorage, ModuleSection.Overview, system.Count > 0, system.Select(s => s.Title).ToList());
        Add(HubEntry.Files, ModuleSection.Files, capabilities.Supports("SYNO.FileStation.List"));
        Add(HubEntry.Downloads, ModuleSection.Files, capabilities.Supports("SYNO.DownloadStation.Task"));
        var administration = AdministrationForm.AvailableSections(capabilities);
        Add(HubEntry.Administration, ModuleSection.Administration, administration.Count > 0, administration.Select(s => s.Title).ToList());
        Add(HubEntry.Packages, ModuleSection.Administration, capabilities.Supports("SYNO.Core.Package"));
        Add(HubEntry.UsbCopy, ModuleSection.Applications, capabilities.Supports("SYNO.USBCopy"));
        Add(HubEntry.HyperBackup, ModuleSection.Applications, capabilities.Supports("SYNO.Backup.Task"));
        Add(HubEntry.Containers, ModuleSection.Applications, capabilities.Supports("SYNO.Docker.Container"));
        Add(HubEntry.VirtualMachines, ModuleSection.Applications,
            capabilities.Supports("SYNO.Virtualization.API.Guest") && capabilities.Supports("SYNO.Virtualization.API.Guest.Action"));
        Add(HubEntry.Surveillance, ModuleSection.Applications, capabilities.Supports("SYNO.SurveillanceStation.Camera"));
        return items;
    }
}
