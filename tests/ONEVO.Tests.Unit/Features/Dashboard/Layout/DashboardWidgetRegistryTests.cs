using ONEVO.Application.Features.Dashboard.Layout.Grid;
using ONEVO.Application.Features.Dashboard.Layout.Registry;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Dashboard.Layout;

public sealed class DashboardWidgetRegistryTests
{
    private static readonly string[] Dashboards = [DashboardKeys.MyWork, DashboardKeys.MyTeam];

    [Fact]
    public void Catalogs_are_disjoint_and_every_key_belongs_to_exactly_one_dashboard()
    {
        var work = DashboardWidgetRegistry.ForDashboard(DashboardKeys.MyWork).Select(d => d.Key).ToList();
        var team = DashboardWidgetRegistry.ForDashboard(DashboardKeys.MyTeam).Select(d => d.Key).ToList();

        Assert.Equal(10, work.Count);
        Assert.Equal(9, team.Count); // team-schedule, team-plan-today, team-work-vs-task and the two overtime forecasts all live on My Team
        Assert.Empty(work.Intersect(team));
        Assert.Equal(work.Count + team.Count, work.Concat(team).Distinct().Count());
        foreach (var key in work.Concat(team))
        {
            Assert.Equal(
                1,
                Dashboards.Count(d => DashboardWidgetRegistry.ForDashboard(d).Any(w => w.Key == key)));
        }
    }

    [Fact]
    public void Team_schedule_is_a_2x2_my_team_widget_placed_below_the_rest()
    {
        var def = DashboardWidgetRegistry.Get("team-schedule")!;
        var placed = DashboardWidgetRegistry.DefaultLayout(DashboardKeys.MyTeam, Breakpoints.Desktop)
            .Single(p => p.Key == "team-schedule");

        Assert.Equal(("My team schedule today", DashboardKeys.MyTeam, true), (def.Title, def.DashboardKey, def.HasProvider));
        Assert.Equal((2, 2, 12, 8), (def.MinW, def.MinH, def.MaxW, def.MaxH));
        Assert.Equal(new GridRect(0, 18, 8, 6), placed.Rect); // below team-plan-today (0, 12) since the 2026-11-04 merge
        Assert.Equal("My team working / break / time off", DashboardWidgetRegistry.Get("team-status")!.Title);
    }

    [Fact]
    public void TodayTotalTime_is_weekly_work_progress_with_a_2x2_minimum()
    {
        var def = DashboardWidgetRegistry.Get("today-total-time")!;

        Assert.Equal("My weekly progress", def.Title);
        Assert.Equal((2, 2, 12, 8), (def.MinW, def.MinH, def.MaxW, def.MaxH));
    }

    [Fact]
    public void Web_hidden_widgets_are_flagged()
    {
        var hidden = DashboardWidgetRegistry.ForDashboard(DashboardKeys.MyWork)
            .Concat(DashboardWidgetRegistry.ForDashboard(DashboardKeys.MyTeam))
            .Where(d => !d.ShownOnWeb).Select(d => d.Key).OrderBy(k => k);

        Assert.Equal(new[] { "my-tasks", "notifications", "wellbeing", "work-pattern" }, hidden);
    }

    [Fact]
    public void Default_layouts_are_valid_for_every_dashboard_and_breakpoint()
    {
        foreach (var dashboard in Dashboards)
        {
            foreach (var breakpoint in Breakpoints.All)
            {
                var layout = DashboardWidgetRegistry.DefaultLayout(dashboard, breakpoint);

                Assert.NotEmpty(layout);
                Assert.Empty(DashboardGrid.Validate(layout, breakpoint));
            }
        }
    }

    [Fact]
    public void Default_rects_respect_each_definitions_min_and_max()
    {
        foreach (var dashboard in Dashboards)
        {
            foreach (var (key, rect) in DashboardWidgetRegistry.DefaultLayout(dashboard, Breakpoints.Desktop))
            {
                var def = DashboardWidgetRegistry.Get(key)!;

                Assert.InRange(rect.W, def.MinW, def.MaxW);
                Assert.InRange(rect.H, def.MinH, def.MaxH);
            }
        }
    }

