using System.Collections.Concurrent;
using GuildTournament.Core.Enums;
using GuildTournament.Core.Match;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;

namespace GuildTournament.Api;

internal sealed class Rooms(GameDatabase database, IHubContext<RoomHub, IRoomClient> hub,
    TimeProvider clock, Random random, IConfiguration configuration, ILogger<Rooms> logger)
{
    private readonly ConcurrentDictionary<Guid, Room> _rooms = new();
    private readonly TimeSpan _botDelay = TimeSpan.FromMilliseconds(
        Math.Clamp(configuration.GetValue("Game:BotDelayMs", 450), 0, 10_000));

    public RoomAccess Create(GameMode mode, string name, ChampionType champion, int? teamId)
    {
        var host = new RoomPlayer(Guid.NewGuid(), name, champion, teamId, false);
        var room = new Room(Guid.NewGuid(), mode, host.MemberId);
        var token = RoomAuthentication.CreateToken();
        room.Players.Add(host);
        if (mode == GameMode.Solo)
        {
            room.Players.AddRange(Enum.GetValues<ChampionType>().Where(value => value != champion)
                .Select(value => new RoomPlayer(Guid.NewGuid(), value.ToString(), value, null, true)));
        }

        database.AddPlayers(room.Id, room.Players.Select(player =>
            (player, player.IsBot ? null : RoomAuthentication.Hash(token))));
        var access = new RoomAccess(host.MemberId, token, room.State(host.MemberId));
        _rooms[room.Id] = room;
        return access;
    }

    public bool Exists(Guid roomId) => _rooms.ContainsKey(roomId);

    public Task<IResult> Join(Guid roomId, string name, ChampionType champion, int? teamId) =>
        WithRoom(roomId, async room =>
        {
            if (!ValidTeam(room.Mode, teamId)) return ApiErrors.BadRequest("invalid_team");
            if (room.Match is not null || room.Players.Count == 4)
                return ApiErrors.Conflict("room_closed");
            if (room.Players.Count(player => player.TeamId == teamId) >= 2)
                return ApiErrors.Conflict("team_full");

            var player = new RoomPlayer(Guid.NewGuid(), name, champion, teamId, false);
            var token = RoomAuthentication.CreateToken();
            database.AddPlayers(room.Id, [(player, RoomAuthentication.Hash(token))]);
            room.Players.Add(player);
            room.Version++;
            await Publish(room);
            return TypedResults.Ok(new RoomAccess(player.MemberId, token, room.State(player.MemberId)));
        });

    public Task<IResult> Start(Guid roomId, Guid memberId) => WithRoom(roomId, async room =>
    {
        if (memberId != room.HostId) return TypedResults.Forbid();
        if (room.Match is not null) return TypedResults.Ok(room.State(memberId));
        if (room.Players.Count != 4) return ApiErrors.Conflict("room_not_full");

        var match = new GameMatch(room.Mode,
            room.Players.Select(player => new Seat(player.Name, player.Champion, player.IsBot, player.TeamId)),
            database.GetQuestions(), random: random, clock: clock);
        foreach (var player in match.GetView().Players)
            room.PlayerIds.Add(room.Players[-player.CellId - 1].MemberId, player.Id);
        room.Match = match;
        room.Version++;
        room.NextBotStep = clock.GetUtcNow() + _botDelay;
        await Publish(room);
        return TypedResults.Ok(room.State(memberId));
    });

    public Task<IResult> State(Guid roomId, Guid memberId) =>
        WithRoom(roomId, room => Task.FromResult<IResult>(TypedResults.Ok(room.State(memberId))));

    public Task<IResult> Board(Guid roomId) => WithRoom(roomId, room => Task.FromResult<IResult>(
        room.Match is { } match ? TypedResults.Ok(match.GetBoard()) : ApiErrors.Conflict("match_not_started")));

    public Task<IResult> Submit(Guid roomId, Guid memberId, long revision, MatchAction action) =>
        WithRoom(roomId, async room =>
        {
            if (room.Match is not { } match) return ApiErrors.Conflict("match_not_started");

            var reply = match.Submit(room.PlayerIds[memberId], revision, action);
            if (!reply.Accepted)
                return TypedResults.Conflict(new CommandResponse(false, reply.Error, room.State(memberId)));

            await AfterCommand(room, reply);
            return TypedResults.Ok(new CommandResponse(true, null, room.State(memberId, reply.View.Events)));
        });

    public async Task Tick(CancellationToken cancellationToken)
    {
        foreach (var room in _rooms.Values)
        {
            if (!await room.Gate.WaitAsync(0, cancellationToken)) continue;
            try
            {
                if (room.Match is not { } match) continue;
                var state = match.GetView();
                if (state.Phase == MatchPhase.Finished)
                {
                    SaveResult(room, state);
                    continue;
                }

                var active = state.Players.Single(player => player.Id == state.ActivePlayerId);
                var now = clock.GetUtcNow();
                MatchReply? reply = null;
                if (active.IsBot && now >= room.NextBotStep)
                {
                    reply = match.StepBot(state.Revision);
                }
                else if (!active.IsBot && state.Phase == MatchPhase.QuizAnswer &&
                         match.GetView(active.Id).Question is { } question && now >= question.Deadline)
                {
                    reply = match.ExpireQuiz(state.Revision);
                }
                if (reply is { Accepted: true }) await AfterCommand(room, reply);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Could not advance room {RoomId}", room.Id);
            }
            finally
            {
                room.Gate.Release();
            }
        }
    }

    public static bool ValidTeam(GameMode mode, int? teamId) =>
        mode == GameMode.Solo ? teamId is null : teamId is 1 or 2;

    private async Task<IResult> WithRoom(Guid roomId, Func<Room, Task<IResult>> operation)
    {
        if (!_rooms.TryGetValue(roomId, out var room)) return TypedResults.NotFound();
        await room.Gate.WaitAsync();
        try
        {
            return await operation(room);
        }
        finally
        {
            room.Gate.Release();
        }
    }

    private async Task AfterCommand(Room room, MatchReply reply)
    {
        room.Version++;
        room.NextBotStep = clock.GetUtcNow() + _botDelay;
        if (reply.View.Phase == MatchPhase.Finished) SaveResult(room, reply.View);
        await Publish(room, reply.View.Events);
    }

    private void SaveResult(Room room, MatchView view)
    {
        if (room.ResultSaved) return;

        room.Result ??= new MatchResult(room.Id, view.Id, room.Mode,
            room.PlayerIds.Single(entry => entry.Value == view.WinnerId).Key,
            view.WinningTeamId, view.Round, clock.GetUtcNow(), room.Players.Select(member =>
            {
                var player = view.Players.Single(player => player.Id == room.PlayerIds[member.MemberId]);
                return new ResultPlayer(member.MemberId, player.Id, player.Name, player.TeamId,
                    player.IsBot, player.Seals, player.Scrolls);
            }).ToArray());
        try
        {
            database.SaveResult(room.Result);
            room.ResultSaved = true;
        }
        catch (SqliteException exception)
        {
            logger.LogError(exception, "Could not save result for room {RoomId}", room.Id);
        }
    }

    private async Task Publish(Room room, IReadOnlyList<MatchEvent>? events = null)
    {
        try
        {
            await Task.WhenAll(room.Players.Where(player => !player.IsBot).Select(player =>
                hub.Clients.Group(RoomHub.MemberGroup(player.MemberId)).RoomUpdated(room.State(player.MemberId, events))));
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not publish room {RoomId} version {Version}", room.Id, room.Version);
        }
    }

    private sealed class Room(Guid id, GameMode mode, Guid hostId)
    {
        public Guid Id { get; } = id;
        public GameMode Mode { get; } = mode;
        public Guid HostId { get; } = hostId;
        public SemaphoreSlim Gate { get; } = new(1);
        public List<RoomPlayer> Players { get; } = [];
        public Dictionary<Guid, Guid> PlayerIds { get; } = [];
        public GameMatch? Match { get; set; }
        public long Version { get; set; } = 1;
        public DateTimeOffset NextBotStep { get; set; }
        public MatchResult? Result { get; set; }
        public bool ResultSaved { get; set; }

        public RoomState State(Guid memberId, IReadOnlyList<MatchEvent>? events = null)
        {
            var playerId = PlayerIds.TryGetValue(memberId, out var id) ? id : (Guid?)null;
            var view = Match?.GetView(playerId);
            if (view is not null && events is not null)
            {
                view = view with
                {
                    Events = events.Where(entry => entry.Kind != MatchEventKind.TrapPlaced ||
                        entry.PlayerId == playerId).ToArray()
                };
            }
            return new RoomState(Id, Version, Mode, HostId, Players.Select(player =>
                PlayerIds.TryGetValue(player.MemberId, out var gameId) ? player with { PlayerId = gameId } : player)
                .ToArray(), view);
        }
    }
}

internal sealed class RoomWorker(Rooms rooms) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await rooms.Tick(stoppingToken);
    }
}
