using System.Buffers.Binary;
using Godot;

namespace Parallax.Client;

/// <summary>Original stereo ambience for the spectator camera. No simulation, lookup or inference dependencies.</summary>
internal sealed class FieldSound
{
    public const int SampleRate = 48000;
    private const float Step = MathF.Tau / SampleRate;
    private const float Slew = 1f / (SampleRate * .047f);
    private readonly Node? owner;
    private readonly AudioStreamPlayer? player;
    private AudioStreamGeneratorPlayback? playback;
    private readonly Vector2[] buffer = new Vector2[1024];
    private const int Families = 9;
    private readonly Motor[] engines = new Motor[Families];
    private Channel left = new(0x410c3e71), right = new(0xa6b419cb);
    private Vector4 weather, target;
    private long cursor;
    private float gust, crest, flutter, pulse;
    private bool active;
    private int capacity;
    private long updated;
    private double reserve;
#if DEBUG
    internal bool IsPlaying => player is { Playing: true } && playback != null && active;
#endif
    private float volume = .68f, gain;

    public float Volume
    {
        get => volume;
        set
        {
            volume = float.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
            if (volume == 0) Stop();
        }
    }

    // The parameterless instance is a deterministic offline renderer. Both paths use NextFrame.
    public FieldSound() { }

    public FieldSound(Node owner)
    {
        this.owner = owner;
        player = new AudioStreamPlayer
        {
            Name = "FieldSound", VolumeDb = 9,
            Stream = new AudioStreamGenerator
            {
                MixRateMode = AudioStreamGenerator.AudioStreamGeneratorMixRate.Custom,
                MixRate = SampleRate, BufferLength = 1.1f
            }
        };
        owner.AddChild(player);
        owner.TreeExiting += Stop;
        if (owner is CanvasItem canvas) canvas.VisibilityChanged += VisibilityChanged;
        if (owner is Node3D spatial) spatial.VisibilityChanged += VisibilityChanged;
    }

    private bool Visible() => owner switch
    {
        CanvasItem item => item.IsVisibleInTree(),
        Node3D node => node.IsVisibleInTree(),
        _ => true
    };

    private void VisibilityChanged()
    {
        if (!Visible()) Stop();
    }

    /// <summary>Discard all queued sound and listener history. The next enabled Update starts from silence.</summary>
    public void Stop()
    {
        if (!active) return;
        active = false;
        if (player != null && GodotObject.IsInstanceValid(player)) player.Stop();
        playback = null;
        gain = 0;
        cursor = 0;
        weather = target = Vector4.Zero;
        left = new(0x410c3e71);
        right = new(0xa6b419cb);
        Array.Clear(engines);
    }

    /// <summary>Call once per display frame. Height is metres above terrain. Pass only projected, visible units.</summary>
    public void Update(Transform3D listener, float height, float? seaLevel, bool underwater, bool rain,
        IEnumerable<(string Layer, Vector3 Position, bool Moving)> visible)
    {
        if (volume == 0 || owner != null && (!owner.IsInsideTree() || !owner.CanProcess() || !Visible()))
        {
            Stop();
            return;
        }
        float surf = 0;
        if (seaLevel is float sea)
        {
            float above = listener.Origin.Y - sea;
            float coast = 1 - Mathf.SmoothStep(1.5f, 9, above - height);
            surf = coast * (1 - Mathf.SmoothStep(1.5f, 29, MathF.Abs(above)));
        }
        target = new(Mathf.SmoothStep(2, 110, height), surf, rain ? 1 : 0, underwater ? 1 : 0);

        // Sum power per vehicle family. More pieces affect the balance, never the number of oscillators.
        Span<Power> sources = stackalloc Power[Families];
        sources.Clear();
        Vector3 ear = listener.Basis.X.Normalized();
        foreach (var (layer, position, moving) in visible)
        {
            int i = layer switch
            {
                "ground" => 0, "surface" => 1, "air" => 2, "underwater" => 3,
                "infantry" => 4, "tank" => 5, "carrier" => 6, "jet" => 7, "ship" => 8, _ => -1
            };
            if (i == 4 && !moving) continue;
            if (i < 0) continue;
            Vector3 offset = position - listener.Origin;
            float distance = offset.Length();
            float scale = i switch
            {
                0 => 16, 1 => 23, 2 => 32, 4 => 4.2f, 5 => 22, 6 => 18, 7 => 54, 8 => 36, _ => 10
            };
            float range = distance / scale;
            if (range >= 6) continue;
            float level = (1 - Mathf.SmoothStep(4, 6, range)) / (1 + range * range);
            if (underwater && i is 0 or 2 or 4 or 5 or 6 or 7 || !underwater && i == 3) level *= .06f;
            float pan = .89f * offset.Dot(ear) / MathF.Max(distance, 1.1f);
            sources[i].Add(level * level, pan, moving);
        }
        for (int i = 0; i < engines.Length; i++) engines[i].Target = sources[i].Mix();
        active = true;
        if (player == null) return;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (playback == null || !player.Playing)
        {
            player.Play();
            playback = (AudioStreamGeneratorPlayback)player.GetStreamPlayback();
            capacity = playback.GetFramesAvailable();
            reserve = .15;
        }
        else
        {
            // A fixed short queue breaks up in a software renderer. Grow on a long frame and
            // shed the surplus gradually. At normal display rates aim for under 90 ms queued.
            double dt = System.Diagnostics.Stopwatch.GetElapsedTime(updated, now).TotalSeconds;
            reserve = Math.Clamp(Math.Max(1.39 * dt + .025, reserve - .115 * dt), .085, 1.06);
        }
        updated = now;
        int available = playback.GetFramesAvailable();
        int queued = capacity - available;
        int remaining = Math.Clamp((int)(reserve * SampleRate) - queued, 0, available);
        while (remaining > 0)
        {
            int count = Math.Min(remaining, buffer.Length);
            for (int i = 0; i < count; i++) buffer[i] = NextFrame();
            if (!playback.PushBuffer(buffer.AsSpan(0, count))) break;
            remaining -= count;
        }
    }

