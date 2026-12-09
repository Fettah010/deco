using System.Text.Json;

namespace DevCli.Commands;

/// <summary>
/// Report shaping for `sandbox diagnose` (pure, fixture-tested). The guest
/// writes manifest.json (+ optional tree.json); this turns it into a stable,
/// printable report. Missing fields degrade to empty, never throw.
/// </summary>
public static class SandboxDiagnose
{
    public sealed record CensusWindow(long Hwnd, string Title, long W, long H, long Pid);

    public sealed record AppInfo(long Pid, long Hwnd, string Title, long W, long H);

    public sealed record Report(
        string StartedUtc, string FinishedUtc,
        string User, bool Elevated, string Os,
        string Resolution, int Screens,
        List<CensusWindow> Windows,
        AppInfo? App, bool HasTree);

    public static Report BuildReport(string manifestJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(manifestJson);
            var root = doc.RootElement;
            var windows = new List<CensusWindow>();
            if (root.TryGetProperty("windows", out var ws) && ws.ValueKind == JsonValueKind.Array)
            {
                foreach (var w in ws.EnumerateArray())
                {
                    windows.Add(new CensusWindow(
                        Num(w, "hwnd"), Str(w, "title"),
                        Num(w, "w"), Num(w, "h"), Num(w, "pid")));
                }
            }

            AppInfo? app = null;
            if (root.TryGetProperty("app", out var a) && a.ValueKind == JsonValueKind.Object)
            {
                app = new AppInfo(Num(a, "pid"), Num(a, "hwnd"), Str(a, "title"), Num(a, "w"), Num(a, "h"));
            }

            return new Report(
                Str(root, "startedUtc"), Str(root, "finishedUtc"),
                Str(root, "user"), Bool(root, "elevated"), Str(root, "os"),
                Str(root, "resolution"), Int(root, "screens"),
                windows, app,
                root.TryGetProperty("tree", out var t) && t.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(t.GetString()));
        }
        catch
        {
            return new Report(string.Empty, string.Empty, string.Empty, false, string.Empty,
                string.Empty, 0, [], null, false);
        }
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : 0;

    private static long Num(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Number)
        {
            return 0;
        }

        if (v.TryGetInt64(out long l))
        {
            return l;
        }

        return 0;
    }
}
