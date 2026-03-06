using System.Globalization;
using System.Reflection;
using AssettoServer.Commands;
using AssettoServer.Network.Tcp;
using AssettoServer.Server;
using AssettoServer.Server.Plugin;
using AssettoServer.Shared.Network.Packets.Shared;
using AssettoServer.Shared.Services;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace SRPOvertakePlugin;

public class SRPOvertakePlugin : CriticalBackgroundService, IAssettoServerAutostart
{
    private readonly SRPOvertakeConfiguration _config;
    private readonly EntryCarManager _entryCarManager;
    private readonly LeaderboardService _leaderboard;
    private readonly ChatService _chatService;

    private const string ScorePrefix = "$SRP:";

    public SRPOvertakePlugin(
        SRPOvertakeConfiguration config,
        CSPServerScriptProvider scriptProvider,
        ChatService chatService,
        EntryCarManager entryCarManager,
        LeaderboardService leaderboard,
        IHostApplicationLifetime applicationLifetime) : base(applicationLifetime)
    {
        _config = config;
        _entryCarManager = entryCarManager;
        _leaderboard = leaderboard;
        _chatService = chatService;

        // Deliver Lua script to CSP clients with all configuration values
        var luaPath = Path.Join(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "lua", "overtake.lua");
        var luaScript = File.ReadAllText(luaPath);
        scriptProvider.AddScript(luaScript, "overtake.lua", new Dictionary<string, object>
        {
            ["minSpeedKph"] = config.MinimumSpeedKph,
            ["tooSlowTimeoutSeconds"] = config.TooSlowTimeoutSeconds,
            ["overtakeDistMeters"] = config.OvertakeDistanceMeters,
            ["closeOvertakeDistMeters"] = config.CloseOvertakeDistanceMeters,
            ["baseOvertakePoints"] = config.BaseOvertakePoints,
            ["closeOvertakeMultiplier"] = config.CloseOvertakeMultiplier,
            ["comboDecayPerSecond"] = config.ComboDecayPerSecond,
            ["humanCollisionMultiplierPenalty"] = config.HumanCollisionMultiplierPenalty,
            ["enableUIByDefault"] = config.EnableUIByDefault ? "true" : "false",
            ["overtakeMessages"] = string.Join("|", config.OvertakeMessages),
            ["closeOvertakeMessages"] = string.Join("|", config.CloseOvertakeMessages),
            ["collisionMessages"] = string.Join("|", config.CollisionMessages)
        });

        Log.Information("SRPOvertakePlugin initialized (detection range: {Range}m, min speed: {Speed} kph)",
            config.OvertakeDistanceMeters, config.MinimumSpeedKph);
    }

    internal LeaderboardService Leaderboard => _leaderboard;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _chatService.MessageReceived += OnChatMessage;

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException) { }
        finally
        {
            _chatService.MessageReceived -= OnChatMessage;
        }
    }

    /// <summary>
    /// Intercepts $SRP: chat messages containing final run scores from clients.
    /// Format: $SRP:score:combo:carModel
    /// </summary>
    private void OnChatMessage(ACTcpClient sender, ChatEventArgs args)
    {
        var message = args.Message;
        if (message == null || !message.StartsWith(ScorePrefix)) return;

        args.Cancel = true;

        try
        {
            var payload = message.Substring(ScorePrefix.Length);
            var parts = payload.Split(':');
            if (parts.Length < 2) return;

            if (!long.TryParse(parts[0], out var score) || score <= 0) return;
            if (!float.TryParse(parts[1], CultureInfo.InvariantCulture, out var combo)) combo = 1.0f;
            var car = parts.Length >= 3 ? string.Join(":", parts, 2, parts.Length - 2) : "unknown";

            var steamId = sender.Guid.ToString();
            var playerName = sender.Name ?? "Unknown";

            Log.Information("SRPOvertake: Score from {Name}: {Score} pts (x{Combo:F1}) in {Car}",
                playerName, score, combo, car);

            _leaderboard.TryUpdateScore(steamId, playerName, score, combo, car,
                out bool isNewRecord, out long previousBest);

            if (isNewRecord)
            {
                _entryCarManager.BroadcastPacket(new ChatMessage
                {
                    SessionId = 255,
                    Message = $"\ud83c\udfc6 {playerName} new record: {score:N0} pts!"
                });
            }
            else
            {
                sender.SendPacket(new ChatMessage
                {
                    SessionId = 255,
                    Message = $"Run finished! Score: {score:N0} pts (PB: {previousBest:N0})"
                });
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "SRPOvertake: Failed to parse score from {Name}", sender.Name);
        }
    }
}
