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

public class LeaderboardService
{
    private readonly string _filePath;
    private readonly object _lock = new();
    private List<LeaderboardEntry> _entries = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public LeaderboardService(SRPOvertakeConfiguration config)
    {
        var dir = Path.Combine(Directory.GetCurrentDirectory(), "score-tracker");
        Directory.CreateDirectory(dir);
        _filePath = Path.Combine(dir, $"leaderboard_{config.LeaderboardName}.json");
        Load();
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var json = File.ReadAllText(_filePath);
                _entries = JsonSerializer.Deserialize<List<LeaderboardEntry>>(json) ?? new List<LeaderboardEntry>();
                Log.Information("SRPOvertake: Loaded {Count} leaderboard entries from {Path}", _entries.Count, _filePath);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "SRPOvertake: Failed to load leaderboard from {Path}", _filePath);
            _entries = new List<LeaderboardEntry>();
        }
    }

    private void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(_entries, JsonOptions);
            File.WriteAllText(_filePath, json);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "SRPOvertake: Failed to save leaderboard to {Path}", _filePath);
        }
    }

    public bool TryUpdateScore(string steamId, string name, long score, float maxCombo, string car, out bool isNewRecord, out long previousBest)
    {
        lock (_lock)
        {
            var existing = _entries.FirstOrDefault(e => e.SteamId == steamId);
            previousBest = existing?.Score ?? 0;

            if (existing != null)
            {
                if (score > existing.Score)
                {
                    existing.Score = score;
                    existing.Name = name;
                    existing.MaxCombo = maxCombo;
                    existing.Car = car;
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
                _entries.Add(new LeaderboardEntry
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

            _entries = _entries.OrderByDescending(e => e.Score).ToList();
            Save();
            return true;
        }
    }

    public List<LeaderboardEntry> GetTop(int count = 50)
    {
        lock (_lock)
        {
            return _entries.Take(count).ToList();
        }
    }

    public LeaderboardEntry? GetPlayerEntry(string steamId)
    {
        lock (_lock)
        {
            return _entries.FirstOrDefault(e => e.SteamId == steamId);
        }
    }
}
