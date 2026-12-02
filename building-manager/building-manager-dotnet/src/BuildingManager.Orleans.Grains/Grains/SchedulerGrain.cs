using System.Globalization;
using BuildingManager.Core.Enums;
using BuildingManager.Core.Rules;
using BuildingManager.Orleans.Interfaces;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;

namespace BuildingManager.Orleans.Grains;

public class SchedulerGrain : Grain, ISchedulerGrain, IRemindable
{
    private const string SweepReminder = "sweep";
    private static readonly TimeSpan FirstSweepDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SweepPeriod = TimeSpan.FromMinutes(5);

    private const int DeadlineSevenDays = 1;
    private const int DeadlineThreeDays = 2;
    private const int DeadlineOneDay = 3;
    private const int DeadlineOverdue = 4;
    private const int DeadlineDone = 5;

    private const int AssemblyTwoDays = 2;
    private const int AssemblyOneDay = 3;
    private const int AssemblyDayOf = 4;
    private const int AssemblyDone = 5;

    private const int Emergency12Hours = 1;
    private const int Emergency24Hours = 2;
    private const int Emergency40Hours = 3;
    private const int Emergency48Hours = 4;
    private const int EmergencyDone = 5;

    private const int KeyOverdueNow = 1;
    private const int KeyOverdue24Hours = 2;
    private const int KeyOverdue72Hours = 3;

    private readonly IPersistentState<SchedulerState> _state;
    private readonly ILogger<SchedulerGrain> _logger;
    private readonly INotificationEmailSender? _emailSender;

