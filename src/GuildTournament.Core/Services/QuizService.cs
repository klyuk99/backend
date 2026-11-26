using GuildTournament.Core.Enums;
using GuildTournament.Core.Models;
namespace GuildTournament.Core.Services;

public sealed class QuizService
{
    public static int GetTimeLimit(QuizDifficulty difficulty, ChampionType champion)
    {
        int seconds = difficulty switch
        {
            QuizDifficulty.Easy => 30,
            QuizDifficulty.Medium => 25,
            QuizDifficulty.Risk => 20,
            _ => throw new ArgumentOutOfRangeException(nameof(difficulty))
        };
        return seconds + (champion == ChampionType.Scientist ? 8 : 0);
    }

    public QuizResult Evaluate(QuizQuestion question, ChampionType champion, int? answerIndex, TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(elapsed));
        if (answerIndex is int index && (index < 0 || index >= question.Options.Count))
            throw new ArgumentOutOfRangeException(nameof(answerIndex));
        bool timeout = elapsed.TotalSeconds >= GetTimeLimit(question.Difficulty, champion);
        bool correct = !timeout && answerIndex == question.CorrectIndex;
        return (question.Difficulty, correct) switch
        {
            (QuizDifficulty.Easy, true) => new(true, false, 1, 0, 0),
            (QuizDifficulty.Medium, true) => new(true, false, 1, 1, 0),
            (QuizDifficulty.Risk, true) => new(true, false, 2, 0, 0),
            (QuizDifficulty.Easy, false) => new(false, timeout, 0, 0, 2),
            (QuizDifficulty.Medium, false) => new(false, timeout, 0, 0, 3),
            (QuizDifficulty.Risk, false) => new(false, timeout, -1, 0, 4),
            _ => throw new ArgumentOutOfRangeException(nameof(question))
        };
    }

    public void ApplyResources(Player player, QuizResult result)
    {
        player.Seals = Math.Max(0, player.Seals + result.SealDelta);
        player.Scrolls += result.ScrollDelta;
    }

    public IReadOnlyList<int> GetFiftyFiftyOptions(QuizQuestion question, ChampionType champion, Random? random = null)
    {
        if (champion != ChampionType.Scientist)
            throw new InvalidOperationException("Only Scientist can use this hint.");
        var wrong = Enumerable.Range(0, question.Options.Count).Where(i => i != question.CorrectIndex).ToArray();
        return new[] { question.CorrectIndex, wrong[(random ?? Random.Shared).Next(wrong.Length)] }.OrderBy(i => i).ToArray();
    }
}
