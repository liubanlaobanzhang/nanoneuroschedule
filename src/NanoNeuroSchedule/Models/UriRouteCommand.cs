namespace NanoNeuroSchedule.Models;

public enum UriRouteAction
{
    Unknown,
    OpenTasks,
    CreateTask,
    CompleteTask,
    OpenSchedule,
    OpenFocus,
    OpenDeadline,
    OpenSettings
}

public sealed class UriRouteCommand
{
    public UriRouteAction Action { get; init; }
    public string RawUri { get; init; } = string.Empty;
    public Dictionary<string, string> Parameters { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public string? GetParam(string key) =>
        Parameters.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    public bool GetBoolParam(string key, bool defaultValue = false)
    {
        var raw = GetParam(key);
        if (raw is null) return defaultValue;
        return raw.Equals("true", StringComparison.OrdinalIgnoreCase) || raw == "1";
    }

    public int? GetIntParam(string key)
    {
        var raw = GetParam(key);
        return int.TryParse(raw, out var value) ? value : null;
    }

    public Guid? GetGuidParam(string key)
    {
        var raw = GetParam(key);
        return Guid.TryParse(raw, out var value) ? value : null;
    }

    public DateTimeOffset? GetDateTimeOffsetParam(string key)
    {
        var raw = GetParam(key);
        return DateTimeOffset.TryParse(raw, out var value) ? value : null;
    }
}
