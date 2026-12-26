using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>What the card about visitors shows.</summary>
/// <param name="Home">The home's name.</param>
/// <param name="District">Its district, which gives the door and the colours.</param>
/// <param name="Night">Whether it's night outside.</param>
/// <param name="Arrived">Whether they arrived, or left.</param>
/// <param name="Names">Their names.</param>
/// <param name="Looks">Their paintings, as far as the game says who they are.</param>
internal sealed record VisitorScene(string Home, ResidentialDistrict District, bool Night, bool Arrived, IReadOnlyList<string> Names, IReadOnlyList<VisitorLook> Looks);

/// <summary>
/// Draws the card about visitors: a room with the home's front door, which opens on whoever came or goes (Renomaly approved
/// front-door-4.png, 2026-12-26). The door drifts shut as the card's time runs out, and the light on the floor with it.
/// Every size here is at 100% UI scale, counted from the card's top left corner. The door stands out above the room.
/// </summary>
/// <param name="scene">What to show.</param>
/// <param name="draw">What to draw on.</param>
/// <param name="origin">The card's top left corner on the screen.</param>
internal sealed class VisitorCard(VisitorScene scene, ImDrawListPtr draw, Vector2 origin)
{
    /// <summary>How wide the card is.</summary>
    public const float Wide = 380;

    /// <summary>How tall it is, with the part of the door above the room.</summary>
    public const float Tall = 168;

    /// <summary>Where the room starts, under the top of the door.</summary>
    public const float RoomTop = 34;

    private const float Corner = 14;

    // The doorway's top left corner, and the floor's back edge, which the door stands on.
    private const float DoorX = 46;
    private const float DoorY = 14;
    private const float Floor = DoorY + FrontDoor.Tall;

    // The door's and the visitors' paintings are cells of 110 by 150, with the doorway's corner at 18, 26.
    private const float CellWide = 110;
    private const float CellTall = 150;
    private const float CellX = 18;
    private const float CellY = 26;

    // How wide the landscape behind the door is.
    private const float Outside = 300;

    // Where the words start.
    private const float Words = 146;

    private readonly float scale = ImGuiHelpers.GlobalScale;
    private readonly Palette palette = Theme.Settings.ColoursFollowHome ? Palette.For(scene.District) : Palette.Mist;
    private readonly bool slides = FrontDoor.Slides(scene.District);

    private Vector4 Warm => Theme.Of(scene.Night ? new Rgb(255, 206, 130) : new Rgb(255, 226, 158));

    /// <summary>Draws the card.</summary>
    /// <param name="time">How long it has shown, in seconds, without the time it was pointed at.</param>
    public void Draw(float time)
    {
        var moving = Theme.Moving;
        var open = moving ? FrontDoor.Open(time) : 1;
        var light = FrontDoor.Light(open, slides);

        // Without moving pictures everybody stays where they are halfway.
        var at = moving ? time : 2;
        var heights = scene.Looks.Select(l => l.Height).ToList();
        var spots = scene.Arrived ? FrontDoor.Arriving(heights, at) : FrontDoor.Leaving(heights, at);
        var step = moving ? (int)(ImGui.GetTime() * (scene.Arrived ? 4 : 3.6)) : 0;

        using var alpha = ImRaii.PushStyle(ImGuiStyleVar.Alpha, moving ? Math.Max(FrontDoor.Shown(time), 0.01f) : 1);
        DrawRoom(light);
        DrawLight(light, spots, step);
        var door = Get(Picture.Door(scene.District), Picture.Door(scene.District).Width);
        if (light > 0)
        {
            DrawOutside(door, spots, step);
        }

        if (slides)
        {
            DrawDoor(door, open);
        }

        if (door is not null)
        {
            Image(door, Cell(0, 3), At(DoorX - CellX, DoorY - CellY), At(DoorX - CellX + CellWide, DoorY - CellY + CellTall), Vector4.One);
        }

        if (!slides)
        {
            DrawDoor(door, open);
        }

        DrawWords();
        if (!moving)
        {
            var left = Math.Clamp(1 - (time / FrontDoor.Seconds), 0, 1);
            draw.AddRectFilled(At(Corner, Tall - 3), At(Corner + ((Wide - (2 * Corner)) * left), Tall - 1), ImGui.GetColorU32(Theme.WithAlpha(Warm, 0.7f)), scale);
        }
    }

