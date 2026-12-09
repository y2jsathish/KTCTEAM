using FluentAssertions;
using Ktc.Application.Abstractions;
using Ktc.Application.CashPlan;
using Ktc.Application.Options;
using Ktc.Domain.Entities;
using Ktc.Domain.Enums;
using Ktc.Infrastructure.Data;
using Ktc.Infrastructure.Jobs;
using Ktc.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ktc.Tests.CashPlan;

public class CashPlanOrderTests
{
    class FakePlan : ICashPlanService
    {
        public List<CashPlanVisit> Visits = new();
        public Task<CashPlanResult> GetPlanAsync(CancellationToken ct = default) => Task.FromResult(new CashPlanResult(DateTime.UtcNow, Visits.Count, 0, Visits, new List<CashPlanTrip>(), new List<string>()));
    }
    class NullAudit : IAuditService { public Task LogAsync(string c, string a, string? t = null, string? d = null, bool s = true, string? u = null) => Task.CompletedTask; }
    class NullMail : INotificationSender
    {
        public Task<string> SendAsync(AlertChannels c, string s, string b, IEnumerable<string>? r, CancellationToken ct = default) => Task.FromResult("");
        public Task SendEmailAsync(IEnumerable<string> to, string s, string h, (string Name, byte[] Data, string MimeType)? a = null, CancellationToken ct = default) => Task.CompletedTask;
    }

    static CashPlanVisit V(string id, string pr = "P2") => new(id, "ATM " + id, "Dubai", 20, 5, pr, "High", null, DateTime.UtcNow, DateTime.UtcNow.AddHours(6),
        new[] { new CashPlanLoad(100, 500, 2000) }, 2000, 200000, 0.8, false, new[] { "test" });

    static (CashPlanOrderService svc, FakePlan plan) Make(IDispatchGateway? gw = null, Action<ForecastingSettings>? cfg = null)
    {
        var sc = new ServiceCollection();
        sc.AddDbContext<KtcDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        sc.AddScoped<IUnitOfWork, UnitOfWork>(); sc.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        var sp = sc.BuildServiceProvider().CreateScope().ServiceProvider;
        var s = new ForecastingSettings(); s.Orders.EmailOnCreate = false; cfg?.Invoke(s);
        var plan = new FakePlan();
        var clock = new PortalClock(Options.Create(new PortalOptions()));
        return (new CashPlanOrderService(plan, sp.GetRequiredService<IUnitOfWork>(), new NullAudit(), gw ?? new MockDispatchGateway(), new NullMail(), Options.Create(s), clock, NullLogger<CashPlanOrderService>.Instance), plan);
    }

    [Fact]
    public async Task Generate_creates_draft_and_skips_atms_with_open_order()
    {
        var (svc, plan) = Make(); plan.Visits.AddRange(new[] { V("1"), V("2") });
        var r1 = await svc.GenerateAsync("08:00", "alice");
        r1.Order!.Lines.Should().Be(2); r1.Order.Status.Should().Be("Draft");
        var r2 = await svc.GenerateAsync("12:00", "alice");
        r2.Order.Should().BeNull(); r2.Skipped.Should().Be(2);
    }

    [Fact]
    public async Task Higher_priority_for_an_open_atm_escalates_into_a_new_order()
    {
        var (svc, plan) = Make(); plan.Visits.Add(V("1", "P3")); await svc.GenerateAsync("08:00", "alice");
        plan.Visits.Clear(); plan.Visits.Add(V("1", "P1"));
        var r = await svc.GenerateAsync("12:00", "alice");
        r.Order.Should().NotBeNull(); r.Escalated.Should().Be(1);
    }

    [Fact]
    public async Task Four_eyes_blocks_self_approval_but_not_other_user()
    {
        var (svc, plan) = Make(); plan.Visits.Add(V("1"));
        var o = (await svc.GenerateAsync("Manual", "alice")).Order!;
        var self = () => svc.ApproveAsync(o.Id, "Alice", true); await self.Should().ThrowAsync<OrderRuleException>();
        (await svc.ApproveAsync(o.Id, "bob", false)).Status.Should().Be("Approved");
    }

