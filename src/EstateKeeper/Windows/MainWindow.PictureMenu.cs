using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using EstateKeeper.Core.Dashboard;
using EstateKeeper.Core.Estates;
using EstateKeeper.Core.Housing;
using EstateKeeper.Core.Look;

namespace EstateKeeper.Windows;

/// <summary>
/// What the picture button opens (Renomaly approved the Daylight mock-ups, 2026-12-23): how much picture to show. On a
/// home's page also whose picture, by which light, which words stand on it and what the home is called. All of that is for
/// this home alone, until the player uses it for every home.
/// </summary>
internal sealed partial class MainWindow
{
    private const string PictureMenu = "##picture-menu";

    // The room for a line's name, with the gap after it.
    private const float PictureNames = 74;

    // The home that is to have a picture of the player's own but has none yet: the landscape stays until one is chosen.
    private Guid? wantsPicture;

    // A home whose new name still has to be saved with the name it had before, when its box was last there and whether the box
    // is to take the keyboard.
    private (Estate Home, string Name)? homeRenamed;
    private int homeNameDrawn;
    private bool homeNaming;

    /// <summary>Draws the picture button's menu, when it's open.</summary>
    /// <param name="corner">Its upper right corner on the screen.</param>
    /// <param name="width">The window's width, at 100% UI scale.</param>
    private void DrawPictureMenu(Vector2 corner, float width)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextWindowPos(corner, ImGuiCond.Always, new Vector2(1, 0));
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(20, 16) * scale);
        using var border = ImRaii.PushColor(ImGuiCol.Border, Theme.Middle);
        SaveHomeName();
        SaveTypedName();
        using var popup = Widgets.Popup(PictureMenu);
        if (!popup)
        {
            wantsPicture = null;
            return;
        }

        using var content = Theme.PushContent();
        using var shape = new Widgets.Buttons(tall: 30);
        var pen = new Lettering(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos());
        var room = (width < 700 ? width - 36 : 396) - 40;
        var y = page == MainTab.Decorate && homePage.Home is { } home ? DrawHomePicture(pen, home, room) : DrawPagePicture(pen, room);
        ImGui.SetCursorScreenPos(pen.At(0, 0));
        ImGui.Dummy(new Vector2(room, y + 1) * scale);
    }

    /// <summary>The menu on every page but a home's: it has the same choices as Settings, for all of them. Returns where it ends.</summary>
    private float DrawPagePicture(Lettering pen, float room)
    {
        var config = plugin.Configuration;
        var changed = false;
        var (picked, y) = DrawHeaderSizes(pen, null, config.LookOf(null), room);
        if (picked is { } display)
        {
            config.Display = display;
            changed = true;
        }

        y = PictureLine(pen, "Light", y + 16);
        changed |= LookOptions.Light(config);
        if (ImGui.IsItemHovered())
        {
            Widgets.Tooltip("The light on the pictures of your homes");
        }

        if (changed)
        {
            plugin.SaveConfiguration();
        }

        return DrawPictureFoot(pen, "For every page", "More in Settings", "settings", y + 14, room, () =>
        {
            ImGui.CloseCurrentPopup();
            plugin.OpenAppearance();
        });
    }

    /// <summary>The menu on a home's page. Returns where it ends.</summary>
    private float DrawHomePicture(Lettering pen, Estate home, float room)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var pictures = plugin.HomePictures;
        var before = plugin.Configuration.LookOf(home.Look);
        var look = before;
        var (picked, y) = DrawHeaderSizes(pen, home, look, room);
        look = look with { Display = picked ?? look.Display };

        // Its own picture shows as soon as there is one, so without one only the choice of a picture opens.
        var kept = pictures.FileOf(look.Picture);
        var copying = pictures.CopyingFor(home.Id);
        var own = pictures.Shown(look) is not null || copying is not null || wantsPicture == home.Id;
        y = PictureLine(pen, "Picture", y + 16);
        var whose = own ? 1 : 0;
        if (Widgets.Segmented("home-picture", ["District landscape", "Your own"], ref whose))
        {
            pictures.StopCopying();
            wantsPicture = whose == 1 && kept is null ? home.Id : null;
            look = kept is null ? look : look with { OwnPicture = whose == 1 };
        }

        if (own)
        {
            y = DrawScreenshots(pen, home, look, kept, copying, y + 11, room);
        }
        else
        {
            y = PictureLine(pen, "Light", y + 12);
            var light = LookOptions.IndexOf(look.Light);
            if (Widgets.Segmented("home-light", LookOptions.Lights, ref light))
            {
                look = look with { Light = LookOptions.LightAt(light) };
            }
        }

        const float Line = 22;
        y += 14;
        pen.Write(plugin.Fonts.Body, 0, y, Line, Theme.Muted, "Show");
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(0, ((Line * scale) - ImGui.GetTextLineHeight()) / 2)))
        {
            var (name, address) = (look.ShowName, look.ShowAddress);
            ImGui.SetCursorScreenPos(pen.At(PictureNames, y));
            var changed = Widgets.Checkbox("Estate name", ref name);
#if TEST_COMMANDS
            Qa.TestHook.Press("home-picture.show-name", ref changed, look.ShowName ? "ticked" : null);
            name = changed ? !look.ShowName : name;
#endif
            look = changed ? look with { ShowName = name } : look;
            ImGui.SameLine(0, 18 * scale);
            changed = Widgets.Checkbox("Address", ref address);
#if TEST_COMMANDS
            Qa.TestHook.Press("home-picture.show-address", ref changed, look.ShowAddress ? "ticked" : null);
            address = changed ? !look.ShowAddress : address;
#endif
            look = changed ? look with { ShowAddress = address } : look;
        }

        y += Line + 13;
        pen.Write(plugin.Fonts.Body, 0, y, 32, Theme.Muted, "Name");
        ImGui.SetCursorScreenPos(pen.At(PictureNames, y));
        DrawHomeName(home, room - PictureNames);
        y += 32;
        if (look != before)
        {
            home.Look = HomeLook.For(home.Look, plugin.Configuration.LookOf(null), look);
            plugin.Store.Save();
        }

        return DrawPictureFoot(pen, "Only this home", "Use for every home", "use-everywhere", y + 14, room, () =>
        {
            UseForEveryHome(look);
            ImGui.CloseCurrentPopup();
        });
    }

    /// <summary>The three sizes of the picture, each with the page's own in small.</summary>
    private (DisplayOption? Picked, float End) DrawHeaderSizes(Lettering pen, Estate? home, PageLook look, float room)
    {
        // Pages of no home have several pictures, so there it's the Goblet's, as in Settings.
        var district = home?.District ?? ResidentialDistrict.Goblet;
        var own = home is null ? null : plugin.HomePictures.Shown(look);
        var night = home is not null && EorzeaTime.IsNight(look.Light, DateTimeOffset.UtcNow) ? 1 : 0;
        return LookOptions.Headers(pen, look.Display, room, (at, size) =>
        {
            var land = new Landscape(ImGui.GetWindowDrawList(), at, size.X, size.Y) { Corner = LookOptions.Corner };
            if (own is not null)
            {
                land.Photo(own, Theme.Background);
                return;
            }

            const float Over = 8;
            var picture = Picture.Home(district, night: false);
            var large = Math.Max((size.Y - 3) / (picture.Height - 60), (size.X + Over + 4) / picture.Width);
            land.Sky(Skies.For(district), Skies.HomeNight, night);
            land.Place(picture, Picture.Home(district, night: true), night, large, size.Y * 0.1f, -400, -300, clouds: false, inset: -Over);
        });
    }

    /// <summary>Writes a line's name, and puts the cursor where its choices start. Returns where the line ends.</summary>
    private float PictureLine(Lettering pen, string name, float y)
    {
        const float Tall = 30;
        pen.Write(plugin.Fonts.Body, 0, y, Tall, Theme.Muted, name);
        ImGui.SetCursorScreenPos(pen.At(PictureNames, y));
        return y + Tall;
    }

    /// <summary>The last line: what the choices count for, and a link.</summary>
    private float DrawPictureFoot(Lettering pen, string words, string link, string mark, float y, float room, Action opens)
    {
        const float Line = 19;
        pen.Write(plugin.Fonts.Note, 0, y, Line, Theme.Muted, words);
        if (SmallLink(pen, link, mark, room, y, Line))
        {
            opens();
        }

        return y + Line;
    }

    // A link in the letters of a note, which ends at the right.
    private bool SmallLink(Lettering pen, string words, string mark, float end, float y, float line)
    {
        var font = plugin.Fonts.NoteMedium;
        var x = end - pen.Width(font, words);
        ImGui.SetCursorScreenPos(pen.At(x, y));
        var clicked = ImGui.InvisibleButton($"##picture-{mark}", new Vector2(end - x, line) * ImGuiHelpers.GlobalScale);
#if TEST_COMMANDS
        Qa.TestHook.Press($"home-picture.{mark}", ref clicked);
#endif
        var hovered = ImGui.IsItemHovered();
        pen.Link(font, x, y, line, words, hovered);
        if (hovered)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Widgets.Outline(pen.At(x, y), pen.At(end, y + line), 4 * ImGuiHelpers.GlobalScale);
        return clicked;
    }

    /// <summary>
    /// The player's newest screenshots, for a picture of their own. The one in use has a yellow edge. When it's an older one
    /// or came from another folder, EstateKeeper's copy of it stands first.
    /// </summary>
    /// <param name="kept">EstateKeeper's copy of the picture the home has, or null.</param>
    /// <param name="copying">The screenshot that was just chosen and is being copied, or null.</param>
    /// <returns>Where the line under them ends.</returns>
    private float DrawScreenshots(Lettering pen, Estate home, PageLook look, string? kept, string? copying, float y, float room)
    {
        const int Most = 4;
        const float Tall = 46;
        const float Gap = 8;
        const float Line = 19;
        var scale = ImGuiHelpers.GlobalScale;
        var draw = ImGui.GetWindowDrawList();
        var from = home.Look?.PictureFrom;
        List<(string File, string Name, DateTime? Taken)> shots = [.. PlotPhotos.Recent(Most).Select(f => (f.FullName, f.Name, (DateTime?)f.LastWriteTime))];
        if (kept is not null && !shots.Exists(s => s.Name == from))
        {
            shots = [(kept, from ?? string.Empty, null), .. shots.Take(Most - 1)];
        }

        var used = copying is not null ? Path.GetFileName(copying) : plugin.HomePictures.Shown(look) is not null ? from : null;
        var size = new Vector2((room - (Gap * (Most - 1))) / Most, Tall);
        for (var i = 0; i < shots.Count; i++)
        {
            var (file, name, taken) = shots[i];
            var at = pen.At((size.X + Gap) * i, y);
            ImGui.SetCursorScreenPos(at);
            var clicked = ImGui.InvisibleButton($"##screenshot-{i}", size * scale);
            var on = name == used;
#if TEST_COMMANDS
            Qa.TestHook.Press($"home-picture.recent-{i + 1}", ref clicked, on);
#endif
            var hovered = ImGui.IsItemHovered();
            if (hovered)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                Widgets.Tooltip(taken is { } day ? $"Taken {day.ToString("d MMM, HH:mm", CultureInfo.InvariantCulture)}" : "The picture this home has now");
            }

            if (clicked && !on && file != kept)
            {
                plugin.HomePictures.Choose(home.Id, file);
            }

            new Landscape(draw, at, size.X, size.Y) { Corner = 7, Whole = true }.Photo(file, Theme.Background);
            LookOptions.Edge(at, size, on, hovered, 7);
            Widgets.Outline(at, at + (size * scale), 7 * scale);
        }

        if (shots.Count == 0)
        {
            y -= 4;
            foreach (var line in pen.Wrap(plugin.Fonts.Note, "Screenshots you take in the game show up here, such as one of the house in GPose.", room))
            {
                pen.Write(plugin.Fonts.Note, 0, y, Line, Theme.Muted, line);
                y += Line;
            }
        }
        else
        {
            y += Tall + 8;
        }

        var unread = plugin.HomePictures.Failed == home.Id;
        pen.Write(plugin.Fonts.Note, 0, y, Line, unread ? Theme.Attention : Theme.Muted, unread ? "That file couldn't be read as a picture" : shots.Count == 0 ? string.Empty : "Your newest screenshots");
        if (SmallLink(pen, "Choose a file", "choose-file", room, y, Line))
        {
            ChoosePictureFile(home);
        }

        return y + Line;
    }

    // Any picture will do: from GShade's own folder, or one that was edited.
    private void ChoosePictureFile(Estate home)
    {
        var id = home.Id;
        ImGui.CloseCurrentPopup();
        fileDialog.OpenFileDialog(
            $"Choose a picture for {HomeText.Name(home)}",
            "Pictures{.png,.jpg,.jpeg,.bmp},.*",
            (ok, files) =>
            {
                if (ok && files.Count > 0)
                {
                    plugin.HomePictures.Choose(id, files[0]);
                }
            },
            1,
            PlotPhotos.ScreenshotFolder);
    }

    /// <summary>
    /// The box with a home's name. What is typed shows on the page at once, and it's saved when the player leaves the box or
    /// closes the menu it's in. Escape puts the old name back.
    /// </summary>
    /// <param name="home">The home.</param>
    /// <param name="width">The box's width, at 100% UI scale.</param>
    private void DrawHomeName(Estate home, float width)
    {
        const float Pen = 32;
        var scale = ImGuiHelpers.GlobalScale;
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, 32) * scale;
        ImGui.GetWindowDrawList().AddRectFilled(at, at + size, ImGui.GetColorU32(Theme.Background), 9 * scale);
        var text = home.Nickname;
        bool typed;
        using (ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero).Push(ImGuiCol.FrameBgHovered, Vector4.Zero).Push(ImGuiCol.FrameBgActive, Vector4.Zero))
        using (ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(11 * scale, (size.Y - ImGui.GetTextLineHeight()) / 2)))
        {
            if (homeNaming)
            {
                homeNaming = false;
                ImGui.SetKeyboardFocusHere();
            }

            ImGui.SetNextItemWidth(size.X - (Pen * scale));
            typed = ImGui.InputTextWithHint($"##home-name-{home.Id}", "Give it a name", ref text, 40);
        }

        homeNameDrawn = ImGui.GetFrameCount();
        if (text.Length == 0 && home.IsHouse && ImGui.IsItemHovered() && !ImGui.IsItemActive())
        {
            Widgets.Tooltip(home.PlacardName is { Length: > 0 } sign ? $"On its placard: {sign}" : "Open the home's placard in the game, and it gets the name on it.");
        }