    private void DrawRoom(float light)
    {
        var (wall, middle) = (palette.Panel, palette.Middle);
        var ground = wall.Mix(new Rgb(0x1A, 0x0F, 0x0A), 0.45);
        draw.AddRectFilled(At(0, RoomTop), At(Wide, Tall), Colour(ground), Corner * scale);
        draw.AddRectFilled(At(0, RoomTop), At(Wide, Floor), Colour(wall), Corner * scale, ImDrawFlags.RoundCornersTop);

        // The boards of the wall, away from its round corners.
        for (var x = 24f; x < Wide - 10; x += 24)
        {
            draw.AddRectFilled(At(x, RoomTop), At(x + 1, Floor - 7), ImGui.GetColorU32(new Vector4(1, 1, 1, 0.045f)));
        }

        // The light on the wall around the door.
        if (light > 0 && Get(Picture.Glow, 300) is { } glow)
        {
            const float round = 150;
            var middleAt = new Vector2(DoorX + 50, RoomTop + 55);
            var from = new Vector2(0, RoomTop);
            var to = new Vector2(middleAt.X + round, Floor);
            var whole = middleAt - new Vector2(round);
            var strength = (scene.Arrived ? 0.5f : 0.26f) * light;
            draw.AddImageRounded(glow.Handle, At(from), At(to), (from - whole) / (2 * round), (to - whole) / (2 * round), ImGui.GetColorU32(Theme.WithAlpha(Warm, strength)), Corner * scale, ImDrawFlags.RoundCornersTopLeft);
        }

        draw.AddRectFilled(At(0, Floor - 7), At(Wide, Floor), Colour(wall.Mix(middle, 0.38)));
        draw.AddRectFilled(At(0, Floor - 7), At(Wide, Floor - 6), ImGui.GetColorU32(new Vector4(1, 1, 1, 0.13f)));

        // The floor is darkest at the wall, and its boards run towards the player.
        var (dark, none) = (ImGui.GetColorU32(new Vector4(0, 0, 0, 0.3f)), ImGui.GetColorU32(Vector4.Zero));
        draw.AddRectFilledMultiColor(At(0, Floor), At(Wide, Tall - Corner), dark, dark, none, none);
        var line = ImGui.GetColorU32(new Vector4(0, 0, 0, 0.28f));
        Vector2[] floor = [new(0, Floor), new(Wide, Floor), new(Wide, Tall - Corner), new(Wide - Corner, Tall), new(Corner, Tall), new(0, Tall - Corner)];
        const float centre = DoorX + (FrontDoor.Wide / 2);
        for (var across = -15f; across < Wide + 60; across += 29.5f)
        {
            var (back, front) = (across, centre + ((across - centre) * 1.65f));
            var board = FrontDoor.Cut([(new Vector2(back, Floor), default), (new Vector2(front, Tall), default)], floor);
            if (board.Count > 1)
            {
                draw.AddLine(At(board.MinBy(p => p.At.Y).At), At(board.MaxBy(p => p.At.Y).At), line, scale);
            }
        }

        draw.AddRect(At(0, RoomTop), At(Wide, Tall), Colour(palette.Line), Corner * scale, ImDrawFlags.RoundCornersAll, scale);
    }