    public SchedulerGrain(
        [PersistentState("scheduler", "buildingStorage")] IPersistentState<SchedulerState> state,
        ILogger<SchedulerGrain> logger,
        INotificationEmailSender? emailSender = null)
    {
        _state = state;
        _logger = logger;
        _emailSender = emailSender;
    }

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await this.RegisterOrUpdateReminder(SweepReminder, FirstSweepDelay, SweepPeriod);
        await base.OnActivateAsync(cancellationToken);
    }

    public Task ReceiveReminder(string reminderName, TickStatus status) =>
        reminderName == SweepReminder ? RunSweepAsync() : Task.CompletedTask;

    public Task EnsureScheduledAsync() => Task.CompletedTask;

    public async Task RunSweepAsync()
    {
        var now = DateTime.UtcNow;
        var buildings = await GrainFactory.GetGrain<IBuildingRegistryGrain>("global").GetAllAsync();
        var dirty = false;
        var seenManagers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var building in buildings)
        {
            try
            {
                await PublishDueAnnouncementsAsync(building.Id);
                dirty |= await SendAssemblyRemindersAsync(building.Id, now);
                dirty |= await SendEmergencyEscalationsAsync(building.Id, now);
                dirty |= await SendOverdueKeyRemindersAsync(building.Id, now);
                dirty |= await SendDeadlineRemindersAsync(building.Id, now);
                dirty |= await SendMonthlyPaymentRemindersAsync(building.Id, now);
                foreach (var mgr in await ManagerMembersAsync(building.Id))
                {
                    seenManagers.Add(mgr.Trim().ToLowerInvariant());
                }
            }
            catch (KeyNotFoundException)
            {
                _logger.LogDebug("Skipping uninitialized building {BuildingId} during sweep", building.Id);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Sweep failed for building {BuildingId}", building.Id);
            }
        }

        foreach (var email in seenManagers)
        {
            try
            {
                dirty |= await SendCredentialExpiryRemindersAsync(email, now);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Credential check failed for {Email}", email);
            }
        }

        dirty |= PruneFinished();
        if (dirty || _state.State.LastDailyPassUtc?.Date != now.Date)
        {
            _state.State.LastDailyPassUtc = now;
            await _state.WriteStateAsync();
        }
    }

    private async Task PublishDueAnnouncementsAsync(string buildingId)
    {
        var published = await GrainFactory.GetGrain<IBuildingGrain>(buildingId).PublishDueAnnouncementsAsync();
        if (published.Count == 0)
            return;

        var members = await MembersAsync(buildingId);
        foreach (var announcement in published)
        {
            foreach (var email in members)
            {
                await AddNotificationAsync(email, buildingId, NotificationType.Announcement,
                    $"Announcement: {announcement.Title}", Preview(announcement.Content), "/announcements");
            }
        }
    }

    private async Task<bool> SendAssemblyRemindersAsync(string buildingId, DateTime now)
    {
        var dirty = false;
        var assemblyIds = await GrainFactory.GetGrain<IAssemblyRegistryGrain>(buildingId).GetAssemblyIdsAsync();
        List<string>? members = null;

        foreach (var assemblyId in assemblyIds)
        {
            AssemblyDetails assembly;
            try
            {
                assembly = await GrainFactory.GetGrain<IAssemblyGrain>($"{buildingId}|{assemblyId}").GetAsync();
            }
            catch (KeyNotFoundException)
            {
                continue;
            }

            var key = $"{buildingId}|{assemblyId}";
            if (assembly.Status is AssemblyStatus.Completed or AssemblyStatus.Cancelled)
            {
                if (_state.State.AssemblyReminderStage.Remove(key))
                    dirty = true;
                continue;
            }

            if (assembly.Status != AssemblyStatus.NoticeSent)
                continue;

            var target = AssemblyReminderStage(assembly.Date - now);
            var sent = _state.State.AssemblyReminderStage.GetValueOrDefault(key);
            if (target <= sent)
                continue;

            if (target is AssemblyTwoDays or AssemblyOneDay or AssemblyDayOf)
            {
                members ??= await MembersAsync(buildingId);
                var title = target == AssemblyDayOf
                    ? "Owners' assembly starting soon"
                    : "Reminder: owners' assembly";
                var link = $"/buildings/{Uri.EscapeDataString(buildingId)}/assemblies/{assemblyId}";
                foreach (var email in members)
                {
                    await AddNotificationAsync(email, buildingId, NotificationType.Assembly,
                        title,
                        $"{assembly.Date.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)} (UTC) at {assembly.Location}",
                        link);
                }
            }

            _state.State.AssemblyReminderStage[key] = target;
            dirty = true;
        }

        return dirty;
    }

    private async Task<bool> SendEmergencyEscalationsAsync(string buildingId, DateTime now)
    {
        var dirty = false;
        var building = GrainFactory.GetGrain<IBuildingGrain>(buildingId);
        var stages = _state.State.EmergencyStage;
        var workOrders = await building.GetWorkOrdersAsync();
        List<string>? managers = null;

        foreach (var w in workOrders)
        {
            if (!w.IsEmergency)
                continue;

            var key = $"{buildingId}|{w.Id}";
            if (w.Status is WorkOrderStatus.Completed or WorkOrderStatus.Cancelled)
            {
                if (stages.Remove(key))
                    dirty = true;
                continue;
            }

            var target = EmergencyEscalationStage(w.CreatedAt, w.EmergencyDeadline, now);
            if (target == 0 || target <= stages.GetValueOrDefault(key))
                continue;

            managers ??= await ManagerMembersAsync(buildingId);
            var (title, body) = EmergencyMessage(w, target);
            foreach (var email in managers)
            {
                await AddNotificationAsync(email, buildingId, NotificationType.WorkOrder, title, body, "/workorders");
            }

            stages[key] = target;
            dirty = true;
        }

        return dirty;
    }

    private async Task<bool> SendOverdueKeyRemindersAsync(string buildingId, DateTime now)
    {
        var dirty = false;
        var building = GrainFactory.GetGrain<IBuildingGrain>(buildingId);
        var stages = _state.State.OverdueKeyStage;
        var overdueKeys = (await building.GetOverdueKeysAsync()).ToList();

        var activeKeys = new HashSet<string>(StringComparer.Ordinal);
        var newlyOverdue = new List<(KeyInfo Key, string StateKey, int Target)>();

        foreach (var key in overdueKeys)
        {
            if (key.CurrentCheckout is not { } checkout)
                continue;

            var stateKey = $"{buildingId}|{key.Id}|{checkout.CheckedOutAt.Ticks}";
            activeKeys.Add(stateKey);

            var target = OverdueKeyReminderStage(now - checkout.ExpectedReturn);
            if (target > stages.GetValueOrDefault(stateKey))
            {
                newlyOverdue.Add((key, stateKey, target));
            }
        }

        var prefix = $"{buildingId}|";
        foreach (var stale in stages.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal) && !activeKeys.Contains(k)).ToList())
        {
            stages.Remove(stale);
            dirty = true;
        }

        if (newlyOverdue.Count == 0)
            return dirty;

        var managers = await ManagerMembersAsync(buildingId);
        var summary = string.Join("\n", newlyOverdue.Take(5).Select(item =>
            $"Key {item.Key.Identifier}{(string.IsNullOrEmpty(item.Key.UnitNumber) ? "" : $" (unit {item.Key.UnitNumber})")} to " +
            $"{item.Key.CurrentCheckout?.RecipientName}, was due {item.Key.CurrentCheckout?.ExpectedReturn.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}"));
        var title = newlyOverdue.Count == 1
            ? "1 key is overdue for return"
            : $"{newlyOverdue.Count} keys are overdue for return";

        foreach (var email in managers)
        {
            await AddNotificationAsync(email, buildingId, NotificationType.WorkOrder, title, summary, "/keys");
        }

        foreach (var (_, stateKey, target) in newlyOverdue)
        {
            stages[stateKey] = target;
        }

        return true;
    }

    private async Task<bool> SendDeadlineRemindersAsync(string buildingId, DateTime now)
    {
        var dirty = false;
        var building = GrainFactory.GetGrain<IBuildingGrain>(buildingId);
        var stages = _state.State.DeadlineReminderStage;
        List<string>? managers = null;

        foreach (var deadline in await building.GetDeadlinesAsync())
        {
            var key = $"{buildingId}|{deadline.Id}";
            if (deadline.CompletedAtUtc is not null)
            {
                if (stages.Remove(key))
                    dirty = true;
                continue;
            }

            var target = DeadlineStage(deadline.DueAtUtc, now);
            if (target is 0 or DeadlineDone || target <= stages.GetValueOrDefault(key))
                continue;

            var daysLeft = (deadline.DueAtUtc.Date - now.Date).Days;
            var when = target == DeadlineOverdue
                ? $"OVERDUE (was due {deadline.DueAtUtc.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)})"
                : daysLeft <= 0
                    ? $"due today ({deadline.DueAtUtc.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)})"
                    : daysLeft == 1
                        ? $"due tomorrow ({deadline.DueAtUtc.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)})"
                        : $"due {deadline.DueAtUtc.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)} ({daysLeft} days left)";

            managers ??= await ManagerMembersAsync(buildingId);
            foreach (var email in managers)
            {
                await AddNotificationAsync(email, buildingId, NotificationType.System,
                    $"Deadline {when}: {deadline.Title}",
                    deadline.LegalBasis, "/deadlines");
            }

            stages[key] = target;
            dirty = true;
        }

        return dirty;
    }

    private async Task<bool> SendMonthlyPaymentRemindersAsync(string buildingId, DateTime now)
    {
        if (now.Day < 16)
            return false;

        var monthKey = now.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        if (_state.State.LastPaymentReminderMonth.TryGetValue(buildingId, out var sentMonth) && sentMonth == monthKey)
            return false;

        var building = GrainFactory.GetGrain<IBuildingGrain>(buildingId);
        var status = await building.GetPaymentStatusAsync(now.Year, now.Month);
        if (status.FeeName is null)
            return false;

        var unpaidUnits = status.Units
            .Where(u => u.Expected > 0 && u.Paid < u.Expected
                        && u.Standing is PaymentStanding.OneMonthBehind or PaymentStanding.TwoOrMoreMonthsBehind)
            .ToList();

        if (unpaidUnits.Count > 0)
        {
            var residents = (await building.GetResidentsAsync()).ToList();
            foreach (var unit in unpaidUnits)
            {
                var remaining = unit.Expected - unit.Paid;
                var ownerEmails = residents
                    .Where(r => r.Role is ResidentRole.Owner or ResidentRole.CoOwner
                                && string.Equals(r.UnitNumber, unit.UnitNumber, StringComparison.OrdinalIgnoreCase)
                                && !string.IsNullOrWhiteSpace(r.Email))
                    .Select(r => r.Email!.Trim().ToLowerInvariant())
                    .Distinct();

                foreach (var email in ownerEmails)
                {
                    await AddNotificationAsync(email, buildingId, NotificationType.Payment,
                        $"Fee reminder for unit {unit.UnitNumber} ({monthKey})",
                        $"Remaining balance: {remaining.ToString("N2", CultureInfo.InvariantCulture)} RSD (paid {unit.Paid.ToString("N2", CultureInfo.InvariantCulture)} of {unit.Expected.ToString("N2", CultureInfo.InvariantCulture)} RSD).",
                        "/finance");
                }
            }
        }

        _state.State.LastPaymentReminderMonth[buildingId] = monthKey;
        return true;
    }

    private async Task<bool> SendCredentialExpiryRemindersAsync(string email, DateTime now)
    {
        ManagerCredentialsInfo creds;
        try
        {
            creds = await GrainFactory.GetGrain<IUserGrain>(email).GetManagerCredentialsAsync();
        }
        catch (KeyNotFoundException)
        {
            return false;
        }

        var dirty = false;
        dirty |= await CheckCredentialExpiryAsync(email, "license", "Professional manager license", creds.LicenseExpiresAtUtc, now);
        dirty |= await CheckCredentialExpiryAsync(email, "insurance", "Professional liability insurance", creds.InsuranceValidToUtc, now);
        return dirty;
    }

    private async Task<bool> CheckCredentialExpiryAsync(string email, string kind, string label, DateTime? expiresAtUtc, DateTime now)
    {
        var key = $"{email}|{kind}";
        var target = ManagerComplianceRules.ExpiryStage(expiresAtUtc, now);
        if (target == 0)
        {
            return _state.State.CredentialReminderStage.Remove(key);
        }

        if (target <= _state.State.CredentialReminderStage.GetValueOrDefault(key))
            return false;

        var title = target == ManagerComplianceRules.StageExpired
            ? $"{label} has expired"
            : $"{label} expires on {expiresAtUtc!.Value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}";
        var body = target == ManagerComplianceRules.StageExpired
            ? "Renew and update your professional credentials to stay compliant."
            : $"{Math.Max(0, (expiresAtUtc!.Value.Date - now.Date).Days)} day(s) remaining until expiration.";

        await AddNotificationAsync(email, string.Empty, NotificationType.System, title, body, "/account/credentials");
        _state.State.CredentialReminderStage[key] = target;
        return true;
    }

    private bool PruneFinished()
    {
        var dirty = false;
        dirty |= PruneAbove(_state.State.AssemblyReminderStage, AssemblyDone);
        dirty |= PruneAbove(_state.State.DeadlineReminderStage, DeadlineDone);
        dirty |= PruneAbove(_state.State.EmergencyStage, EmergencyDone);
        return dirty;
    }

    private static bool PruneAbove(Dictionary<string, int> dict, int doneStage)
    {
        if (dict.Count <= 1_000)
            return false;

        var finished = dict.Where(kv => kv.Value >= doneStage).Select(kv => kv.Key).ToList();
        foreach (var key in finished)
            dict.Remove(key);
        return finished.Count > 0;
    }

    public static int AssemblyReminderStage(TimeSpan untilMeeting) =>
        untilMeeting <= TimeSpan.Zero ? AssemblyDone
        : untilMeeting <= TimeSpan.FromHours(2) ? AssemblyDayOf
        : untilMeeting <= TimeSpan.FromDays(1) ? AssemblyOneDay
        : untilMeeting <= TimeSpan.FromDays(2) ? AssemblyTwoDays
        : 0;

    public static int DeadlineStage(DateTime dueAtUtc, DateTime now) =>
        dueAtUtc <= now ? DeadlineOverdue
        : dueAtUtc - now <= TimeSpan.FromDays(1) ? DeadlineOneDay
        : dueAtUtc - now <= TimeSpan.FromDays(3) ? DeadlineThreeDays
        : dueAtUtc - now <= TimeSpan.FromDays(7) ? DeadlineSevenDays
        : 0;

    public static int EmergencyEscalationStage(DateTime createdAtUtc, DateTime? emergencyDeadlineUtc, DateTime now)
    {
        var deadline = emergencyDeadlineUtc ?? createdAtUtc.AddHours(48);
        if (now >= deadline)
            return Emergency48Hours;

        var elapsed = now - createdAtUtc;
        if (deadline - now <= TimeSpan.FromHours(8) || elapsed >= TimeSpan.FromHours(40))
            return Emergency40Hours;
        if (elapsed >= TimeSpan.FromHours(24))
            return Emergency24Hours;
        if (elapsed >= TimeSpan.FromHours(12))
            return Emergency12Hours;
        return 0;
    }

    public static int OverdueKeyReminderStage(TimeSpan overdueBy) =>
        overdueBy >= TimeSpan.FromHours(72) ? KeyOverdue72Hours
        : overdueBy >= TimeSpan.FromHours(24) ? KeyOverdue24Hours
        : overdueBy > TimeSpan.Zero ? KeyOverdueNow
        : 0;

    private static (string Title, string Body) EmergencyMessage(WorkOrderInfo w, int stage)
    {
        var body = $"{w.ReferenceNumber}: {w.Title} (opened {w.CreatedAt.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)} UTC)";
        return stage switch
        {
            Emergency12Hours => ("Emergency work order open 12 hours", body),
            Emergency24Hours => ("Emergency work order open 24 hours", body),
            Emergency40Hours => ("Emergency work order: under 8 hours to 48-hour deadline", body),
            _ => ("Emergency past the 48-hour deadline", body)
        };
    }

    private async Task<List<string>> MembersAsync(string buildingId) =>
        await GrainFactory.GetGrain<IBuildingAccessGrain>(buildingId).GetMemberEmailsAsync();

    private async Task<List<string>> ManagerMembersAsync(string buildingId)
    {
        var managers = new List<string>();
        foreach (var email in await MembersAsync(buildingId))
        {
            try
            {
                var role = await GrainFactory.GetGrain<IUserGrain>(email.Trim().ToLowerInvariant())
                    .GetBuildingRoleAsync(buildingId);
                if (role is BuildingRole.Manager or BuildingRole.SubstituteManager)
                    managers.Add(email);
            }
            catch (KeyNotFoundException)
            {

            }
        }
        return managers;
    }

    private async Task AddNotificationAsync(string email, string buildingId, NotificationType type,
        string title, string? body, string link)
    {
        var normalized = email.Trim().ToLowerInvariant();
        if (normalized.Length == 0)
            return;

        var info = new NotificationInfo
        {
            Id = Guid.NewGuid(),
            Type = type,
            BuildingId = buildingId,
            Title = title,
            Body = body,
            Link = link,
            CreatedAt = DateTime.UtcNow
        };
        await GrainFactory.GetGrain<INotificationGrain>(normalized).AddAsync(info);
        if (_emailSender is not null)
        {
            await _emailSender.SendNotificationAsync(normalized, info);
        }
    }

    private static string? Preview(string content)
    {
        var trimmed = content.Trim();
        return trimmed.Length <= 150 ? trimmed : trimmed[..147] + "…";
    }
}

[GenerateSerializer]
public class SchedulerState
{
    [Id(0)] public DateTime? LastDailyPassUtc { get; set; }

    [Id(1)] public Dictionary<string, int> AssemblyReminderStage { get; set; } = new();

    [Id(2)] public Dictionary<string, int> DeadlineReminderStage { get; set; } = new();

    [Id(3)] public Dictionary<string, int> EmergencyStage { get; set; } = new();

    [Id(4)] public Dictionary<string, int> OverdueKeyStage { get; set; } = new();

    [Id(5)] public Dictionary<string, string> LastPaymentReminderMonth { get; set; } = new();

    [Id(6)] public Dictionary<string, int> CredentialReminderStage { get; set; } = new();
}
