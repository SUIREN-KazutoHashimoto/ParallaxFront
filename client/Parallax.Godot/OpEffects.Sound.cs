using System.Buffers.Binary;
using Godot;

namespace Parallax.Client;

internal sealed partial class OpEffects
{
    // Live output and exported footage use the same stereo mixer. All source positions
    // come from projected actors or events. A perspective change also flushes the device queue.
    private sealed class OpMix
    {
        private const int Rate = FieldSound.SampleRate;
        private readonly FieldSound ambience = new() { Volume = 1 };
        private readonly AudioStreamPlayer player;
        private readonly Vector2[] buffer = new Vector2[1024];
        private readonly MemoryStream background = new(4096);
        private readonly Voice[] voices = new Voice[16];
        // IDs 0–3 retain the original operation-v1 sounds and levels. All material is synthesized
        // locally once. The audio renderer needs only the event position and a sound ID.
        private static readonly (float Reach, float Gain, float[] Samples)[] Clips =
        [
            (26, .41f, Clip(0)), (72, .53f, Clip(1)), (150, .65f, Clip(2)), (525, .77f, Clip(3)),
            (105, .64f, Equipment(4, 1.55f)), // launch
            (6, .36f, Equipment(5, .39f)),    // placement
            (8, .34f, Equipment(6, .32f)),    // throw
            (12, .37f, Equipment(7, .24f)),   // bounce
            (18, .31f, Equipment(8, 2.4f)),   // smoke
            (34, .49f, Equipment(9, 1.2f))    // flare
        ];
        private AudioStreamGeneratorPlayback? output;
        private int capacity;
        private long updated;
        private double reserve;
        // Headless runs have no listener device. Keep the PCM mixer available for offline use.
        private readonly bool liveOutput = DisplayServer.GetName() != "headless";
        private bool muted;

        public bool Muted
        {
            get => muted;
            set
            {
                if (muted == value) return;
                Stop();
                muted = value;
            }
        }

        public OpMix(Node3D world)
        {
            player = new AudioStreamPlayer
            {
                Name = "CoastalStereo",
                Stream = new AudioStreamGenerator
                {
                    MixRateMode = AudioStreamGenerator.AudioStreamGeneratorMixRate.Custom,
                    MixRate = Rate, BufferLength = .8f
                }
            };
            world.AddChild(player);
            world.TreeExiting += Stop;
        }

        public void Stop()
        {
            if (GodotObject.IsInstanceValid(player) && player.Playing) player.Stop();
            output = null;
            updated = 0;
            ambience.Stop();
            Array.Clear(voices);
        }

        // A crack, low body and air tail, generated once from a seeded texture.
        private static float[] Clip(int type)
        {
            float length = type switch { 0 => .32f, 1 => .8f, 2 => 1.5f, _ => 2.8f };
            var sample = new float[(int)(length * Rate)];
            var random = new Random(725 + type);
            float phase = 0, low = 0, mid = 0;
            for (int i = 0; i < sample.Length; ++i)
            {
                float t = (float)i / Rate, u = t / length;
                float texture = random.NextSingle() * 2 - 1;
                mid += .22f * (texture - mid);
                low += .019f * (mid - low);
                phase += MathF.Tau * (107f / (1 + .55f * type) + 210 * MathF.Exp(-t * 35)) / Rate;
                float body = (.35f * MathF.Sin(phase) + 2.3f * low) * MathF.Exp(-u * 11);
                float crack = .52f * (texture - mid) * MathF.Exp(-t * 160);
                float air = (low * 1.5f + mid * .17f) * MathF.Exp(-u * 4);
                sample[i] = Math.Clamp((crack + body + air) * Math.Min(1, t * 2500), -1, 1);
            }
            return sample;
        }