    // The light on the floor, as wide as the door is open, with the visitors' shadows in it.
    private void DrawLight(float light, IReadOnlyList<DoorSpot> spots, int step)
    {
        if (light <= 0.005f)
        {
            return;
        }

        const float right = DoorX + FrontDoor.Wide;
        const float foot = Tall - 1;
        Vector2[] shape = [new(right - (FrontDoor.Wide * light), Floor), new(right, Floor), new(right + (150 * light) + 10, foot), new(right - (FrontDoor.Wide * light) + (42 * light), foot)];
        var (low, high) = (shape[0], shape[2]);
        var strength = Math.Min(1, light * 4) * (scene.Arrived ? 1 : 0.5f);
        var strong = scene.Night ? 0.75f : 0.9f;
        uint Shine(Vector2 p)
        {
            var share = (((p.X - low.X) / (high.X - low.X)) + ((p.Y - low.Y) / (high.Y - low.Y))) / 2;
            return ImGui.GetColorU32(Theme.WithAlpha(Warm, strength * (strong + ((0.28f - strong) * share))));
        }

        var first = draw.VtxBuffer.Size;
        draw.AddQuadFilled(At(shape[0]), At(shape[1]), At(shape[2]), At(shape[3]), 0xFFFFFFFF);
        Recolour(first, p => Shine((p - origin) / scale));

        foreach (var spot in spots)
        {
            var picture = Picture.Visitor(scene.Looks[spot.Who]);
            if (Get(picture, picture.Width * spot.Size) is not { } wrap)
            {
                continue;
            }

            // The painting lies on the floor, head towards the player and leaning to the right.
            var (from, to) = Cell(Frame(step), 4);
            Vector2 Lying(float x, float y)
            {
                var down = -0.42f * spot.Size * y;
                return new Vector2(DoorX + spot.X + (0.9f * spot.Size * x) + (1.15f * down), Floor - 1 + down);
            }

            var shadow = FrontDoor.Cut(
                [
                    (Lying(-CellWide / 2, -(CellTall - 8)), from),
                    (Lying(CellWide / 2, -(CellTall - 8)), new Vector2(to.X, from.Y)),
                    (Lying(CellWide / 2, 8), to),
                    (Lying(-CellWide / 2, 8), new Vector2(from.X, to.Y)),
                ],
                shape);
            var dark = ImGui.GetColorU32(new Vector4(0, 0, 0, (scene.Arrived ? 0.5f : 0.15f) * Math.Min(1, light * 1.3f)));
            for (var i = 1; i + 1 < shadow.Count; i++)
            {
                var (a, b, c) = (shadow[0], shadow[i], shadow[i + 1]);
                draw.AddImageQuad(wrap.Handle, At(a.At), At(b.At), At(c.At), At(c.At), a.On, b.On, c.On, c.On, dark);
            }
        }
    }

