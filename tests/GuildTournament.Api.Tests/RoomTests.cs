using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using GuildTournament.Core.Enums;
using GuildTournament.Core.Match;
using GuildTournament.Core.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.Sqlite;

namespace GuildTournament.Api.Tests;

public sealed class RoomTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task FourHumansCanFinishTeamMatchAndReadSavedResultAfterRestart()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"guild-test-{Guid.NewGuid()}.db");
        try
        {
            RoomAccess host;
            MatchResult result;
            await using (var api = new GameApi(databasePath))
            using (var client = api.CreateClient())
            {
                host = await Create(client, "Team", 1);
                var url = Url(host);
                using var hostClient = Client(api, host);
                using var tooEarly = await hostClient.PostAsync(url + "/start", null);
                Assert.Equal(HttpStatusCode.Conflict, tooEarly.StatusCode);

                var second = await Join(client, url, "Second", 1);
                using var fullTeam = await client.PostAsJsonAsync(url + "/join",
                    new { name = "Extra", champion = "Healer", teamId = 1 });
                Assert.Equal(HttpStatusCode.Conflict, fullTeam.StatusCode);

                var third = await Join(client, url, "Third", 2);
                var fourth = await Join(client, url, "Fourth", 2);
                using var secondClient = Client(api, second);
                using var thirdClient = Client(api, third);
                using var fourthClient = Client(api, fourth);
                using var forbiddenStart = await secondClient.PostAsync(url + "/start", null);
                Assert.Equal(HttpStatusCode.Forbidden, forbiddenStart.StatusCode);
                var started = await Read<RoomState>(await hostClient.PostAsync(url + "/start", null));
                Assert.Equal(4, started.Match!.Players.Count);
                Assert.All(started.Match.Players, player => Assert.False(player.IsBot));
                var board = (await Read<CellView[]>(await hostClient.GetAsync(url + "/board"))).ToDictionary(cell => cell.Id);
                Assert.Equal(87, board.Count);

                var clients = new[] { hostClient, secondClient, thirdClient, fourthClient };
                var members = new[] { host, second, third, fourth };
                var turns = started.Players.ToDictionary(player => player.PlayerId!.Value,
                    player => clients[Array.FindIndex(members, member => member.MemberId == player.MemberId)]);
                var state = started;
                var acted = new HashSet<Guid>();
                var bank = PrototypeQuestions.Create().ToDictionary(question => question.Id);
                for (int step = 0; step < 3000 && state.Match!.Phase != MatchPhase.Finished; step++)
                {
                    var view = state.Match!;
                    var active = turns[view.ActivePlayerId];
                    acted.Add(view.ActivePlayerId);
                    if (view.Phase == MatchPhase.QuizAnswer && view.Question is null)
                        view = (await Read<RoomState>(await active.GetAsync(url))).Match!;

                    var action = ChooseAction(view, board, bank);
                    var reply = await Send(active, url, view.Revision, action.Kind, action.Value);
                    Assert.True(reply.Accepted);
                    state = reply.State;
                }

                Assert.Equal(4, acted.Count);
                Assert.Equal(MatchPhase.Finished, state.Match!.Phase);
                result = await Read<MatchResult>(await hostClient.GetAsync(url + "/result"));
                Assert.Equal(state.Match.Id, result.MatchId);
                Assert.Equal(state.Match.WinningTeamId, result.WinningTeamId);
                Assert.Equal(4, result.Players.Count);
                Assert.Equal(state.Match.WinnerId,
                    result.Players.Single(player => player.MemberId == result.WinnerId).PlayerId);
                Assert.True(result.Players.Where(player => player.TeamId == result.WinningTeamId).Sum(player => player.Seals) >= 6);
                using var rejected = await hostClient.PostAsJsonAsync(url + "/commands",
                    new { revision = state.Match.Revision, kind = "Roll" });
                Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
            }

            await using var restarted = new GameApi(databasePath);
            using var restoredClient = Client(restarted, host);
            var restored = await Read<MatchResult>(await restoredClient.GetAsync(Url(host) + "/result"));
            Assert.Equal(result with { Players = restored.Players }, restored);
            Assert.Equal(result.Players, restored.Players);
        }
        finally
        {
            DeleteTestDatabase(databasePath);
        }
    }

    [Fact]
    public async Task SignalRDeliversPrivateQuizStateAndTimeoutOnlyThroughAuthorizedRoom()
    {
        await using var api = new GameApi();
        using var guest = api.CreateClient();
        var host = await Create(guest, "Team", 1);
        var url = Url(host);
        var peer = await Join(guest, url, "Peer", 1);
        await Join(guest, url, "Third", 2);
        await Join(guest, url, "Fourth", 2);
        var outsider = await Create(guest, "Solo", null);
        using var hostClient = Client(api, host);
        using var peerClient = Client(api, peer);
        using var outsiderClient = Client(api, outsider);
        using var unauthenticated = await guest.GetAsync(url);
        using var wrongRoom = await outsiderClient.GetAsync(url);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, wrongRoom.StatusCode);

        await using var hostHub = Hub(api, host);
        await using var peerHub = Hub(api, peer);
        var hostUpdates = Channel.CreateUnbounded<RoomState>();
        var peerUpdates = Channel.CreateUnbounded<RoomState>();
        hostHub.On<RoomState>("RoomUpdated", state => { hostUpdates.Writer.TryWrite(state); });
        peerHub.On<RoomState>("RoomUpdated", state => { peerUpdates.Writer.TryWrite(state); });
        await hostHub.StartAsync();
        await peerHub.StartAsync();
        await Assert.ThrowsAsync<HubException>(() => hostHub.InvokeAsync("Subscribe", outsider.State.RoomId));
        await hostHub.InvokeAsync("Subscribe", host.State.RoomId);
        await peerHub.InvokeAsync("Subscribe", host.State.RoomId);

        var match = (await Read<RoomState>(await hostClient.PostAsync(url + "/start", null))).Match!;
        using var wrongPlayer = await peerClient.PostAsJsonAsync(url + "/commands",
            new { revision = match.Revision, kind = "Roll" });
        Assert.Equal(HttpStatusCode.Conflict, wrongPlayer.StatusCode);
        Assert.Equal("wrong_player", (await wrongPlayer.Content.ReadFromJsonAsync<CommandResponse>(Json))!.Error);

        var roll = await Send(hostClient, url, match.Revision, ActionKind.AllIn);
        using var stale = await hostClient.PostAsJsonAsync(url + "/commands", new { revision = 0, kind = "Roll" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("stale_revision", (await stale.Content.ReadFromJsonAsync<CommandResponse>(Json))!.Error);
        var toTower = roll;
        foreach (var cell in new[] { 1, 20, 21, 22, 23, 2 })
            toTower = await Send(hostClient, url, toTower.State.Match!.Revision, ActionKind.Move, cell);
        var stop = toTower.State.Match!.Phase == MatchPhase.Moving
            ? await Send(hostClient, url, toTower.State.Match.Revision, ActionKind.EndMovement)
            : toTower;
        var quiz = await Send(hostClient, url, stop.State.Match!.Revision, ActionKind.ChooseDifficulty, 0);
        using var expiry = await hostClient.PostAsJsonAsync(url + "/commands",
            new { revision = quiz.State.Match!.Revision, kind = "ExpireQuiz" });
        Assert.Equal(HttpStatusCode.BadRequest, expiry.StatusCode);

        var hostState = await WaitForUpdate(hostUpdates, quiz.State.Version);
        var peerState = await WaitForUpdate(peerUpdates, quiz.State.Version);
        Assert.Equal(4, hostState.Match!.Question!.Options.Count);
        Assert.Null(peerState.Match!.Question);
        Assert.Null(peerState.Match.Players.Single(player => player.Id == match.ActivePlayerId).Inventory);
        using var currentResponse = await hostClient.GetAsync(url);
        var body = await currentResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("correctIndex", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("correctAnswer", body, StringComparison.OrdinalIgnoreCase);

        var hint = await Send(hostClient, url, quiz.State.Match.Revision, ActionKind.Hint);
        Assert.Equal(2, hint.State.Match!.Question!.AvailableIndices.Count);
        api.Clock.Advance(TimeSpan.FromMinutes(1));
        var timedOut = await WaitForUpdate(hostUpdates, hint.State.Version + 1);
        Assert.Contains(timedOut.Match!.Events, evt => evt.Quiz is { TimedOut: true });
        Assert.Null(timedOut.Match.Question);
    }

    [Fact]
    public async Task SoloHasThreeBotsAndLoadsAllDifficultiesFromSqlite()
    {
        await using var api = new GameApi();
        using var guest = api.CreateClient();
        var host = await Create(guest, "Solo", null);
        var url = Url(host);
        using var client = Client(api, host);
        Assert.Equal(3, host.State.Players.Count(player => player.IsBot));
        using var closed = await guest.PostAsJsonAsync(url + "/join",
            new { name = "Extra", champion = "Healer" });
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);

        using (var database = new SqliteConnection($"Data Source={api.DatabasePath}"))
        {
            database.Open();
            using var query = database.CreateCommand();
            query.CommandText = "SELECT COUNT(*) FROM questions GROUP BY difficulty ORDER BY difficulty;";
            using var rows = query.ExecuteReader();
            var counts = new List<int>();
            while (rows.Read()) counts.Add(rows.GetInt32(0));
            Assert.Equal(new[] { 15, 15, 15 }, counts);
        }

        await using var hub = Hub(api, host);
        var updates = Channel.CreateUnbounded<RoomState>();
        hub.On<RoomState>("RoomUpdated", state => { updates.Writer.TryWrite(state); });
        await hub.StartAsync();
        await hub.InvokeAsync("Subscribe", host.State.RoomId);
        var state = await Read<RoomState>(await client.PostAsync(url + "/start", null));
        var roll = await Send(client, url, state.Match!.Revision, ActionKind.Roll);
        var move = await Send(client, url, roll.State.Match!.Revision, ActionKind.Move, 1);
        var stop = await Send(client, url, move.State.Match!.Revision, ActionKind.EndMovement);
        var update = await WaitForUpdate(updates, stop.State.Version + 1);
        Assert.Contains(update.Match!.Events,
            evt => evt.Kind == MatchEventKind.Roll && update.Match.Players.Single(player => player.Id == evt.PlayerId).IsBot);

        using var swagger = await guest.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, swagger.StatusCode);
        using var document = JsonDocument.Parse(await swagger.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        Assert.True(paths.GetProperty("/api/rooms/{roomId}/commands").GetProperty("post").TryGetProperty("security", out _));
        Assert.False(paths.GetProperty("/api/rooms").GetProperty("post").TryGetProperty("security", out _));
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        foreach (var name in new[] { "ActionKind", "GameMode", "ChampionType", "MatchPhase" })
            Assert.Equal("string", schemas.GetProperty(name).GetProperty("type").GetString());
    }

    private static MatchAction ChooseAction(MatchView view, Dictionary<int, CellView> board,
        Dictionary<Guid, QuizQuestion> bank)
    {
        var active = view.Players.Single(player => player.Id == view.ActivePlayerId);
        bool canFinish = view.Players.Where(player => player.TeamId == active.TeamId).Sum(player => player.Seals) >= 6;
        switch (view.Phase)
        {
            case MatchPhase.AwaitRoll:
                return new(active.Scrolls >= 2 && !canFinish ? ActionKind.ExchangeScrolls : ActionKind.Roll);
            case MatchPhase.Moving:
                var target = canFinish ? CellType.Finish : CellType.Tower;
                // A start-of-turn cell cannot be used as a landing without moving off it first.
                if (view.Events.Any(evt => evt.Kind == MatchEventKind.Move) && board[active.CellId].Type == target)
                    return new(ActionKind.EndMovement);
                return new(ActionKind.Move, view.Destinations.MinBy(cell => Distance(cell, target, board)));
            case MatchPhase.Stop:
                return new(active.Scrolls > 0 ? ActionKind.PayStopWithScroll : ActionKind.StopHere);
            case MatchPhase.Trap:
                return new(ActionKind.BypassTrap);
            case MatchPhase.QuizDifficulty:
                return new(ActionKind.ChooseDifficulty, 2);
            case MatchPhase.QuizAnswer:
                var question = view.Question!;
                var original = bank[question.Id];
                return new(ActionKind.Answer, Array.IndexOf(question.Options.ToArray(), original.Options[original.CorrectIndex]));
            case MatchPhase.Duel:
                return new(ActionKind.DeclineDuel);
            default:
                throw new InvalidOperationException($"Unexpected phase {view.Phase}.");
        }
    }

    private static int Distance(int start, CellType target, Dictionary<int, CellView> board)
    {
        var pending = new Queue<(int Id, int Distance)>();
        var visited = new HashSet<int> { start };
        pending.Enqueue((start, 0));
        while (pending.TryDequeue(out var entry))
        {
            if (board[entry.Id].Type == target) return entry.Distance;
            foreach (var next in board[entry.Id].NextCellIds)
                if (visited.Add(next)) pending.Enqueue((next, entry.Distance + 1));
        }
        return int.MaxValue;
    }

    private static string Url(RoomAccess access) => $"/api/rooms/{access.State.RoomId}";

    private static async Task<RoomAccess> Create(HttpClient client, string mode, int? teamId)
    {
        using var response = await client.PostAsJsonAsync("/api/rooms",
            new { mode, name = "Host", champion = "Scientist", teamId });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Read<RoomAccess>(response);
    }

    private static async Task<RoomAccess> Join(HttpClient client, string url, string name, int teamId) =>
        await Read<RoomAccess>(await client.PostAsJsonAsync(url + "/join", new { name, champion = "Healer", teamId }));

    private static HttpClient Client(GameApi api, RoomAccess access)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access.AccessToken);
        return client;
    }

    private static HubConnection Hub(GameApi api, RoomAccess access) => new HubConnectionBuilder()
        .WithUrl(new Uri(api.Server.BaseAddress, "/hubs/rooms"), options =>
        {
            options.Transports = HttpTransportType.LongPolling;
            options.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
            options.AccessTokenProvider = () => Task.FromResult<string?>(access.AccessToken);
        })
        .AddJsonProtocol(options => options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
        .Build();

    private static async Task<RoomState> WaitForUpdate(Channel<RoomState> updates, long version)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var state = await updates.Reader.ReadAsync(timeout.Token);
            if (state.Version >= version) return state;
        }
    }

    private static async Task<CommandResponse> Send(HttpClient client, string url, long revision, ActionKind kind, int? value = null) =>
        await Read<CommandResponse>(await client.PostAsJsonAsync(url + "/commands",
            new { revision, kind = kind.ToString(), value }));

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            return (await response.Content.ReadFromJsonAsync<T>(Json))!;
        }
    }

    private static void DeleteTestDatabase(string path)
    {
        // SQLite pools keep file handles open after connections are disposed.
        SqliteConnection.ClearAllPools();
        File.Delete(path);
    }

    private sealed class GameApi(string? databasePath = null) : WebApplicationFactory<Program>
    {
        public string DatabasePath { get; } = databasePath ?? Path.Combine(Path.GetTempPath(), $"guild-test-{Guid.NewGuid()}.db");
        public TestClock Clock { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Game:DatabasePath", DatabasePath);
            builder.UseSetting("Game:BotDelayMs", "0");
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(Clock);
                services.AddSingleton<Random>(new Random(17));
            });
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            if (databasePath is null)
                DeleteTestDatabase(DatabasePath);
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private long _ticks;
        private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public override DateTimeOffset GetUtcNow() => Start.AddTicks(GetTimestamp());
        public void Advance(TimeSpan duration) => Interlocked.Add(ref _ticks, duration.Ticks);
    }
}
