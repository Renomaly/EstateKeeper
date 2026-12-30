using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using EstateKeeper.Core.Look;
using EstateKeeper.Core.Look.Caretaker;

namespace EstateKeeper.Windows;

/// <summary>
/// Caretaker in 3D, with brushstrokes (Renomaly: "I love the 3D painted!", 2026-12-27). It's in memory only while it's out.
/// Its picture is made of the same flat triangles as everything else in the windows, so it can't get in the way of how the
/// game or another plugin draws.
/// </summary>
internal sealed class CaretakerArt : IDisposable
{
    // Its picture is made anew this often at most. A faster screen shows the last one again.
    private const float PerSecond = 60;

    private Task<(CaretakerFigure Figure, IDalamudTextureWrap Skin)?>? loading;
    private CaretakerPose made;
    private float madeScale;
    private long madeAt;
    private long drawnAt;
    private CaretakerSeason season;

    /// <summary>Gets a value indicating whether it's ready to be drawn. The first look at this starts reading it.</summary>
    public bool Ready => Held is not null;

    /// <summary>Gets a value indicating whether it couldn't be read, so a still picture has to do.</summary>
    public bool Missing => loading is { IsCompleted: true } && Held is null;

    /// <summary>Gets where the lantern's flame is, from the middle of its feet, in pixels.</summary>
    public Vector2 Flame { get; private set; }

    /// <summary>Gets how much taller it is with what it wears, in the model's units.</summary>
    public float Taller => loading is { IsCompletedSuccessfully: true, Result.Figure: var figure } ? figure.Outfit?.Taller ?? 0 : 0;

    private (CaretakerFigure Figure, IDalamudTextureWrap Skin)? Held
    {
        get
        {
            drawnAt = Environment.TickCount64;
            if (loading is null)
            {
                var wears = season;
                loading = Task.Run(() => LoadAsync(wears));
            }

            return loading.IsCompletedSuccessfully ? loading.Result : null;
        }
    }

    /// <summary>Has it wear a season's outfit.</summary>
    /// <param name="wears">Which one.</param>
    public void Wear(CaretakerSeason wears)
    {
        if (wears != season)
        {
            season = wears;
            LetGo();
        }
    }

    /// <summary>Draws it.</summary>
    /// <param name="draw">What to draw on.</param>
    /// <param name="pose">How it stands.</param>
    /// <param name="feet">The middle of its feet on the screen.</param>
    /// <param name="scale">How many pixels one of its units is. It's about nine units tall.</param>
    /// <param name="shown">How much of it shows, 0 to 1.</param>
    public unsafe void Draw(ImDrawListPtr draw, in CaretakerPose pose, Vector2 feet, float scale, float shown = 1)
    {
        if (Held is not var (figure, skin) || scale <= 0 || shown <= 0)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (scale != madeScale || (pose != made && now - madeAt >= 1000 / PerSecond))
        {
            figure.Build(pose, Vector2.Zero, scale);
            (made, madeScale, madeAt, Flame) = (pose, scale, now, figure.Flame);
        }

        var corners = figure.Corners;
        var triangles = figure.Triangles;
        draw.PushTextureID(skin.Handle);
        draw.PrimReserve(triangles.Length, corners.Length);
        var first = draw.VtxCurrentIdx;
        var point = draw.VtxBuffer.Data + (draw.VtxBuffer.Size - corners.Length);
        foreach (var (at, on, colour) in corners)
        {
            var ink = shown >= 1 ? colour : (colour & 0x00FFFFFF) | ((uint)((colour >> 24) * shown) << 24);
            *point++ = new ImDrawVert { Pos = feet + at, Uv = on, Col = ink };
        }

        var index = draw.IdxBuffer.Data + (draw.IdxBuffer.Size - triangles.Length);
        foreach (var corner in triangles)
        {
            *index++ = (ushort)(first + corner);
        }

        draw.VtxCurrentIdx += (uint)corners.Length;
        draw.PopTextureID();
    }

    /// <summary>Lets go of it once it hasn't been drawn for a while. Called every frame.</summary>
    public void Tidy()
    {
        if (loading is { IsCompleted: true } && Environment.TickCount64 - drawnAt > 10_000)
        {
            LetGo();
        }
    }

    public void Dispose() => LetGo();

    private void LetGo()
    {
        loading?.ContinueWith(t => t.Result?.Skin.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        loading = null;
        madeScale = 0;
    }

    /// <summary>Reads one of its files, which are inside the DLL.</summary>
    internal static byte[] File(string name)
    {
        using var file = typeof(CaretakerArt).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException("The file isn't inside the plugin", name);
        using MemoryStream copy = new();
        file.CopyTo(copy);
        return copy.ToArray();
    }

    private static async Task<(CaretakerFigure Figure, IDalamudTextureWrap Skin)?> LoadAsync(CaretakerSeason wears)
    {
        try
        {
            var model = CaretakerModel.Read(File("caretaker.bin"));
            var picture = Painting.Read(File("caretaker-skin.png"));
            var skin = await Plugin.TextureProvider
                .CreateFromRawAsync(RawImageSpecification.Rgba32(picture.Width, picture.Height), picture.Pixels, "Caretaker")
                .ConfigureAwait(false);
            return (new CaretakerFigure(model, Outfit(wears)), skin);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Caretaker couldn't be loaded");
            return null;
        }
    }

    // Without its outfit it still answers, so a file that can't be read is no reason to leave it out.
    private static CaretakerOutfit? Outfit(CaretakerSeason wears)
    {
        try
        {
            return CaretakerOutfit.File(wears) is { } name ? CaretakerOutfit.Read(File(name)) : null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Caretaker's outfit couldn't be loaded");
            return null;
        }
    }
}