#if TEST_COMMANDS
        var entered = false;
        var shown = text;
        Qa.TestHook.Text("home-picture.name", ref text, ref entered, 40);
        typed |= text != shown;
#endif
        if (homeRenamed is { } was && ImGui.IsItemActive() && Plugin.KeyState[VirtualKey.ESCAPE])
        {
            home.Nickname = was.Name;
        }
        else if (typed)
        {
            homeRenamed ??= (home, home.Nickname);
            home.Nickname = text.Trim();
        }

        ImGui.SetCursorScreenPos(at + new Vector2(size.X - (Pen * scale), 0));
        homeNaming = ImGui.InvisibleButton($"##home-name-pen-{home.Id}", new Vector2(Pen * scale, size.Y));
        var lit = ImGui.IsItemHovered();
        if (lit)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.TextInput);
        }

        new Lettering(ImGui.GetWindowDrawList(), at).Icon(FontAwesomeIcon.Pen, width - 17, 17.5f, 12, lit ? Theme.Text : Theme.Muted);
    }

    /// <summary>Saves a home's new name once nobody types in its box any more.</summary>
    private void SaveHomeName()
    {
        if (homeRenamed is { } was && (!ImGui.IsAnyItemActive() || ImGui.GetFrameCount() > homeNameDrawn + 1))
        {
            homeRenamed = null;
            DirectoryBook.Rename(plugin.Store.Data, was.Home, was.Name);
            plugin.Store.Save();
        }
    }

    /// <summary>
    /// Gives every home the look of this one. What Settings says for homes changes with it, so it also counts for the next
    /// one the player gets. The size of the picture is every page's in Settings, so that stays there and each home gets its own.
    /// </summary>
    private void UseForEveryHome(PageLook look)
    {
        var config = plugin.Configuration;
        List<Estate> homes = [.. plugin.Store.Estates.All, .. plugin.Store.Estates.Shared];
        var had = homes.ConvertAll(h => (Home: h.Id, h.Look));
        var settings = config.LookOf(null);
        void Set(PageLook to) => (config.HomeLight, config.HomeOwnPictures, config.HomeShowsName, config.HomeShowsAddress) = (to.Light, to.OwnPicture, to.ShowName, to.ShowAddress);
        void Save()
        {
            plugin.SaveConfiguration();
            plugin.Store.Save();
        }

        Set(look);
        homes.ForEach(h => h.Look = HomeLook.For(h.Look, config.LookOf(null), look));
        Save();
        OfferUndo("Every home looks like this one now.", () =>
        {
            Set(settings);
            foreach (var (id, own) in had)
            {
                if (plugin.Store.Estates.Find(id) is { } home)
                {
                    home.Look = own;
                }
            }

            Save();
        });
    }
}
