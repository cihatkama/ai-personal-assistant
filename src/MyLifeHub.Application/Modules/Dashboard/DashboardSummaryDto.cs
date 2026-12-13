namespace MyLifeHub.Application.Modules.Dashboard;

public sealed record DashboardSummaryDto(
    string UserFirstName,
    string UserFullName,
    DateTimeOffset CurrentDate,
    int WeeklyEventCount,
    int MonthlyRenewalCount,
    int UpcomingImportantDateCount,
    IReadOnlyList<AgendaItemDto> WeeklyAgenda,
    IReadOnlyList<ActionItemDto> PendingActions);

public sealed record AgendaItemDto(
    string TimeLabel,
    string Title,
    string CategoryLabel);

public sealed record ActionItemDto(
    string Title,
    string Subtitle,
    string TargetController,
    string IconType);
