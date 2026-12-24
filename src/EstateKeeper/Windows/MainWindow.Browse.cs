using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Decorating;

namespace EstateKeeper.Windows;

internal sealed partial class MainWindow
{
    private string browseSearch = string.Empty;

    // The project new furnishings go into.
    private Guid browseInto = UnsortedProject;

    /// <summary>Opens Browse furnishings, to add to a project or to the furnishings that aren't in one.</summary>
    private void OpenBrowse(DecorProject? project, string search = "")
    {
        (browseInto, browseSearch) = (project?.Id ?? UnsortedProject, search);
        OpenPage(MainTab.Browse);
    }

    private void DrawBrowse()
    {
    }
}
