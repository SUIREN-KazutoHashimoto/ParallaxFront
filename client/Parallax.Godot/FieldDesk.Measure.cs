using System.Diagnostics;
using System.Security.Cryptography;
using Godot;
using Parallax.Adapters;
using Parallax.App;
using Parallax.App.Fields;
using Parallax.Core;
using Parallax.Core.Fields;
using Process = System.Diagnostics.Process;

namespace Parallax.Client;

/// <summary>Opt-in wall-clock measurement of a real rendered match and an independent trace of all simulation ticks.</summary>
internal partial class FieldDesk
{
    private bool measuringView;

    internal async void MeasureView(string output)
    {
        try
        {
            if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("A desktop is required.");
            measuringView = true;
            Expand(true, true);
            board.BlockInput = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var samples = new List<object>();
            string? reference = null;
            var all = new Audience(Perspective.All);
            using var process = Process.GetCurrentProcess();
            // Same map and camera path across modes. Save no matches, prepare the 3D scene before timing.
            for (int trial = 1; trial <= 3; trial++)
            foreach (var mode in new[] { Detail.Standard, Detail.Light, Detail.High })
            {
                var run = new FieldSession(content);
                var states = new List<SurveyState> { run.State };
                run.Committed += frame => states.Add(frame.State);
                board.SetQuality(mode);
                board.Present(run.Observe(all, 0), "A1", 0);
                board.Overview();
                board.Rig.Viewpoint(6, true);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                board.Visit(false);
                board.Rig.Viewpoint(5, true);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

                var frames = new List<double>();
                bool ascending = false, descending = false;
                double low = board.Rig.Height, high = low;
                run.Play();
                board.Present(run.Observe(all, 0), "A1", 1);
                long before = Stopwatch.GetTimestamp(), previous = before;
                while (run.Result == null)
                {
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    long now = Stopwatch.GetTimestamp();
                    var elapsed = Stopwatch.GetElapsedTime(previous, now);
                    previous = now;
                    frames.Add(elapsed.TotalMilliseconds);
                    run.Advance(elapsed);
                    board.Rig.AdvanceView(elapsed.TotalSeconds);
                    if (run.Tick >= 20 && !ascending)
                    {
                        ascending = true;
                        board.Rig.Viewpoint(6, false, true);
                    }
                    if (run.Tick >= 110 && !descending)
                    {
                        descending = true;
                        board.Rig.Viewpoint(5, false, true);
                    }
                    low = Math.Min(low, board.Rig.Height);
                    high = Math.Max(high, board.Rig.Height);
                    board.Present(run.Observe(all, 0), "A1", run.Result == null ? 1 : 0);
                }
                double seconds = Stopwatch.GetElapsedTime(before, previous).TotalSeconds;
                process.Refresh();
                long peak = process.PeakWorkingSet64;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                for (int i = 0; i < states.Count; i++)
                {
                    if (states[i].Tick != i) throw new InvalidOperationException("Simulation tick missing");
                    hash.AppendData(JsonData.Write(states[i]));
                    hash.AppendData("\n"u8);
                }
                string digest = Convert.ToHexStringLower(hash.GetHashAndReset());
                reference ??= digest;
                if (digest != reference || states.Count != run.Tick + 1 || high < 500 || low > 20)
                    throw new InvalidOperationException("Different match trace or incomplete flight");
                samples.Add(new
                {
                    trial, quality = mode.ToString(), framesMs = frames, elapsedSeconds = seconds, low, high,
                    fps = frames.Count / seconds, speed = run.Tick / (FieldScenario.TickHz * seconds),
                    peakWorkingSetBytes = peak, states = states.Count, stateTraceSha256 = digest, run.Result
                });
                GD.Print($"View {trial} {mode} {frames.Count} frames {seconds:F2} s {states.Count} states");
            }
            var size = GetWindow().Size;
            OutputFiles.WriteNew(Path.Combine(output, "view.json"), JsonData.Write(new
            {
                build = Product.Build, configuration = OS.IsDebugBuild() ? "Debug" : "Release",
                godot = Engine.GetVersionInfo()["string"].AsString(), platform = OS.GetName(),
                adapter = RenderingServer.GetVideoAdapterName(), cpu = OS.GetProcessorName(),
                processors = OS.GetProcessorCount(), width = size.X, height = size.Y,
                viewportWidth = (int)board.Size.X, viewportHeight = (int)board.Size.Y, maxFps = Engine.MaxFps,
                Draft.Generation, Draft.MatchSeed, units = Draft.Roster.Length,
                scenarioHash = JsonData.Digest(JsonData.Write(Draft)), recording = false, audio = false, samples
            }));
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PrintErr(e.ToString());
            GetTree().Quit(1);
        }
    }
}
