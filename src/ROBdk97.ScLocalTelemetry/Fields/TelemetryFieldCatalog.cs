using System.Collections.ObjectModel;
using System.Globalization;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Dynamic;
using ROBdk97.ScLocalTelemetry.Models;
using Sc.Game.Telemetry.V1;
using Availability = ROBdk97.ScLocalTelemetry.Models.Availability;
using Gauge = ROBdk97.ScLocalTelemetry.Models.Gauge;

namespace ROBdk97.ScLocalTelemetry.Fields;

/// <summary>Schema-derived, AOT-safe telemetry metadata and independent derived readings. Does not use CIG's catalog data.</summary>
public sealed class TelemetryFieldCatalog
{
    private readonly DynamicTelemetrySchema _schema;
    private readonly IReadOnlyDictionary<string, TelemetryField> _byId;

    /// <summary>Builds a catalog from the bundled schema or a selected executable's runtime schema.</summary>
    /// <param name="schema">Schema to describe; null selects the bundled schema.</param>
    public TelemetryFieldCatalog(DynamicTelemetrySchema? schema = null)
    {
        _schema = schema ?? DynamicTelemetrySchema.Bundled;
        var fields = new List<TelemetryField>();
        Visit(_schema.Response, "", fields, new HashSet<string>(StringComparer.Ordinal));
        AddDerived(fields);
        Fields = fields.AsReadOnly();
        _byId = new ReadOnlyDictionary<string, TelemetryField>(fields.ToDictionary(field => field.Id, StringComparer.Ordinal));
    }

    /// <summary>Reusable catalog for the bundled schema.</summary>
    public static TelemetryFieldCatalog Bundled { get; } = new();
    /// <summary>All scalar, gauge, availability, repeated and derived field definitions.</summary>
    public IReadOnlyList<TelemetryField> Fields { get; }

    /// <summary>Finds a stable field identifier, or null when absent.</summary>
    /// <param name="id">A protobuf path or derived.* identifier.</param>
    /// <returns>The field definition, or null.</returns>
    public TelemetryField? Find(string id) => _byId.TryGetValue(id, out var field) ? field : null;

    /// <summary>Decodes a protobuf frame once, then reads all catalog values, preserving absent values as null.</summary>
    /// <param name="frame">An original protobuf response.</param>
    /// <returns>Read-only values keyed by stable field identifier.</returns>
    public IReadOnlyDictionary<string, object?> ReadValues(TelemetryStreamResponse frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return ReadValues(DynamicTelemetryDecoder.Decode(_schema.Response, frame.ToByteArray()));
    }

    /// <summary>Reads all values from an already decoded frame, avoiding serialization and decoding.</summary>
    /// <param name="frame">A dynamic frame using this catalog's schema.</param>
    /// <returns>Read-only values keyed by stable field identifier.</returns>
    public IReadOnlyDictionary<string, object?> ReadValues(IReadOnlyDictionary<string, object?> frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return new ReadOnlyDictionary<string, object?>(Fields.ToDictionary(field => field.Id, field => field.Read(frame), StringComparer.Ordinal));
    }

    private static void Visit(MessageDescriptor message, string prefix, List<TelemetryField> fields, HashSet<string> active)
    {
        if (!active.Add(message.FullName)) return;
        foreach (var field in message.Fields.InFieldNumberOrder())
        {
            var id = prefix + field.Name;
            var label = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(field.Name.Replace('_', ' '));
            if (field.FieldType == FieldType.Message)
            {
                if (!field.IsRepeated && field.MessageType.Name is "Gauge" or "Availability")
                {
                    var gauge = field.MessageType.Name == "Gauge";
                    fields.Add(new(id, label, gauge ? TelemetryFieldKind.Gauge : TelemetryFieldKind.Availability,
                        frame => ConvertPair(ReadPath(frame, id), gauge), Rules(id, TelemetryFieldKind.Number), toggle: Toggle(id)));
                }
                Visit(field.MessageType, id + (field.IsRepeated ? "[]." : "."), fields, active);
                continue;
            }
            var kind = field.FieldType switch
            {
                FieldType.Bool => TelemetryFieldKind.Boolean,
                FieldType.String or FieldType.Bytes => TelemetryFieldKind.Text,
                FieldType.Enum => TelemetryFieldKind.Enum,
                FieldType.Float or FieldType.Double => IsRatio(id) ? TelemetryFieldKind.Ratio : TelemetryFieldKind.Number,
                _ => TelemetryFieldKind.Count
            };
            IReadOnlyDictionary<int, string>? states = null;
            if (field.FieldType == FieldType.Enum)
            {
                var names = field.EnumType.Values;
                var common = names[0].Name;
                foreach (var value in names)
                    while (!value.Name.StartsWith(common, StringComparison.Ordinal)) common = common[..^1];
                var start = common.LastIndexOf('_') + 1;
                states = new ReadOnlyDictionary<int, string>(names.GroupBy(value => value.Number)
                    .ToDictionary(group => group.Key, group => group.First().Name[start..]));
            }
            var cycle = id == "actor.state.operator_mode";
            fields.Add(new(id, label, kind, frame => ReadPath(frame, id), Rules(id, kind), states, Toggle(id),
                cycle ? GameActions.SeatGeneral.OperatorModeCycleForward : null,
                cycle ? GameActions.SeatGeneral.OperatorModeCycleBack : null));
        }
        active.Remove(message.FullName);
    }

