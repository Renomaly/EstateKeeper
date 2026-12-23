using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Housing;

namespace EstateKeeper.Windows;

/// <summary>
/// A plot's details in a window of their own, opened from the details in the main window. Shows one plot at a time: opening
/// another swaps it.
/// </summary>
internal sealed class PlotDetailsWindow : Window
{
    private readonly Action<PlotDetailsWindow> body;
    private IDisposable? style;

    public PlotDetailsWindow(Action<PlotDetailsWindow> body)
        : base("Plot details###ek-plot-details", WindowHeader.Flags)
    {
        this.body = body;
        Size = new Vector2(700, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(380, 300) };
        BgAlpha = 1f;
        WindowOptions.NoMenu(this);
    }

    /// <summary>Gets or sets the colours of the house hunt's pages, which turn to night while results are out.</summary>
    public Func<Core.Look.Palette>? Colours { get; set; }

    /// <summary>Gets the world of the plot shown.</summary>
    public string World { get; private set; } = string.Empty;

    /// <summary>Gets the district of the plot shown.</summary>
    public ResidentialDistrict District { get; private set; }

    /// <summary>Gets the ward of the plot shown.</summary>
    public int Ward { get; private set; }

    /// <summary>Gets the plot number shown.</summary>
    public int Plot { get; private set; }

    /// <summary>Gets whether the window is open on this plot.</summary>
    public bool Shows(string world, ResidentialDistrict district, int ward, int plot) =>
        IsOpen && District == district && Ward == ward && Plot == plot && World.Equals(world, StringComparison.OrdinalIgnoreCase);

    /// <summary>Opens the window on a plot, or closes it when it already shows that plot.</summary>
    public void Toggle(string world, ResidentialDistrict district, int ward, int plot)
    {
        if (Shows(world, district, ward, plot))
        {
            IsOpen = false;
            return;
        }

        Open(world, district, ward, plot);
    }

    /// <summary>Opens the window on a plot and brings it to the front.</summary>
    public void Open(string world, ResidentialDistrict district, int ward, int plot)
    {
        (World, District, Ward, Plot) = (world, district, ward, plot);
        WindowName = $"{HousingInfo.Address(district, ward, plot)}###ek-plot-details";
        IsOpen = true;
        BringToFront();
    }

    public override void PreDraw() => style = Theme.Push(Colours?.Invoke(), ownHeader: true);

    public override void PostDraw()
    {
        style?.Dispose();
        style = null;
    }

    public override void Draw()
    {
        using var content = Theme.PushContent();
        body(this);
    }
}
