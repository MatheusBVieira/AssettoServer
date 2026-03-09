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

    [HttpGet("/scores/history")]
    public IActionResult GetHistory()
    {
        var histories = _leaderboard.GetAllPlayerHistories();
        return Ok(histories);
    }

    [HttpGet("/scores/html")]
    public IActionResult GetScoresHtml([FromQuery] int top = 100)
    {
        var entries = _leaderboard.GetTop(top);
        var sb = new StringBuilder();

        AppendHtmlHead(sb, "SRP Overtake — Best Scores");
        sb.AppendLine("<body>");
        AppendNav(sb, "leaderboard");

        sb.AppendLine("<div class='container'>");
        sb.AppendLine("<h1>🏆 Best Scores per Car</h1>");
        sb.AppendLine("<p class='subtitle'>Melhor pontuação de cada jogador em cada carro</p>");

        // Group by car for visual separation
        var byCar = entries.GroupBy(e => e.Car).OrderByDescending(g => g.Max(e => e.Score));

        foreach (var group in byCar)
        {
            sb.AppendLine($"<h2 class='car-header'>🚗 {System.Net.WebUtility.HtmlEncode(group.Key)}</h2>");
            sb.AppendLine("<table>");
            sb.AppendLine("<tr><th>#</th><th>Jogador</th><th>Pontuação</th><th>Max Combo</th><th>Data</th></tr>");

            var carEntries = group.OrderByDescending(e => e.Score).ToList();
            for (int i = 0; i < carEntries.Count; i++)
            {
                var e = carEntries[i];
                var rankClass = (i + 1) switch
                {
                    1 => "rank rank-1",
                    2 => "rank rank-2",
                    3 => "rank rank-3",
                    _ => "rank"
                };
                sb.AppendLine($"<tr>");
                sb.AppendLine($"  <td class='{rankClass}'>{i + 1}</td>");
                sb.AppendLine($"  <td class='player-name'>{System.Net.WebUtility.HtmlEncode(e.Name)}</td>");
                sb.AppendLine($"  <td class='score'>{e.Score:N0}</td>");
                sb.AppendLine($"  <td class='combo'>x{e.MaxCombo:F1}</td>");
                sb.AppendLine($"  <td class='time'>{e.Timestamp:dd/MM/yyyy HH:mm}</td>");
                sb.AppendLine($"</tr>");
            }

            sb.AppendLine("</table>");
        }

        if (!entries.Any())
        {
            sb.AppendLine("<div class='empty'>Nenhuma pontuação ainda. Começa a dirigir!</div>");
        }

        sb.AppendLine("</div></body></html>");
        return Content(sb.ToString(), "text/html");
    }

    [HttpGet("/scores/html/history")]
    public IActionResult GetHistoryHtml()
    {
        var histories = _leaderboard.GetAllPlayerHistories();
        var sb = new StringBuilder();

        AppendHtmlHead(sb, "SRP Overtake — Histórico de Jogadores");
        sb.AppendLine("<body>");
        AppendNav(sb, "history");

        sb.AppendLine("<div class='container'>");
        sb.AppendLine("<h1>📋 Histórico de Jogadores</h1>");
        sb.AppendLine("<p class='subtitle'>Últimas 30 tentativas e Top 10 melhores de cada jogador</p>");

        if (!histories.Any())
        {
            sb.AppendLine("<div class='empty'>Nenhum histórico ainda. Começa a dirigir!</div>");
        }

        foreach (var player in histories)
        {
            sb.AppendLine($"<div class='player-section'>");
            sb.AppendLine($"  <div class='player-header'>👤 {System.Net.WebUtility.HtmlEncode(player.Name)}</div>");
            sb.AppendLine($"  <div class='player-body'>");

            // Top 10
            sb.AppendLine($"    <div class='history-block'>");
            sb.AppendLine($"      <h3>🥇 Top 10 Melhores</h3>");
            if (player.Top10.Any())
            {
                sb.AppendLine("      <table>");
                sb.AppendLine("        <tr><th>#</th><th>Pontuação</th><th>Max Combo</th><th>Carro</th><th>Data</th></tr>");
                for (int i = 0; i < player.Top10.Count; i++)
                {
                    var a = player.Top10[i];
                    var rankClass = (i + 1) switch { 1 => "rank rank-1", 2 => "rank rank-2", 3 => "rank rank-3", _ => "rank" };
                    sb.AppendLine($"        <tr>");
                    sb.AppendLine($"          <td class='{rankClass}'>{i + 1}</td>");
                    sb.AppendLine($"          <td class='score'>{a.Score:N0}</td>");
                    sb.AppendLine($"          <td class='combo'>x{a.MaxCombo:F1}</td>");
                    sb.AppendLine($"          <td>{System.Net.WebUtility.HtmlEncode(a.Car)}</td>");
                    sb.AppendLine($"          <td class='time'>{a.Timestamp:dd/MM/yyyy HH:mm}</td>");
                    sb.AppendLine($"        </tr>");
                }
                sb.AppendLine("      </table>");
            }
            else
            {
                sb.AppendLine("      <p class='no-data'>Sem dados</p>");
            }
            sb.AppendLine($"    </div>");

            // Last 30
            sb.AppendLine($"    <div class='history-block'>");
            sb.AppendLine($"      <h3>🕐 Últimas {Math.Min(player.RecentAttempts.Count, 30)} Tentativas</h3>");
            if (player.RecentAttempts.Any())
            {
                sb.AppendLine("      <div class='table-scroll'>");
                sb.AppendLine("      <table>");
                sb.AppendLine("        <tr><th>#</th><th>Pontuação</th><th>Max Combo</th><th>Carro</th><th>Data</th></tr>");
                for (int i = 0; i < player.RecentAttempts.Count; i++)
                {
                    var a = player.RecentAttempts[i];
                    sb.AppendLine($"        <tr>");
                    sb.AppendLine($"          <td class='attempt-num'>{i + 1}</td>");
                    sb.AppendLine($"          <td class='score'>{a.Score:N0}</td>");
                    sb.AppendLine($"          <td class='combo'>x{a.MaxCombo:F1}</td>");
                    sb.AppendLine($"          <td>{System.Net.WebUtility.HtmlEncode(a.Car)}</td>");
                    sb.AppendLine($"          <td class='time'>{a.Timestamp:dd/MM/yyyy HH:mm}</td>");
                    sb.AppendLine($"        </tr>");
                }
                sb.AppendLine("      </table>");
                sb.AppendLine("      </div>");
            }
            else
            {
                sb.AppendLine("      <p class='no-data'>Sem dados</p>");
            }
            sb.AppendLine($"    </div>");

            sb.AppendLine($"  </div>"); // player-body
            sb.AppendLine($"</div>"); // player-section
        }

        sb.AppendLine("</div></body></html>");
        return Content(sb.ToString(), "text/html");
    }

    private static void AppendHtmlHead(StringBuilder sb, string title)
    {
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html><head>");
        sb.AppendLine("<meta charset='utf-8'>");
        sb.AppendLine("<meta name='viewport' content='width=device-width, initial-scale=1'>");
        sb.AppendLine($"<title>{System.Net.WebUtility.HtmlEncode(title)}</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("* { box-sizing: border-box; margin: 0; padding: 0; }");
        sb.AppendLine("body { font-family: 'Segoe UI', Arial, sans-serif; background: #1a1a2e; color: #eee; padding: 0; }");
        sb.AppendLine(".container { max-width: 1100px; margin: 0 auto; padding: 20px; }");
        sb.AppendLine("h1 { text-align: center; color: #e94560; text-shadow: 0 0 10px rgba(233,69,96,0.5); font-size: 2em; margin: 20px 0 6px; }");
        sb.AppendLine(".subtitle { text-align: center; color: #888; margin-bottom: 30px; font-size: 0.95em; }");
        sb.AppendLine("h2.car-header { color: #e9a046; margin: 30px 0 10px; font-size: 1.2em; border-left: 4px solid #e9a046; padding-left: 10px; }");
        sb.AppendLine("table { width: 100%; border-collapse: collapse; margin-bottom: 10px; }");
        sb.AppendLine("th { background: #16213e; color: #e94560; padding: 10px 14px; text-align: left; font-size: 13px; text-transform: uppercase; letter-spacing: 0.5px; }");
        sb.AppendLine("td { padding: 9px 14px; border-bottom: 1px solid #1e2a45; font-size: 14px; }");
        sb.AppendLine("tr:hover td { background: #16213e; }");
        sb.AppendLine(".rank { color: #e94560; font-weight: bold; font-size: 16px; }");
        sb.AppendLine(".rank-1 { color: #ffd700; text-shadow: 0 0 8px rgba(255,215,0,0.6); }");
        sb.AppendLine(".rank-2 { color: #c0c0c0; text-shadow: 0 0 6px rgba(192,192,192,0.4); }");
        sb.AppendLine(".rank-3 { color: #cd7f32; text-shadow: 0 0 6px rgba(205,127,50,0.4); }");
        sb.AppendLine(".score { font-weight: bold; color: #e94560; }");
        sb.AppendLine(".combo { color: #53d769; }");
        sb.AppendLine(".time { color: #777; font-size: 12px; }");
        sb.AppendLine(".player-name { font-weight: 600; }");
        sb.AppendLine(".attempt-num { color: #666; }");
        sb.AppendLine("/* Nav */");
        sb.AppendLine("nav { background: #0f172a; padding: 12px 24px; display: flex; gap: 20px; align-items: center; border-bottom: 2px solid #e94560; }");
        sb.AppendLine("nav a { color: #aaa; text-decoration: none; font-size: 14px; font-weight: 600; padding: 6px 14px; border-radius: 6px; transition: all 0.2s; }");
        sb.AppendLine("nav a:hover { color: #eee; background: #16213e; }");
        sb.AppendLine("nav a.active { color: #e94560; background: #1e2a45; }");
        sb.AppendLine("nav .brand { color: #e94560; font-weight: bold; font-size: 16px; margin-right: auto; }");
        sb.AppendLine("/* Player sections */");
        sb.AppendLine(".player-section { background: #16213e; border-radius: 10px; margin-bottom: 24px; overflow: hidden; border: 1px solid #1e2a45; }");
        sb.AppendLine(".player-header { background: #0f172a; padding: 14px 20px; font-weight: bold; font-size: 1.1em; color: #e9a046; border-bottom: 1px solid #1e2a45; }");
        sb.AppendLine(".player-body { display: flex; gap: 0; flex-wrap: wrap; }");
        sb.AppendLine(".history-block { flex: 1; min-width: 320px; padding: 16px; border-right: 1px solid #1e2a45; }");
        sb.AppendLine(".history-block:last-child { border-right: none; }");
        sb.AppendLine(".history-block h3 { color: #e94560; font-size: 0.95em; text-transform: uppercase; letter-spacing: 0.5px; margin-bottom: 12px; }");
        sb.AppendLine(".table-scroll { max-height: 400px; overflow-y: auto; }");
        sb.AppendLine(".no-data { color: #555; font-style: italic; padding: 10px 0; }");
        sb.AppendLine(".empty { text-align: center; padding: 60px; color: #555; font-size: 1.1em; }");
        sb.AppendLine("</style>");
        sb.AppendLine("</head>");
    }

    private static void AppendNav(StringBuilder sb, string activePage)
    {
        sb.AppendLine("<nav>");
        sb.AppendLine("  <span class='brand'>🏁 SRP Overtake</span>");
        sb.AppendLine($"  <a href='/scores/html' class='{(activePage == "leaderboard" ? "active" : "")}'>🏆 Leaderboard</a>");
        sb.AppendLine($"  <a href='/scores/html/history' class='{(activePage == "history" ? "active" : "")}'>📋 Histórico</a>");
        sb.AppendLine("</nav>");
    }
}
