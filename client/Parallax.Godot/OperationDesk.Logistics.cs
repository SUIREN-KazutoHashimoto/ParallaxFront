using Godot;
using Parallax.Core.Operations;
using static Parallax.Client.Ui;
using static Godot.HorizontalAlignment;

namespace Parallax.Client;

internal partial class OperationDesk
{
    private sealed record LogisticsCard(Panel Panel, Label Balance, Label Rate, Label Report, Button Flight);
    private readonly LogisticsCard[] logistics = new LogisticsCard[2];
    private int nextBase;

    internal static string UnitName(Kind kind, bool scout) => scout
        ? kind == Kind.Infantry ? "偵察兵" : "偵察機"
        : Catalog.Bodies[(int)kind].Name;

    private static string Callsign(VisibleUnit unit) => UnitName(unit.Entry.Kind, unit.Service.Scout);

    private static string Status(VisibleUnit unit)
    {
        if (unit.State.Mode is Activity.Home or Activity.Disabled or Activity.Lost) return Status(unit.State.Mode);
        return unit.Service.Duty switch
        {
            Duty.Standby => "基地待機", Duty.Outbound => "出撃中",
            Duty.Inbound => "帰投中", Duty.Servicing => "基地補給",
            _ => Status(unit.State.Mode)
        };
    }

    private static string ServiceLine(ServiceState service)
    {
        string rate = $"運用 {service.Rate / 1000m:0.###} pt/秒";
        return service.Capacity > 0 ? $"{rate}    活動残り {service.Fuel:N0} 秒" : $"{rate}    出撃 {service.Sorties} 回";
    }

    private void BuildLogistics()
    {
        for (int i = 0; i < 2; i++)
        {
            int team = i;
            var p = Bar(hud, 1012, 100, 410, 86);
            Text(p, i == 0 ? "A" : "B", 14, 5, 26, 34, 19, TeamColors[i], Bold);
            var balance = Text(p, "", 43, 5, 208, 34, 16, Frost, Bold);
            var rate = Text(p, "", 250, 5, 146, 34, 15, Sand, Normal, Right);
            var report = Text(p, "", 14, 42, 133, 33, 14, Dim);
            balance.MouseFilter = report.MouseFilter = MouseFilterEnum.Stop;
            var flight = KeyButton(p, "", 150, 42, 102, 33, () => CycleAircraft(team),
                "出撃中の航空機に順番に追従", 14);
            int x = 258;
            foreach (var (domain, name) in new[] { (Domain.Ground, "陸"), (Domain.Air, "空"), (Domain.Sea, "海") })
            {
                string site = domain switch { Domain.Air => "航空基地", Domain.Sea => "海軍基地", _ => "陸上基地" };
                KeyButton(p, name, x, 42, 42, 33, () => BaseCamera(team, domain),
                    $"{(i == 0 ? "攻撃" : "防衛")}側の{site}へ移動   B で巡回", 14);
                x += 48;
            }
            logistics[i] = new(p, balance, rate, report, flight);
        }
    }

    private void RefreshLogistics()
    {
        // Hiding and redisplaying a visible card every tick would cancel button presses.
        // Only drop the cards outside this perspective, including after a replay switch.
        int y = 100;
        for (int i = 0; i < logistics.Length; i++)
        {
            var row = logistics[i];
            int index = Array.FindIndex(view.Teams, t => t.Team == i);
            row.Panel.Visible = view.V3 && index >= 0;
            if (!row.Panel.Visible) continue;
            var team = view.Teams[index];
            row.Panel.Position = new(1012, y);
            y += 94;
            row.Balance.Text = $"運用残   {(team.Budget - team.Spent) / 1000m:N0} pt";
            row.Balance.TooltipText = $"運用予算   {team.Budget / 1000m:N0} pt     累計   {team.Spent / 1000m:N2} pt";
            row.Rate.Text = $"{team.Rate / 1000m:N2} pt/秒";
            row.Report.Text = team.LastReport > 0 ? $"偵察   {Elapsed(team.LastReport)}" : "偵察報告なし";
            row.Report.TooltipText = $"偵察報告   {team.Reports:N0} 件    /    最後の受信時刻を表示";
            row.Flight.Text = $"出撃 {team.Airborne} 機";
            row.Flight.Disabled = team.Airborne == 0;
        }
    }

    private void CycleAircraft(int team)
    {
        int index = Array.FindIndex(view.Units, u => u.Index == Stage.Following);
        for (int step = 1; step <= view.Units.Length; step++)
        {
            var unit = view.Units[(index + step) % view.Units.Length];
            if (unit.Entry.Team != team || Catalog.Bodies[(int)unit.Entry.Kind].Domain != Domain.Air ||
                unit.Service.Duty is Duty.Standby or Duty.Servicing || unit.State.Hp <= 0 ||
                !OpPopulation.Shown(unit)) continue;
            Select(unit.Index, true);
            return;
        }
    }

    private void CycleBase()
    {
        if (!view.V3 || audience == 2 || view.Bases.Length == 0) return;
        for (int i = 0; i < view.Bases.Length; i++)
        {
            var site = view.Bases[(nextBase + i) % view.Bases.Length];
            if (audience >= 0 && audience != site.Team) continue;
            BaseCamera(site.Team, site.Domain);
            return;
        }
    }

    private void BaseCamera(int team, Domain domain)
    {
        if (!view.V3 || audience >= 0 && audience != team) return;
        int index = Array.FindIndex(view.Bases, s => s.Team == team && s.Domain == domain);
        if (index < 0) return;
        nextBase = (index + 1) % view.Bases.Length;
        var site = view.Bases[index];
        Vector3 Point(float dx, float height, float dz) =>
            new(site.X + (team == 0 ? dx : -dx), height, site.Z + dz);
        StopObjectFollow();
        Stage.Camera.Fov = 54;
        switch (domain)
        {
            case Domain.Air:
                Stage.Look(Point(144, 106, -108), Point(52, 89, -44));
                break;
            case Domain.Sea:
                Stage.Look(Point(152, 58, 162 - site.HalfZ), Point(-3, 6, 47 - site.HalfZ));
                break;
            default:
                Stage.Look(Point(177, 122, 232), Point(8, 60, 140));
                break;
        }
        CameraLabel();
    }
}
