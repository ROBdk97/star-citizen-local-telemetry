using ROBdk97.ScLocalTelemetry.Actions;

namespace TelemetryExplorer;

internal static class MappedActionText
{
    public static string State(GameToggle toggle, bool? state) => state switch
    {
        true => toggle.OnStateLabel,
        false => toggle.OffStateLabel,
        null => "Unknown"
    };

    public static string ToggleButton(GameToggle? toggle, bool? state)
    {
        if (toggle is null || state is null) return "Toggle (state unknown)";
        var target = state.Value ? toggle.OffStateLabel : toggle.OnStateLabel;
        return target is "On" or "Off" ? $"Turn {target}" : $"Switch to {target}";
    }
}