    /// <summary>Write interleaved signed 16-bit stereo PCM at 48 kHz without a container header.</summary>
    public void WritePcm(Stream output, int frames)
    {
        if (player != null) throw new InvalidOperationException("Use a separate offline FieldSound for capture.");
        ArgumentOutOfRangeException.ThrowIfNegative(frames);
        Span<byte> block = stackalloc byte[4096];
        while (frames > 0)
        {
            int count = Math.Min(frames, block.Length / 4);
            for (int i = 0; i < count; i++)
            {
                Vector2 pair = active ? NextFrame() : Vector2.Zero;
                BinaryPrimitives.WriteInt16LittleEndian(block[(4 * i)..], (short)MathF.Round(pair.X * 32767));
                BinaryPrimitives.WriteInt16LittleEndian(block[(4 * i + 2)..], (short)MathF.Round(pair.Y * 32767));
            }
            output.Write(block[..(count * 4)]);
            frames -= count;
        }
    }

    private Vector2 NextFrame()
    {
        // Control-rate modulation is tied to sample number, independent of video or audio block length.
        if ((cursor++ & 63) == 0)
        {
            double t = cursor / (double)SampleRate;
            gust = .84f + .17f * (float)Math.Sin(.82 * t) + .13f * (float)Math.Sin(1.79 * t + 1.3);
            float swell = .52f + .34f * (float)Math.Sin(1.45 * t) + .14f * (float)Math.Sin(2.28 * t + .57);
            crest = .19f + .81f * swell * swell;
            flutter = (float)Math.Sin(3.6 * t + .4 * Math.Sin(1.34 * t));
            pulse = (float)Math.Sin(17.2 * t + .28 * Math.Sin(2.7 * t));
        }
        weather += (target - weather) * Slew;
        gain += (volume - gain) * (.003f);
        var machinery = Vector2.Zero;
        for (int i = 0; i < engines.Length; i++) machinery += engines[i].Sample(i, flutter, pulse);
        float l = left.Sample(weather, gust, crest, machinery.X);
        float r = right.Sample(weather, gust, crest, machinery.Y);
        return new(Math.Clamp(l * gain, -.95f, .95f), Math.Clamp(r * gain, -.95f, .95f));
    }

    private struct Power
    {
        private float l, r, total, load;
        public void Add(float energy, float pan, bool moving)
        {
            l += energy * (1 - pan);
            r += energy * (1 + pan);
            total += energy;
            if (moving) load += energy;
        }

        public readonly Vector3 Mix()
        {
            if (total == 0) return Vector3.Zero;
            float scale = 1 / (1 + total);
            return new(MathF.Sqrt(l * scale), MathF.Sqrt(r * scale), load / total);
        }
    }

    private struct Motor
    {
        public Vector3 Target;
        private Vector3 mix;
        private float phase, impact, low, grit;
        private uint seed;

