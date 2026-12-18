using ROBdk97.ScLocalTelemetry.Fields;
using Sc.Game.Telemetry.V1;

namespace TelemetryExplorer;

internal sealed record CatalogRow(string Id, string Label, string Value, string Kind, string Bindings, string States);

internal static class FieldCatalogModel
{
    public static IReadOnlyList<CatalogRow> Read(TelemetryStreamResponse? frame,
        TelemetryDisplaySurface surface = TelemetryDisplaySurface.Title)
    {
        var catalog = TelemetryFieldCatalog.Bundled;
        var values = frame is null ? null : catalog.ReadValues(frame);
        return catalog.Fields.Select(field => new CatalogRow(
            field.Id, field.Label, field.Format(values?[field.Id], surface), field.Kind.ToString(),
            string.Join(", ", new[] { field.Toggle?.OnAction, field.Toggle?.OffAction,
                field.CycleForward, field.CycleBackward }.OfType<string>().Distinct()),
            field.States is null ? "" : string.Join(", ", field.States.Select(state => $"{state.Key}={state.Value}"))))
            .ToArray();
    }
}
