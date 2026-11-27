using System.Text.Json;
using GuildTournament.Core.Enums;
using GuildTournament.Core.Match;
using GuildTournament.Core.Models;
using Microsoft.Data.Sqlite;

namespace GuildTournament.Api;

internal sealed class GameDatabase(IConfiguration configuration, IHostEnvironment environment)
{
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = configuration["Game:DatabasePath"] ?? Path.Combine(environment.ContentRootPath, "guild-tournament.db"),
        ForeignKeys = true,
        DefaultTimeout = 5
    }.ToString();

    public void Initialize()
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var schema = connection.CreateCommand();
        schema.Transaction = transaction;
        schema.CommandText = """
            CREATE TABLE IF NOT EXISTS questions (
                id TEXT PRIMARY KEY, text TEXT NOT NULL, difficulty INTEGER NOT NULL,
                options TEXT NOT NULL, correct_index INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS players (
                id TEXT PRIMARY KEY, room_id TEXT NOT NULL, name TEXT NOT NULL,
                champion INTEGER NOT NULL, team_id INTEGER, is_bot INTEGER NOT NULL,
                token_hash TEXT UNIQUE
            );
            CREATE TABLE IF NOT EXISTS match_results (
                room_id TEXT PRIMARY KEY, match_id TEXT NOT NULL UNIQUE,
                winner_id TEXT NOT NULL REFERENCES players(id), data TEXT NOT NULL
            );
            """;
        schema.ExecuteNonQuery();

        foreach (var question in PrototypeQuestions.Create())
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO questions (id, text, difficulty, options, correct_index)
                VALUES ($id, $text, $difficulty, $options, $correct)
                ON CONFLICT(id) DO NOTHING;
                """;
            insert.Parameters.AddWithValue("$id", question.Id.ToString());
            insert.Parameters.AddWithValue("$text", question.Text);
            insert.Parameters.AddWithValue("$difficulty", (int)question.Difficulty);
            insert.Parameters.AddWithValue("$options", JsonSerializer.Serialize(question.Options));
            insert.Parameters.AddWithValue("$correct", question.CorrectIndex);
            insert.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public IReadOnlyList<QuizQuestion> GetQuestions()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, text, difficulty, options, correct_index FROM questions ORDER BY id;";
        using var rows = command.ExecuteReader();
        var questions = new List<QuizQuestion>();
        while (rows.Read())
        {
            questions.Add(new QuizQuestion(Guid.Parse(rows.GetString(0)), rows.GetString(1),
                (QuizDifficulty)rows.GetInt32(2), JsonSerializer.Deserialize<string[]>(rows.GetString(3))!,
                rows.GetInt32(4)));
        }
        return questions;
    }

    public void AddPlayers(Guid roomId, IEnumerable<(RoomPlayer Player, string? TokenHash)> players)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach (var (player, tokenHash) in players)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO players (id, room_id, name, champion, team_id, is_bot, token_hash)
                VALUES ($id, $room, $name, $champion, $team, $bot, $token);
                """;
            command.Parameters.AddWithValue("$id", player.MemberId.ToString());
            command.Parameters.AddWithValue("$room", roomId.ToString());
            command.Parameters.AddWithValue("$name", player.Name);
            command.Parameters.AddWithValue("$champion", (int)player.Champion);
            command.Parameters.AddWithValue("$team", (object?)player.TeamId ?? DBNull.Value);
            command.Parameters.AddWithValue("$bot", player.IsBot);
            command.Parameters.AddWithValue("$token", (object?)tokenHash ?? DBNull.Value);
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public (Guid RoomId, Guid MemberId)? FindMember(string tokenHash)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT room_id, id FROM players WHERE token_hash = $token;";
        command.Parameters.AddWithValue("$token", tokenHash);
        using var rows = command.ExecuteReader();
        return rows.Read() ? (Guid.Parse(rows.GetString(0)), Guid.Parse(rows.GetString(1))) : null;
    }

    public void SaveResult(MatchResult result)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO match_results (room_id, match_id, winner_id, data)
            VALUES ($room, $match, $winner, $data)
            ON CONFLICT(room_id) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$room", result.RoomId.ToString());
        command.Parameters.AddWithValue("$match", result.MatchId.ToString());
        command.Parameters.AddWithValue("$winner", result.WinnerId.ToString());
        command.Parameters.AddWithValue("$data", JsonSerializer.Serialize(result));
        command.ExecuteNonQuery();
    }

    public MatchResult? FindResult(Guid roomId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT data FROM match_results WHERE room_id = $room;";
        command.Parameters.AddWithValue("$room", roomId.ToString());
        return command.ExecuteScalar() is string data ? JsonSerializer.Deserialize<MatchResult>(data) : null;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
