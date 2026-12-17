using System.Collections.Immutable;

namespace Parallax.Core.Fields;

/// <summary>Single-use tick transactions. The scenario and the previous state contain all replay inputs.</summary>
public static class SurveyBoard
{
    public static SurveyFrame Initial(FieldScenario scenario)
    {
        if (scenario.Roster.Any(u => u.Equipment != null && !FieldGear.Valid(u.Equipment)) ||
            scenario.Teams.Any(t => FieldGear.Budget(t) is < 0 or > FieldGear.MaxBudget ||
                FieldGear.Spent(scenario, t.Id) > FieldGear.Budget(t)))
            throw new ArgumentException("Invalid equipment or team budget.", nameof(scenario));
        var catalog = scenario.UnitCatalog.ToDictionary(t => t.Id, StringComparer.Ordinal);
        var units = scenario.Roster.OrderBy(u => u.Id, StringComparer.Ordinal).Select(u =>
        {
            var layer = catalog[u.Type].Layer;
            if (!FieldDomain.Contains(scenario.Map, scenario.Regions, layer, u.Position))
                throw new ArgumentException("Initial placement outside movement domain.", nameof(scenario));
            return new SurveyUnit(u.Id, u.Team, u.Type, layer, u.Position, [], "ready", "start", null, null)
            {
                Arena = ArenaGear.Profile(FieldGear.Loadout(u)) is { } profile ? ArenaState.Start(profile) : null
            };
        });
        var teams = scenario.Teams.OrderBy(t => t.Id, StringComparer.Ordinal).Select(t => new SurveyTeam(t.Id, 0, "score"));
        SurveyState initial = new(0, [.. units], [], [.. teams], [], 0, null);
        return new Turn(scenario, initial, 0).Run();
    }

    public static SurveyFrame Step(FieldScenario scenario, SurveyState before, ImmutableArray<SurveyPolicy> policies = default)
    {
        if (before.Result != null) throw new InvalidOperationException("Match already finished.");
        return new Turn(scenario, before, before.Tick + 1).Run(policies);
    }

    private sealed class Turn(FieldScenario scenario, SurveyState before, long tick)
    {
        private readonly Dictionary<string, FieldUnit> roster = scenario.Roster.ToDictionary(u => u.Id, StringComparer.Ordinal);
        private readonly Dictionary<string, SurveyTeam> teams = before.Teams.ToDictionary(t => t.Id, StringComparer.Ordinal);
        private readonly SurveyUnit[] units = before.Units.ToArray();
        private ImmutableArray<SurveyNotice> pending = before.Pending;
        private readonly List<SurveyNotice> published = [];
        private readonly SurveyRoutes routes = new(scenario.Map, scenario.Regions);
        private readonly HashSet<string> collected = before.Collected.ToHashSet(StringComparer.Ordinal);
        private readonly List<SurveyEvent> events = [];
        private long sequence = before.NextSequence;

        public SurveyFrame Run(ImmutableArray<SurveyPolicy> policies = default)
        {
            // One complete batch is visible to every decision in this tick, including scoring.
            if (!policies.IsDefaultOrEmpty)
            {
                foreach (var input in policies.OrderBy(p => p.TeamId, StringComparer.Ordinal))
                {
                    var previous = teams[input.TeamId];
                    teams[previous.Id] = previous with { Policy = input.Policy };
                    events.Add(new(tick, sequence++, "policy-" + input.Reason, TeamId: previous.Id,
                        Before: previous.Policy, After: input.Policy));
                }
            }
            if (tick == 0) events.Add(new(tick, sequence++, "start"));
            foreach (var task in scenario.Tasks.Where(t => t.OpensAt == tick).OrderBy(t => t.Id, StringComparer.Ordinal))
                Publish(task, "open");
            Deliver();
            SurveyResult? result = null;
            if (tick != 0)
            {
                Move();
                Score();
                if (tick % ArenaReferee.Period == 0) ArenaRound();
                Deliver(); // Zero-delay completion notices are visible after this tick, never during its decisions.
                result = Evaluate();
            }
            return new(new(tick, [.. units], pending, [.. teams.Values.OrderBy(t => t.Id, StringComparer.Ordinal)],
                [.. collected.Order(StringComparer.Ordinal)], sequence, result), [.. events]);
        }

