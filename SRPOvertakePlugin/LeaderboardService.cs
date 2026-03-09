using System.Text.Json;
using System.Text.Json.Serialization;
using Serilog;

namespace SRPOvertakePlugin;

public class LeaderboardEntry
{
    [JsonPropertyName("steamId")]
    public string SteamId { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("score")]
    public long Score { get; set; }

    [JsonPropertyName("maxCombo")]
    public float MaxCombo { get; set; }

    [JsonPropertyName("car")]
    public string Car { get; set; } = "";

    [JsonPropertyName("timestamp")]
    public DateTime Timestamp { get; set; }
}

public class AttemptEntry
{
    [JsonPropertyName("steamId")]
    public string SteamId { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("score")]
    public long Score { get; set; }

    [JsonPropertyName("maxCombo")]
    public float MaxCombo { get; set; }

    [JsonPropertyName("car")]
    public string Car { get; set; } = "";

    [JsonPropertyName("timestamp")]
    public DateTime Timestamp { get; set; }
}

public class PlayerHistory
{
    [JsonPropertyName("steamId")]
    public string SteamId { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    // Last 30 attempts, newest first
    [JsonPropertyName("recentAttempts")]
    public List<AttemptEntry> RecentAttempts { get; set; } = new();

    // Top 10 best attempts of all time
    [JsonPropertyName("top10")]
    public List<AttemptEntry> Top10 { get; set; } = new();
}

public class LeaderboardService
{
    private readonly string _bestScoresPath;
    private readonly string _historyPath;
    private readonly object _lock = new();

    // Best score per (steamId, car) combination
    private List<LeaderboardEntry> _bestScores = new();

    // Full history per player
    private Dictionary<string, PlayerHistory> _playerHistories = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public LeaderboardService(SRPOvertakeConfiguration config)
    {
        var dir = Path.Combine(Directory.GetCurrentDirectory(), "score-tracker");
        Directory.CreateDirectory(dir);
        _bestScoresPath = Path.Combine(dir, $"leaderboard_{config.LeaderboardName}.json");
        _historyPath = Path.Combine(dir, $"history_{config.LeaderboardName}.json");
        Load();
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_bestScoresPath))
            {
                var json = File.ReadAllText(_bestScoresPath);
                _bestScores = JsonSerializer.Deserialize<List<LeaderboardEntry>>(json) ?? new();
                Log.Information("SRPOvertake: Loaded {Count} best scores from {Path}", _bestScores.Count, _bestScoresPath);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "SRPOvertake: Failed to load best scores from {Path}", _bestScoresPath);
            _bestScores = new();
        }

        try
        {
            if (File.Exists(_historyPath))
            {
                var json = File.ReadAllText(_historyPath);
                var list = JsonSerializer.Deserialize<List<PlayerHistory>>(json) ?? new();
                _playerHistories = list.ToDictionary(h => h.SteamId);
                Log.Information("SRPOvertake: Loaded history for {Count} players from {Path}", _playerHistories.Count, _historyPath);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "SRPOvertake: Failed to load player history from {Path}", _historyPath);
            _playerHistories = new();
        }
    }

    private void SaveBestScores()
    {
        try
        {
            var json = JsonSerializer.Serialize(_bestScores, JsonOptions);
            File.WriteAllText(_bestScoresPath, json);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "SRPOvertake: Failed to save best scores to {Path}", _bestScoresPath);
        }
    }

    private void SaveHistory()
    {
        try
        {
            var list = _playerHistories.Values.ToList();
            var json = JsonSerializer.Serialize(list, JsonOptions);
            File.WriteAllText(_historyPath, json);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "SRPOvertake: Failed to save player history to {Path}", _historyPath);
        }
    }

    public bool TryUpdateScore(string steamId, string name, long score, float maxCombo, string car, out bool isNewRecord, out long previousBest)
    {
        lock (_lock)
        {
            // --- Best score per (player, car) ---
            var existing = _bestScores.FirstOrDefault(e => e.SteamId == steamId && e.Car == car);
            previousBest = existing?.Score ?? 0;

            if (existing != null)
            {
                if (score > existing.Score)
                {
                    existing.Score = score;
                    existing.Name = name;
                    existing.MaxCombo = maxCombo;
                    existing.Timestamp = DateTime.UtcNow;
                    isNewRecord = true;
                }
                else
                {
                    isNewRecord = false;
                }
            }
            else
            {
                _bestScores.Add(new LeaderboardEntry
                {
                    SteamId = steamId,
                    Name = name,
                    Score = score,
                    MaxCombo = maxCombo,
                    Car = car,
                    Timestamp = DateTime.UtcNow
                });
                isNewRecord = true;
            }

            _bestScores = _bestScores.OrderByDescending(e => e.Score).ToList();
            SaveBestScores();

            // --- Player attempt history ---
            if (!_playerHistories.TryGetValue(steamId, out var history))
            {
                history = new PlayerHistory { SteamId = steamId, Name = name };
                _playerHistories[steamId] = history;
            }

            history.Name = name;

            var attempt = new AttemptEntry
            {
                SteamId = steamId,
                Name = name,
                Score = score,
                MaxCombo = maxCombo,
                Car = car,
                Timestamp = DateTime.UtcNow
            };

            // Newest first, cap at 30
            history.RecentAttempts.Insert(0, attempt);
            if (history.RecentAttempts.Count > 30)
                history.RecentAttempts.RemoveRange(30, history.RecentAttempts.Count - 30);

            // Keep top 10 by score
            history.Top10.Add(attempt);
            history.Top10 = history.Top10.OrderByDescending(a => a.Score).Take(10).ToList();

            SaveHistory();
            return true;
        }
    }

    public List<LeaderboardEntry> GetTop(int count = 50)
    {
        lock (_lock)
        {
            return _bestScores.Take(count).ToList();
        }
    }

    public LeaderboardEntry? GetPlayerEntry(string steamId)
    {
        lock (_lock)
        {
            return _bestScores.FirstOrDefault(e => e.SteamId == steamId);
        }
    }

    public List<PlayerHistory> GetAllPlayerHistories()
    {
        lock (_lock)
        {
            return _playerHistories.Values.OrderBy(h => h.Name).ToList();
        }
    }

    public PlayerHistory? GetPlayerHistory(string steamId)
    {
        lock (_lock)
        {
            return _playerHistories.TryGetValue(steamId, out var h) ? h : null;
        }
    }
}