        private static float[] Equipment(int type, float seconds)
        {
            var samples = new float[(int)(seconds * Rate)];
            var random = new Random(1120 + type);
            float bass = 0, mid = 0, treble = 0;
            static float Tone(float t, float hz) => MathF.Sin(MathF.Tau * t * hz);
            static float Pulse(float t, float start, float rise, float tail)
            {
                float x = t - start;
                return x <= 0 ? 0 : Math.Min(1, x / rise) * MathF.Exp(-x / tail);
            }

            for (int i = 0; i < samples.Length; ++i)
            {
                float t = (float)i / Rate;
                float noise = random.NextSingle() * 2 - 1;
                bass += .024f * (noise - bass);
                mid += .16f * (noise - mid);
                treble += .63f * (noise - treble);
                float rumble = 6 * bass, rustle = 2.2f * (mid - bass), hiss = treble - mid;
                float wave = type switch
                {
                    // Low transient followed by a rolling band of air.
                    4 => (.66f * Tone(t, 74 + 119 * MathF.Exp(-30 * t)) + hiss) * Pulse(t, 0, .001f, .068f)
                        + (rumble + .51f * rustle + .26f * hiss) * Pulse(t, .016f, .075f, .48f)
                            * (.89f + .11f * Tone(t, 13)),
                    // Soft scrape, then a short mechanical click.
                    5 => (.9f * rustle + .45f * rumble) * Pulse(t, 0, .035f, .092f)
                        + (.51f * Tone(t, 784) + .34f * Tone(t, 1960) + hiss) * Pulse(t, .145f, .001f, .024f),
                    // Fabric and air as the hand comes forward.
                    6 => hiss * Pulse(t, 0, .001f, .013f)
                        + (rumble + .6f * rustle) * Pulse(t, .022f, .10f, .055f) * 3,
                    // Brief knock and damped metal resonance.
                    7 => (rustle + .5f * hiss) * Pulse(t, 0, .0005f, .012f)
                        + (.44f * Tone(t, 341) + .29f * Tone(t, 1105)) * Pulse(t, 0, .001f, .038f),
                    8 => (.79f * hiss + .23f * rustle) * Pulse(t, 0, .066f, 1.86f)
                        * (.84f + .11f * Tone(t, 3.3f) + .05f * Tone(t, 7.6f)),
                    // Ignition pop, rising whistle and sputter.
                    9 => (rumble + hiss) * Pulse(t, 0, .001f, .042f)
                        + (.18f * Tone(t, 492 + 165 * t) + .74f * hiss) * Pulse(t, .026f, .035f, .5f)
                            * (.73f + .27f * Tone(t, 23)),
                    _ => 0
                };
                samples[i] = Math.Clamp(wave, -1, 1) * Math.Min(1, (seconds - t) * 15);
            }
            return samples;
        }

        private struct Voice
        {
            public int Clip, Cursor;
            public Vector3 Origin;
            public Vector2 Level, Target;
            public readonly float Power => Level.X + Level.Y;
        }

        private static Vector2 Stereo(Transform3D listener, Vector3 point, int clip, out float gain)
        {
            Vector3 offset = point - listener.Origin;
            float distance = offset.Length();
            float relative = distance / Clips[clip].Reach;
            gain = relative > 15 ? 0 : Clips[clip].Gain / (1 + relative * relative * .48f);
            if (gain == 0) return Vector2.Zero;
            float pan = Math.Clamp(.85f * offset.Dot(listener.Basis.X) / Math.Max(distance, .5f), -1, 1);
            return gain * new Vector2(MathF.Sqrt(1 - pan), MathF.Sqrt(1 + pan));
        }

        public void Cue(Transform3D listener, Vector3 point, int clip, int seed)
        {
            if ((uint)clip >= Clips.Length) return;
            var level = Stereo(listener, point, clip, out float gain);
            if (level == Vector2.Zero) return;
            int slot = 0;
            for (int i = 1; i < voices.Length; i++)
                if (voices[i].Power < voices[slot].Power) slot = i;
            if (voices[slot].Power > gain * 2) return;

            // Offset concurrent transients slightly to keep dense scenes intelligible.
            voices[slot] = new Voice
            {
                Clip = clip,
                Origin = point,
                Level = level, Target = level,
                Cursor = -((seed * 3571) & 2047)
            };
        }

