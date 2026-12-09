using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace DevCli.Tui.Ui;

/// <summary>
/// Dark-first palette with a light and a plain (no-color) variant. Every view in
/// a runnable gets the scheme explicitly so rendering never depends on the
/// user's Terminal.Gui configuration.
/// </summary>
public sealed class TuiTheme
{
    private TuiTheme(string name, Scheme baseScheme, Scheme header, Scheme statusBar, Scheme dialog,
        Attribute muted, Attribute success, Attribute warning, Attribute error, Attribute accent, Attribute title)
    {
        Name = name;
        Base = baseScheme;
        Header = header;
        StatusBar = statusBar;
        Dialog = dialog;
        Muted = muted;
        Success = success;
        Warning = warning;
        Error = error;
        Accent = accent;
        Title = title;
    }

    public string Name { get; }

    public Scheme Base { get; }

    public Scheme Header { get; }

    public Scheme StatusBar { get; }

    public Scheme Dialog { get; }

    public Attribute Muted { get; }

    public Attribute Success { get; }

    public Attribute Warning { get; }

    public Attribute Error { get; }

    public Attribute Accent { get; }

    public Attribute Title { get; }

    public static TuiTheme Create(string? name) => NameOf(name) switch
    {
        "light" => Light(),
        "plain" => Plain(),
        _ => Dark(),
    };

    public static string NameOf(string? name) => (name ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "light" => "light",
        "plain" => "plain",
        _ => "dark",
    };

    /// <summary>Applies the scheme to a view and everything below it.</summary>
    public void ApplyTo(View view)
    {
        ArgumentNullException.ThrowIfNull(view);
        view.SetScheme(Base);
        foreach (View child in view.SubViews)
        {
            ApplyTo(child);
        }
    }

    public void ApplyHeader(View view) => view.SetScheme(Header);

    public void ApplyStatusBar(View view) => view.SetScheme(StatusBar);

    public void ApplyDialog(View view)
    {
        ArgumentNullException.ThrowIfNull(view);
        view.SetScheme(Dialog);
        foreach (View child in view.SubViews)
        {
            ApplyTo(child);
        }
    }

    /// <summary>Attribute for a log line, pairing color with a text tag (never color alone).</summary>
    public Attribute LogAttribute(string text, bool isError)
    {
        if (isError)
        {
            return Error;
        }

        if (text.StartsWith("ok ", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("all green", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("succeeded", StringComparison.OrdinalIgnoreCase))
        {
            return Success;
        }

        if (text.StartsWith("warn", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("warning", StringComparison.OrdinalIgnoreCase))
        {
            return Warning;
        }

        if (text.StartsWith("fail", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("error", StringComparison.OrdinalIgnoreCase))
        {
            return Error;
        }

        return text.StartsWith("·", StringComparison.Ordinal) ? Muted : Base.Normal;
    }

    private static Scheme MakeScheme(Attribute normal, Attribute focus, Attribute active, Attribute muted, Attribute disabled)
    {
        return new Scheme
        {
            Normal = normal,
            HotNormal = normal,
            Focus = focus,
            HotFocus = focus,
            Active = active,
            HotActive = active,
            Highlight = active,
            Editable = normal,
            ReadOnly = normal,
            Disabled = disabled,
            Code = normal,
            CodeComment = muted,
            CodeKeyword = active,
            CodeString = normal,
            CodeNumber = normal,
            CodeOperator = normal,
            CodeType = normal,
            CodePreprocessor = muted,
            CodeIdentifier = normal,
            CodeConstant = normal,
            CodePunctuation = muted,
            CodeFunctionName = normal,
        };
    }

    private static TuiTheme Dark()
    {
        Color bg = new(13, 17, 23);
        Color panel = new(22, 27, 34);
        Color fg = new(230, 237, 243);
        Color muted = new(139, 148, 158);
        Color accent = new(88, 166, 255);
        Color accentBg = new(31, 111, 235);
        Color success = new(63, 185, 80);
        Color warning = new(210, 153, 34);
        Color error = new(248, 81, 73);

        Scheme baseScheme = MakeScheme(
            new Attribute(fg, bg),
            new Attribute(Color.Black, accent),
            new Attribute(Color.White, accentBg),
            new Attribute(muted, bg),
            new Attribute(muted, bg));
        Scheme header = MakeScheme(
            new Attribute(Color.White, accentBg),
            new Attribute(Color.Black, fg),
            new Attribute(Color.White, accentBg),
            new Attribute(fg, accentBg),
            new Attribute(muted, accentBg));
        Scheme status = MakeScheme(
            new Attribute(muted, panel),
            new Attribute(Color.White, accentBg),
            new Attribute(Color.White, accentBg),
            new Attribute(muted, panel),
            new Attribute(muted, panel));
        Scheme dialog = MakeScheme(
            new Attribute(fg, panel),
            new Attribute(Color.Black, accent),
            new Attribute(Color.White, accentBg),
            new Attribute(muted, panel),
            new Attribute(muted, panel));

        return new TuiTheme(
            "dark", baseScheme, header, status, dialog,
            new Attribute(muted, bg),
            new Attribute(success, bg),
            new Attribute(warning, bg),
            new Attribute(error, bg),
            new Attribute(accent, bg),
            new Attribute(accent, bg));
    }

    private static TuiTheme Light()
    {
        Color bg = new(246, 248, 250);
        Color panel = new(255, 255, 255);
        Color fg = new(31, 35, 40);
        Color muted = new(110, 119, 129);
        Color accent = new(9, 105, 218);
        Color success = new(26, 127, 55);
        Color warning = new(154, 103, 0);
        Color error = new(207, 34, 46);

        Scheme baseScheme = MakeScheme(
            new Attribute(fg, bg),
            new Attribute(Color.White, accent),
            new Attribute(Color.White, accent),
            new Attribute(muted, bg),
            new Attribute(muted, bg));
        Scheme header = MakeScheme(
            new Attribute(Color.White, accent),
            new Attribute(fg, bg),
            new Attribute(Color.White, accent),
            new Attribute(bg, accent),
            new Attribute(bg, accent));
        Scheme status = MakeScheme(
            new Attribute(muted, panel),
            new Attribute(Color.White, accent),
            new Attribute(Color.White, accent),
            new Attribute(muted, panel),
            new Attribute(muted, panel));
        Scheme dialog = MakeScheme(
            new Attribute(fg, panel),
            new Attribute(Color.White, accent),
            new Attribute(Color.White, accent),
            new Attribute(muted, panel),
            new Attribute(muted, panel));

        return new TuiTheme(
            "light", baseScheme, header, status, dialog,
            new Attribute(muted, bg),
            new Attribute(success, bg),
            new Attribute(warning, bg),
            new Attribute(error, bg),
            new Attribute(accent, bg),
            new Attribute(accent, bg));
    }

    private static TuiTheme Plain()
    {
        Attribute normal = new(Color.None, Color.None);
        Attribute focus = new(Color.Black, Color.Gray);
        Attribute strong = new(Color.White, Color.DarkGray);
        Scheme baseScheme = MakeScheme(normal, focus, strong, normal, normal);
        return new TuiTheme("plain", baseScheme, baseScheme, baseScheme, baseScheme, normal, normal, normal, normal, normal, normal);
    }
}
