namespace Lethen.Core;

/// <summary>A durable user-defined collection with a stable presentation identifier.</summary>
public sealed record HistoryCollection(Guid Id,string Name,string Icon="folder");