        public void Update(Transform3D listener, List<(string, Vector3, bool)> engines)
        {
            // The camera can turn or follow a projectile while its launch sound decays
            // at the original position. Never query the live object or its owner here.
            foreach (ref var voice in voices.AsSpan())
            {
                if (voice.Clip < 4) continue;
                voice.Target = Stereo(listener, voice.Origin, voice.Clip, out _);
                if (voice.Target == Vector2.Zero) voice = default;
            }
            var eye = listener.Origin;
            bool coast = eye.Z >= 2545;
            ambience.Update(listener, eye.Y - OpLandscape.Height(eye.X, eye.Z),
                coast ? 0 : null, coast && eye.Y < 0, false, engines);
            if (muted || !liveOutput) return;
            long stamp = System.Diagnostics.Stopwatch.GetTimestamp();
            if (output == null || !player.Playing)
            {
                player.Play();
                output = (AudioStreamGeneratorPlayback)player.GetStreamPlayback();
                capacity = output.GetFramesAvailable();
                reserve = .15;
            }
            else
            {
                double dt = System.Diagnostics.Stopwatch.GetElapsedTime(updated, stamp).TotalSeconds;
                reserve = Math.Clamp(Math.Max(dt * 1.5 + .025, reserve - dt * .12), .09, .76);
            }
            updated = stamp;
            int available = output.GetFramesAvailable();
            int frames = Math.Clamp((int)(Rate * reserve) - (capacity - available), 0, available);
            while (frames > 0)
            {
                int n = Math.Min(frames, buffer.Length);
                Mix(n);
                if (!output.PushBuffer(buffer.AsSpan(0, n))) break;
                frames -= n;
            }
        }

        public void WritePcm(Stream stream, int frames)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(frames);
            Span<byte> bytes = stackalloc byte[4096];
            while (frames > 0)
            {
                int n = Math.Min(frames, buffer.Length);
                Mix(n);
                for (int i = 0; i < n; i++)
                {
                    BinaryPrimitives.WriteInt16LittleEndian(bytes[(4 * i)..], (short)(buffer[i].X * short.MaxValue));
                    BinaryPrimitives.WriteInt16LittleEndian(bytes[(4 * i + 2)..], (short)(buffer[i].Y * short.MaxValue));
                }
                stream.Write(bytes[..(n * 4)]);
                frames -= n;
            }
        }

        private void Mix(int n)
        {
            background.Position = 0;
            ambience.WritePcm(background, n);
            var bytes = background.GetBuffer().AsSpan();
            for (int i = 0; i < n; ++i)
                buffer[i] = new Vector2(BinaryPrimitives.ReadInt16LittleEndian(bytes[(4 * i)..]),
                    BinaryPrimitives.ReadInt16LittleEndian(bytes[(4 * i + 2)..])) * (1.8f / 32767);
            for (int j = 0; j < voices.Length; ++j)
            {
                ref var v = ref voices[j];
                if (v.Power <= 0) continue;
                var clip = Clips[v.Clip].Samples;
                int end = Math.Min(n, clip.Length - v.Cursor);
                for (int i = Math.Max(0, -v.Cursor); i < end; ++i)
                {
                    if (v.Clip >= 4) v.Level = v.Level.Lerp(v.Target, 1f / (.015f * Rate));
                    buffer[i] += v.Level * clip[v.Cursor + i];
                }
                v.Cursor += n;
                if (v.Cursor >= clip.Length) v = default;
            }
            for (int i = 0; i < n; i++)
            {
                var pair = buffer[i];
                float peak = Math.Max(Math.Abs(pair.X), Math.Abs(pair.Y));
                buffer[i] = pair / (1 + .95f * peak);
            }
        }
    }
}
