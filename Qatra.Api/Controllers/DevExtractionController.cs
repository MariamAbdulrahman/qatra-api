using Microsoft.AspNetCore.Mvc;
using Qatra.Api.Interfaces;

namespace Qatra.Api.Controllers;

public record ExtractRequest(string Text);

[ApiController]
[Route("api/dev/extract")]
public class DevExtractionController : ControllerBase
{
    private readonly IAiExtractionService _svc;
    private readonly IWebHostEnvironment _env;

    public DevExtractionController(IAiExtractionService svc, IWebHostEnvironment env)
    {
        _svc = svc;
        _env = env;
    }

    [HttpPost]
    public async Task<IActionResult> Post([FromBody] ExtractRequest request, CancellationToken ct)
    {
        if (!_env.IsDevelopment())
            return NotFound();

        return Ok(await _svc.ExtractAsync(request.Text, ct));
    }
}