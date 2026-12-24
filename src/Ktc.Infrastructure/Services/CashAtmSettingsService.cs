using Ktc.Application.Abstractions;
using Ktc.Application.CashPlan;
using Ktc.Application.Models;
using Ktc.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Ktc.Infrastructure.Services;

/// <summary>ATM cash settings edited on screen. Stored in CashAtmProfiles; imported usage rates and note mix are left as they are.</summary>
public class CashAtmSettingsService : ICashAtmSettingsService
{
    private readonly IDashboardService _dash; private readonly IUnitOfWork _uow; private readonly IAuditService _audit;
    public CashAtmSettingsService(IDashboardService dash, IUnitOfWork uow, IAuditService audit) { _dash = dash; _uow = uow; _audit = audit; }

    public async Task<IReadOnlyList<CashAtmSettingsRow>> ListAsync(CancellationToken ct = default)
    {
        var atms = await _dash.GetAtmsAsync(new AtmFilter(), ct);
        var profiles = (await _uow.Repo<CashAtmProfile>().Query().AsNoTracking().ToListAsync(ct)).ToDictionary(p => p.AtmId);
        return atms.DistinctBy(a => a.Id).OrderBy(a => a.Name).Select(a =>
        {
            var p = profiles.GetValueOrDefault(a.Id);
            return new CashAtmSettingsRow(a.Id, a.Name, a.Client, p?.NeverOrder == true, p?.AlwaysAdd == true, p?.IsTg == true, p?.DeliverySlot,
                p?.Max100, p?.Max500, p?.Max1000, p?.Location, p?.Emirate, p?.ImportedBy, p?.ImportedUtc);
        }).ToList();
    }

    public async Task SaveAsync(string atmId, CashAtmSettingsInput input, string actor, CancellationToken ct = default)
    {
        static string? Text(string? v, int max) => string.IsNullOrWhiteSpace(v) ? null : v.Trim().Length <= max ? v.Trim() : throw new OrderRuleException($"'{v.Trim()[..20]}…' is longer than {max} characters.");
        if (input.NeverOrder && input.AlwaysAdd) throw new OrderRuleException("An ATM cannot be both 'never order' and 'always add'.");
        if (new[] { input.Max100, input.Max500, input.Max1000 }.Any(n => n is < 0 or > 100_000)) throw new OrderRuleException("A note limit must be from 0 to 100,000, or empty for the default.");
        var slot = Text(input.DeliverySlot, 100); var location = Text(input.Location, 200); var emirate = Text(input.Emirate, 100);
        var atm = (await _dash.GetAtmsAsync(new AtmFilter(), ct)).FirstOrDefault(a => a.Id == atmId) ?? throw new OrderRuleException("KTC has no ATM with this id.");

        var repo = _uow.Repo<CashAtmProfile>();
        var p = await repo.Query().FirstOrDefaultAsync(x => x.AtmId == atmId, ct);
        if (p == null) { p = new CashAtmProfile { AtmId = atmId }; await repo.AddAsync(p, ct); }
        else repo.Update(p);
        p.AtmName = atm.Name; p.NeverOrder = input.NeverOrder; p.AlwaysAdd = input.AlwaysAdd; p.IsTg = input.IsTg; p.DeliverySlot = slot;
        p.Max100 = input.Max100; p.Max500 = input.Max500; p.Max1000 = input.Max1000; p.Location = location; p.Emirate = emirate;
        p.ImportedBy = actor; p.ImportedUtc = DateTime.UtcNow;
        await _uow.SaveChangesAsync(ct);
        await _audit.LogAsync("CashForecast", "ATM cash settings saved", atm.Name,
            $"never={input.NeverOrder} always={input.AlwaysAdd} tg={input.IsTg} slot={slot} max100={input.Max100} max500={input.Max500} max1000={input.Max1000} location={location} emirate={emirate}", userOverride: actor);
    }
}
