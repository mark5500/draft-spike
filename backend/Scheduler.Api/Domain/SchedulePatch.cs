using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentValidation;
using Scheduler.Api.Validation;

namespace Scheduler.Api.Domain;

/// <summary>
/// Every change to a draft is one of these: a set of field-level changes keyed by entity id.
/// The browser and the MCP tools both send patches to DraftService, so there is one mutation path.
///
/// For each collection, the key is the entity's id and the value is:
/// - an object holding only the fields to change (anything left out is untouched);
/// - an object holding every field, under an id the draft does not have yet, to add an entity;
/// - null to remove the entity.
/// </summary>
public sealed record SchedulePatch
{
    /// <summary>Any of name, dayStart, dayEnd.</summary>
    public JsonObject? Event { get; init; }
    public Dictionary<string, JsonObject?>? Rooms { get; init; }
    public Dictionary<string, JsonObject?>? Tracks { get; init; }
    public Dictionary<string, JsonObject?>? Speakers { get; init; }
    public Dictionary<string, JsonObject?>? Sessions { get; init; }
}

/// <summary>The schedule's own fields, as one patchable thing.</summary>
public sealed record EventDetails(string Name, string DayStart, string DayEnd);

/// <summary>Result of applying a patch: the new schedule, which entity ids it touched, and a one-line summary.</summary>
public sealed record Patched(Schedule Schedule, IReadOnlyList<string> Touched, string Summary);

/// <summary>
/// The patch could not be applied, so nothing was saved. Keys are field paths in the patch's own
/// shape, e.g. "rooms.room_ab12.capacity" or "event.dayStart".
/// </summary>
public sealed class PatchRejectedException(IDictionary<string, string[]> errors) : Exception("The change was rejected.")
{
    public IDictionary<string, string[]> Errors { get; } = errors;
}

/// <summary>
/// Pure function from (schedule, patch) to a new schedule. It only rejects patches that cannot be
/// applied (wrong types, malformed values, references to things that do not exist); business rules
/// are checked afterwards by ScheduleValidator and never block a save.
/// </summary>
public static partial class SchedulePatcher
{
    public const string EventEntityId = "event";

    [GeneratedRegex("^[A-Za-z0-9_-]{1,40}$")]
    private static partial Regex IdPattern();

    private static readonly EventRules EventRules = new();
    private static readonly RoomRules RoomRules = new();
    private static readonly TrackRules TrackRules = new();
    private static readonly SpeakerRules SpeakerRules = new();
    private static readonly SessionRules SessionRules = new();

    /// <summary>Returns null when the patch changes nothing.</summary>
    public static Patched? Apply(Schedule s, SchedulePatch patch)
    {
        var run = new Run();

        var details = new EventDetails(s.Name, s.DayStart, s.DayEnd);
        if (patch.Event is not null)
        {
            details = run.Overlay(details, patch.Event, "event", EventRules, e => e, out var changed);
            if (changed.Count > 0) run.Note(EventEntityId, "Updated event details");
        }

        var rooms = run.Merge(s.Rooms, patch.Rooms, "rooms", "room", RoomRules,
            id => new Room(id, "", 0), r => r, r => r.Name);
        var tracks = run.Merge(s.Tracks, patch.Tracks, "tracks", "track", TrackRules,
            id => new Track(id, "", ""), t => t, t => t.Name);
        var speakers = run.Merge(s.Speakers, patch.Speakers, "speakers", "speaker", SpeakerRules,
            id => new Speaker(id, "", null), p => p with { Company = Blank(p.Company) }, p => p.Name);
        var sessions = run.Merge(s.Sessions, patch.Sessions, "sessions", "session", SessionRules,
            id => new Session(id, "", SessionKind.Talk, null, null, null, 0, 0, []),
            x => x with
            {
                TrackId = Blank(x.TrackId), RoomId = Blank(x.RoomId), Start = Blank(x.Start),
                SpeakerIds = x.SpeakerIds.Distinct().ToList(),
            },
            x => x.Title);

        // Sessions let go of anything this patch removed.
        sessions = sessions.Select(x =>
        {
            if (!run.Removed.Contains(x.RoomId ?? "") && !run.Removed.Contains(x.TrackId ?? "") && !x.SpeakerIds.Any(run.Removed.Contains))
                return x;
            run.Touched.Add(x.Id);
            return x with
            {
                RoomId = run.Removed.Contains(x.RoomId ?? "") ? null : x.RoomId,
                TrackId = run.Removed.Contains(x.TrackId ?? "") ? null : x.TrackId,
                SpeakerIds = x.SpeakerIds.Where(id => !run.Removed.Contains(id)).ToList(),
            };
        }).ToList();

        // Sessions this patch wrote must point at things that exist.
        foreach (var x in sessions.Where(x => run.Written.Contains(x.Id)))
        {
            if (x.RoomId is not null && rooms.All(r => r.Id != x.RoomId))
                run.Error($"sessions.{x.Id}.roomId", $"No room with id '{x.RoomId}' in this draft.");
            if (x.TrackId is not null && tracks.All(t => t.Id != x.TrackId))
                run.Error($"sessions.{x.Id}.trackId", $"No track with id '{x.TrackId}' in this draft.");
            foreach (var id in x.SpeakerIds.Where(id => speakers.All(p => p.Id != id)))
                run.Error($"sessions.{x.Id}.speakerIds", $"No speaker with id '{id}' in this draft.");
        }

        if (run.Errors.Count > 0)
            throw new PatchRejectedException(run.Errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));
        if (run.Summaries.Count == 0) return null;

