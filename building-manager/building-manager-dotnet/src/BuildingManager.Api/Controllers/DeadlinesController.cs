using System.ComponentModel.DataAnnotations;
using BuildingManager.Api.Authorization;
using BuildingManager.Orleans.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Orleans;

namespace BuildingManager.Api.Controllers;

/// <summary>
/// Legal deadlines (UC-012): statutory obligations and custom deadlines with
/// due dates, completion tracking and the scheduler's 7/3/1-day and overdue
/// reminders. Manager-facing — owners do not see compliance internals.
/// </summary>
[ApiController]
[Authorize(Policy = AuthPolicies.ManageOnly)]
[Authorize(Policy = AuthPolicies.BuildingAccess)]
[Route("api/buildings/{buildingId}/deadlines")]
public class DeadlinesController : ControllerBase
{
    private readonly IGrainFactory _grainFactory;

    public DeadlinesController(IGrainFactory grainFactory)
    {
        _grainFactory = grainFactory;
    }

    /// <summary>Open deadlines soonest due first, then completed ones.</summary>
    [HttpGet]
    public async Task<ActionResult<List<DeadlineInfo>>> GetDeadlines(string buildingId) =>
        Ok(await Grain(buildingId).GetDeadlinesAsync());

    [HttpPost]
    public async Task<ActionResult<DeadlineInfo>> AddDeadline(string buildingId, [FromBody] DeadlineRequest request)
    {
        var deadline = new DeadlineInfo
        {
            Id = Guid.NewGuid(),
            Title = request.Title,
            Description = request.Description,
            LegalBasis = request.LegalBasis,
            DueAtUtc = request.DueAtUtc,
            IsCustom = request.IsCustom,
            CreatedBy = Guid.TryParse(User.FindFirst("sub")?.Value, out var userId) ? userId : Guid.Empty,
            CreatedByName = User.FindFirst("name")?.Value,
            CreatedAt = DateTime.UtcNow
        };
        await Grain(buildingId).AddDeadlineAsync(deadline);
        return StatusCode(StatusCodes.Status201Created, deadline);
    }

    [HttpPost("{deadlineId:guid}/complete")]
    public async Task<IActionResult> CompleteDeadline(string buildingId, Guid deadlineId)
    {
        await Grain(buildingId).CompleteDeadlineAsync(deadlineId, DateTime.UtcNow);
        return Ok();
    }

    [HttpDelete("{deadlineId:guid}")]
    public async Task<IActionResult> RemoveDeadline(string buildingId, Guid deadlineId)
    {
        await Grain(buildingId).RemoveDeadlineAsync(deadlineId);
        return Ok();
    }

    private IBuildingGrain Grain(string buildingId) => _grainFactory.GetGrain<IBuildingGrain>(buildingId);
}

public record DeadlineRequest
{
    [Required, MaxLength(200)]
    public string Title { get; init; } = string.Empty;

    [MaxLength(2000)]
    public string? Description { get; init; }

    /// <summary>The law or article the deadline comes from, for statutory ones.</summary>
    [MaxLength(200)]
    public string? LegalBasis { get; init; }

    public DateTime DueAtUtc { get; init; }

    public bool IsCustom { get; init; }
}