    // What the doorway shows: the district by day or by night, the path, and the visitors.
    private void DrawOutside(IDalamudTextureWrap? door, IReadOnlyList<DoorSpot> spots, int step)
    {
        var sky = scene.Night ? Skies.HomeNight : Skies.For(scene.District);
        InDoorway(new Vector2(-1, -8), new Vector2(FrontDoor.Wide + 1, FrontDoor.Tall), (from, to) =>
        {
            var top = from.Y;
            foreach (var stop in sky.Select(s => (s.At * (FrontDoor.Tall + 8)) - 8).Append(FrontDoor.Tall))
            {
                var foot = Math.Min(stop, to.Y);
                if (foot <= top)
                {
                    continue;
                }

                uint Of(float y) => Colour(Skies.At(sky, (y + 8) / (FrontDoor.Tall + 8)));
                draw.AddRectFilledMultiColor(InDoor(from.X, top), InDoor(to.X, foot), Of(top), Of(top), Of(foot), Of(foot));
                top = foot;
            }
        });

        // The part of the landscape beside the house, as if the player looked out of it.
        var beside = scene.District switch
        {
            ResidentialDistrict.LavenderBeds => 0.38f,
            ResidentialDistrict.Shirogane => 0.385f,
            ResidentialDistrict.Empyreum => 0.45f,
            _ => 0.44f,
        };
        var land = Picture.Home(scene.District, scene.Night);
        var tall = Outside * land.Height / land.Width;
        Painted(Get(land, Outside), (Vector2.Zero, Vector2.One), new Vector2(-beside * Outside, FrontDoor.Tall - tall), new Vector2(Outside, tall), Vector4.One);
        if (!scene.Arrived)
        {
            Painted(door, Cell(2, 3), new Vector2(-CellX, -CellY), new Vector2(CellWide, CellTall), new Vector4(1, 1, 1, scene.Night ? 0.45f : 1));
        }

        var glow = Get(Picture.Glow, 140);
        Painted(glow, (Vector2.Zero, Vector2.One), new Vector2(-23, 3), new Vector2(120, 140), Theme.WithAlpha(Warm, 0.5f));
        foreach (var spot in spots)
        {
            var picture = Picture.Visitor(scene.Looks[spot.Who]);
            var size = new Vector2(CellWide, CellTall) * spot.Size;
            var bob = !scene.Arrived && ((step + spot.Who) % 2) == 1 ? 0.8f * spot.Size : 0;
            var corner = new Vector2(spot.X - (size.X / 2), FrontDoor.Tall - spot.Up - bob - ((CellTall - 8) * spot.Size));
            var shade = scene.Night ? 0.8f : 1;
            Painted(Get(picture, picture.Width * spot.Size), Cell(Frame(step + spot.Who), 4), corner, size, new Vector4(shade, shade, shade, 1));
            if (scene.Night && !scene.Arrived)
            {
                // Their lantern, at the right hand.
                var around = new Vector2(64 * spot.Size);
                var lantern = corner + (new Vector2(CellX + 57, CellY + 100) * spot.Size);
                Painted(glow, (Vector2.Zero, Vector2.One), lantern - (around / 2), around, new Vector4(1, 0.83f, 0.5f, 0.7f));
            }
        }
    }

    // The door itself, in upright strips, because a picture seen at an angle isn't evenly narrower.
    private void DrawDoor(IDalamudTextureWrap? wrap, float open)
    {
        if (wrap is null)
        {
            return;
        }

        const int strips = 14;
        const float above = -8;
        var bright = slides ? 1 : 1 - (0.28f * Math.Clamp(open, 0, 1));
        var tint = new Vector4(bright, bright, bright, 1);
        var (from, to) = Cell(1, 3);
        Vector2 On(float x, float y) => from + ((to - from) * new Vector2((x + CellX) / CellWide, (y + CellY) / CellTall));
        if (slides)
        {
            // Beside the doorway it slides along the wall, so there it ends where the room does.
            var shift = FrontDoor.OnDoor(open, slides, 0, 0).X;
            Part(Math.Max(shift, -37), Math.Min(0, shift + FrontDoor.Wide), RoomTop - DoorY);
            Part(Math.Max(shift, 0), Math.Min(FrontDoor.Wide, shift + FrontDoor.Wide), 0);
            return;

            void Part(float left, float right, float top)
            {
                if (left < right)
                {
                    Image(wrap, (On(left - shift, top), On(right - shift, FrontDoor.Tall)), InDoor(left, top), InDoor(right, FrontDoor.Tall), tint);
                }
            }
        }

        var colour = ImGui.GetColorU32(tint);
        for (var i = 0; i < strips; i++)
        {
            var (left, right) = (FrontDoor.Wide * i / strips, FrontDoor.Wide * (i + 1) / strips);
            Vector2 There(float x, float y) => InDoor(FrontDoor.OnDoor(open, slides, x, y));
            draw.AddImageQuad(
                wrap.Handle,
                There(left, above),
                There(right, above),
                There(right, FrontDoor.Tall),
                There(left, FrontDoor.Tall),
                On(left, above),
                On(right, above),
                On(right, FrontDoor.Tall),
                On(left, FrontDoor.Tall),
                colour);
        }
    }