        // Procedural wind rush, gravel and cloth. The mix holds no unit IDs or coordinates.
        private float Texture(int kind, float load, float flutter)
        {
            if (seed == 0) seed = 0x54b93a77u ^ (uint)kind;
            seed ^= seed << 13;
            seed ^= seed >> 17;
            seed ^= seed << 5;
            float n = unchecked((int)seed) * (1f / 2147483648f);
            low += .026f * (n - low);
            grit += .36f * (n - grit);
            if (kind == 4)
            {
                // Two footfalls for a two-metre cycle in the default jogging animation.
                impact += Step * (3.48f + .07f * flutter);
                if (impact >= MathF.Tau) impact -= MathF.Tau;
                float envelope = MathF.Exp(-impact * 1.13f);
                return envelope * (.28f * low + .095f * (grit - low) + .089f * MathF.Sin(phase));
            }
            return kind switch
            {
                5 => .031f * low + .019f * load * grit * (.47f + .53f * MathF.Sin(phase * 2)),
                6 => .027f * low + .012f * load * grit,
                7 => .23f * low + .057f * (grit - low),
                _ => .044f * low + .014f * load * grit
            };
        }

        public Vector2 Sample(int kind, float flutter, float pulse)
        {
            mix += (Target - mix) * Slew;
            if (mix.X + mix.Y < .0001f) return Vector2.Zero;
            float load = mix.Z;
            float hz = kind switch
            {
                0 => 42 + 31 * load,
                1 => 33 + 24 * load,
                2 => 78 + 22 * load,
                4 => 87 + 12 * MathF.Exp(-impact * 3),
                5 => 31 + 18 * load, 6 => 40 + 27 * load, 7 => 118 + 44 * load, 8 => 26 + 12 * load,
                _ => 96 + 30 * load
            };
            phase += Step * (hz + .69f * flutter + .21f * pulse);
            if (phase >= MathF.Tau) phase -= MathF.Tau;
            float tone = MathF.Sin(phase) + .47f * MathF.Sin(2 * phase + .33f * flutter);
            float sound = kind switch
            {
                0 => .046f * (tone + .29f * MathF.Sin(4 * phase + pulse * .14f)),
                1 => .048f * (tone + .25f * MathF.Sin(3 * phase + .92f)) * (1 + .07f * pulse),
                2 => .036f * (tone + .19f * MathF.Sin(5 * phase)) * (1 + .26f * pulse),
                4 => 0f,
                5 => .059f * (tone + .39f * MathF.Sin(phase * 3 + .42f)) * (.93f + .07f * flutter),
                6 => .043f * (tone + .24f * MathF.Sin(phase * 4 + pulse * .29f)),
                7 => .015f * (tone + .23f * MathF.Sin(phase * 5 + .21f * pulse)),
                8 => .047f * (tone + .28f * MathF.Sin(phase * 3 + .12f * flutter)),
                _ => .022f * tone
            };
            if (kind >= 4) sound += Texture(kind, load, flutter);
            return new Vector2(mix.X, mix.Y) * (sound * (.53f + .61f * load));
        }
    }

    // Independent stereo noise, with slower shared wind and wave envelopes to keep a coherent image.
    private struct Channel(uint seed)
    {
        private uint random = seed;
        private float low, dc, air, spray, hiss, rain, drop, rumble, submerged;

        private float Noise()
        {
            random ^= random << 13;
            random ^= random >> 17;
            random ^= random << 5;
            return unchecked((int)random) * (1f / 2147483648f);
        }

        public float Sample(Vector4 mix, float gust, float crest, float motor)
        {
            float wind = Noise();
            low += .014f * (wind - low);
            dc += .0019f * (low - dc);
            air += .088f * (wind - air);
            float breeze = (.19f * (low - dc) + (.029f + .048f * mix.X) * (air - low)) * gust * (1 + mix.X);
            float water = Noise();
            spray += .165f * (water - spray);
            rumble += .005f * (water - rumble);
            float surf = (.11f * spray + .21f * rumble) * crest * mix.Y;
            float droplets = Noise();
            rain += .54f * (droplets - rain);
            hiss += .095f * (droplets - hiss);
            drop = (random & 2047) == 0 ? .087f : drop * .995f;
            float shower = ((rain - hiss) * .052f + droplets * drop) * mix.Z;
            submerged += .047f * (motor - submerged);
            float open = breeze + surf + shower + motor;
            float deep = .47f * rumble + .067f * low + .84f * submerged;
            return open + (deep - open) * mix.W;
        }
    }
}
