using MyLifeHub.Domain.Modules.Website;

namespace MyLifeHub.Web.Models;

public sealed class WebsiteStudioViewModel
{
    public required WebsiteStudioState State { get; init; }
    public bool AiConfigured { get; init; }
    public string? FeedbackMessage { get; init; }
    public bool IsFeedbackError { get; init; }

    public string EducationText { get; init; } = string.Empty;
    public string ExperiencesText { get; init; } = string.Empty;
    public string SkillsText { get; init; } = string.Empty;

    public PublishedSiteVersion? ActivePublishedVersion =>
        State.IsSitePublished && State.ActivePublishedVersionNumber is int v
            ? State.PublishedVersions.FirstOrDefault(x => x.VersionNumber == v)
            : null;

    public List<ShareableSourceRecord> PendingProposals =>
        State.ShareableRecords.Where(r => r.IsShareable && !r.IsAppliedToDraft).ToList();

    public static WebsiteStudioViewModel FromState(
        WebsiteStudioState state,
        bool aiConfigured,
        string? feedbackMessage,
        bool isFeedbackError)
    {
        var educationText = string.Join(
            Environment.NewLine,
            state.Draft.Education.Select(e =>
                string.Join(" | ", new[] { e.Institution, e.Degree, e.Period }.Where(s => !string.IsNullOrWhiteSpace(s)))));

        var experiencesText = string.Join(
            Environment.NewLine,
            state.Draft.Experiences.Select(e =>
                string.Join(" | ", new[] { e.Role, e.Organization, e.Period, e.Summary }.Where(s => !string.IsNullOrWhiteSpace(s)))));

        var skillsText = string.Join(", ", state.Draft.Skills);

        return new WebsiteStudioViewModel
        {
            State = state,
            AiConfigured = aiConfigured,
            FeedbackMessage = feedbackMessage,
            IsFeedbackError = isFeedbackError,
            EducationText = educationText,
            ExperiencesText = experiencesText,
            SkillsText = skillsText
        };
    }
}
