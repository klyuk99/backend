using GuildTournament.Core.Enums;
namespace GuildTournament.Core.Models;
public sealed class QuizQuestion
{
    public Guid Id { get; }
    public string Text { get; }
    public QuizDifficulty Difficulty { get; }
    public IReadOnlyList<string> Options { get; }
    public int CorrectIndex { get; }
    public QuizQuestion(Guid id, string text, QuizDifficulty difficulty, IEnumerable<string> options, int correctIndex)
    {
        var choices = options.ToArray();
        if (choices.Length != 4 || correctIndex < 0 || correctIndex >= choices.Length)
            throw new ArgumentException("Four options and a valid correct index required.");
        Id = id; Text = text; Difficulty = difficulty;
        Options = Array.AsReadOnly(choices); CorrectIndex = correctIndex;
    }
}
