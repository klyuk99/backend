using GuildTournament.Core.Board;
using GuildTournament.Core.Enums;
using GuildTournament.Core.Match;
using GuildTournament.Core.Services;

namespace GuildTournament.Core.Tests;

public sealed class MatchTests
{
    private static readonly Seat[] SoloSeats =
    [
        new("Учёный", ChampionType.Scientist), new("Лекарь", ChampionType.Healer),
        new("Инженер", ChampionType.Engineer), new("Следопыт", ChampionType.Pathfinder)
    ];

    [Fact]
    public void DefaultContentHasExpectedSizesAndAllCellsAreReachable()
    {
        var match = new GameMatch(GameMode.Solo, SoloSeats);
        var cells = match.GetBoard().ToDictionary(cell => cell.Id);
        Assert.Equal(87, cells.Count);
        Assert.Equal(5, cells.Values.Count(cell => cell.Type == CellType.Tower));
        Assert.Equal(CellType.Finish, cells[60].Type);
        var visited = new HashSet<int> { -1, -2, -3, -4 };
        var pending = new Queue<int>(visited);
        while (pending.TryDequeue(out int cell))
        {
            foreach (int next in cells[cell].NextCellIds)
            {
                if (visited.Add(next)) pending.Enqueue(next);
            }
        }
        Assert.Equal(cells.Count, visited.Count);
        Assert.Equal(45, PrototypeQuestions.Create().Select(question => question.Id).Distinct().Count());
        Assert.All(PrototypeQuestions.Create().GroupBy(question => question.Difficulty),
            group => Assert.Equal(15, group.Count()));
    }

    [Theory]
    [InlineData(ChampionType.Engineer, 1, 3)]
    [InlineData(ChampionType.Pathfinder, 6, 7)]
    [InlineData(ChampionType.Healer, 4, 4)]
    [InlineData(ChampionType.Scientist, 2, 2)]
    public void ChampionDice(ChampionType champion, int face, int steps)
        => Assert.Equal(steps, DiceService.GetSteps(champion, face));

    [Fact]
    public void InvalidAndRepeatedCommandsLeaveRevisionUnchanged()
    {
        var match = new GameMatch(GameMode.Solo, SoloSeats, random: new MinimumRandom());
        var view = match.GetView();
        var opponent = view.Players[1].Id;
        Assert.Equal("wrong_player", match.Submit(opponent, view.Revision, new(ActionKind.Roll)).Error);
        Act(match, ActionKind.Roll);
        Assert.Equal("stale_revision", match.Submit(view.ActivePlayerId, view.Revision, new(ActionKind.Roll)).Error);
        view = match.GetView();
        Assert.Equal("invalid_action", match.Submit(view.ActivePlayerId, view.Revision, new(ActionKind.Move, 60)).Error);
        Assert.Equal(view.Revision, match.GetView().Revision);
    }

    [Fact]
    public void ScientistHintAndDeadlineAreServerControlled()
    {
        var clock = new ManualClock();
        var match = new GameMatch(GameMode.Solo, SoloSeats, board: BoardWith(CellType.Tower),
            random: new MinimumRandom(), clock: clock);
        Guid player = match.GetView().ActivePlayerId;
        Act(match, ActionKind.Roll);
        Act(match, ActionKind.Move, 1);
        var chosen = Act(match, ActionKind.ChooseDifficulty, (int)QuizDifficulty.Risk).Question!;
        Assert.Equal(clock.GetUtcNow().AddSeconds(28), chosen.Deadline);
        Assert.Null(match.GetView().Question);
        Assert.Null(match.GetView(match.GetView().Players[1].Id).Question);
        Assert.Equal("invalid_action", match.ExpireQuiz(match.GetView().Revision).Error);
        var hinted = Act(match, ActionKind.Hint).Question!;
        Assert.Equal(2, hinted.AvailableIndices.Count);
        clock.Advance(28);
        var result = match.ExpireQuiz(match.GetView().Revision);
        Assert.True(result.Accepted);
        Assert.True(result.View.Events.Single(entry => entry.Kind == MatchEventKind.Quiz).Quiz!.TimedOut);
        Assert.Equal(-1, result.View.Players.Single(seat => seat.Id == player).CellId);
        Assert.Equal(0, result.View.Players.Single(seat => seat.Id == player).Seals);
    }

