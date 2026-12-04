using Scheduler.Api.Domain;

namespace Scheduler.Api.Drafts;

public enum ChangeOrigin { User, Agent }

/// <summary>Who made the latest change and what it touched; drives attribution in the UI.</summary>
public sealed record ChangeInfo(
    ChangeOrigin Origin,
    string? ClientId,
    string Summary,
    IReadOnlyList<string> EntityIds,
    DateTimeOffset At);

/// <summary>
/// A business-rule violation, keyed by stable entity id rather than list index.
/// EntityType is event | room | track | speaker | session. EntityId is null for the event itself;
/// Field is null when the problem is about the entity as a whole.
/// </summary>
public sealed record Problem(string EntityType, string? EntityId, string? Field, string Code, string Message);

public sealed record Draft(
    string Id,
    string OwnerId,
    string? ConferenceId,
    int Revision,
    Schedule Schedule,
    IReadOnlyList<Problem> Problems,
    ChangeInfo? LastChange,
    DateTimeOffset UpdatedAt);

/// <summary>A published schedule.</summary>
public sealed record Conference(string Id, string OwnerId, int Version, Schedule Schedule, DateTimeOffset PublishedAt);

public sealed record ConferenceSummary(
    string Id,
    string Name,
    int Version,
    int RoomCount,
    int SessionCount,
    DateTimeOffset PublishedAt,
    string? DraftId);

public sealed record DraftSummary(
    string Id,
    string? ConferenceId,
    string Name,
    int Revision,
    int ProblemCount,
    DateTimeOffset UpdatedAt);

/// <summary>Pushed over SSE on a draft's stream. Kind is snapshot | published | discarded.</summary>
public sealed record DraftEvent(string Kind, Draft? Draft, string? ConferenceId);

/// <summary>Pushed over SSE when the lists of conferences or drafts change.</summary>
public sealed record CatalogEvent(string Reason);

public interface ICurrentUser
{
    string Id { get; }
}

/// <summary>Spike: everyone is the same user, including the MCP client.</summary>
public sealed class HardCodedUser : ICurrentUser
{
    public string Id => "user-1";
}