        private void Publish(FieldTask task, string kind)
        {
            string id = kind + ":" + task.Id;
            events.Add(new(tick, sequence++, kind, TaskId: task.Id, NoticeId: id));
            foreach (var unit in units)
                if (FieldGear.DeliveryDelay(roster[unit.Id], task.Kind) is int delay)
                    published.Add(new(id, unit.Id, task, kind, tick, tick + delay));
        }

        private void Deliver()
        {
            if (published.Count > 0)
            {
                // A task may open and close at the same instant. It must end up closed in Known.
                pending = [.. pending.Concat(published).OrderBy(n => n.Due)
                    .ThenBy(n => n.Recipient, StringComparer.Ordinal).ThenBy(n => n.Created)
                    .ThenBy(n => n.Task.Id, StringComparer.Ordinal).ThenBy(n => n.Kind == "closed")];
                published.Clear();
            }
            if (pending.IsEmpty || pending[0].Due != tick) return;
            int count = 0;
            for (int i = 0; i < units.Length && count < pending.Length && pending[count].Due == tick; i++)
            {
                var unit = units[i];
                if (pending[count].Recipient != unit.Id) continue;
                var known = unit.Known.ToDictionary(n => n.Task.Id, StringComparer.Ordinal);
                while (count < pending.Length && pending[count].Due == tick && pending[count].Recipient == unit.Id)
                {
                    var n = pending[count++];
                    known[n.Task.Id] = n;
                    events.Add(new(tick, sequence++, "received", unit.Id, unit.Team, n.Task.Id, n.Id, After: n.Kind));
                    if (n.Kind == "open" && (n.Task.Layer == unit.Layer || n.Task.Layer == "any") &&
                        FieldGear.HasChart(roster[unit.Id]) &&
                        routes.Distance(unit.Layer, unit.Position, n.Task) < 0)
                        events.Add(new(tick, sequence++, "unreachable", unit.Id, unit.Team, n.Task.Id, n.Id));
                }
                units[i] = unit with { Known = [.. known.Values.OrderBy(n => n.Task.Id, StringComparer.Ordinal)] };
            }
            pending = pending.RemoveRange(0, count);
        }

        private void Move()
        {
            var catalog = scenario.UnitCatalog.ToDictionary(t => t.Id, StringComparer.Ordinal);
            // Pieces can pass through or share a cell. No unit can block another's route.
            // All decisions consume only the corresponding unit and public information.
            for (int i = 0; i < units.Length; i++)
            {
                var unit = units[i];
                var next = AdvanceUnit(unit, roster[unit.Id], catalog[unit.Type].StepTicks);
                if (next.Mode != unit.Mode || next.Reason != unit.Reason || next.NoticeId != unit.NoticeId)
                    events.Add(new(tick, sequence++, next.Reason, unit.Id, unit.Team, next.TargetId, next.NoticeId,
                        unit.Mode, next.Mode));
                units[i] = next;
            }
        }

        private SurveyUnit AdvanceUnit(SurveyUnit unit, FieldUnit settings, int interval)
        {
            int first = Math.Max(1, settings.ReadyTick);
            if (tick < first)
                return unit with { Mode = "ready", Reason = "not-ready", TargetId = null, NoticeId = null };
            // Delivery can change Known between action ticks. Keep the last decision until the next one.
            if ((tick - first) % interval != 0) return unit;
            if (!FieldGear.HasChart(settings))
                return unit with { Mode = "hold", Reason = "no-chart", TargetId = null, NoticeId = null };

            var choices = routes.ChoicesFor(unit, tick);
            var chosen = UnitDecision.Decide(choices, teams[unit.Team].Policy == "bonus");
            var notice = chosen is { } action ? unit.Known[action.NoticeIndex] : null;
            return unit with
            {
                Position = chosen?.Next ?? unit.Position,
                Mode = chosen is { Distance: > 0 } ? "move" : "hold",
                Reason = chosen switch
                {
                    null => "no-task",
                    { Distance: < 0 } => "unreachable",
                    { Distance: 0 } => "at-known",
                    _ => "toward-known"
                },
                TargetId = notice?.Task.Id,
                NoticeId = notice?.Id
            };
        }

