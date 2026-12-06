using NanoNeuroSchedule.Models;

namespace NanoNeuroSchedule.Services;

/// <summary>
/// Parses custom nanoneuro:// URIs into structured navigation/action commands.
/// Supported examples:
/// - nanoneuro://tasks?folder=学习与研究 (or tag=GE1)
/// - nanoneuro://task/new?title=写周报&amp;folder=项目开发&amp;tag=GE1&amp;planned=2026-12-01&amp;ddl=2026-12-03T18:00&amp;important=true&amp;steps=第一步%0A第二步
/// - nanoneuro://task/complete?id=&lt;guid&gt;
/// - nanoneuro://schedule?date=2026-12-01
/// - nanoneuro://focus?taskId=&lt;guid&gt;&amp;minutes=25&amp;fullscreen=true&amp;topmost=false&amp;autostart=true
/// - nanoneuro://deadline?week=2026-12-01
/// - nanoneuro://settings
/// </summary>
public static class UriNavigationService
{
    public const string Scheme = "nanoneuro";

    public static UriRouteCommand Parse(string rawUri)
    {
        if (string.IsNullOrWhiteSpace(rawUri) || !Uri.TryCreate(rawUri.Trim(), UriKind.Absolute, out var uri))
        {
            return new UriRouteCommand { Action = UriRouteAction.Unknown, RawUri = rawUri ?? string.Empty };
        }

        if (!uri.Scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return new UriRouteCommand { Action = UriRouteAction.Unknown, RawUri = rawUri };
        }

        var host = uri.Host.ToLowerInvariant();
        var path = uri.AbsolutePath.Trim('/').ToLowerInvariant();
        var routeKey = string.IsNullOrEmpty(path) ? host : $"{host}/{path}";

        var action = routeKey switch
        {
            "tasks" => UriRouteAction.OpenTasks,
            "task/new" => UriRouteAction.CreateTask,
            "task/complete" => UriRouteAction.CompleteTask,
            "schedule" => UriRouteAction.OpenSchedule,
            "focus" => UriRouteAction.OpenFocus,
            "deadline" => UriRouteAction.OpenDeadline,
            "settings" => UriRouteAction.OpenSettings,
            _ => UriRouteAction.Unknown
        };

        try
        {
            var parameters = ParseQuery(uri.Query);
            return new UriRouteCommand
            {
                Action = action,
                RawUri = rawUri,
                Parameters = parameters
            };
        }
        catch (UriFormatException)
        {
            return new UriRouteCommand { Action = UriRouteAction.Unknown, RawUri = rawUri };
        }
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(query)) return result;

        var trimmed = query.TrimStart('?');
        foreach (var pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            if (idx < 0)
            {
                result[Uri.UnescapeDataString(pair)] = string.Empty;
            }
            else
            {
                var key = Uri.UnescapeDataString(pair[..idx]);
                var value = Uri.UnescapeDataString(pair[(idx + 1)..].Replace('+', ' '));
                result[key] = value;
            }
        }

        return result;
    }
}