    private static object? ConvertPair(object? value, bool gauge)
    {
        if (value is not IReadOnlyDictionary<string, object?> pair) return null;
        return gauge
            ? new Gauge(Convert.ToSingle(pair["current"], CultureInfo.InvariantCulture), Convert.ToSingle(pair["max"], CultureInfo.InvariantCulture))
            : new Availability(pair["enabled"] is true, pair["active"] is true);
    }

    private static object? ReadPath(IReadOnlyDictionary<string, object?> frame, string path)
    {
        var dot = path.IndexOf('.');
        var segment = dot < 0 ? path : path[..dot];
        var repeated = segment.EndsWith("[]", StringComparison.Ordinal);
        if (repeated) segment = segment[..^2];
        if (!frame.TryGetValue(segment, out var value)) return null;
        if (dot < 0) return value;
        var rest = path[(dot + 1)..];
        if (repeated && value is IReadOnlyList<object?> values)
            return Array.AsReadOnly(values.Select(item => item is IReadOnlyDictionary<string, object?> nested ? ReadPath(nested, rest) : null).ToArray());
        return value is IReadOnlyDictionary<string, object?> child ? ReadPath(child, rest) : null;
    }

    private static TelemetryDisplayRules Rules(string id, TelemetryFieldKind kind)
    {
        if (kind == TelemetryFieldKind.Ratio)
            return new() { Multiplier = 100, Unit = "%", Precision = 0 };
        var leaf = id[(id.LastIndexOf('.') + 1)..];
        var unit = leaf switch
        {
            "speed" or "vertical_speed_indicator" => "m/s",
            "altitude" or "radar_altitude" or "remaining_distance_m" => "m",
            "heart_rate" => "BPM",
            "body_temperature" or "external_temperature" => "C",
            "gravity" => "G",
            "pressure" => "atm",
            "atmospheric_density" => "kg/m^3",
            "heading" => "deg",
            "used_mb" or "budget_mb" => "MiB",
            "bits_per_second_in" or "bits_per_second_out" => "bit/s",
            "packet_loss_percent" => "%",
            "fps" => "FPS",
            _ => leaf.EndsWith("_ms", StringComparison.Ordinal) && !leaf.EndsWith("unix_ms", StringComparison.Ordinal) ? "ms" : null
        };
        return new()
        {
            Unit = unit,
            Precision = kind is TelemetryFieldKind.Count or TelemetryFieldKind.Boolean ? 0 : 1,
            SentinelMagnitude = leaf is "altitude" or "radar_altitude" ? float.MaxValue : null,
            NumberFormat = leaf == "eta_seconds" ? TelemetryNumberFormat.Duration
                : leaf == "remaining_distance_m" ? TelemetryNumberFormat.Distance : TelemetryNumberFormat.Fixed
        };
    }

    private static bool IsRatio(string id) =>
        id.EndsWith("_ratio", StringComparison.Ordinal) || id.EndsWith("_fuel", StringComparison.Ordinal) ||
        id.StartsWith("vehicle.state.shields.", StringComparison.Ordinal) ||
        id.StartsWith("vehicle.state.flight.instruments.boost.", StringComparison.Ordinal) ||
        id == "vehicle.state.health" || id.StartsWith("force_feedback.", StringComparison.Ordinal);

