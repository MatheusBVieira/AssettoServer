using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace SRPOvertakePlugin;

[ApiController]
public class SRPOvertakeController : ControllerBase
{
    private readonly LeaderboardService _leaderboard;

    public SRPOvertakeController(LeaderboardService leaderboard)
    {
        _leaderboard = leaderboard;
    }

    [HttpGet("/scores")]
    public IActionResult GetScores([FromQuery] int top = 50)
    {
        var entries = _leaderboard.GetTop(top);
        return Ok(entries);
    }

    [HttpGet("/scores/html")]
    public IActionResult GetScoresHtml([FromQuery] int top = 50)
    {
        var entries = _leaderboard.GetTop(top);
        var sb = new StringBuilder();

        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html><head>");
        sb.AppendLine("<meta charset='utf-8'>");
        sb.AppendLine("<title>SRP Overtake Leaderboard</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("body { font-family: 'Segoe UI', Arial, sans-serif; background: #1a1a2e; color: #eee; margin: 0; padding: 20px; }");
        sb.AppendLine("h1 { text-align: center; color: #e94560; text-shadow: 0 0 10px rgba(233,69,96,0.5); }");
        sb.AppendLine("table { width: 100%; max-width: 900px; margin: 20px auto; border-collapse: collapse; }");
        sb.AppendLine("th { background: #16213e; color: #e94560; padding: 12px 16px; text-align: left; font-size: 14px; text-transform: uppercase; }");
        sb.AppendLine("td { padding: 10px 16px; border-bottom: 1px solid #16213e; }");
        sb.AppendLine("tr:hover { background: #16213e; }");
        sb.AppendLine(".rank { color: #e94560; font-weight: bold; font-size: 18px; }");
        sb.AppendLine(".rank-1 { color: #ffd700; text-shadow: 0 0 8px rgba(255,215,0,0.6); }");
        sb.AppendLine(".rank-2 { color: #c0c0c0; text-shadow: 0 0 6px rgba(192,192,192,0.4); }");
        sb.AppendLine(".rank-3 { color: #cd7f32; text-shadow: 0 0 6px rgba(205,127,50,0.4); }");
        sb.AppendLine(".score { color: #0f3460; font-weight: bold; font-size: 16px; color: #e94560; }");
        sb.AppendLine(".combo { color: #53d769; }");
        sb.AppendLine(".time { color: #888; font-size: 12px; }");
        sb.AppendLine("</style>");
        sb.AppendLine("</head><body>");
        sb.AppendLine("<h1>🏆 SRP Overtake Leaderboard</h1>");
        sb.AppendLine("<table>");
        sb.AppendLine("<tr><th>#</th><th>Player</th><th>Score</th><th>Max Combo</th><th>Car</th><th>Date</th></tr>");

        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var rankClass = (i + 1) switch
            {
                1 => "rank rank-1",
                2 => "rank rank-2",
                3 => "rank rank-3",
                _ => "rank"
            };

            sb.AppendLine($"<tr>");
            sb.AppendLine($"  <td class='{rankClass}'>{i + 1}</td>");
            sb.AppendLine($"  <td>{System.Net.WebUtility.HtmlEncode(e.Name)}</td>");
            sb.AppendLine($"  <td class='score'>{e.Score:N0}</td>");
            sb.AppendLine($"  <td class='combo'>x{e.MaxCombo:F1}</td>");
            sb.AppendLine($"  <td>{System.Net.WebUtility.HtmlEncode(e.Car)}</td>");
            sb.AppendLine($"  <td class='time'>{e.Timestamp:yyyy-MM-dd HH:mm}</td>");
            sb.AppendLine($"</tr>");
        }

        if (entries.Count == 0)
        {
            sb.AppendLine("<tr><td colspan='6' style='text-align:center; padding:40px; color:#888;'>No scores yet. Start driving!</td></tr>");
        }

        sb.AppendLine("</table>");
        sb.AppendLine("</body></html>");

        return Content(sb.ToString(), "text/html");
    }
}
