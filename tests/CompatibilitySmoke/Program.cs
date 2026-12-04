using System.Runtime.Versioning;
using Google.Protobuf;
using Google.Protobuf.Reflection;

using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Dynamic;
using ROBdk97.ScLocalTelemetry.Models;
using ROBdk97.ScLocalTelemetry.Streaming;

var target = typeof(StarCitizenTelemetryClient).Assembly
    .GetCustomAttributes(typeof(TargetFrameworkAttribute), false)
    .Cast<TargetFrameworkAttribute>()
    .Single().FrameworkName;
if (Environment.Version.Major == 10 && target != ".NETStandard,Version=v2.1")
    throw new InvalidOperationException($"Expected the netstandard2.1 library, got {target}.");

using var client = new StarCitizenTelemetryClient();
var schema = DynamicTelemetrySchema.FromExecutable(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
if (!schema.IsFallback || schema.FallbackReason is null)
    throw new InvalidOperationException("The bundled descriptor fallback failed.");
using var dynamicClient = new DynamicTelemetryClient(schema);
await using var session = new TelemetrySession(dynamicSchema: schema);
if (session.Current.Status != TelemetryStreamEventKind.Disconnected)
    throw new InvalidOperationException("The initial session snapshot was not disconnected.");
await using (var updates = session.WatchAsync().GetAsyncEnumerator())
await using (var states = session.WatchStateAsync(snapshot => snapshot.Vehicle?.LightsOn, latestOnly: true).GetAsyncEnumerator())
{
    if (!await updates.MoveNextAsync() || !await states.MoveNextAsync() || states.Current is not null)
        throw new InvalidOperationException("Session watchers did not yield their initial state.");
}

var descriptorPath = Path.Combine(Path.GetTempPath(), "sc-schema-smoke-" + Guid.NewGuid().ToString("N") + ".bin");
var created = false;
try
{
    var file = new FileDescriptorProto
    {
        Name = "sc/game/telemetry/v1/example.proto",
        Package = "sc.game.telemetry.v1",
        Syntax = "proto3",
        MessageType =
        {
            new DescriptorProto
            {
                Name = "TelemetryStreamResponse",
                Field = { new FieldDescriptorProto { Name = "value", Number = 1, Label = FieldDescriptorProto.Types.Label.Optional, Type = FieldDescriptorProto.Types.Type.String } }
            }
        }
    };
    using (var output = new FileStream(descriptorPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
    {
        created = true;
        file.WriteTo(output);
    }
    var extracted = DynamicTelemetrySchema.FromExecutable(descriptorPath);
    if (extracted.IsFallback)
        throw new InvalidOperationException($"Descriptor extraction failed: {extracted.FallbackReason}");
}
finally
{
    if (created) File.Delete(descriptorPath);
}

var vehicle = new VehicleTelemetry("ship", "", "", VehicleType.Spaceship, true, null, null, null, null, null, 0, null)
{
    ReportedHealth = 0
};
var lights = GameToggles.Known.Single(toggle => toggle.Id == "lights");
if (lights.GetState(vehicle) != true || vehicle.ReportedHealth != 0)
    throw new InvalidOperationException("Typed models or toggle state failed.");

Console.WriteLine($"Compatibility smoke passed: runtime {Environment.Version}, library {target}.");
