using System.Runtime.Versioning;
using Google.Protobuf;
using Google.Protobuf.Reflection;

using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Dynamic;
using ROBdk97.ScLocalTelemetry.Models;
using ROBdk97.ScLocalTelemetry.Streaming;
using ROBdk97.ScLocalTelemetry.Fields;
using ROBdk97.ScLocalTelemetry.Protocol;
using ROBdk97.ScLocalTelemetry.Setup;
using Grpc.Core;

var target = typeof(StarCitizenTelemetryClient).Assembly
    .GetCustomAttributes(typeof(TargetFrameworkAttribute), false)
    .Cast<TargetFrameworkAttribute>()
    .Single().FrameworkName;
if (Environment.Version.Major == 10 && target != ".NETCoreApp,Version=v10.0")
    throw new InvalidOperationException($"Expected the net10.0 library, got {target}.");
if (Environment.Version.Major < 10 && target != ".NETStandard,Version=v2.1")
    throw new InvalidOperationException($"Expected the netstandard2.1 library, got {target}.");

using var client = new StarCitizenTelemetryClient();
var profileRoot = Path.Combine(Path.GetTempPath(), "sc-profile-smoke-" + Guid.NewGuid().ToString("N"));
try
{
    var profile = Directory.CreateDirectory(Path.Combine(profileRoot, "USER", "Client", "0", "Profiles", "default"));
    File.WriteAllText(Path.Combine(profile.FullName, "attributes.xml"),
        "<Attributes><Attr name=\"GameTelemetryPassphrase\" value=\"smoke&amp;test\"/></Attributes>");
    var credential = TelemetryProfilePassphrase.Read(new GameChannel("PTU", profileRoot, null));
    if (credential?.Passphrase.Value != "smoke&test")
        throw new InvalidOperationException("Profile credential lookup failed.");
}
finally
{
    if (Directory.Exists(profileRoot)) Directory.Delete(profileRoot, recursive: true);
}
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

using var boundedClient = new StarCitizenTelemetryClient(new StarCitizenTelemetryOptions
{
    Passphrase = "valid internal spaces",
    RpcTimeout = TimeSpan.FromSeconds(1)
}, logger: null);
var details = new ContractTelemetry("id", "Delivery", "Giver", null, 0, 1, null);
var tracked = new TrackedContractTelemetry(7, details);
var (revision, originalDetails) = tracked;
var pending = new TrackedContractTelemetry(8, details) { DetailsRevision = 7 };
if (revision != 7 || originalDetails != details || tracked.DetailsRevision != 7 || tracked.IsPending ||
    !pending.IsPending || new TrackedContractTelemetry(0, null).IsPending)
    throw new InvalidOperationException("Contract revision metadata or existing deconstruction failed.");

using var capture = new MemoryStream();
var protocol = new Sc.Game.Telemetry.V1.TelemetryStreamResponse
{
    Header = new() { Sequence = 42 },
    Vehicle = new() { State = new() { Health = .25f } }
};
await TelemetryCapture.WriteFrameAsync(capture, protocol);
capture.Position = 0;
await foreach (var frame in TelemetryCapture.ReadAsync(capture))
{
    var catalog = TelemetryFieldCatalog.Bundled;
    if (frame.Header.Sequence != 42 || catalog.Find("vehicle.state.health")!
        .Format(catalog.ReadValues(frame)["vehicle.state.health"]) != "25%")
        throw new InvalidOperationException("Public protocol, capture or field catalog failed.");
}

if (args.Length != 0)
{
    if (args.Length != 4 || args[0] != "--mock-address" || args[2] != "--hanging-address")
        throw new ArgumentException("Expected explicit mock addresses.");
    var address = MockAddress(args[1]);
    var hanging = MockAddress(args[3]);
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var ct = timeout.Token;
    var connection = new StarCitizenTelemetryOptions
    {
        Address = address,
        Passphrase = "mock-only",
        ConnectionTimeout = TimeSpan.FromSeconds(1)
    };
    using var network = new StarCitizenTelemetryClient(connection, null);
    if ((await network.GetActionsAsync(ct)).Count != 1 ||
        !(await network.TriggerActionAsync("example", cancellationToken: ct)).IsSuccess)
        throw new InvalidOperationException("Compatibility unary RPCs failed.");
    using var reading = CancellationTokenSource.CreateLinkedTokenSource(ct);
    await using (var stream = network.ReadProtocolTelemetryAsync(reading.Token).GetAsyncEnumerator(reading.Token))
    {
        if (!await stream.MoveNextAsync() || stream.Current.Header.Sequence != 42 ||
            !await stream.MoveNextAsync() || stream.Current.Header.Sequence != 43)
            throw new InvalidOperationException("The initial-response timeout interrupted an established stream.");
        reading.Cancel();
        try { await stream.MoveNextAsync(); throw new InvalidOperationException("Stream cancellation was ignored."); }
        catch (OperationCanceledException) when (reading.IsCancellationRequested) { }
    }
    await using (var live = new TelemetrySession(connection, DynamicTelemetrySchema.Bundled))
    {
        await live.StartAsync(ct);
        await foreach (var update in live.WatchAsync(ct))
        {
            if (update.ProtocolFrame is null) continue;
            if (update.ProtocolFrame.Header.Sequence != 42 || update.DynamicFrame is null ||
                update.Snapshot.Actions?.Count != 1)
                throw new InvalidOperationException("Compatibility shared session failed.");
            break;
        }
    }
    if (target == ".NETStandard,Version=v2.1")
    {
        using var waiting = new StarCitizenTelemetryClient(new()
        {
            Address = hanging,
            ConnectionTimeout = TimeSpan.FromMilliseconds(100),
            RpcTimeout = null
        }, null);
        await ExpectStatus(() => waiting.GetActionsAsync(ct), StatusCode.Unavailable);
    }
    using var bounded = new StarCitizenTelemetryClient(new()
    {
        Address = hanging,
        RpcTimeout = TimeSpan.FromMilliseconds(100)
    }, null);
    await ExpectStatus(() => bounded.GetActionsAsync(ct), StatusCode.DeadlineExceeded);
    using var canceled = new CancellationTokenSource();
    var pendingTrigger = bounded.TriggerActionAsync("example", cancellationToken: canceled.Token);
    canceled.Cancel();
    try { await pendingTrigger; throw new InvalidOperationException("Unary cancellation was ignored."); }
    catch (OperationCanceledException) when (canceled.IsCancellationRequested) { }
}

Console.WriteLine($"Compatibility smoke passed: runtime {Environment.Version}, library {target}.");

static Uri MockAddress(string text)
{
    var uri = new Uri(text);
    if (uri.Host != "127.0.0.1" || uri.Port == 2942 || uri.Scheme != "http")
        throw new ArgumentException("Only explicit non-game loopback mock ports are allowed.");
    return uri;
}

static async Task ExpectStatus(Func<Task> action, StatusCode expected)
{
    try { await action(); throw new InvalidOperationException($"Expected gRPC {expected}."); }
    catch (RpcException error) when (error.StatusCode == expected) { }
}
