using System.Threading.Channels;

namespace Scheduler.Api.Drafts;

/// <summary>
/// In-process pub/sub behind the SSE endpoints. Also remembers which draft was most recently
/// opened in a browser, so the MCP server can answer "what is the user looking at?".
/// </summary>
public sealed class EventHub
{
    public const string CatalogTopic = "catalog";

    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<Channel<object>>> _topics = [];
    private readonly Dictionary<string, DateTimeOffset> _draftOpenedAt = [];

    public static string DraftTopic(string draftId) => $"draft:{draftId}";

    public Subscription Subscribe(string topic)
    {
        var channel = Channel.CreateUnbounded<object>();
        lock (_gate)
        {
            if (!_topics.TryGetValue(topic, out var channels)) _topics[topic] = channels = [];
            channels.Add(channel);
            if (topic.StartsWith("draft:")) _draftOpenedAt[topic] = DateTimeOffset.UtcNow;
        }
        return new Subscription(channel.Reader, () =>
        {
            lock (_gate)
            {
                if (!_topics.TryGetValue(topic, out var channels)) return;
                channels.Remove(channel);
                if (channels.Count == 0) _topics.Remove(topic);
            }
        });
    }

    public void Publish(string topic, object message)
    {
        lock (_gate)
        {
            if (!_topics.TryGetValue(topic, out var channels)) return;
            foreach (var channel in channels) channel.Writer.TryWrite(message);
        }
    }

    /// <summary>The draft with a live browser subscription that was opened most recently, if any.</summary>
    public string? ActiveDraftId()
    {
        lock (_gate)
        {
            return _draftOpenedAt
                .Where(entry => _topics.ContainsKey(entry.Key))
                .OrderByDescending(entry => entry.Value)
                .Select(entry => entry.Key["draft:".Length..])
                .FirstOrDefault();
        }
    }

    public sealed class Subscription(ChannelReader<object> reader, Action unsubscribe) : IDisposable
    {
        public ChannelReader<object> Reader { get; } = reader;
        public void Dispose() => unsubscribe();
    }
}
