using System.Collections.Concurrent;

namespace Scheduler.Api.Drafts;

public interface IDraftRepository
{
    Task<Draft?> GetAsync(string id);
    Task<IReadOnlyList<Draft>> ListByOwnerAsync(string ownerId);
    Task SaveAsync(Draft draft);
    Task DeleteAsync(string id);
}

public interface IConferenceRepository
{
    Task<Conference?> GetAsync(string id);
    Task<IReadOnlyList<Conference>> ListByOwnerAsync(string ownerId);
    Task SaveAsync(Conference conference);
}

// Drafts and conferences are immutable records, so handing out the stored instance is safe.

public sealed class InMemoryDraftRepository : IDraftRepository
{
    private readonly ConcurrentDictionary<string, Draft> _drafts = new();

    public Task<Draft?> GetAsync(string id) => Task.FromResult(_drafts.GetValueOrDefault(id));

    public Task<IReadOnlyList<Draft>> ListByOwnerAsync(string ownerId) =>
        Task.FromResult<IReadOnlyList<Draft>>(
            _drafts.Values.Where(d => d.OwnerId == ownerId).OrderByDescending(d => d.UpdatedAt).ToList());

    public Task SaveAsync(Draft draft)
    {
        _drafts[draft.Id] = draft;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string id)
    {
        _drafts.TryRemove(id, out _);
        return Task.CompletedTask;
    }
}

public sealed class InMemoryConferenceRepository : IConferenceRepository
{
    private readonly ConcurrentDictionary<string, Conference> _conferences = new();

    public Task<Conference?> GetAsync(string id) => Task.FromResult(_conferences.GetValueOrDefault(id));

    public Task<IReadOnlyList<Conference>> ListByOwnerAsync(string ownerId) =>
        Task.FromResult<IReadOnlyList<Conference>>(
            _conferences.Values.Where(c => c.OwnerId == ownerId).OrderBy(c => c.Schedule.Name).ToList());

    public Task SaveAsync(Conference conference)
    {
        _conferences[conference.Id] = conference;
        return Task.CompletedTask;
    }
}
