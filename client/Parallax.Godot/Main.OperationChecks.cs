#if DEBUG
using Godot;
using Parallax.Core.Operations;
using Parallax.Adapters;
using static Parallax.Client.Ui;

namespace Parallax.Client;

public partial class Main
{
    // The film samples a live session. Only camera position and clock are overridden.
    private async void CaptureOperation(OperationDesk desk, string path, string kind)
    {
        try
        {
            if (Directory.Exists(path)) throw new IOException("Select an unused capture directory.");
            Directory.CreateDirectory(path);
            var stage = desk.Stage;
            desk.Running = false;
            var game = desk.Game;
            stage.Muted = true;
            var shots = new List<object>();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            async Task Draw(string file)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage();
                if (image == null || image.SaveJpg(Path.Combine(path,file+".jpg"), .96f) != Error.Ok)
                    throw new IOException("Cannot save capture.");
            }
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await Draw("opening");
            if (kind == "checks")
            {
                var editor = Add(desk, new OperationEditor(), 0,0,1440,900);
                editor.Initialize(game.Scenario,_=>{},()=>{});
                await Draw("editor");
                GD.Print("Operation editor checks ",await editor.EditorChecks());
                editor.QueueFree();
                await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                await desk.CheckOperation();
                await Draw("verified");
                await desk.StressOperation(path);
                GetTree().Quit();
                return;
            }

            bool film = kind == "film";
            using var pcm = new FileStream(Path.Combine(path,"audio.pcm"),FileMode.CreateNew);
            desk.ShowHud(false);
            stage.Playing = true;
            stage.Scale3D = 1;
            int index = 0;
            foreach (var (tag, tick, actor, length) in new[]
                { ("road", 78, 807, 56), ("wing", 255, 886, 92), ("armor", 767, 801, 138),
                  ("water", 1229, 921, 78), ("column", 1501, 46, 62), ("front", 1901, 34, 110),
                  ("tower", 2011, -1, 66), ("exit", 2480, 385, 72) })
            {
                game.RunTo(tick);
                desk.Present();
                stage.Mark(actor);
                for (int n=0; n<length; n++)
                {
                    if (n % 2 == 0) { game.Step(); desk.Present(); }
                    stage.TickFraction = (n%2) / 2f;
                    if (!film && n != 0 && n != length / 2 && n != length - 1) continue;
                    float a = (float)n / length;
                    var target = actor < 0 ? new Vector3(2048,28,2048) : stage.PositionOf(actor);
                    Vector3 offset;
                    switch (tag)
                    {
                        case "wing": offset = new(-20 + 15*a,8,22); break;
                        case "road": offset = new(10-15*a,3.6f,10); target.Y += 1.3f; break;
                        case "armor": offset = new(-23+3*a,6,8-6*a); target += new Vector3(7,1.4f,0); break;
                        case "water": offset = new(-15+30*a,10,-36); target.Y += 3; break;
                        case "tower": offset = new(-90+34*a,30,78); break;
                        case "column": offset = new(3.5f-6*a, 1.25f,4); target.Y += 1.25f; break;
                        case "front": offset = new(-12+3*a,6,5); target += new Vector3(2,1,0); break;
                        default: offset = new(24,34+50*a,-26-22*a); break;
                    }
                    stage.Look(target + offset, target);
                    await Draw($"frame-{index:D5}");
                    stage.Effects.WritePcm(pcm,2400);
                    shots.Add(new {index,tag,game.Tick,actor,target = new[]{target.X,target.Y,target.Z}});
                    if (index++ % 30 == 0) GD.Print(tag," ",index," at tick ",game.Tick," / ",timer.Elapsed);
                }
            }
            File.WriteAllBytes(Path.Combine(path,"shots.json"),JsonData.Write(shots));
            GD.Print("P7 capture done ",index);
            GetTree().Quit();
        }
        catch(Exception e){ GD.PrintErr(e); GetTree().Quit(1); }
    }
}

internal partial class OperationDesk
{
    internal async Task StressOperation(string path)
    {
        var sample = new List<object>();
        foreach (int count in new[] {1872,4096})
        {
            var game = new Operation(count == 1872 ? Formation.Standard() : Formation.Stress(count));
            Start(game,false);
            Stage.Overview();
            Stage.Scale3D = .5f;
            game.RunTo(500); Present();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var frames = new List<double>();
            for (int i=0;i<25;i++)
            {
                var start = System.Diagnostics.Stopwatch.GetTimestamp();
                game.Step(); Present();
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                frames.Add(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
            frames.Sort();
            sample.Add(new { count, fps = 1000 / frames.Average(), medianMs = frames[12], p95Ms = frames[23],
                peakBytes = System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64, game.Tick, digest = game.Digest() });
        }
        File.WriteAllBytes(Path.Combine(path,"render.json"), JsonData.Write(sample));
    }

    internal async Task CheckOperation()
    {
        void Expect(bool valid, string why) { if (!valid) throw new InvalidOperationException(why); }
        Select(807,true);
        Game.RunTo(730);
        Present();
        string before = Game.Digest();
        Audience(0);
        Expect(view.Units.Length == 936 && view.Units.All(x=>x.Entry.Team == 0),"team perspective");
        Audience(2);
        Expect(view.Units.Length == 1 && view.Units[0].Index == 807,"individual");
        Audience(1);
        Expect(view.Units.Length == 936 && view.Home == -1 && selected == -1,"clear selection");
        Audience(-1);
        Expect(before == Game.Digest(),"observer changed the simulation");
        Game.Seek(150); Game.RunTo(730);
        Expect(Game.Digest() == before, "seek");
        Present();
        for (int i=0;i<12;i++)
        {
            Game.Step(); Present();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        Stage.Overview();
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        Game.RunTo(Game.Scenario.Seconds*10);
        Present();
        Expect(Game.Phase == Phase.End, "did not finish");
        GD.Print($"P7 desktop verified {Game.Tick} / {Game.Home} / {Game.Alive} / {Game.Digest()}");
    }
}
#endif
