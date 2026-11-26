using GuildTournament.Core.Board;
using GuildTournament.Core.Enums;
using GuildTournament.Core.Models;
using GuildTournament.Core.Services;

namespace GuildTournament.Core.Match;

public sealed partial class GameMatch
{
    private readonly object _gate = new();
    private readonly GameSession _session;
    private readonly HashSet<Guid> _bots = new();
    private readonly Dictionary<Guid, int> _movementPenalties = new();
    private readonly Dictionary<int, Guid> _traps = new();
    private readonly List<MatchEvent> _events = new();
    private readonly Dictionary<QuizDifficulty, QuizQuestion[]> _questions;
    private readonly HashSet<Guid> _usedQuestions = new();
    private readonly Random _random;
    private readonly TimeProvider _clock;
    private readonly RouteHistory _history = new();
    private readonly ResourceService _resources = new();
    private readonly QuizService _quiz = new();
    private readonly ObstacleService _obstacles;
    private readonly RandomEventService _randomEvents;
    private long _revision;
    private int _round = 1;
    private MatchPhase _phase;
    private int _steps;
    private bool _horseUsed;
    private bool _movedThisTurn;
    private int _eventsDrawn;
    private QuizQuestion? _question;
    private long _questionStarted;
    private DateTimeOffset _deadline;
    private int[]? _hint;
    private Player? _duelOpponent;
    private Player Active => _session.CurrentPlayer;

    public GameMatch(GameMode mode, IEnumerable<Seat> seats,
        IEnumerable<QuizQuestion>? questions = null, GameBoard? board = null,
        Random? random = null, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(seats);
        var roster = seats.ToArray();
        if (roster.Any(seat => string.IsNullOrWhiteSpace(seat.Name) || !Enum.IsDefined(seat.Champion)))
        {
            throw new ArgumentException("Every seat needs a name and valid champion.", nameof(seats));
        }

        var players = roster.Select(seat => new Player(seat.Name, seat.Champion)
        {
            TeamId = seat.TeamId
        }).ToArray();
        _session = new GameSession(mode, players, CopyBoard(board ?? BoardFactory.CreatePrototypeBoard()));
        for (int index = 0; index < roster.Length; index++)
        {
            if (roster[index].IsBot) _bots.Add(players[index].Id);
        }

        var bank = (questions ?? PrototypeQuestions.Create()).ToArray();
        if (bank.Select(question => question.Id).Distinct().Count() != bank.Length ||
            bank.Any(question => !Enum.IsDefined(question.Difficulty)) ||
            Enum.GetValues<QuizDifficulty>().Any(difficulty => bank.All(question => question.Difficulty != difficulty)))
        {
            throw new ArgumentException("The question bank needs unique IDs and every difficulty.", nameof(questions));
        }

        _questions = bank.GroupBy(question => question.Difficulty).ToDictionary(group => group.Key, group => group.ToArray());
        _random = random ?? Random.Shared;
        _clock = clock ?? TimeProvider.System;
        _obstacles = new ObstacleService(_random);
        _randomEvents = new RandomEventService(_random);
    }

    public static GameMatch CreateSolo(ChampionType champion, string name,
        Random? random = null, TimeProvider? clock = null)
    {
        var opponents = Enum.GetValues<ChampionType>().Where(type => type != champion)
            .Select(type => new Seat(type.ToString(), type, IsBot: true));
        return new GameMatch(GameMode.Solo, opponents.Prepend(new Seat(name, champion)), random: random, clock: clock);
    }

    public IReadOnlyList<CellView> GetBoard() => _session.Board.Cells
        .Select(cell => new CellView(cell.Id, cell.Type, cell.NextCellIds.ToArray())).ToArray();

    public MatchView GetView(Guid? viewerId = null)
    {
        lock (_gate) return View(viewerId);
    }