    [Fact]
    public void Mobile_derived_layout_is_single_column_in_desktop_reading_order()
    {
        var mobile = DashboardWidgetRegistry.DefaultLayout(DashboardKeys.MyWork, Breakpoints.Mobile);

        Assert.Equal(
            ["today-at-a-glance", "today-total-time", "todays-schedule", "action-center", "active-projects", "quick-actions", "my-tasks", "work-pattern"],
            mobile.Select(i => i.Key).ToArray());
        Assert.All(mobile, i =>
        {
            Assert.Equal(0, i.Rect.X);
            Assert.Equal(4, i.Rect.W);
        });
    }

    [Fact]
    public void Notifications_and_wellbeing_are_in_catalog_but_not_in_default_layout()
    {
        var keys = DashboardWidgetRegistry.DefaultLayout(DashboardKeys.MyWork, Breakpoints.Desktop).Select(i => i.Key).ToList();

        Assert.NotNull(DashboardWidgetRegistry.Get("notifications"));
        Assert.NotNull(DashboardWidgetRegistry.Get("wellbeing"));
        Assert.DoesNotContain("notifications", keys);
        Assert.DoesNotContain("wellbeing", keys);
    }

    [Fact]
    public void Desktop_default_layout_matches_the_catalog_table()
    {
        var work = DashboardWidgetRegistry.DefaultLayout(DashboardKeys.MyWork, Breakpoints.Desktop);

        Assert.Equal(new GridRect(0, 0, 4, 3), work.Single(i => i.Key == "today-at-a-glance").Rect);
        Assert.Equal(new GridRect(0, 3, 5, 3), work.Single(i => i.Key == "action-center").Rect);
        Assert.Equal(new GridRect(0, 10, 12, 4), work.Single(i => i.Key == "work-pattern").Rect);
        Assert.Equal(new GridRect(8, 4, 4, 6), DashboardWidgetRegistry.DefaultLayout(DashboardKeys.MyTeam, Breakpoints.Desktop).Single(i => i.Key == "team-progress").Rect);
        Assert.Equal(new GridRect(0, 6, 8, 6), DashboardWidgetRegistry.DefaultLayout(DashboardKeys.MyTeam, Breakpoints.Desktop).Single(i => i.Key == "team-attendance").Rect);
    }

    [Fact]
    public void Desktop_default_layout_is_a_copy_not_the_shared_array()
    {
        var first = DashboardWidgetRegistry.DefaultLayout(DashboardKeys.MyWork, Breakpoints.Desktop);

        Assert.False(first is (string, GridRect)[]);
        Assert.NotSame(first, DashboardWidgetRegistry.DefaultLayout(DashboardKeys.MyWork, Breakpoints.Desktop));
    }

    [Fact]
    public void Default_size_is_default_rect_or_min_size()
    {
        Assert.Equal((6, 4), DashboardWidgetRegistry.DefaultSize("my-tasks"));
        Assert.Equal((3, 3), DashboardWidgetRegistry.DefaultSize("notifications"));
        Assert.Equal((3, 3), DashboardWidgetRegistry.DefaultSize("wellbeing"));
        Assert.Equal((8, 6), DashboardWidgetRegistry.DefaultSize("team-status"));
        Assert.Equal((8, 6), DashboardWidgetRegistry.DefaultSize("team-attendance"));
    }

    [Theory]
    [InlineData("team-module-forecast")]
    [InlineData("team-employee-forecast")]
    public void Forecast_widgets_are_offered_at_4x4_but_still_shrink_to_2x2(string key)
    {
        Assert.Equal((4, 4), DashboardWidgetRegistry.DefaultSize(key));
        var def = DashboardWidgetRegistry.Get(key)!;
        Assert.Equal((2, 2, 12, 8), (def.MinW, def.MinH, def.MaxW, def.MaxH));
    }

