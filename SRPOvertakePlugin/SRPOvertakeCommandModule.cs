using AssettoServer.Commands;
using Qmmands;

namespace SRPOvertakePlugin;

public class SRPOvertakeCommandModule : ACModuleBase
{
    private readonly SRPOvertakePlugin _plugin;

    public SRPOvertakeCommandModule(SRPOvertakePlugin plugin)
    {
        _plugin = plugin;
    }

    [Command("overtake", "ot")]
    public void OvertakeCommand()
    {
        var top = _plugin.Leaderboard.GetTop(5);
        if (top.Count == 0)
        {
            Reply("No scores yet. Start driving!");
            return;
        }

        Reply("🏆 Top 5 Overtake Scores:");
        for (int i = 0; i < top.Count; i++)
        {
            Reply($"  {i + 1}. {top[i].Name} — {top[i].Score:N0} pts (x{top[i].MaxCombo:F1})");
        }
    }
}