        return new Patched(
            new Schedule(details.Name, details.DayStart, details.DayEnd, rooms, tracks, speakers, sessions),
            run.Touched.Distinct().ToList(),
            string.Join("; ", run.Summaries));
    }

    private static string? Blank(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static string Label(string name) => string.IsNullOrWhiteSpace(name) ? "(unnamed)" : $"“{name}”";

    private static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];

    /// <summary>What one Apply call accumulates.</summary>
    private sealed class Run
    {
        public Dictionary<string, List<string>> Errors { get; } = [];
        public List<string> Touched { get; } = [];
        public List<string> Summaries { get; } = [];
        public HashSet<string> Removed { get; } = [];
        public HashSet<string> Written { get; } = [];

        public void Error(string path, string message)
        {
            if (!Errors.TryGetValue(path, out var messages)) Errors[path] = messages = [];
            messages.Add(message);
        }

        public void Note(string entityId, string summary)
        {
            Touched.Add(entityId);
            Summaries.Add(summary);
        }

        public IReadOnlyList<T> Merge<T>(
            IReadOnlyList<T> list, Dictionary<string, JsonObject?>? patch, string group, string noun,
            IValidator<T> rules, Func<string, T> blank, Func<T, T> normalise, Func<T, string> name) where T : IEntity
        {
            if (patch is null) return list;
            var result = list.ToList();

            foreach (var (id, fields) in patch)
            {
                var index = result.FindIndex(x => x.Id == id);

                if (fields is null)
                {
                    if (index < 0) continue;
                    Note(id, $"Removed {noun} {Label(name(result[index]))}");
                    Removed.Add(id);
                    result.RemoveAt(index);
                    continue;
                }

                if (index < 0)
                {
                    // An unknown id adds an entity, but only when every field is given; a partial
                    // change to something that is not there is a mistake, not an add.
                    var required = JsonSerializer.SerializeToNode(blank(id), JsonConfig.Options)!.AsObject()
                        .Select(p => p.Key).Where(key => key != "id");
                    if (!IdPattern().IsMatch(id) || required.Any(key => !fields.ContainsKey(key)))
                    {
                        Error($"{group}.{id}", $"No {noun} with id '{id}' in this draft.");
                        continue;
                    }
                    var added = Overlay(blank(id), fields, $"{group}.{id}", rules, normalise, out _);
                    result.Add(added);
                    Written.Add(id);
                    Note(id, $"Added {noun} {Label(name(added))}");
                    continue;
                }

                var next = Overlay(result[index], fields, $"{group}.{id}", rules, normalise, out var changed);
                if (changed.Count == 0) continue;
                result[index] = next;
                Written.Add(id);
                Note(id, $"Updated {noun} {Label(name(next))} ({string.Join(", ", changed)})");
            }

            return result;
        }

        /// <summary>Lays the given fields over an entity, then checks the result is well-formed.</summary>
        public T Overlay<T>(T current, JsonObject fields, string path, IValidator<T> rules, Func<T, T> normalise, out List<string> changed)
        {
            changed = [];
            var before = JsonSerializer.SerializeToNode(current, JsonConfig.Options)!.AsObject();
            var merged = before.DeepClone().AsObject();

            foreach (var (field, value) in fields)
            {
                if (field == "id") continue;
                if (!merged.ContainsKey(field))
                {
                    Error($"{path}.{field}", "There is no such field.");
                    continue;
                }
                merged[field] = value?.DeepClone();
            }

            T next;
            try
            {
                next = normalise(merged.Deserialize<T>(JsonConfig.Options)!);
            }
            catch (JsonException e)
            {
                var field = e.Path is { Length: > 2 } p ? p[2..].Split('[')[0] : null;
                Error(field is null ? path : $"{path}.{field}", "That value is the wrong kind of thing for this field.");
                return current;
            }

            foreach (var failures in rules.Validate(next).Errors.GroupBy(f => f.PropertyName))
            {
                foreach (var failure in failures) Error($"{path}.{Camel(failures.Key)}", failure.ErrorMessage);
            }

            var after = JsonSerializer.SerializeToNode(next, JsonConfig.Options)!.AsObject();
            changed = after.Where(p => !JsonNode.DeepEquals(p.Value, before[p.Key])).Select(p => p.Key).ToList();
            return next;
        }
    }
}