    [Fact]
    public void Tablet_derive_keeps_widgets_at_least_their_min_width()
    {
        var tablet = DashboardWidgetRegistry.DefaultLayout(DashboardKeys.MyTeam, Breakpoints.Tablet);

        Assert.Equal(3, tablet.Single(i => i.Key == "team-progress").Rect.W);
        Assert.Equal(6, tablet.Single(i => i.Key == "team-status").Rect.W);
    }
    private static readonly string[] AllWork =
        DashboardWidgetRegistry.ForDashboard(DashboardKeys.MyWork).Select(d => d.Key).ToArray();

    public static TheoryData<string, string[]> VariantCases() => new()
    {
        { DashboardKeys.MyWork, AllWork.Where(k => k != "action-center").ToArray() },
        { DashboardKeys.MyTeam, ["team-quick-actions", "team-progress"] },
        { DashboardKeys.MyTeam, ["team-quick-actions"] },
        { DashboardKeys.MyTeam, ["team-quick-actions", "team-progress", "team-plan-today"] },
        { DashboardKeys.MyTeam, ["team-quick-actions", "team-plan-today"] },
    };

    // Team planner (2026-11-03): a manager without Team Status still gets "Team plan today", below what is there.
    [Fact]
    public void My_team_variants_place_team_plan_today_in_the_first_free_rows()
    {
        Assert.Equal(
            [("team-progress", new GridRect(0, 0, 8, 6)), ("team-quick-actions", new GridRect(8, 0, 4, 4)),
                ("team-plan-today", new GridRect(0, 6, 8, 6))],
            DashboardWidgetRegistry.DefaultLayoutFor(DashboardKeys.MyTeam,
                new HashSet<string> { "team-quick-actions", "team-progress", "team-plan-today" }, Breakpoints.Desktop));
        Assert.Equal(
            [("team-quick-actions", new GridRect(8, 0, 4, 4)), ("team-plan-today", new GridRect(0, 0, 8, 6))],
            DashboardWidgetRegistry.DefaultLayoutFor(DashboardKeys.MyTeam,
                new HashSet<string> { "team-quick-actions", "team-plan-today" }, Breakpoints.Desktop));
        Assert.Contains(("team-plan-today", new GridRect(0, 12, 8, 6)),
            DashboardWidgetRegistry.DefaultLayout(DashboardKeys.MyTeam, Breakpoints.Desktop));
    }

    [Theory]
    [MemberData(nameof(VariantCases))]
    public void Every_variant_is_valid_on_all_breakpoints_and_respects_min_max(string dashboard, string[] allowed)
    {
        var set = new HashSet<string>(allowed);
        Assert.True(DashboardWidgetRegistry.HasVariant(dashboard, set));
        foreach (var breakpoint in Breakpoints.All)
        {
            var layout = DashboardWidgetRegistry.DefaultLayoutFor(dashboard, set, breakpoint);

            Assert.NotEmpty(layout);
            Assert.Empty(DashboardGrid.Validate(layout, breakpoint));
            Assert.All(layout, i => Assert.Contains(i.Key, allowed));
            Assert.Equal(
                DashboardWidgetRegistry.Derive(DashboardWidgetRegistry.DefaultLayoutFor(dashboard, set, Breakpoints.Desktop), breakpoint),
                layout);
        }

        foreach (var (key, rect) in DashboardWidgetRegistry.DefaultLayoutFor(dashboard, set, Breakpoints.Desktop))
        {
            var def = DashboardWidgetRegistry.Get(key)!;
            Assert.InRange(rect.W, def.MinW, def.MaxW);
            Assert.InRange(rect.H, def.MinH, def.MaxH);
        }
    }

    [Fact]
    public void My_work_default_is_the_owners_saved_layout()
    {
        // The Dapi owner's saved My Work layout (2026-10-29): Today's schedule on the right, five rows tall.
        Assert.Equal(
            [
                ("today-at-a-glance", new GridRect(0, 0, 4, 3)),
                ("today-total-time", new GridRect(4, 0, 4, 3)),
                ("todays-schedule", new GridRect(8, 0, 4, 5)),
                ("action-center", new GridRect(0, 3, 5, 3)),
                ("active-projects", new GridRect(5, 3, 3, 3)),
                ("quick-actions", new GridRect(0, 6, 3, 3)),
                ("my-tasks", new GridRect(3, 6, 6, 4)),
                ("work-pattern", new GridRect(0, 10, 12, 4)),
            ],
            DashboardWidgetRegistry.DefaultLayout(DashboardKeys.MyWork, Breakpoints.Desktop));
    }

