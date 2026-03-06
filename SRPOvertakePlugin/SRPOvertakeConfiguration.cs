namespace SRPOvertakePlugin;

public class SRPOvertakeConfiguration
{
    public string LeaderboardName { get; init; } = "Default";
    public int MinimumSpeedKph { get; init; } = 80;
    public int TooSlowTimeoutSeconds { get; init; } = 3;
    public float OvertakeDistanceMeters { get; init; } = 15f;
    public float CloseOvertakeDistanceMeters { get; init; } = 5f;
    public bool EnableUIByDefault { get; init; } = true;
    public int BaseOvertakePoints { get; init; } = 100;
    public int CloseOvertakeMultiplier { get; init; } = 3;
    public float ComboDecayPerSecond { get; init; } = 0.1f;
    public float HumanCollisionMultiplierPenalty { get; init; } = 0.5f;

    public List<string> CollisionMessages { get; init; } = new()
    {
        "Collision!",
        "Oops!",
        "Crashed!"
    };

    public List<string> OvertakeMessages { get; init; } = new()
    {
        "Overtake!",
        "Nice!",
        "Clean!"
    };

    public List<string> CloseOvertakeMessages { get; init; } = new()
    {
        "Close Overtake!",
        "Near Miss!",
        "Too Close!"
    };
}