    private static GameToggle? Toggle(string id)
    {
        var leaf = id[(id.LastIndexOf('.') + 1)..];
        var key = leaf switch
        {
            "lights_enabled" => "lights",
            "landing_gear" => "gear",
            "vtol" => "vtol",
            "ifcs_coupled" => "decoupled",
            "ifcs_g_safe" => "gsafe",
            "ifcs_proximity_assist" => "proximity",
            "ifcs_speed_limiter" => "speedlimiter",
            "ifcs_gravity_compensation" => "gravitycompensation",
            "ifcs_stability" => "stability",
            "ifcs_core" => "ifcscore",
            "ifcs_command_behaviour" => "ifcscommand",
            "ifcs_wind_compensation" => "windcompensation",
            "gimbals_locked" => "gimbalslocked",
            "use_lag_pips" => "lagpips",
            "use_single_pips" => "singlepips",
            "use_fading_pips" => "fadingpips",
            "precision_lines" => "precisionlines",
            "staggered_fire" => "staggeredfire",
            "magnified_ui" => "magnifiedweaponui",
            "open_state" => "doors",
            "lock_state" => "locks",
            "light_amplification" or "flight_light_amplification" => "nightvision",
            _ => id == "vehicle.state.master_mode.mode" ? "mastermode"
                : id == "vehicle.state.power.shield_generators" ? "shields"
                : id == "vehicle.state.power.weapons" ? "weapons" : id == "vehicle.state.power.engines" ? "engines" : null
        };
        return key is null ? null : GameToggles.Known.FirstOrDefault(toggle => toggle.Id == key);
    }

    private static void AddDerived(List<TelemetryField> fields)
    {
        void Add(string id, string label, TelemetryFieldKind kind, Func<IReadOnlyDictionary<string, object?>, object?> read,
            TelemetryDisplayRules? rules = null, GameToggle? toggle = null) =>
            fields.Add(new("derived." + id, label, kind, read, rules ?? Rules(id, kind), toggle: toggle));
        IReadOnlyList<object?>? List(IReadOnlyDictionary<string, object?> frame, string path) => ReadPath(frame, path) as IReadOnlyList<object?>;
        string? Name(object? value) => value is IReadOnlyDictionary<string, object?> location &&
            location.TryGetValue("display_name", out var name) && name is string text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
        Add("location.system", "Star System", TelemetryFieldKind.Text, frame => Name(List(frame, "actor.state.location.hierarchy")?.FirstOrDefault()));
        Add("location.local", "Local Location", TelemetryFieldKind.Text, frame => Name(List(frame, "actor.state.location.hierarchy")?.LastOrDefault()));
        Add("location.jurisdiction", "Jurisdiction", TelemetryFieldKind.Text, frame => Name(ReadPath(frame, "actor.state.location.jurisdiction")));
        Add("weapons.total", "Weapon Count", TelemetryFieldKind.Count, frame => List(frame, "weapons.weapons")?.Count);
        Add("weapons.ready", "Ready Weapons", TelemetryFieldKind.Count, frame => List(frame, "weapons.weapons")?
            .Count(item => item is IReadOnlyDictionary<string, object?> weapon && weapon["ready_to_fire"] is true));
        Add("weapons.preset", "Active Preset", TelemetryFieldKind.Text, frame =>
            ReadPath(frame, "weapons.preset_name") is string text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null);
        foreach (var (name, ordinal) in new[] { ("decoy", 1), ("noise", 2) })
            Add("countermeasures." + name, name == "decoy" ? "Decoy Rounds" : "Noise Rounds", TelemetryFieldKind.Count, frame =>
            {
                var pods = List(frame, "weapons.countermeasures");
                if (pods is null) return null;
                ulong total = 0;
                foreach (var pod in pods.OfType<IReadOnlyDictionary<string, object?>>())
                    if (Convert.ToInt32(pod["type"], CultureInfo.InvariantCulture) == ordinal)
                        total = Math.Min(uint.MaxValue, total + Convert.ToUInt32(pod["amount"], CultureInfo.InvariantCulture));
                return (uint)total;
            });
        foreach (var (name, index) in new[] { ("front", 0), ("back", 1), ("left", 2), ("right", 3) })
            Add("shields." + name, "Shield " + name, TelemetryFieldKind.Ratio,
                frame => List(frame, "vehicle.state.shields.faces") is { } faces && faces.Count > index ? faces[index] : null);
        Add("power.all", "All Power", TelemetryFieldKind.Boolean, frame =>
            ReadPath(frame, "vehicle.state.power") is IReadOnlyDictionary<string, object?> power && power.Values.Any(value => value is bool)
                ? power.Values.OfType<bool>().All(value => value) : null,
            toggle: GameToggles.Known.First(toggle => toggle.Id == "power"));
        Add("light_amplification", "Light Amplification", TelemetryFieldKind.Boolean, frame =>
            ReadPath(frame, "turret.light_amplification") ?? ReadPath(frame, "vehicle.state.flight.settings.flight_light_amplification"),
            toggle: GameToggles.Known.First(toggle => toggle.Id == "nightvision"));
    }
}