    [Fact]
    public void My_work_without_action_center_variant_matches_ruling()
    {
        var layout = DashboardWidgetRegistry.DefaultLayoutFor(
            DashboardKeys.MyWork, new HashSet<string>(AllWork.Where(k => k != "action-center")), Breakpoints.Desktop);

        // The owner's layout with Active projects and Quick actions filling the row Action center leaves.
        Assert.Equal(
            [
                ("today-at-a-glance", new GridRect(0, 0, 4, 3)),
                ("today-total-time", new GridRect(4, 0, 4, 3)),
                ("todays-schedule", new GridRect(8, 0, 4, 5)),
                ("active-projects", new GridRect(0, 3, 4, 3)),
                ("quick-actions", new GridRect(4, 3, 4, 3)),
                ("my-tasks", new GridRect(0, 6, 6, 4)),
                ("work-pattern", new GridRect(0, 10, 12, 4)),
            ],
            layout);
    }

    [Fact]
    public void My_team_variants_match_ruling()
    {
        Assert.Equal(
            [("team-progress", new GridRect(0, 0, 8, 6)), ("team-quick-actions", new GridRect(8, 0, 4, 4))],
            DashboardWidgetRegistry.DefaultLayoutFor(
                DashboardKeys.MyTeam, new HashSet<string> { "team-quick-actions", "team-progress" }, Breakpoints.Desktop));
        Assert.Equal(
            [("team-quick-actions", new GridRect(8, 0, 4, 4))],
            DashboardWidgetRegistry.DefaultLayoutFor(
                DashboardKeys.MyTeam, new HashSet<string> { "team-quick-actions" }, Breakpoints.Desktop));
    }

    [Fact]
    public void Full_permissions_select_no_variant_and_return_full_default()
    {
        var team = new HashSet<string> { "team-quick-actions", "team-status", "team-progress" };
        var statusOnly = new HashSet<string> { "team-quick-actions", "team-status" };

        Assert.False(DashboardWidgetRegistry.HasVariant(DashboardKeys.MyWork, new HashSet<string>(AllWork)));
        Assert.False(DashboardWidgetRegistry.HasVariant(DashboardKeys.MyTeam, team));
        Assert.False(DashboardWidgetRegistry.HasVariant(DashboardKeys.MyTeam, statusOnly));
        foreach (var breakpoint in Breakpoints.All)
        {
            Assert.Equal(
                DashboardWidgetRegistry.DefaultLayout(DashboardKeys.MyWork, breakpoint),
                DashboardWidgetRegistry.DefaultLayoutFor(DashboardKeys.MyWork, new HashSet<string>(AllWork), breakpoint));
            Assert.Equal(
                DashboardWidgetRegistry.DefaultLayout(DashboardKeys.MyTeam, breakpoint),
                DashboardWidgetRegistry.DefaultLayoutFor(DashboardKeys.MyTeam, statusOnly, breakpoint));
        }
    }

    [Fact]
    public void Tablet_width_rule_is_shared()
    {
        var progress = DashboardWidgetRegistry.Get("team-progress")!;
        var tasks = DashboardWidgetRegistry.Get("my-tasks")!;

        Assert.Equal(3, DashboardWidgetRegistry.TabletWidth(progress, 4));
        Assert.Equal(6, DashboardWidgetRegistry.TabletWidth(progress, 8));
        Assert.Equal(3, DashboardWidgetRegistry.TabletWidth(tasks, 3));
        Assert.Equal(6, DashboardWidgetRegistry.TabletWidth(tasks, 12));
        Assert.Equal(3, DashboardWidgetRegistry.TabletWidth(null, 2));
    }

    [Fact]
    public void Dashboard_titles_come_from_DashboardKeys()
    {
        Assert.Equal("My Work", DashboardKeys.Title(DashboardKeys.MyWork));
        Assert.Equal("My Team", DashboardKeys.Title(DashboardKeys.MyTeam));
    }
}
