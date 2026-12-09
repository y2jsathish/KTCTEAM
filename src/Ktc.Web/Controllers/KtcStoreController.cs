using Ktc.Infrastructure.KtcApi;
using Ktc.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ktc.Web.Controllers;

/// <summary>Admin view of the stored KTC answers: how many, how big, how old, which calls fail.</summary>
public class KtcStoreController : Controller
{
    private readonly KtcStore _store;
    public KtcStoreController(KtcStore store) { _store = store; }

    [HttpGet("/data/store/status"), Authorize(Policy = Policies.Admin)]
    public async Task<IActionResult> Status(CancellationToken ct) => Ok(await _store.StatusAsync(ct));
}
