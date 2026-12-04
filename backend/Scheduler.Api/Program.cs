using Scheduler.Api;
using Scheduler.Api.Api;
using Scheduler.Api.Drafts;
using Scheduler.Api.Mcp;
using Scheduler.Api.Validation;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options => JsonConfig.Configure(options.SerializerOptions));
builder.Services.AddOpenApi();

builder.Services.AddSingleton<ICurrentUser, HardCodedUser>();
builder.Services.AddSingleton<IDraftRepository, InMemoryDraftRepository>();
builder.Services.AddSingleton<IConferenceRepository, InMemoryConferenceRepository>();
builder.Services.AddSingleton<EventHub>();
builder.Services.AddSingleton<CommandValidator>();
builder.Services.AddSingleton<ScheduleValidator>();
builder.Services.AddSingleton<DraftService>();

// The MCP server lives in the same process, so its tools call the same DraftService as the HTTP API.
builder.Services.AddMcpServer()
    .WithHttpTransport()
    .WithTools<ScheduleTools>();

var app = builder.Build();

await Seed.RunAsync(app.Services);

app.MapOpenApi();
app.MapSchedulerApi();
app.MapMcp("/mcp");

app.Run();