        private void Score()
        {
            var rule = scenario.ScoreRule;
            var arrivals = new List<(FieldTask Task, SurveyUnit Unit)>();
            foreach (var task in scenario.Tasks.OrderBy(t => t.Id, StringComparer.Ordinal))
            {
                if (task.OpensAt > tick || collected.Contains(task.Id)) continue;
                var claimants = units.Where(u => roster[u.Id].ReadyTick <= tick &&
                        u.Position.X == task.X && u.Position.Z == task.Z && (task.Layer == "any" || task.Layer == u.Layer))
                    .DistinctBy(u => u.Team, StringComparer.Ordinal).OrderBy(u => u.Team, StringComparer.Ordinal);
                foreach (var claimant in claimants)
                {
                    arrivals.Add((task, claimant));
                    if (rule.Simultaneous == "first") break;
                }
            }
            // A simultaneous regular/bonus opportunity is consumed once, even for the unselected kind.
            foreach (var group in arrivals.GroupBy(a => a.Unit.Team, StringComparer.Ordinal))
            {
                var team = teams[group.Key];
                string preferred = team.Policy == "bonus" ? "bonus" : "collect";
                bool choose = group.Any(a => a.Task.Kind == preferred);
                foreach (var (task, unit) in group)
                {
                    if (choose && task.Kind != preferred) continue;
                    int points = task.Kind == "bonus" ? rule.BonusPoints : rule.CollectPoints;
                    team = team with { Score = team.Score + points };
                    events.Add(new(tick, sequence++, "point", unit.Id, team.Id, task.Id, "open:" + task.Id,
                        Points: points));
                }
                teams[group.Key] = team;
            }
            foreach (var (task, _) in arrivals)
                if (collected.Add(task.Id)) Publish(task, "closed");
        }

        private void ArenaRound()
        {
            if (!units.Any(u => u.Arena != null)) return;
            var plays = new Dictionary<int, ArenaPlay>();
            for (int i = 0; i < units.Length; i++)
            {
                var unit = units[i];
                if (unit.Arena is not { } terminal) continue;
                var settings = roster[unit.Id];
                if (tick < settings.ReadyTick) continue;
                var profile = ArenaGear.Profile(FieldGear.Loadout(settings))!;
                plays.Add(i, ArenaPlay.Submit(profile, terminal));
            }

            // Decisions are now sealed. Only the referee owns pairings, receipts and the scoreboard.
            var seats = plays.Keys.Select(i => (i, units[i].Team));
            var receipts = new SortedDictionary<int, ArenaState>();
            foreach (var (i, other) in ArenaSchedule.Pairs(seats, checked((int)(tick / ArenaReferee.Period))))
            {
                if (other is int j) (receipts[i], receipts[j]) = ArenaReferee.Resolve(plays[i], plays[j]);
                else receipts[i] = ArenaReferee.Wait(plays[i]);
            }
            foreach (var (i, receipt) in receipts)
            {
                var unit = units[i];
                var previous = plays[i].Own;
                units[i] = unit with { Arena = receipt };
                int gain = receipt.Points - previous.Points;
                var team = teams[unit.Team];
                if (gain != 0) teams[unit.Team] = team with { Score = team.Score + gain };
                events.Add(new(tick, sequence++, "arena-" + receipt.Outcome, unit.Id, unit.Team,
                    Before: FormattableString.Invariant($"{previous.Hp}/{previous.Energy}"),
                    After: FormattableString.Invariant($"{receipt.Hp}/{receipt.Energy}/{receipt.LastCard}"), Points: gain));
            }
        }

        private SurveyResult? Evaluate()
        {
            int highest = teams.Values.Max(t => t.Score);
            bool scored = highest >= scenario.ScoreRule.Limit;
            if (!scored && tick < (long)scenario.TimeLimitSeconds * FieldScenario.TickHz) return null;
            var leaders = teams.Values.Where(t => t.Score == highest).ToArray();
            string? winner = leaders.Length == 1 ? leaders[0].Id : null;
            string reason = scored ? "score" : "time";
            events.Add(new(tick, sequence++, reason, TeamId: winner));
            return new(tick, reason, winner);
        }
    }
}
