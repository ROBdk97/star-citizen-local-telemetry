using GameActionsGenerator;
using ROBdk97.ScLocalTelemetry.Actions;

namespace ROBdk97.ScLocalTelemetry.Tests;

public class GameActionsGeneratorTests
{
    [Fact]
    public void RenderingTheKnownCatalogReproducesGameActionsFile()
    {
        var path = Path.Combine(FindRepoRoot(), "src", "ROBdk97.ScLocalTelemetry", "Actions", "GameActions.cs");

        var rendered = GameActionsWriter.Render(GameActions.Known, "5.0.202.10025");

        Assert.True(GameActionsWriter.HasSameCatalog(File.ReadAllText(path).ReplaceLineEndings("\n"), rendered));
    }

    [Fact]
    public void MovedActionsAreGeneratedOnlyInTheirReportedCategory()
    {
        var rendered = GameActionsWriter.Render(GameActions.Known);
        var start = rendered.IndexOf("public static class SpaceshipGeneral", StringComparison.Ordinal);
        var end = rendered.IndexOf("    }\n", start, StringComparison.Ordinal);
        var general = rendered[start..end];
        foreach (var action in GameActions.Known.Where(action => action.Category == GameActions.SeatGeneral.Category))
        {
            Assert.DoesNotContain($"= \"{action.Name}\";", general);
            Assert.Contains($"= \"{action.Name}\";", rendered);
        }
        Assert.DoesNotContain("Compatibility alias", rendered);
    }

    [Fact]
    public void VersionProvenanceIsExplicitAndIndependentOfCatalogComparison()
    {
        GameAction[] actions = [new("v_test", "test", false)];
        var unknown = GameActionsWriter.Render(actions);
        var executable = GameActionsWriter.Render(actions, executableVersion: "4.10.201.48085");
        var supplied = GameActionsWriter.Render(actions, gameVersion: "5.0.202.35026");
        var channel = GameActionsWriter.Render(actions, executableVersion: "4.10.201.48085", channel: "live");

        Assert.StartsWith("// Action names from ListTriggerableActions. Game version unknown.", unknown);
        Assert.StartsWith("// Action names from ListTriggerableActions. Executable file version: 4.10.201.48085 (not verified", executable);
        Assert.StartsWith("// Action names from ListTriggerableActions. User-supplied game version: 5.0.202.35026 (not verified", supplied);
        Assert.True(GameActionsWriter.HasSameCatalog(unknown, executable));
        Assert.True(GameActionsWriter.HasSameCatalog(executable, supplied));
        Assert.Contains("Selected channel: LIVE (not verified by the telemetry service).", channel);
        Assert.True(GameActionsWriter.HasSameCatalog(executable, channel));
        Assert.False(GameActionsWriter.HasSameCatalog(unknown, GameActionsWriter.Render([new("v_other", "test", false)])));
        Assert.False(GameActionsWriter.HasSameCatalog("bad header\n" + unknown, unknown));
        Assert.Throws<ArgumentException>(() => GameActionsWriter.Render(actions, gameVersion: "5.0\n// injected"));
        Assert.Throws<ArgumentException>(() => GameActionsWriter.Render(actions, gameVersion: "5.0\n"));
        Assert.Throws<ArgumentException>(() => GameActionsWriter.Render(actions, "5.0", "4.0"));
        Assert.Throws<ArgumentException>(() => GameActionsWriter.Render(actions, channel: "LIVE\n// injected"));
    }

    [Fact]
    public void RenderHandlesNewCategoriesAndNameCollisions()
    {
        var text = GameActionsWriter.Render(
        [
            new GameAction("v_new-thing", "new.category", true),
            new GameAction("new_thing", "new.category", false),
            new GameAction("v_2d_map", "new.category", false),
            new GameAction("v_flightready", "spaceship_general", false)
        ], "1.0");

        Assert.Contains("public static class NewCategory", text);
        Assert.Contains("public const string NewThing = \"new_thing\";", text);
        Assert.Contains("public const string NewThing2 = \"v_new-thing\";", text);
        Assert.Contains("public const string _2dMap = \"v_2d_map\";", text);
        Assert.Contains("public const string FlightReady = \"v_flightready\";", text);
        Assert.Contains("new(NewCategory.NewThing2, NewCategory.Category, true),", text);
    }

    [Fact]
    public void RenderingEscapesUntrustedNamesInLiteralsAndDocumentation()
    {
        const string actionName = "run\"; public const string Pwned = \"true\n";
        const string category = "cat<&\n";

        var rendered = GameActionsWriter.Render([new(actionName, category, false)]);

        Assert.Contains("Category = \"cat<&\\n\";", rendered);
        Assert.Contains("= \"run\\\"; public const string Pwned = \\\"true\\n\";", rendered);
        Assert.Contains("<c>cat&lt;&amp;&#xA;</c>", rendered);
        Assert.Contains("<c>run\"; public const string Pwned = \"true&#xA;</c>", rendered);
        Assert.DoesNotContain("\npublic const string Pwned =", rendered);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ROBdk97.ScLocalTelemetry.slnx"))) return dir.FullName;
        }

        throw new DirectoryNotFoundException("Repository root not found.");
    }
}
