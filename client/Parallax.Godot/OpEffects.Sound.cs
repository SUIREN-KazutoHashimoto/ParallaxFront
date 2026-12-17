using System.Buffers.Binary;
using Godot;

namespace Parallax.Client;

internal sealed partial class OpEffects
{
    // Live output and exported footage use the same stereo mixer. All source positions
    // come from projected actors, and a perspective change flushes even the device queue.
    private sealed class OpMix
    {
        private const int Rate = FieldSound.SampleRate;
        private readonly FieldSound ambience = new() { Volume = 1 };
        private readonly AudioStreamPlayer player;
        private readonly Vector2[] buffer = new Vector2[1024];
        private readonly MemoryStream background = new(4096);
        private readonly Voice[] voices = new Voice[16];
        private static readonly float[][] Clips = [Clip(0), Clip(1), Clip(2), Clip(3)];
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

        private struct Voice
        {
            public int Clip, Cursor;
            public Vector2 Level;
            public readonly float Power => Level.X + Level.Y;
        }

        public void Cue(Transform3D listener, Vector3 point, int clip, int seed)
        {
            Vector3 offset = point - listener.Origin;
            float distance = offset.Length();
            float reach = clip switch { 0 => 26f, 1 => 72, 2 => 150, _ => 525 };
            float relative = distance / reach;
            if (relative > 15) return;
            float gain = (.41f + .12f * clip) / (1 + relative * relative * .48f);
            float pan = .85f * offset.Dot(listener.Basis.X) / Math.Max(distance, .5f);
            int slot = 0;
            for (int i = 1; i < voices.Length; i++)
                if (voices[i].Power < voices[slot].Power) slot = i;
            if (voices[slot].Power > gain * 2) return;

            // Offset concurrent transients slightly to keep dense scenes intelligible.
            voices[slot] = new Voice
            {
                Clip = clip,
                Level = gain * new Vector2(MathF.Sqrt(1 - pan), MathF.Sqrt(1 + pan)),
                Cursor = -((seed * 3571) & 2047)
            };
        }

        public void Update(Transform3D listener, List<(string, Vector3, bool)> engines)
        {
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
                var clip = Clips[v.Clip];
                int end = Math.Min(n, clip.Length - v.Cursor);
                for (int i = Math.Max(0, -v.Cursor); i < end; ++i)
                    buffer[i] += v.Level * clip[v.Cursor + i];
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
