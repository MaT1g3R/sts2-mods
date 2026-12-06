namespace Sts2McpBridge.Config;

public enum BridgeMode
{
    Play = 0,
    Verify = 1
}

public static class BridgeModeExtensions
{
    public static string ToWireString(this BridgeMode mode) => mode switch
    {
        BridgeMode.Verify => "verify",
        _ => "play"
    };

    public static bool TryParse(string? raw, out BridgeMode mode)
    {
        if (string.Equals(raw?.Trim(), "play", StringComparison.OrdinalIgnoreCase))
        {
            mode = BridgeMode.Play;
            return true;
        }

        if (string.Equals(raw?.Trim(), "verify", StringComparison.OrdinalIgnoreCase))
        {
            mode = BridgeMode.Verify;
            return true;
        }

        mode = BridgeMode.Play;
        return false;
    }
}