    [Fact]
    public async Task Dispatch_requires_approval_and_off_gateway_keeps_order_approved()
    {
        var (svc, plan) = Make(new OffDispatchGateway()); plan.Visits.Add(V("1"));
        var o = (await svc.GenerateAsync("Manual", "alice")).Order!;
        var early = () => svc.DispatchAsync(o.Id, "bob"); await early.Should().ThrowAsync<OrderRuleException>();
        await svc.ApproveAsync(o.Id, "bob", false);
        (await svc.DispatchAsync(o.Id, "bob")).Accepted.Should().BeFalse();
        (await svc.GetAsync(o.Id))!.Status.Should().Be("Approved");
    }

    [Fact]
    public async Task Mock_dispatch_then_complete_and_invalid_transition_rejected()
    {
        var (svc, plan) = Make(); plan.Visits.Add(V("1"));
        var o = (await svc.GenerateAsync("Manual", "alice")).Order!;
        await svc.ApproveAsync(o.Id, "bob", false);
        (await svc.DispatchAsync(o.Id, "bob")).Reference.Should().StartWith("MOCK-");
        (await svc.SetStatusAsync(o.Id, "Completed", "bob")).Status.Should().Be("Completed");
        var bad = () => svc.SetStatusAsync(o.Id, "Cancelled", "bob"); await bad.Should().ThrowAsync<OrderRuleException>();
    }

    [Fact]
    public async Task Export_produces_xlsx_and_pdf()
    {
        var (svc, plan) = Make(); plan.Visits.Add(V("1"));
        var o = (await svc.GenerateAsync("Manual", "alice")).Order!;
        var x = await svc.ExportAsync(o.Id, "xlsx"); x.Data.Length.Should().BeGreaterThan(1000); x.Data[0].Should().Be((byte)'P');
        var p = await svc.ExportAsync(o.Id, "pdf"); System.Text.Encoding.ASCII.GetString(p.Data, 0, 4).Should().Be("%PDF");
    }

    [Fact]
    public async Task Override_needs_reason_and_valid_payload_and_can_be_revoked()
    {
        var (svc, _) = Make();
        var noReason = () => svc.AddOverrideAsync("1", "SetLoad", "{\"100\":1000}", " ", 24, "a"); await noReason.Should().ThrowAsync<OrderRuleException>();
        var badPayload = () => svc.AddOverrideAsync("1", "SetLoad", "{\"x\":1}", "why", 24, "a"); await badPayload.Should().ThrowAsync<OrderRuleException>();
        var o = await svc.AddOverrideAsync("1", "SetLoad", "{\"100\":1000}", "branch request", 24, "a");
        (await svc.ListOverridesAsync()).Should().ContainSingle();
        await svc.RevokeOverrideAsync(o.Id, "a");
        (await svc.ListOverridesAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Settings_are_validated_saved_and_applied()
    {
        var (svc, _) = Make();
        var bad = () => svc.SaveSettingsAsync("{\"CoverageDays\":0}", "admin"); await bad.Should().ThrowAsync<OrderRuleException>();
        var notJson = () => svc.SaveSettingsAsync("nope", "admin"); await notJson.Should().ThrowAsync<OrderRuleException>();
        await svc.SaveSettingsAsync("{\"CoverageDays\":3}", "admin");
        System.Text.RegularExpressions.Regex.IsMatch(await svc.GetSettingsJsonAsync(), "\"coverageDays\":\\s*3").Should().BeTrue();
    }

    [Fact]
    public void Job_slot_is_due_only_inside_window_and_once()
    {
        var slots = new[] { "08:00", "12:00", "16:00", "20:00" }; var none = new HashSet<string>();
        CashPlanJob.DueSlot(slots, new DateTime(2026, 12, 9, 12, 10, 0), 30, none).Should().Be("12:00");
        CashPlanJob.DueSlot(slots, new DateTime(2026, 12, 9, 12, 40, 0), 30, none).Should().BeNull();
        CashPlanJob.DueSlot(slots, new DateTime(2026, 12, 9, 12, 10, 0), 30, new HashSet<string> { "12:00" }).Should().BeNull();
        CashPlanJob.DueSlot(slots, new DateTime(2026, 12, 9, 7, 59, 0), 30, none).Should().BeNull();
    }
}