    [Theory]
    [InlineData(GameMode.Solo, 3)]
    [InlineData(GameMode.Team, 2)]
    public void SealsUnlockThroneAndWinnerClosesMatch(GameMode mode, int rounds)
    {
        var roster = SoloSeats.Select((seat, index) => seat with { TeamId = index % 2 }).ToArray();
        var board = BoardWith(CellType.Tower);
        board.ConnectCells(1, 1);
        var match = new GameMatch(mode, roster, board: board, random: new MinimumRandom());
        Guid champion = match.GetView().ActivePlayerId;
        for (int round = 0; round < rounds; round++)
        {
            Act(match, ActionKind.Roll);
            Act(match, ActionKind.Move, 1);
            Act(match, ActionKind.ChooseDifficulty, (int)QuizDifficulty.Risk);
            var question = match.GetView(champion).Question!;
            int correct = CorrectIndex(question);
            Act(match, ActionKind.Answer, correct);
            if (match.GetView().Phase == MatchPhase.Duel) Act(match, ActionKind.DeclineDuel);
            for (int opponent = 0; opponent < 3; opponent++)
            {
                Act(match, ActionKind.Roll);
                Act(match, ActionKind.Move, 1);
                while (match.GetView().Phase == MatchPhase.Moving) Act(match, ActionKind.Move, 1);
                Act(match, ActionKind.ChooseDifficulty, (int)QuizDifficulty.Easy);
                if (opponent == 1 && mode == GameMode.Team)
                {
                    var view = match.GetView();
                    var partnerQuestion = match.GetView(view.ActivePlayerId).Question!;
                    int partnerCorrect = CorrectIndex(partnerQuestion);
                    Act(match, ActionKind.Answer, partnerCorrect);
                    if (match.GetView().Phase == MatchPhase.Duel) Act(match, ActionKind.DeclineDuel);
                }
                else
                {
                    var view = match.GetView();
                    int answer = CorrectIndex(match.GetView(view.ActivePlayerId).Question!);
                    Act(match, ActionKind.Answer, (answer + 1) % 4);
                    if (match.GetView().Phase == MatchPhase.Duel) Act(match, ActionKind.DeclineDuel);
                }
            }
            if (match.GetView().Phase == MatchPhase.Duel) Act(match, ActionKind.DeclineDuel);
        }

        Act(match, ActionKind.Roll);
        var finished = Act(match, ActionKind.Move, 60);
        Assert.Equal(MatchPhase.Finished, finished.Phase);
        Assert.Equal(champion, finished.WinnerId);
        Assert.Equal(mode == GameMode.Team ? 0 : (int?)null, finished.WinningTeamId);
        Assert.Equal("finished", match.Submit(champion, finished.Revision, new(ActionKind.Roll)).Error);
    }

    [Fact]
    public void LockedThroneEndsMovementWithoutWinning()
    {
        var board = BoardWith(CellType.Normal);
        board.ConnectCells(-1, 60);
        var match = new GameMatch(GameMode.Solo, SoloSeats, board: board, random: new MinimumRandom());
        Guid champion = match.GetView().ActivePlayerId;
        Act(match, ActionKind.Roll);
        var result = Act(match, ActionKind.Move, 60);
        Assert.Null(result.WinnerId);
        Assert.NotEqual(champion, result.ActivePlayerId);
        Assert.Equal(0, result.StepsLeft);
    }