    public MatchReply Submit(Guid playerId, long revision, MatchAction action)
    {
        lock (_gate)
        {
            if (revision != _revision) return Reject("stale_revision", playerId);
            if (_phase == MatchPhase.Finished) return Reject("finished", playerId);
            if (playerId != Active.Id || _bots.Contains(playerId)) return Reject("wrong_player", playerId);
            return Apply(action, playerId);
        }
    }

    public MatchReply ExpireQuiz(long revision)
    {
        lock (_gate)
        {
            if (revision != _revision) return Reject("stale_revision", null);
            return Apply(new MatchAction(ActionKind.ExpireQuiz), null);
        }
    }

    public MatchReply StepBot(long revision)
    {
        lock (_gate)
        {
            if (revision != _revision) return Reject("stale_revision", null);
            if (_phase == MatchPhase.Finished) return Reject("finished", null);
            if (!_bots.Contains(Active.Id)) return Reject("human_turn", null);
            return Apply(ChooseBotAction(), null);
        }
    }

    private MatchReply Apply(MatchAction action, Guid? viewerId)
    {
        _events.Clear();
        if (!TryApply(action)) return Reject("invalid_action", viewerId);
        _revision++;
        return new MatchReply(true, null, View(viewerId, includeEvents: true));
    }

    private MatchReply Reject(string error, Guid? viewerId) => new(false, error, View(viewerId));

    private MatchView View(Guid? viewerId, bool includeEvents = false)
    {
        QuestionView? question = null;
        if (_question is { } current && viewerId == Active.Id)
        {
            question = new QuestionView(current.Id, current.Text, current.Options,
                _hint?.ToArray() ?? Enumerable.Range(0, current.Options.Count).ToArray(), _deadline);
        }

        return new MatchView(_session.Id, _revision, _session.Mode, _round, _phase, Active.Id,
            _session.Winner?.Id, _session.Mode == GameMode.Team ? _session.Winner?.TeamId : null, _steps,
            _session.Players.OrderByDescending(player => player.Seals).Select(player =>
                new PlayerView(player.Id, player.Name, player.Champion, _bots.Contains(player.Id), player.TeamId,
                    player.Position, player.Seals, player.Scrolls, player.SkipNextTurn,
                    viewerId == player.Id ? player.Inventory.ToArray() : null)).ToArray(),
            _phase == MatchPhase.Moving ? Destinations().ToArray() : Array.Empty<int>(), question,
            _duelOpponent?.Id, includeEvents ? _events.Where(entry => entry.Kind != MatchEventKind.TrapPlaced ||
                entry.PlayerId == viewerId).ToArray() : Array.Empty<MatchEvent>());
    }

    private static GameBoard CopyBoard(GameBoard source)
    {
        var result = new GameBoard();
        foreach (var cell in source.Cells)
        {
            result.AddCell(new Cell(cell.Id, cell.Type));
        }
        foreach (var cell in source.Cells)
        {
            foreach (int next in cell.NextCellIds) result.ConnectCells(cell.Id, next);
        }
        if (!result.HasCell(BoardFactory.ThroneId) || result.GetCell(BoardFactory.ThroneId).Type != CellType.Finish ||
            result.Cells.Count(cell => cell.Type == CellType.Finish) != 1)
        {
            throw new ArgumentException("The board needs exactly one finish at cell 60.", nameof(source));
        }
        return result;
    }

    private IReadOnlyList<int> Destinations() => _session.Board.GetNextCells(Active.Position);
    private bool HasVictorySeals => _session.Mode == GameMode.Solo ? Active.Seals >= 5 :
        _session.Players.Where(player => player.TeamId == Active.TeamId).Sum(player => player.Seals) >= 6;
    private bool IsOpponent(Player player) => player.Id != Active.Id &&
        (_session.Mode == GameMode.Solo || player.TeamId != Active.TeamId);

    private void Log(MatchEventKind kind, int? cell = null, int? value = null,
        RandomEventType? randomEvent = null, QuizResult? quiz = null, Guid? opponent = null)
        => _events.Add(new MatchEvent(kind, Active.Id, cell, value, randomEvent, quiz, opponent));
}
