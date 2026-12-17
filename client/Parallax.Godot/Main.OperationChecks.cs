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
                GD.Print("Planner checks ", PlannerDialog.Checks(desk));
                desk.ShowSettings(true);
                await Draw("planner");
                desk.ShowSettings(false);
                GD.Print("Legacy operation checks ", await desk.CheckDeskV2(Draw));
                GD.Print("Operation checks ", await desk.CheckDeskV3(Draw));
                var editor = Add(desk, new OperationEditor(), 0,0,1440,900);
                editor.Initialize(game.Scenario,_=>{},()=>{});
                await Draw("editor");
                GD.Print("Operation editor checks ",await editor.EditorChecks());
                editor.QueueFree();
                await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
                await desk.CheckOperation();
                await Draw("verified");
                GetTree().Quit();
                return;
            }

            bool patrol = kind == "patrol";
            bool film = kind == "film" || patrol;
            using var pcm = new FileStream(Path.Combine(path,"audio.pcm"),FileMode.CreateNew);
            desk.ShowHud(false);
            stage.Playing = true;
            stage.Scale3D = 1;
            int index = 0;
            // Locate the actors and objects in the simulated history, not in a scripted scene.
            game.RunTo(patrol ? 2450 : 5200);
            if (patrol)
            {
                // Follow one fighter from its own received dispatch until its actual landing.
                var fighter = game.Events.First(e => e.Kind == "sortie" && game.Scenario.Roster[e.Actor].Kind == Kind.Jet &&
                    game.Events.Any(b => b.Kind == "refuel" && b.Actor == e.Actor));
                var scout = game.Events.First(e => e.Kind == "sortie");
                var launch = game.ObjectEvents.First(e => e.Actor == fighter.Actor && e.Kind == "launch");
                var landing = game.Events.First(e => e.Actor == fighter.Actor && e.Kind == "landed");
                foreach (var (tag, tick, actor, frames, offset) in new[]
                {
                    ("patrol", scout.Tick, scout.Actor, 40, new Vector3(13,6,20)),
                    ("climb", fighter.Tick + 97, fighter.Actor, 60, new Vector3(-14,6,16)),
                    ("combat", launch.Tick - 9, fighter.Actor, 52, new Vector3(-19,6,11)),
                    ("turn", fighter.Tick + 308, fighter.Actor, 60, new Vector3(-13,9,18)),
                    ("return", landing.Tick - 182, fighter.Actor, 56, new Vector3(12,5,-16)),
                    ("apron", landing.Tick - 10, fighter.Actor, 40, new Vector3(16,7,19))
                })
                {
                    game.Seek(tick);
                    desk.Present();
                    for (int n = 0; n < frames; ++n)
                    {
                        if ((n & 1) == 0) { game.Step(); desk.Present(); }
                        stage.TickFraction = (n & 1) * .5f;
                        stage.Mark(actor);
                        var target = stage.PositionOf(actor);
                        var m = game.Units[actor].Pose;
                        var camera = tag is "combat" or "turn" ? offset.Rotated(Vector3.Up, -m.Yaw) : offset;
                        stage.Look(target + camera, target);
                        await Draw($"frame-{index:D5}");
                        stage.Effects.WritePcm(pcm,2400);
                        shots.Add(new { index, tag, game.Tick, actor, m.Speed, m.Bank });
                        index++;
                    }
                    GD.Print("P9 ",tag," ",index);
                }
                File.WriteAllBytes(Path.Combine(path,"shots.json"),JsonData.Write(shots));
                GetTree().Quit();
                return;
            }
            ObjectEvent First(string family, string action) =>
                game.ObjectEvents.First(e => e.Family == family && e.Kind == action);
            var air = First("aam", "launch");
            var hull = First("asm", "launch");
            var armor = First("main", "shoot");
            var mine = First("mine", "plant");
            var pop = game.ObjectEvents.First(e => e.ObjectId == mine.ObjectId && e.Kind == "blast");
            var toss = First("grenade", "throw");
            var cloud = First("smoke", "smoke");
            foreach (var (tag, tick, actor, track, length, divisor) in new[]
                {
                    ("road", 335, 807, 0, 46, 2),
                    ("wing", air.Tick-15, air.Actor, 0, 46, 2),
                    ("missile", air.Tick+1, air.Actor, air.ObjectId, 48, 12),
                    ("armor", armor.Tick-8, armor.Actor, 0, 44, 2),
                    ("water", hull.Tick-6, hull.Actor, 0, 50, 2),
                    ("plant", mine.Tick-7, mine.Actor, 0, 38, 4),
                    ("mine", pop.Tick-11, mine.Actor, mine.ObjectId, 44, 2),
                    ("throw", toss.Tick-6, toss.Actor, 0, 32, 4),
                    ("grenade", toss.Tick+2, toss.Actor, toss.ObjectId, 76, 4),
                    ("burst", toss.Tick+21, toss.Actor, toss.ObjectId, 34, 2),
                    ("smoke", cloud.Tick, cloud.Actor, cloud.ObjectId, 40, 2),
                    ("tower", game.DemolitionTick-7, -1, 0, 64, 2)
                })
            {
                game.Seek(tick);
                desk.Present();
                stage.Rate = 2f / divisor;
                for (int n=0; n<length; n++)
                {
                    if (n % divisor == 0) { game.Step(); desk.Present(); }
                    stage.TickFraction = (n%divisor) / (float)divisor;
                    stage.Mark(actor);
                    if (!film && n != 0 && n != length / 2 && n != length - 1) continue;
                    float a = (float)n / length;
                    var target = actor < 0 ? new Vector3(2048,28,2048) :
                        track > 0 ? stage.ObjectPosition(track) : stage.PositionOf(actor);
                    if (target == Vector3.Zero) throw new InvalidOperationException($"Missing {tag} {track}");
                    Vector3 offset;
                    switch (tag)
                    {
                        case "wing": offset = new(-17 + 15*a,7,19); break;
                        case "missile": offset = new(-5+3*a,2,6); break;
                        case "road": offset = new(10-15*a,3.6f,10); target.Y += 1.3f; break;
                        case "armor": offset = new(7-4*a,4,-13); target.Y += 1.4f; break;
                        case "water": offset = new(-29+24*a,12,-41); target.Y += 4; break;
                        case "tower": offset = new(-90+34*a,30,78); break;
                        case "plant": offset = new(2-2*a, 1,2.5f); target.Y += .68f; break;
                        case "mine": offset = new(-.95f-3*a*a,.48f+1.5f*a*a,1.3f+3*a*a); break;
                        case "throw": offset = new(1-2*a,1.55f,2.5f); target.Y += 1.12f; break;
                        case "grenade": offset = new(-.68f-.4f*a,.48f,.72f); break;
                        case "burst": offset = new(-4-3*a,2.4f,4+2*a); target.Y += .7f; break;
                        default: offset = new(-10+6*a,4,12); target.Y += 2; break;
                    }
                    stage.Look(target + offset, target);
                    await Draw($"frame-{index:D5}");
                    stage.Effects.WritePcm(pcm,2400);
                    shots.Add(new {index,tag,game.Tick,actor,track,stage.Rate,target = new[]{target.X,target.Y,target.Z}});
                    if (index++ % 30 == 0) GD.Print(tag," ",index," at tick ",game.Tick," / ",timer.Elapsed);
                }
            }
            File.WriteAllBytes(Path.Combine(path,"shots.json"),JsonData.Write(shots));
            GD.Print("P9 capture done ",index);
            GetTree().Quit();
        }
        catch(Exception e){ GD.PrintErr(e); GetTree().Quit(1); }
    }
}

internal partial class OperationDesk
{
    internal void ShowSettings(bool show)
    {
        if (show) ConfigurePlanner();
        else CloseModal();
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
        GD.Print($"P9 desktop verified {Game.Tick} / {Game.Home} / {Game.Alive} / {Game.Digest()}");
    }
}
#endif
