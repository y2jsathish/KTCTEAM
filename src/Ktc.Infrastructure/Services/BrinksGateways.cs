using System.Net.Http.Json;
using Ktc.Application.CashPlan;
using Microsoft.Extensions.Options;

namespace Ktc.Infrastructure.Services;

/// <summary>Config section "Brinks". Mode: Off (default, dispatch refused), Mock (demo reference) or Http.</summary>
public class BrinksOptions
{
    public const string Section = "Brinks";
    public string Mode { get; set; } = "Off";
    public string BaseUrl { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string SubmitPath { get; set; } = "api/orders";
    public string CancelPath { get; set; } = "api/orders/{ref}/cancel";
    public string CustomerCode { get; set; } = "";
}

/// <summary>Dispatch is off until the CIT interface is configured; the order stays Approved.</summary>
public class OffDispatchGateway : IDispatchGateway
{
    public Task<DispatchResult> SubmitAsync(CashPlanOrderDto o, IReadOnlyDictionary<string, string> loc, CancellationToken ct) => Task.FromResult(new DispatchResult(false, null, "CIT dispatch is not configured (Brinks:Mode is Off). Send the exported order to the CIT company and mark it dispatched when configured."));
    public Task<bool> CancelAsync(string reference, CancellationToken ct) => Task.FromResult(true);
}

public class MockDispatchGateway : IDispatchGateway
{
    public Task<DispatchResult> SubmitAsync(CashPlanOrderDto o, IReadOnlyDictionary<string, string> loc, CancellationToken ct) => Task.FromResult(new DispatchResult(true, "MOCK-" + o.Id, null));
    public Task<bool> CancelAsync(string reference, CancellationToken ct) => Task.FromResult(true);
}

/// <summary>UNVERIFIED: Brinks' real interface (REST, file drop or portal) is not known; this payload is a proposal to agree with Brinks.</summary>
public class BrinksHttpGateway : IDispatchGateway
{
    private readonly HttpClient _http; private readonly BrinksOptions _o;
    public BrinksHttpGateway(HttpClient http, IOptions<BrinksOptions> o) { _http = http; _o = o.Value; if (!string.IsNullOrEmpty(_o.ApiKey)) _http.DefaultRequestHeaders.Add("X-Api-Key", _o.ApiKey); }

    public async Task<DispatchResult> SubmitAsync(CashPlanOrderDto o, IReadOnlyDictionary<string, string> loc, CancellationToken ct)
    {
        var payload = new
        {
            customerCode = _o.CustomerCode, externalReference = o.Id, serviceDate = o.OrderDay, currency = "AED",
            stops = (o.Detail ?? new List<CashPlanOrderLineDto>()).Select(l => new { atmId = l.AtmId, name = l.AtmName, windowFrom = l.VisitFromUtc, windowTo = l.VisitToUtc, priority = l.Priority, load = l.Loads.Where(x => x.LoadNotes > 0).Select(x => new { denomination = x.Denomination, notes = x.LoadNotes }), totalAmount = l.TotalAmount })
        };
        try
        {
            var res = await _http.PostAsJsonAsync(_o.SubmitPath, payload, ct);
            if (!res.IsSuccessStatusCode) return new(false, null, $"CIT returned {(int)res.StatusCode}");
            var body = await res.Content.ReadFromJsonAsync<Dictionary<string, object>>(cancellationToken: ct);
            return new(true, body != null && body.TryGetValue("reference", out var r) ? r?.ToString() : "ORDER-" + o.Id, null);
        }
        catch (Exception e) { return new(false, null, e.Message); }
    }

    public async Task<bool> CancelAsync(string reference, CancellationToken ct) => (await _http.PostAsync(_o.CancelPath.Replace("{ref}", Uri.EscapeDataString(reference)), null, ct)).IsSuccessStatusCode;
}
