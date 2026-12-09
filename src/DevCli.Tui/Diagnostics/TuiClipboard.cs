using Terminal.Gui.App;

namespace DevCli.Tui.Diagnostics;

/// <summary>
/// Clipboard copy for log text (spec §5). Redaction happens here, before the
/// text leaves the process, so a copied log cannot carry a secret that the
/// saved log file would have stripped. Clipboard access stays behind this
/// seam so tests never touch the real clipboard.
/// </summary>
public static class TuiClipboard
{
    public static bool TryCopy(IApplication app, string? text)
    {
        ArgumentNullException.ThrowIfNull(app);
        IClipboard? clipboard = app.Clipboard;
        return clipboard is not null &&
               TryCopy(text, t => clipboard.TrySetClipboardData(t), clipboard.IsSupported);
    }

    public static bool TryCopy(string? text, Func<string, bool>? setter, bool? supported)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (supported ?? false)
        {
            try
            {
                return setter is not null && setter(TuiRedaction.Redact(text));
            }
            catch
            {
                return false;
            }
        }

        return false;
    }
}