    [Fact]
    public void TrapBypassConsumesOneStepOnFollowingTurn()
    {
        var match = new GameMatch(GameMode.Solo, SoloSeats.Select(s => s with { Champion = ChampionType.Scientist }), board: BoardWith(CellType.Trap),
            random: new MinimumRandom());
        Act(match, ActionKind.Roll);
        Assert.Equal(MatchPhase.Trap, Act(match, ActionKind.Move, 1).Phase);
        Act(match, ActionKind.BypassTrap);
        for (int index = 0; index < 3; index++)
        {
            Act(match, ActionKind.Roll);
            Act(match, ActionKind.Move, 1);
            Act(match, ActionKind.BypassTrap);
            if (match.GetView().Phase == MatchPhase.Duel) Act(match, ActionKind.DeclineDuel);
        }
        var result = Act(match, ActionKind.Roll);
        Assert.Equal(0, result.Events.Single(entry => entry.Kind == MatchEventKind.Roll).Value);
        Assert.Equal(2, result.Round);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(17)]
    [InlineData(81)]
    public void FullSoloMatchCanReachAWinWithAllFourSeatsPlaying(int seed)
    {
        var match = new GameMatch(GameMode.Solo, SoloSeats.Select(seat => seat with { IsBot = true }),
            random: new Random(seed));
        var view = match.GetView();
        for (int command = 0; command < 10000 && view.WinnerId is null; command++)
        {
            var next = match.StepBot(view.Revision);
            Assert.True(next.Accepted, next.Error);
            view = next.View;
        }
        Assert.Equal(MatchPhase.Finished, view.Phase);
        Assert.Contains(view.Players, seat => seat.Id == view.WinnerId && seat.CellId == 60 && seat.Seals >= 5);
    }

    [Fact]
    public void AllInFailureEndsCurrentTurn()
    {
        var match = new GameMatch(GameMode.Solo, SoloSeats, random: new MinimumRandom());
        Guid player = match.GetView().ActivePlayerId;
        var result = Act(match, ActionKind.AllIn);
        Assert.NotEqual(player, result.ActivePlayerId);
        Assert.Contains(result.Events, entry => entry.Kind == MatchEventKind.Retreat);
    }

    [Theory]
    [InlineData(RandomEventType.Chest, MatchPhase.AwaitRoll)]
    [InlineData(RandomEventType.Portal, MatchPhase.AwaitRoll)]
    [InlineData(RandomEventType.Merchant, MatchPhase.AwaitRoll)]
    [InlineData(RandomEventType.Tailwind, MatchPhase.Moving)]
    [InlineData(RandomEventType.Bandits, MatchPhase.AwaitRoll)]
    [InlineData(RandomEventType.Storm, MatchPhase.AwaitRoll)]
    public void EventCellAppliesDrawnEvent(RandomEventType card, MatchPhase nextPhase)
    {
        var match = new GameMatch(GameMode.Solo, SoloSeats, board: BoardWith(CellType.RandomEvent),
            random: new FixedDrawRandom((int)card));
        Guid id = match.GetView().ActivePlayerId;
        Act(match, ActionKind.Roll);
        var result = Act(match, ActionKind.Move, 1);
        Assert.Equal(nextPhase, result.Phase);
        var player = result.Players.Single(seat => seat.Id == id);
        Assert.Contains(result.Events, entry => entry.RandomEvent == card);
        Assert.Equal(card == RandomEventType.Chest ? 1 : 0, player.Seals);
        Assert.Equal(card == RandomEventType.Merchant ? 1 : 0, player.Scrolls);
        Assert.Equal(card == RandomEventType.Bandits, player.SkipNextTurn);
        Assert.Equal(card == RandomEventType.Tailwind ? 3 : 0, result.StepsLeft);
        Assert.Equal(card switch { RandomEventType.Portal => 60, RandomEventType.Storm => -1, _ => 1 },
            player.CellId);
    }

