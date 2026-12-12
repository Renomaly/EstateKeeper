using EstateKeeper.Windows;
using System.Runtime.InteropServices;

namespace EstateKeeper;

/// <summary>EstateKeeper's own alert sounds, one fixed sound for each kind of alert (Renomaly, 2026-12-12).</summary>
internal enum AlertSound
{
    Opportunity,
    Deadline,
    HomeAtRisk,
    Other,
    Visitor,
}

/// <summary>
/// Plays EstateKeeper's alert sounds (made for EstateKeeper, shipped in its sounds folder) straight through Windows, so
/// they're heard even when the game's own sound is muted (Renomaly, 2026-12-12). Only muting the game in the Windows
/// volume mixer silences them. Players can't change the sounds, only switch them off.
/// </summary>
internal static partial class AlertSounds
{
    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndMemory = 0x0004;

    // Each sound's bytes, pinned for good: Windows reads them while an asynchronous sound plays.
    private static readonly Dictionary<AlertSound, GCHandle?> Loaded = [];

    /// <summary>The sound for an alert card's kind.</summary>
    public static AlertSound For(AlertTone tone) => tone switch
    {
        AlertTone.Opportunity => AlertSound.Opportunity,
        AlertTone.Deadline => AlertSound.Deadline,
        AlertTone.Risk => AlertSound.HomeAtRisk,
        _ => AlertSound.Other,
    };

    /// <summary>Plays a sound without waiting for it. Does nothing if the sound can't be played.</summary>
    public static void Play(AlertSound sound)
    {
        try
        {
            if (Load(sound) is not { } pinned)
            {
                return;
            }

            // Windows' own player: not the game's audio, so the game's mute doesn't silence it. A new sound replaces
            // one still playing.
            PlaySound(pinned.AddrOfPinnedObject(), nint.Zero, SndMemory | SndAsync | SndNoDefault);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, $"Couldn't play the {sound} alert sound.");
        }
    }

    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(nint sound, nint module, uint flags);

    private static GCHandle? Load(AlertSound sound)
    {
        lock (Loaded)
        {
            if (Loaded.TryGetValue(sound, out var known))
            {
                return known;
            }

            var file = sound switch
            {
                AlertSound.Opportunity => "opportunity",
                AlertSound.Deadline => "deadline",
                AlertSound.HomeAtRisk => "home-risk",
                AlertSound.Visitor => "visitor",
                _ => "other",
            };
            GCHandle? bytes = null;
            try
            {
                var path = Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName!, "sounds", file + ".wav");
                if (File.Exists(path))
                {
                    bytes = GCHandle.Alloc(File.ReadAllBytes(path), GCHandleType.Pinned);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, $"Couldn't read the {file} alert sound.");
            }

            Loaded[sound] = bytes;
            return bytes;
        }
    }
}
