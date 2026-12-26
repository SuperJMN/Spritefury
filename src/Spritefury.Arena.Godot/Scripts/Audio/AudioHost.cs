using Godot;

namespace Spritefury.Arena.Godot.Audio;

public partial class AudioHost : Node
{
    private readonly Dictionary<string, AudioStream?> streams = new(StringComparer.Ordinal);
    private readonly List<AudioStreamPlayer> pool = [];
    private AudioStreamPlayer music = null!;
    private string? musicPath;
    private float soundVolume = 0.85f;
    private float musicVolume = 0.45f;

    public override void _Ready()
    {
        music = new AudioStreamPlayer();
        AddChild(music);
    }

    public override void _ExitTree()
    {
        streams.Clear();
    }

    public void SetVolumes(float newMusicVolume, float newSoundVolume, bool muted)
    {
        musicVolume = Math.Clamp(newMusicVolume, 0f, 1f);
        soundVolume = Math.Clamp(newSoundVolume, 0f, 1f);
        AudioServer.SetBusMute(0, muted);
        if (music is not null)
        {
            music.VolumeDb = musicVolume <= 0.001f ? -80f : Mathf.LinearToDb(musicVolume);
        }
    }

    public void PlaySound(string path, float pitch = 1f, float volume = 1f)
    {
        if (soundVolume <= 0.001f || LoadStream(path, loop: false) is not { } stream)
        {
            return;
        }

        var player = pool.FirstOrDefault(p => !p.Playing);
        if (player is null)
        {
            if (pool.Count >= 24)
            {
                return;
            }

            player = new AudioStreamPlayer();
            AddChild(player);
            pool.Add(player);
        }

        player.Stream = stream;
        player.PitchScale = Math.Clamp(pitch, 0.1f, 4f);
        var linear = Math.Clamp(volume, 0f, 2f) * soundVolume;
        player.VolumeDb = linear <= 0.001f ? -80f : Mathf.LinearToDb(linear);
        player.Play();
    }

    public void PlayMusic(string path)
    {
        if (musicPath == path && music.Playing)
        {
            return;
        }

        if (LoadStream(path, loop: true) is not { } stream)
        {
            return;
        }

        musicPath = path;
        music.Stream = stream;
        music.VolumeDb = musicVolume <= 0.001f ? -80f : Mathf.LinearToDb(musicVolume);
        music.Play();
    }

    public void StopMusic()
    {
        music.Stop();
        musicPath = null;
    }

    private AudioStream? LoadStream(string path, bool loop)
    {
        var key = loop ? $"loop|{path}" : path;
        if (streams.TryGetValue(key, out var cached))
        {
            return cached;
        }

        AudioStream? stream = null;
        if (File.Exists(path))
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".mp3":
                    var mp3 = AudioStreamMP3.LoadFromFile(path);
                    if (mp3 is not null)
                    {
                        mp3.Loop = loop;
                    }

                    stream = mp3;
                    break;
                case ".wav":
                    stream = AudioStreamWav.LoadFromFile(path);
                    break;
                case ".ogg":
                    var ogg = AudioStreamOggVorbis.LoadFromFile(path);
                    if (ogg is not null)
                    {
                        ogg.Loop = loop;
                    }

                    stream = ogg;
                    break;
            }
        }

        if (stream is null)
        {
            GD.PushWarning($"Could not load audio '{path}'.");
        }

        streams[key] = stream;
        return stream;
    }
}
