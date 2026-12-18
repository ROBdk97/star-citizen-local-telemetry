namespace ROBdk97.ScLocalTelemetry.Models;

/// <summary>High-level game state.</summary>
public enum GameState
{
    /// <summary>The game did not specify a state.</summary>
    Unknown = 0,
    /// <summary>The front end is active.</summary>
    FrontEnd = 1,
    /// <summary>The game is loading.</summary>
    Loading = 2,
    /// <summary>The player is in game.</summary>
    InGame = 3
}

/// <summary>High-level game state and optional diagnostics.</summary>
/// <param name="State">Reported state.</param>
/// <param name="MenuOpen">Whether a menu is open.</param>
/// <param name="GameMode">Reported game mode.</param>
/// <param name="Debug">Diagnostics when supplied.</param>
public sealed record GameTelemetry(GameState State, bool MenuOpen, string GameMode, GameDebugTelemetry? Debug);

/// <summary>Game performance and network diagnostics.</summary>
/// <param name="Fps">Frames per second.</param>
/// <param name="FrameTimeMs">Frame time in milliseconds.</param>
/// <param name="MainThreadMs">Main-thread time in milliseconds.</param>
/// <param name="RenderThreadMs">Render-thread time in milliseconds.</param>
/// <param name="GpuMs">GPU time in milliseconds when supplied.</param>
/// <param name="VideoMemory">Video-memory data when supplied.</param>
/// <param name="Network">Network data when supplied.</param>
/// <param name="Server">Server performance when supplied.</param>
/// <param name="UniverseTimeUnixMilliseconds">Universe time in Unix milliseconds.</param>
/// <param name="ShardId">Shard identifier when supplied.</param>
/// <param name="ShardName">Shard name when supplied.</param>
public sealed record GameDebugTelemetry(float Fps, float FrameTimeMs, float MainThreadMs, float RenderThreadMs,
    float? GpuMs, VideoMemoryTelemetry? VideoMemory, NetworkTelemetry? Network, ServerTelemetry? Server,
    long UniverseTimeUnixMilliseconds, string? ShardId, string? ShardName);

/// <summary>Video-memory use and budget.</summary>
/// <param name="UsedMb">Memory used in MiB (1,048,576 bytes), despite the wire field's MB suffix.</param>
/// <param name="BudgetMb">Memory budget in MiB (1,048,576 bytes), despite the wire field's MB suffix.</param>
public sealed record VideoMemoryTelemetry(uint UsedMb, uint BudgetMb);

/// <summary>Network diagnostics.</summary>
/// <param name="PingMs">Ping in milliseconds.</param>
/// <param name="PacketLossPercent">Packet loss percentage.</param>
/// <param name="BitsPerSecondIn">Incoming bit rate.</param>
/// <param name="BitsPerSecondOut">Outgoing bit rate.</param>
public sealed record NetworkTelemetry(float PingMs, float PacketLossPercent, uint BitsPerSecondIn, uint BitsPerSecondOut);

/// <summary>Server performance diagnostics.</summary>
/// <param name="Fps">Server frames per second.</param>
/// <param name="MinFrameTimeMs">Minimum frame time in milliseconds.</param>
/// <param name="MaxFrameTimeMs">Maximum frame time in milliseconds.</param>
/// <param name="HitchCount">Reported hitch count.</param>
public sealed record ServerTelemetry(float Fps, float MinFrameTimeMs, float MaxFrameTimeMs, uint HitchCount);
