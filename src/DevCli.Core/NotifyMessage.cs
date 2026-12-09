namespace DevCli.Core;

/// <summary>
/// Pure notification target resolution and redaction helpers for <c>ntfy.sh</c>
/// topics and webhook URLs.
/// </summary>
public static class NotifyMessage
{
    public sealed record Request(
        string Target,
        string Title,
        string Message,
        string Priority = "default",
        string? Tags = null,
        string? ClickUrl = null);

    public static string ResolveEndpoint(string topicOrUrl, string ntfyBaseUrl = "https://ntfy.sh")
    {
        if (string.IsNullOrWhiteSpace(topicOrUrl))
        {
            throw new DecoException("Notification topic or webhook URL is required.", "notify-target");
        }

        string trimmed = topicOrUrl.Trim();
        if (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return $"{ntfyBaseUrl.TrimEnd('/')}/{Uri.EscapeDataString(trimmed.TrimStart('/'))}";
    }

    public static bool IsDiscordWebhook(string endpointUrl) =>
        endpointUrl.Contains("discord.com/api/webhooks/", StringComparison.OrdinalIgnoreCase)
        || endpointUrl.Contains("discordapp.com/api/webhooks/", StringComparison.OrdinalIgnoreCase);

    public static string RedactTarget(string? topicOrUrl)
    {
        if (string.IsNullOrWhiteSpace(topicOrUrl))
        {
            return "(none)";
        }

        string trimmed = topicOrUrl.Trim();
        if (trimmed.Length <= 6)
        {
            return "***";
        }

        return trimmed[..4] + "***" + trimmed[^2..];
    }
}
