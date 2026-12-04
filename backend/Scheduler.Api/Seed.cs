using Scheduler.Api.Domain;
using Scheduler.Api.Drafts;

namespace Scheduler.Api;

public static class Seed
{
    /// <summary>One valid, published conference so the list is not empty on first run.</summary>
    public static async Task RunAsync(IServiceProvider services)
    {
        var user = services.GetRequiredService<ICurrentUser>();
        var conferences = services.GetRequiredService<IConferenceRepository>();

        var main = new Room("room_main", "Main Hall", 400);
        var studio = new Room("room_studio", "Studio B", 120);
        var workshop = new Room("room_workshop", "Workshop Room", 40);

        var platform = new Track("trk_platform", "Platform", "#2563eb");
        var frontend = new Track("trk_frontend", "Frontend", "#db2777");
        var ai = new Track("trk_ai", "AI", "#059669");

        var ada = new Speaker("spk_ada", "Ada Okafor", "Northwind");
        var ben = new Speaker("spk_ben", "Ben Castell", "Tailspin");
        var chloe = new Speaker("spk_chloe", "Chloe Varga", "Contoso");
        var dev = new Speaker("spk_dev", "Dev Raman", "Fabrikam");
        var eli = new Speaker("spk_eli", "Eli Sorensen", null);

        var schedule = new Schedule(
            "DevSummit 2027", "09:00", "17:30",
            [main, studio, workshop],
            [platform, frontend, ai],
            [ada, ben, chloe, dev, eli],
            [
                new("ses_keynote", "Opening keynote: the next ten years", SessionKind.Keynote, null, main.Id, "09:00", 60, 380, [ada.Id]),
                new("ses_platform1", "Zero-downtime migrations", SessionKind.Talk, platform.Id, main.Id, "10:15", 45, 250, [ben.Id]),
                new("ses_frontend1", "Forms that validate themselves", SessionKind.Talk, frontend.Id, studio.Id, "10:15", 45, 110, [chloe.Id]),
                new("ses_ai1", "Agents that edit your drafts", SessionKind.Talk, ai.Id, main.Id, "11:15", 45, 300, [dev.Id]),
                new("ses_lunch", "Lunch", SessionKind.Break, null, null, "12:00", 60, 0, []),
                new("ses_workshop", "Hands-on: build an MCP server", SessionKind.Workshop, ai.Id, workshop.Id, "13:00", 120, 36, [dev.Id, eli.Id]),
                new("ses_frontend2", "State you can subscribe to", SessionKind.Talk, frontend.Id, studio.Id, "13:00", 45, 90, [chloe.Id]),
                new("ses_platform2", "Observability on a budget", SessionKind.Talk, platform.Id, main.Id, "14:00", 45, 220, [ben.Id]),
            ]);

        await conferences.SaveAsync(new Conference("conf_devsummit", user.Id, 1, schedule, DateTimeOffset.UtcNow));
    }
}