    [Fact]
    public void VillageTrapIsPrivateAndAnOpponentTriggersIt()
    {
        var board = BoardWith(CellType.Village);
        board.AddCell(new Cell(2, CellType.Normal));
        board.ConnectCells(1, 2);
        board.ConnectCells(-2, 2);
        var match = new GameMatch(GameMode.Solo, SoloSeats.Select(s => s with { Champion = ChampionType.Scientist }), board: board,
            random: new FixedDrawRandom((int)ItemType.Trap));
        Guid owner = match.GetView().ActivePlayerId;
        Act(match, ActionKind.Roll);
        Act(match, ActionKind.Move, 1);
        Assert.Contains(ItemType.Trap, match.GetView(owner).Players.Single(player => player.Id == owner).Inventory!);
        Assert.Null(match.GetView().Players.Single(player => player.Id == owner).Inventory);
        for (int index = 0; index < 3; index++)
        {
            Act(match, ActionKind.Roll);
            Act(match, ActionKind.Move, 1);
            Act(match, ActionKind.DeclineDuel);
        }
        Assert.Contains(Act(match, ActionKind.PlaceTrap, 2).Events,
            entry => entry.Kind == MatchEventKind.TrapPlaced);
        Assert.Empty(match.GetView().Events);
        Act(match, ActionKind.Roll);
        Act(match, ActionKind.Move, 60);
        Act(match, ActionKind.Roll);
        Assert.Equal(MatchPhase.Trap, Act(match, ActionKind.Move, 2).Phase);
        Act(match, ActionKind.BypassTrap);
    }

    [Fact]
    public void MovementRequiresAllFourStepsAndRejectsExtraStep()
    {
        var board = BoardWith(CellType.Normal);
        for (int i = 2; i <= 5; i++)
        {
            board.AddCell(new Cell(i, CellType.Normal));
            board.ConnectCells(i - 1, i);
        }
        var match = new GameMatch(GameMode.Solo, SoloSeats, board: board, random: new FourRandom());
        var initial = match.GetView();
        Assert.Equal(4, Act(match, ActionKind.Roll).StepsLeft);
        for (int i = 1; i <= 3; i++)
        {
            var view = Act(match, ActionKind.Move, i);
            Assert.Equal(4 - i, view.StepsLeft);
            Assert.Equal("invalid_action", match.Submit(initial.ActivePlayerId, view.Revision,
                new(ActionKind.EndMovement)).Error);
            Assert.Equal(view.Revision, match.GetView().Revision);
        }
        var end = Act(match, ActionKind.Move, 4);
        Assert.Equal(0, end.StepsLeft);
        Assert.NotEqual(initial.ActivePlayerId, end.ActivePlayerId);
        Assert.Equal("wrong_player", match.Submit(initial.ActivePlayerId, end.Revision,
            new(ActionKind.Move, 5)).Error);
    }

    private sealed class FourRandom : Random
    {
        public override int Next(int minValue, int maxValue) => 4;
    }

    private sealed class FixedDrawRandom(int draw) : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
        public override int Next(int maxValue) => draw;
    }

    private static int CorrectIndex(QuestionView view)
    {
        var original = PrototypeQuestions.Create().Single(item => item.Id == view.Id);
        return Array.IndexOf(view.Options.ToArray(), original.Options[original.CorrectIndex]);
    }

    private static MatchView Act(GameMatch match, ActionKind kind, int? value = null)
    {
        var view = match.GetView();
        var reply = match.Submit(view.ActivePlayerId, view.Revision, new(kind, value));
        Assert.True(reply.Accepted, $"{kind} in {view.Phase}: {reply.Error}");
        return reply.View;
    }

    private static GameBoard BoardWith(CellType type)
    {
        var board = new GameBoard();
        board.AddCell(new Cell(1, type));
        board.AddCell(new Cell(60, CellType.Finish));
        board.ConnectCells(1, 60);
        for (int id = -4; id < 0; id++)
        {
            board.AddCell(new Cell(id, CellType.Start));
            board.ConnectCells(id, 1);
        }
        return board;
    }

    private sealed class MinimumRandom : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
        public override int Next(int maxValue) => 0;
    }

    private sealed class ManualClock : TimeProvider
    {
        private int _seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => _seconds;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddSeconds(_seconds);
        public void Advance(int seconds) => _seconds += seconds;
    }
}