    private void DrawWords()
    {
        var fonts = Theme.Fonts;
        var pen = new Lettering(draw, origin);
        var words = VisitorWords.For(scene.Names, scene.Arrived);
        const float room = Wide - Words - 14;
        var name = pen.Width(fonts.Heading, words.Title) <= room ? fonts.Heading : fonts.Stat;

        // The cross stands at the end of the first line.
        pen.Write(fonts.NoteStrong, Words, 52, 19, Theme.Of(palette.Pale), pen.Fit(fonts.NoteStrong, scene.Home, room - 28));
        pen.Write(name, Words, 72, 26, Theme.Text, pen.Fit(name, words.Title, room));
        pen.Write(fonts.Note, Words, 98, 19, Theme.Of(palette.Quiet), pen.Fit(fonts.Note, words.Detail, room));
    }

    // Two frames each: waving by the door, and walking away.
    private int Frame(int step) => (scene.Arrived ? 0 : 2) + (step % 2);

    private static (Vector2 From, Vector2 To) Cell(int which, int of) => (new Vector2((float)which / of, 0), new Vector2((which + 1f) / of, 1));

    private Vector2 At(float x, float y) => origin + (new Vector2(x, y) * scale);

    private Vector2 At(Vector2 place) => origin + (place * scale);

    private Vector2 InDoor(float x, float y) => At(DoorX + x, DoorY + y);

    private Vector2 InDoor(Vector2 place) => InDoor(place.X, place.Y);

    private static uint Colour(Rgb colour) => ImGui.GetColorU32(Theme.Of(colour));

    private IDalamudTextureWrap? Get(Picture picture, float width) => Landscape.Paintings.Get(picture, width * scale);

    private void Image(IDalamudTextureWrap wrap, (Vector2 From, Vector2 To) part, Vector2 from, Vector2 to, Vector4 tint) =>
        draw.AddImage(wrap.Handle, from, to, part.From, part.To, ImGui.GetColorU32(tint));

    // Draws a part of a painting as far as the doorway shows it.
    private void Painted(IDalamudTextureWrap? wrap, (Vector2 From, Vector2 To) part, Vector2 at, Vector2 size, Vector4 tint)
    {
        if (wrap is null)
        {
            return;
        }

        Vector2 On(Vector2 p) => part.From + ((part.To - part.From) * (p - at) / size);
        InDoorway(at, at + size, (from, to) => Image(wrap, Widgets.WithoutEdge(wrap, On(from), On(to)), InDoor(from), InDoor(to), tint));
    }

    // Goes over a box in narrow columns, each only as high as the doorway is there. The door's frame covers their steps.
    private void InDoorway(Vector2 from, Vector2 to, Action<Vector2, Vector2> column)
    {
        const float step = 2;
        var end = Math.Min(to.X, FrontDoor.Wide + 1);
        for (var x = -1f; x < end; x += step)
        {
            var (left, right) = (Math.Max(x, from.X), Math.Min(x + step, end));
            if (left >= right)
            {
                continue;
            }

            var top = Math.Max(from.Y, Math.Min(FrontDoor.Top(scene.District, x), FrontDoor.Top(scene.District, x + step)) - 1);
            var foot = Math.Min(to.Y, FrontDoor.Tall);
            if (top < foot)
            {
                column(new Vector2(left, top), new Vector2(right, foot));
            }
        }
    }

    // Gives the points added since "first" a colour of their own. The see-through ones, which make an edge smooth, stay so.
    private unsafe void Recolour(int first, Func<Vector2, uint> colour)
    {
        var points = draw.VtxBuffer;
        for (var i = first; i < points.Size; i++)
        {
            ref var point = ref points.Data[i];
            point.Col = point.Col >> 24 == 0 ? colour(point.Pos) & 0x00FFFFFF : colour(point.Pos);
        }
    }
}
