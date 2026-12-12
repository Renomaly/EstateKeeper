using EstateKeeper.Windows;
using NAudio.Wave;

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
internal static class AlertSounds
{
    private const float Volume = 0.8f;

    private static readonly Dictionary<AlertSound, byte[]?> Loaded = [];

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
            if (Load(sound) is not { } bytes)
            {
                return;
            }

            var reader = new WaveFileReader(new MemoryStream(bytes, writable: false));
            var output = new WaveOutEvent { Volume = Volume };
            output.PlaybackStopped += (_, _) =>
            {
                output.Dispose();
                reader.Dispose();
            };
            output.Init(reader);
            output.Play();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, $"Couldn't play the {sound} alert sound.");
        }
    }

    private static byte[]? Load(AlertSound sound)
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
            byte[]? bytes = null;
            try
            {
                var path = Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName!, "sounds", file + ".wav");
                bytes = File.Exists(path) ? File.ReadAllBytes(path) : null;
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
