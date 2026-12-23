using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Live;

namespace EstateKeeper.Windows;

/// <summary>
/// A plot's details in their own window. Opened and closed from a plot's winning chance line in the main window, and
/// closed with its own Close button or the X in its header. Shows one plot at a time: opening another plot swaps it.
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

    /// <summary>Gets or sets what to do when the window closes (by any means).</summary>
    public Action? Closed { get; set; }

    /// <summary>Gets the world of the plot shown.</summary>
    public string World { get; private set; } = string.Empty;

    /// <summary>Gets the district of the plot shown.</summary>
    public ResidentialDistrict District { get; private set; }

    /// <summary>Gets the ward of the plot shown.</summary>
    public int Ward { get; private set; }

    /// <summary>Gets the plot number shown.</summary>
    public int Plot { get; private set; }

    /// <summary>Gets whether the window is open on this plot.</summary>
    public bool Shows(LivePlot live) => IsOpen && live.IsAt(World, District, Ward, Plot);

    /// <summary>Opens the window on a plot, or closes it when it already shows that plot.</summary>
    public void Toggle(LivePlot live)
    {
        if (Shows(live))
        {
            IsOpen = false;
            return;
        }

        Open(live);
    }

    /// <summary>Opens the window on a plot and brings it to the front.</summary>
    public void Open(LivePlot live)
    {
        World = live.World;
        District = live.District;
        Ward = live.Ward;
        Plot = live.Plot;
        WindowName = $"{live.Label}###ek-plot-details";
        IsOpen = true;
        BringToFront();
    }

    public override void OnClose() => Closed?.Invoke();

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
