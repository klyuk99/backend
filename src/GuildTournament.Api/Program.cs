using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using GuildTournament.Api;
using GuildTournament.Core.Match;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.OpenApi.Models;
using Microsoft.Extensions.Options;
using Swashbuckle.AspNetCore.SwaggerGen;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(Random.Shared);
builder.Services.AddSingleton<GameDatabase>();
builder.Services.AddSingleton<Rooms>();
builder.Services.AddHostedService<RoomWorker>();
builder.Services.AddAuthentication(RoomAuthentication.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, RoomAuthentication>(RoomAuthentication.SchemeName, _ => { });
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("lobby", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 60,
            Window = TimeSpan.FromMinutes(1)
        }));
});
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
builder.Services.AddSignalR().AddJsonProtocol(options =>
    options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Guild Tournament API",
        Version = "v1",
        Description = "Room lifecycle, player-specific state, actions and results. SignalR: /hubs/rooms."
    });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        Description = "Room accessToken returned by CreateRoom or JoinRoom."
    });
    options.OperationFilter<RoomSecurityOperationFilter>();
});

builder.Services.AddSingleton<ISerializerDataContractResolver>(services =>
    new JsonSerializerDataContractResolver(services
        .GetRequiredService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>().Value.SerializerOptions));

var app = builder.Build();
app.Services.GetRequiredService<GameDatabase>().Initialize();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/rooms"))
        context.Response.Headers.CacheControl = "no-store";
    await next();
});
app.UseSwagger();
app.UseSwaggerUI();
app.UseWebSockets();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

var rooms = app.MapGroup("/api/rooms").WithTags("Rooms");
rooms.MapPost("", (CreateRoomRequest request, Rooms store) =>
{
    if (request.Mode is not { } mode || !Enum.IsDefined(mode) ||
        request.Champion is not { } champion || !Enum.IsDefined(champion) ||
        !ApiErrors.ValidName(request.Name, out var name))
        return ApiErrors.BadRequest("invalid_room_options");
    if (!Rooms.ValidTeam(mode, request.TeamId)) return ApiErrors.BadRequest("invalid_team");

    var access = store.Create(mode, name, champion, request.TeamId);
    return (IResult)TypedResults.Created($"/api/rooms/{access.State.RoomId}", access);
})
    .RequireRateLimiting("lobby").WithName("CreateRoom").WithSummary("Create a lobby and claim the host seat")
    .Produces<RoomAccess>(201).ProducesProblem(400).Produces(429);

rooms.MapPost("/{roomId:guid}/join", (Guid roomId, JoinRoomRequest request, Rooms store) =>
{
    if (request.Champion is not { } champion || !Enum.IsDefined(champion) ||
        !ApiErrors.ValidName(request.Name, out var name))
        return Task.FromResult(ApiErrors.BadRequest("invalid_player_options"));

    return store.Join(roomId, name, champion, request.TeamId);
})
    .RequireRateLimiting("lobby").WithName("JoinRoom").WithSummary("Join a Team lobby using its room ID")
    .Produces<RoomAccess>().ProducesProblem(400).Produces(404).ProducesProblem(409).Produces(429);

var memberRooms = rooms.MapGroup("/{roomId:guid}").RequireAuthorization().AddEndpointFilter(async (context, next) =>
{
    var http = context.HttpContext;
    if (!Guid.TryParse(http.Request.RouteValues["roomId"] as string, out var roomId) ||
        RoomAuthentication.MemberFor(http.User, roomId) is null)
        return TypedResults.Forbid();

    return await next(context);
});

memberRooms.MapGet("", (Guid roomId, HttpContext http, Rooms store) => store.State(roomId, Member(http, roomId)))
    .WithName("GetRoom").WithSummary("Read the authenticated player's current state")
    .Produces<RoomState>().Produces(404);

memberRooms.MapPost("/start", (Guid roomId, HttpContext http, Rooms store) => store.Start(roomId, Member(http, roomId)))
    .WithName("StartRoom").WithSummary("Start a full room as its host")
    .Produces<RoomState>().Produces(404).ProducesProblem(409);

memberRooms.MapGet("/board", (Guid roomId, Rooms store) => store.Board(roomId))
    .WithName("GetBoard").WithSummary("Read the board graph after the match starts")
    .Produces<IReadOnlyList<CellView>>().Produces(404).ProducesProblem(409);

memberRooms.MapPost("/commands", (Guid roomId, CommandRequest request, HttpContext http, Rooms store) =>
{
    if (request.Revision is not >= 0 || request.Kind is not { } kind || !Enum.IsDefined(kind) ||
        kind == ActionKind.ExpireQuiz)
        return Task.FromResult(ApiErrors.BadRequest("invalid_command"));

    return store.Submit(roomId, Member(http, roomId), request.Revision.Value, new MatchAction(kind, request.Value));
})
    .WithName("SubmitCommand").WithSummary("Submit an action using the current match revision")
    .WithDescription("Rejected gameplay actions return 409 with error and current player state. An unstarted match returns a problem response. ExpireQuiz is server-only.")
    .Produces<CommandResponse>().ProducesProblem(400).Produces(404).Produces<CommandResponse>(409);

memberRooms.MapGet("/result", (Guid roomId, GameDatabase database) =>
    database.FindResult(roomId) is { } result ? (IResult)TypedResults.Ok(result) : TypedResults.NotFound())
    .WithName("GetMatchResult").WithSummary("Read the saved result of a completed match")
    .Produces<MatchResult>().Produces(404);

app.MapHub<RoomHub>(RoomAuthentication.HubPath);
app.Run();

static Guid Member(HttpContext context, Guid roomId) => RoomAuthentication.MemberFor(context.User, roomId)!.Value;

public partial class Program;
