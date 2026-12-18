using GameActionsGenerator;
using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Client;

// Regenerates GameActions.cs from the game's ListTriggerableActions response. Never triggers actions.
string? output = null, version = null, executableVersion = null, channel = null;
var address = StarCitizenTelemetryClient.DefaultAddress;
var check = false;
for (var i = 0; i < args.Length; i++)
{
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
    switch (args[i])
    {
        case "--output": output = Next(); break;
        case "--version": version = Next(); break;
        case "--executable-version": executableVersion = Next(); break;
        case "--channel": channel = Next(); break;
        case "--address": address = new Uri(Next()); break;
        case "--check": check = true; break;
        default:
            Console.Error.WriteLine(
                "Usage: GameActionsGenerator --output <GameActions.cs> [--version <x.y.z> | --executable-version <x.y.z>] [--channel <name>] [--address <uri>] [--check]");
            return 2;
    }
}

if (output is null)
{
    Console.Error.WriteLine("--output is required.");
    return 2;
}

if ((version is not null && executableVersion is not null) ||
    (version is not null && !GameActionsWriter.IsValidVersion(version)) ||
    (executableVersion is not null && !GameActionsWriter.IsValidVersion(executableVersion)) ||
    (channel is not null && !GameActionsWriter.IsValidChannel(channel)))
{
    Console.Error.WriteLine("Specify at most one valid numeric version and a valid channel.");
    return 2;
}

IReadOnlyList<GameAction> actions;
var options = new StarCitizenTelemetryOptions
{
    Address = address,
    Passphrase = Environment.GetEnvironmentVariable("SC_GAME_TELEMETRY_PASSPHRASE")
};
using (var client = new StarCitizenTelemetryClient(options, logger: null))
{
    try
    {
        actions = await client.GetActionsAsync();
    }
    catch (Grpc.Core.RpcException ex)
    {
        Console.Error.WriteLine(
            $"Could not list actions from {address} ({ex.StatusCode}). Check that telemetry is enabled and, " +
            "if required, SC_GAME_TELEMETRY_PASSPHRASE is set.");
        return 1;
    }
}

if (actions.Count == 0)
{
    Console.Error.WriteLine("The game returned no actions; keeping the existing catalog.");
    return 1;
}

var oldNames = GameActions.Known.Select(a => a.Name).ToHashSet(StringComparer.Ordinal);
var newNames = actions.Select(a => a.Name).ToHashSet(StringComparer.Ordinal);
foreach (var added in newNames.Except(oldNames).Order(StringComparer.Ordinal)) Console.WriteLine($"+ {added}");
foreach (var removed in oldNames.Except(newNames).Order(StringComparer.Ordinal)) Console.WriteLine($"- {removed}");
var changedHold = actions.Where(a => GameActions.Known.Any(k => k.Name == a.Name && (k.Holdable != a.Holdable || k.Category != a.Category)));
foreach (var changed in changedHold) Console.WriteLine($"~ {changed.Name} (category={changed.Category}, holdable={changed.Holdable})");

var text = GameActionsWriter.Render(actions, version, executableVersion, channel);
var current = File.Exists(output) ? File.ReadAllText(output).ReplaceLineEndings("\n") : null;
if (current == text || (check && current is not null && GameActionsWriter.HasSameCatalog(current, text)))
{
    Console.WriteLine($"{actions.Count} actions; {output} is up to date.");
    return 0;
}

if (check)
{
    Console.WriteLine($"{actions.Count} actions; {output} is out of date.");
    return 1;
}

File.WriteAllText(output, text);
Console.WriteLine($"{actions.Count} actions written to {output}.");
return 0;
