using BuildingManager.Orleans.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Orleans;

namespace BuildingManager.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/notifications")]
public class NotificationsController : ControllerBase
{
    private readonly IGrainFactory _grainFactory;

    public NotificationsController(IGrainFactory grainFactory)
    {
        _grainFactory = grainFactory;
    }

    [HttpGet]
    public async Task<ActionResult<List<NotificationInfo>>> GetRecent([FromQuery] int limit = 30) =>
        Email() is { } email
            ? Ok(await Grain(email).GetRecentAsync(Math.Clamp(limit, 1, 100)))
            : Unauthorized();

    [HttpGet("unread-count")]
    public async Task<ActionResult<int>> GetUnreadCount() =>
        Email() is { } email
            ? Ok(await Grain(email).GetUnreadCountAsync())
            : Unauthorized();

    [HttpPut("{notificationId:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid notificationId)
    {
        if (Email() is not { } email)
            return Unauthorized();

        await Grain(email).MarkReadAsync(notificationId);
        return Ok();
    }

    [HttpPut("read-all")]
    public async Task<IActionResult> MarkAllRead()
    {
        if (Email() is not { } email)
            return Unauthorized();

        await Grain(email).MarkAllReadAsync();
        return Ok();
    }

    [HttpGet("preferences")]
    public async Task<ActionResult<NotificationPreferences>> GetPreferences() =>
        Email() is { } email
            ? Ok(await Grain(email).GetPreferencesAsync())
            : Unauthorized();

    [HttpPut("preferences")]
    public async Task<ActionResult<NotificationPreferences>> SetPreferences([FromBody] NotificationPreferences preferences) =>
        Email() is { } email
            ? Ok(await Grain(email).SetPreferencesAsync(preferences))
            : Unauthorized();

    private string? Email() => User.FindFirst("email")?.Value?.Trim().ToLowerInvariant();

    private INotificationGrain Grain(string email) => _grainFactory.GetGrain<INotificationGrain>(email);
}
