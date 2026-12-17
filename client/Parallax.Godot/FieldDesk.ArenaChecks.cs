#if DEBUG
using Godot;
using Parallax.Adapters;
using Parallax.Adapters.Fields;
using Parallax.App;
using Parallax.Core;
using Parallax.Core.Fields;

namespace Parallax.Client;

public partial class Main
{
    private async void CheckArenaMenu(string output)
    {
        try
        {
            if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("A desktop is required.");
            GetWindow().Size = new(1280, 800);
            GetWindow().Position = new(38, 82);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            for (int i = 0; i < 2; i++)
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            if (image == null || image.SavePng(Path.Combine(output, "menu.png")) != Error.Ok || !arenaEnter.IsVisibleInTree())
                throw new InvalidOperationException("The arena shortcut was not shown.");
            arenaEnter.EmitSignal(BaseButton.SignalName.Pressed);
            await fieldDesk!.CheckArena(output);
            GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr(e.ToString()); GetTree().Quit(1); }
    }
}

internal partial class FieldDesk
{
    internal async Task CheckArena(string output)
    {
        var checks = new List<string> { "menu" };
        void Check(bool pass, string message)
        {
            if (!pass) throw new InvalidOperationException(message);
            checks.Add(message);
        }
        void Press(Button button)
        {
            if (!button.IsVisibleInTree() || button.Disabled) throw new InvalidOperationException("Unavailable " + button.Text);
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
        void Choose(OptionButton socket, int i)
        {
            if (!socket.IsVisibleInTree() || socket.Disabled || i >= socket.ItemCount)
                throw new InvalidOperationException("Unavailable selection " + i);
            socket.Select(i);
            socket.EmitSignal(OptionButton.SignalName.ItemSelected, i);
        }
        void Budget(int amount)
        {
            gearBudget.Text = amount.ToString();
            gearBudget.EmitSignal(LineEdit.SignalName.TextChanged, gearBudget.Text);
        }
        async Task Shot(string name)
        {
            toast.Visible = false;
            for (int i = 0; i < 2; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            Check(image != null && !image.IsEmpty() && image.SavePng(Path.Combine(output, name + ".png")) == Error.Ok, name);
            GD.Print("Arena " + name);
        }
        void Go(int tick)
        {
            while (game.Tick < tick && game.Result == null) game.SingleStep();
            Refresh();
        }

        Check(ArenaMap && board.ArenaKits == 18 && board.CargoCount == 18 && focusUnits.Count == 5 && view.Units.All(u => u.Arena != null),
            "Main shortcut creates 18 visible sport attachments with receipts");
        await Shot("setup");
        Press(presets[3]);
        Check(!ArenaMap && board.ArenaKits == 0, "P5 preset stays opt-in");
        Press(pages[1]);
        var before = Draft;
        Press(equipmentButton);
        Press(gearCargoTab);
        Check(gearCargoRemove.Disabled && sockets["pack/roll"].Disabled, "Child attachment requires storage");
        for (int i = 1; i <= CargoGear.PresetCount; i++)
        {
            Choose(gearCargoPreset, i);
            Check(gearCargoPreset.Selected == i && sockets["pack"].Selected == i && !gearApply.Disabled,
                "Mount and price carry set " + i);
        }
        Choose(gearCargoPreset, 1);
        Check(gearTotal.Text == "49 点" && gearCargoStats.Text.Contains("HP +2") &&
            gearCargoStats.Text.Contains("EN +1"), "Loadout tab bills only carry gear");
        Choose(sockets["pack"], 9);
        Check(sockets["pack/roll"].Selected == 6 && sockets["pack/supply"].Selected == 1 &&
            sockets["pack/cover"].Selected == 1, "Storage swap preserves all attachments");
        Press(gearCargoRemove);
        Check(gearTotal.Text == "40 点" && sockets["pack/cover"].Disabled, "Full storage refund");
        Press(gearArenaTab);
        Check(sockets["arena/deck"].Disabled && sockets["arena/deck/charm"].Disabled && gearArenaRemove.Disabled,
            "Arena children require an attached parent");
        Choose(gearArenaPreset, 1);
        Check(gearTotal.Text == "74 点" && gearApply.Disabled && gearArenaStats.Text.Contains("HP 80") &&
            gearArenaStats.Text.Contains("EN 10"), "Mount the first kit and bill the whole tree");
        await Shot("insufficient");
        Budget(911);
        Check(gearApply.Disabled, "A one point shortfall blocks application");
        Budget(912);
        Check(!gearApply.Disabled, "Exact budget accepted");
        Choose(sockets["arena/deck"], 2);
        Check(sockets["arena/deck/charm"].Selected == 1 && gearArenaPreset.Selected == 0,
            "A compatible child survives a deck swap and becomes custom");
        Choose(sockets["arena/deck"], 0);
        Check(sockets["arena/deck/charm"].Disabled && gearTotal.Text == "63 点",
            "Removing the deck removes its charm and returns both prices");
        Press(gearArenaRemove);
        Check(gearTotal.Text == "40 点" && gearArenaRemove.Disabled, "Remove only the sport equipment");
        CloseDialog();
        Check(before == Draft && board.ArenaKits == 0, "Cancellation leaves P5 untouched");
        Press(pages[0]);
        Press(presets[4]);
        Press(pages[1]);
        for (int i = 1; i <= 9; i++)
        {
            Select("A" + i);
            Press(equipmentButton);
            Press(gearCargoTab);
            Check(gearCargoPreset.Selected > 0, "Preset recognized for " + selected);
            if (i == 1)
            {
                await Shot("cargo");
                Choose(sockets["pack/cover"], 8);
                Check(gearCargoPreset.Selected == 0, "Custom cover is reflected in the unsaved draft");
            }
            Press(gearCargoPreview);
            Check(loadoutPreview != null && !previewFocus.Disabled && board.BlockInput, "Preview fitted model " + i);
            await Shot("look-" + i);
            Press(previewFocus);
            await Shot("detail-" + i);
            Press(previewFit);
            Press(previewBack);
            Check(loadoutPreview == null && dialog != null && gearCargoTab.IsVisibleInTree() && board.BlockInput,
                "Close fitting room without changing the draft " + i);
            if (i == 1)
                Check(sockets["pack/cover"].Selected == 8 && FieldGear.Loadout(Draft.Roster[0]).At("pack")!.At("cover")!.Part == "cover-05",
                    "Pending cover differs from committed loadout");
            CloseDialog();
        }
        Select("A1");
        Press(equipmentButton);
        Press(gearArenaTab);
        Check(gearArenaPreset.Selected == 1 && gearArenaPreset.ItemCount == 11, "Reopen first recommended kit");
        for (int i = 1; i <= ArenaGear.PresetCount; i++)
        {
            Choose(gearArenaPreset, i);
            Check(!gearApply.Disabled && gearArenaPreset.Selected == i && sockets["arena"].Selected == i &&
                gearArenaStats.Text.Contains(ArenaGear.Profile(ArenaGear.Preset(FieldGear.Default, i - 1))!.Tactic),
                "Equip, preview and bill kit " + i);
        }
        Choose(gearArenaPreset, 7);
        Check(gearDelta.Text == "装備差額  +13 点" && gearTotal.Text == "103 点", "Only the net change is charged when swapping sets");
        await Shot("gear");
        Choose(sockets["arena/deck/charm"], 9);
        Check(gearArenaHint.Text.Contains("砂時計") && gearArenaPreset.Selected == 0, "Custom charm effect shown");
        Press(gearApply);
        Check(board.ArenaKits == 18 && board.ArenaAppearance("A1") == (6, 8) &&
            view.Equipment[0].At("arena")?.At("deck")?.At("charm")?.Part == "charm-09",
            "The customized badge is on the actual model and in the projection");
        Press(equipmentButton);
        Press(gearArenaTab);
        Check(gearArenaPreset.Selected == 0 && sockets["arena/deck/charm"].Selected == 9, "Reopen custom configuration");
        Check(gearDelta.Text == "装備差額  0 点", "Reopening the dialog resets the comparison");
        Press(gearArenaRemove);
        Check(gearDelta.Text.StartsWith("装備差額  -") && gearTotal.Text == "56 点", "Display the refund for the removed branch");
        Press(gearApply);
        Check(board.ArenaKits == 17 && view.Units[0].Arena == null, "Removed terminal has no display or receipt");
        Prepare(library.BuiltIn("arena"), true);
        Press(start);
        Press(toggle);
        Go(29);
        Check(arenaPane.Visible && arenaRound.Text.Contains("00") && arenaHp.Text == "92 / 92" &&
            !view.History.Any(e => e.Reason.StartsWith("arena-", StringComparison.Ordinal)), "No early receipt");
        Press(step);
        Check(game.Tick == 30 && arenaHand.Text == "光" && view.Units[0].Arena?.Hp < 92 &&
            hpBar.Size.X < 174 && energyBar.Size.X < 174, "First simultaneous hand and resource meters");
        Check(duel.Visible && duelPlayers[1].Text == "B1" && duelHands[1].Text == "葉",
            "Full spectator sees the two resolved cards");
        await Shot("round");
        Press(tags);
        Check(board.ArenaKits == 0 && board.CargoCount == 18 && !duel.Visible && duelPlayers[1].Text == "", "Hide match card together with labels");
        Press(tags);
        SetFocusLabels(true);
        Check(board.ShowTags && board.FocusLabels && duel.Visible, "Focus labels remove clutter but keep the matchup");
        Expand(true, true);
        Check(board.CargoCount == 18 && board.ArenaKits == 0, "Clean view hides the scoring overlay and leaves the bags");
        Expand(false);
        SetFocusLabels(false);
        Press(arenaRules);
        await Shot("rules");
        CloseDialog();
        Press(arenaStandings);
        Check(arenaRows.Count == 9 && !arenaPageNext!.Disabled, "Full board is paged");
        await Shot("standings");
        Press(arenaPageNext!);
        Check(arenaRows.Count == 9 && arenaRows[0].Text == "B1", "Second team available only from full view");
        Press(arenaRows[0]);
        Check(selected == "B1" && board.Following, "Selecting an entry closes standings and follows the subject");
        Press(audienceButtons[1]);
        Press(arenaStandings);
        Check(arenaRows.Count == 9 && arenaRows.All(b => b.Text.StartsWith('B')) && arenaPageNext!.Disabled &&
            board.ArenaKits == 9 && !duel.Visible && view.Opponents.IsEmpty && duelPlayers[1].Text == "", "Team standings and visuals never include unprojected players");
        CloseDialog();
        Press(audienceButtons[2]);
        Press(arenaStandings);
        Check(arenaRows.Count == 1 && arenaRows[0].Text == "B1" && board.ArenaKits == 1 && board.CargoCount == 1 &&
            view.History.All(e => e.UnitId == null || e.UnitId == "B1"), "One personal receipt and actor");
        CloseDialog();
        Press(arenaToggle);
        Check(!arenaPane.Visible && history.Any(l => l.Text.Contains("相性")), "Switch back to notice and event history");
        await Shot("personal");
        Press(arenaToggle);
        Press(audienceButtons[0]);
        Select("A2");
        Press(nextHand);
        Check(game.Status == Progress.Paused && game.Tick == 60, "Advance exactly one live round and pause");
        Check(board.Rig.Height > 4 && board.Rig.Height < 10, "Following A2 clears the cottage roof without losing the close view");
        await Shot("armor");
        Select("A4");
        Go(90);
        await Shot("air");
        Select("A5");
        Go(120);
        await Shot("ship");
        while (!view.Units.Any(u => u.Arena?.Hp == 0) && game.Result == null) Go((int)game.Tick + ArenaReferee.Period);
        string id = view.Units.First(u => u.Arena?.Hp == 0).Id;
        Select(id);
        long down = game.Tick;
        Check(arenaResult.Text is "一時離脱" or "同時 KO   +3 点" && hpBar.Size.X == 0, "Zero HP pauses only the avatar");
        await Shot("down");
        Go((int)down + ArenaReferee.Period);
        Check(arenaResult.Text == "復帰" && hpBar.Size.X == 174, "One round later the avatar returns");
        game.Finish();
        Arrived();
        Check(saved != null && File.Exists(Path.Combine(saved, "match.json")) && game.State.Teams.All(t =>
            t.Score == game.Events.Where(e => e.TeamId == t.Id).Sum(e => e.Points)), "Verified combined score saved");
        var end = game.Result!;
        await Shot("result");
        CloseDialog();
        SwitchTo(FieldRecording.Verify(saved!).Replay());
        Seek(down);
        Check(arenaHp.Text.StartsWith("0 /") && arenaResult.Text is "一時離脱" or "同時 KO   +3 点", "Seek to a recorded timeout");
        Seek(29);
        Check(view.Units.All(u => u.Arena?.LastCard == 0) && arenaPoints.Text == "0", "Seek before first round forgets all hands");
        Press(nextHand);
        Check(game.Tick == 30 && duel.Visible, "Advance from T29 to T30 and display a committed round");
        Press(priorHand);
        Check(game.Tick == 0 && !duel.Visible, "Step backwards before the first round");
        Press(nextHand);
        Press(audienceButtons[2]);
        Check(board.ArenaKits == 1 && view.History.All(e => e.Tick <= 30), "Replay projection is current and private");
        await Shot("replay");
        Seek(end.Tick);
        Check(game.Result == end, "Replay agrees with live result");
        OutputFiles.WriteNew(Path.Combine(output, "arena.json"), JsonData.Write(new { build = Product.Build, checks, result = end, down }));
        GD.Print($"Arena passed {checks.Count} checks");
    }
}

internal partial class FieldBoard
{
    internal int CargoCount => actors.Values.Count(a => a.Model.Visible && a.Cargo?.Visible == true);
    internal int ArenaKits => actors.Values.Count(a => a.Model.Visible && a.Kit?.Visible == true);
    internal (int, int) ArenaAppearance(string id) => (actors[id].Profile!.Style, actors[id].Profile!.Accent);
}
#endif
