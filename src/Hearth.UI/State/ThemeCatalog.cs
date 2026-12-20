using Hearth.Core.Models;

namespace Hearth.UI.State;

/// <summary>A built-in color theme: CSS custom property values for dark and light mode. Empty sets mean
/// "use the defaults in hearth.css".</summary>
public sealed record ThemePalette(string Id, string Name, string Description,
    IReadOnlyDictionary<string, string> Dark, IReadOnlyDictionary<string, string> Light)
{
    /// <summary>Colors for the picker's preview: background, panel, accent (dark first, then light).</summary>
    public (string bg, string panel, string accent) Swatch(bool light)
    {
        var vars = light ? Light : Dark;
        var defaults = light ? ThemeCatalog.LightDefaults : ThemeCatalog.DarkDefaults;
        string Get(string name) => vars.TryGetValue(name, out var v) ? v : defaults[name];
        return (Get("--bg"), Get("--bg-2"), Get("--accent"));
    }
}

/// <summary>The themes people can pick in Settings → Appearance. Applied by hearth.js, which sets these
/// properties on the page's root element.</summary>
public static class ThemeCatalog
{
    public const string DefaultId = "hearth";
    /// <summary>The person's own theme (<see cref="ThemeSettings.CustomDark"/> and <see cref="ThemeSettings.CustomLight"/>).</summary>
    public const string CustomId = "custom";

    /// <summary>The colors someone can set in their own theme, in plain words.</summary>
    public static readonly IReadOnlyList<(string Var, string Name)> Editable =
    [
        ("--bg", "Background"), ("--bg-2", "Panels and cards"), ("--bg-3", "Raised and hover"), ("--bg-rail", "Side rail"),
        ("--line", "Lines"), ("--line-strong", "Strong lines"), ("--text", "Text"), ("--muted", "Muted text"),
        ("--accent", "Buttons"), ("--accent-text", "Text on buttons"), ("--brand", "Links and focus"),
    ];

    // Mirrors the defaults in hearth.css: the "Hearth" theme, taken from the flame icon.
    internal static readonly Dictionary<string, string> DarkDefaults = new()
    {
        ["--bg"] = "#120c09", ["--bg-2"] = "#1a120e", ["--bg-3"] = "#241913", ["--bg-rail"] = "#0e0907",
        ["--line"] = "#30221a", ["--line-strong"] = "#463226", ["--text"] = "#f6ede6", ["--muted"] = "#ab978a",
        ["--accent"] = "#cf440c", ["--accent-text"] = "#ffffff", ["--brand"] = "#fa7d10",
    };
    internal static readonly Dictionary<string, string> LightDefaults = new()
    {
        ["--bg"] = "#fffaf5", ["--bg-2"] = "#fbf2ea", ["--bg-3"] = "#f4e5d9", ["--bg-rail"] = "#f7ece2",
        ["--line"] = "#ecdacb", ["--line-strong"] = "#dcc1ad", ["--text"] = "#24150d", ["--muted"] = "#6f5a4c",
        ["--accent"] = "#c2410c", ["--accent-text"] = "#ffffff", ["--brand"] = "#b93c0a",
    };

    private static Dictionary<string, string> Surfaces(string bg, string bg2, string bg3, string rail, string line,
        string lineStrong, string text, string muted) => new()
    {
        ["--bg"] = bg, ["--bg-2"] = bg2, ["--bg-3"] = bg3, ["--bg-rail"] = rail,
        ["--line"] = line, ["--line-strong"] = lineStrong, ["--text"] = text, ["--muted"] = muted,
    };

    private static Dictionary<string, string> With(this Dictionary<string, string> vars, string brand, string accent,
        string accentText = "#ffffff")
    {
        vars["--brand"] = brand; vars["--accent"] = accent; vars["--accent-text"] = accentText;
        return vars;
    }

    private static Dictionary<string, string> Accent(string brand, string accent, string accentText = "#ffffff")
        => new Dictionary<string, string>().With(brand, accent, accentText);

    public static readonly IReadOnlyList<ThemePalette> All =
    [
        new(DefaultId, "Hearth", "Flame orange on warm charcoal", new Dictionary<string, string>(), new Dictionary<string, string>()),
        new("indigo", "Indigo", "Indigo on neutral grays",
            Surfaces("#0e0f11", "#15161a", "#1e2025", "#0b0c0e", "#26282f", "#363944", "#ececf1", "#9396a0").With("#8587ff", "#6366f1"),
            Surfaces("#ffffff", "#f6f6f8", "#ececf0", "#efeff3", "#e3e3e9", "#cfd0d8", "#17181c", "#646872").With("#4f52e0", "#4f46e5")),
        new("ocean", "Ocean", "Cool blues",
            Surfaces("#0b1118", "#111a24", "#1a2633", "#081018", "#1f2c3a", "#2c3e52", "#e6eef7", "#8fa1b5").With("#5aa9ff", "#2f80ed"),
            Surfaces("#ffffff", "#f3f7fb", "#e6eef6", "#eaf1f8", "#d9e3ee", "#c3d1e0", "#122030", "#5a6b7e").With("#1f6fd6", "#1e6fe0")),
        new("forest", "Forest", "Calm greens",
            Surfaces("#0c110e", "#121915", "#1b241e", "#090d0b", "#223028", "#304237", "#e7efe9", "#91a297").With("#4fd18b", "#1f9d61"),
            Surfaces("#ffffff", "#f4f8f5", "#e7efe9", "#ebf2ed", "#dae5dd", "#c3d3c8", "#14201a", "#5b6b61").With("#18804f", "#178a53")),
        new("ember", "Ember", "Deep reds",
            Surfaces("#130a0a", "#1b1010", "#261818", "#0f0808", "#321f1f", "#472c2c", "#f5e9e9", "#aa9494").With("#f87171", "#dc2626"),
            Surfaces("#fffafa", "#fbf1f1", "#f4e4e4", "#f8ecec", "#ecd6d6", "#dcbdbd", "#261010", "#715858").With("#b91c1c", "#b91c1c")),
        new("rose", "Rose", "Soft pinks",
            Surfaces("#120d10", "#1a1317", "#251b21", "#0e0a0c", "#30232b", "#43313c", "#f4e9ee", "#a8939d").With("#ff7aa8", "#e0457b"),
            Surfaces("#fffcfd", "#fbf4f7", "#f3e7ed", "#f7eef2", "#ead9e1", "#dcc4cf", "#26131c", "#735d68").With("#c42f66", "#d13a70")),
        new("grape", "Grape", "Rich purples",
            Surfaces("#100d14", "#17131d", "#211b29", "#0c0a10", "#2a2234", "#3b3049", "#efe9f6", "#9d93ab").With("#b78cff", "#8b5cf6"),
            Surfaces("#fdfcff", "#f7f4fc", "#ede7f7", "#f1ecf9", "#e0d7ee", "#cdc0e2", "#1d1428", "#655a74").With("#7340d9", "#7c3aed")),
        new("graphite", "Graphite", "Monochrome, no color",
            Surfaces("#0f0f0f", "#171717", "#212121", "#0a0a0a", "#292929", "#3a3a3a", "#ededed", "#9a9a9a").With("#e0e0e0", "#e6e6e6", "#111111"),
            Surfaces("#ffffff", "#f6f6f6", "#ececec", "#f0f0f0", "#e2e2e2", "#cdcdcd", "#141414", "#666666").With("#262626", "#1f1f1f")),
        new("paper", "Paper", "Warm cream and ink",
            Surfaces("#16130f", "#1e1a15", "#29241d", "#12100c", "#332d24", "#463e33", "#efe6d8", "#a5998a").With("#e0b264", "#c08a2e", "#1a1408"),
            Surfaces("#fbf7ef", "#f4eee2", "#ebe3d3", "#f1e9da", "#e2d8c4", "#cfc2aa", "#2a241a", "#6e6455").With("#8a5a12", "#96631a")),
        new("contrast", "High contrast", "Maximum readability",
            Surfaces("#000000", "#0a0a0a", "#1a1a1a", "#000000", "#5c5c5c", "#8a8a8a", "#ffffff", "#d4d4d4").With("#ffd60a", "#ffd60a", "#000000"),
            Surfaces("#ffffff", "#ffffff", "#eeeeee", "#f5f5f5", "#6b6b6b", "#3d3d3d", "#000000", "#2e2e2e").With("#0033cc", "#0033cc")),
    ];

    public static ThemePalette Find(string? id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];

    /// <summary>The palette these settings use: a built-in one, or the person's own colors.</summary>
    public static ThemePalette For(ThemeSettings t) => t.Palette == CustomId
        ? new ThemePalette(CustomId, "Custom", "Your own colors", Clean(t.CustomDark), Clean(t.CustomLight))
        : Find(t.Palette);

    /// <summary>Every editable color of <paramref name="p"/> in one mode: its own values over the Hearth defaults.</summary>
    public static Dictionary<string, string> Full(ThemePalette p, bool light)
    {
        var all = new Dictionary<string, string>(light ? LightDefaults : DarkDefaults);
        foreach (var (name, value) in light ? p.Light : p.Dark)
            if (all.ContainsKey(name) && IsHex(value)) all[name] = value.ToLowerInvariant();
        return all;
    }

    /// <summary>Only editable colors with #rrggbb values (what a pasted or saved theme may set).</summary>
    public static Dictionary<string, string> Clean(IReadOnlyDictionary<string, string>? vars) =>
        (vars ?? new Dictionary<string, string>()).Where(kv => Editable.Any(e => e.Var == kv.Key) && IsHex(kv.Value))
            .ToDictionary(kv => kv.Key, kv => kv.Value.ToLowerInvariant());

    /// <summary>The theme as JSON to copy and share: name, dark and light colors (with a custom accent applied).</summary>
    public static string Export(ThemeSettings t, string name)
    {
        var p = For(t);
        Dictionary<string, string> Colors(bool light)
        {
            var all = Full(p, light);
            if (IsHex(t.Accent)) { all["--accent"] = t.Accent!.ToLowerInvariant(); all["--accent-text"] = TextOn(t.Accent!); }
            return all;
        }
        return System.Text.Json.JsonSerializer.Serialize(new { name, dark = Colors(false), light = Colors(true) },
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>A shared theme read back (as <see cref="Export"/> writes it); null when it isn't one.</summary>
    public static (Dictionary<string, string> dark, Dictionary<string, string> light)? Import(string? json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json) || System.Text.Json.Nodes.JsonNode.Parse(json) is not System.Text.Json.Nodes.JsonObject o) return null;
            Dictionary<string, string> Read(string key) => Clean((o[key] as System.Text.Json.Nodes.JsonObject)?
                .Where(kv => kv.Value is System.Text.Json.Nodes.JsonValue).ToDictionary(kv => kv.Key, kv => kv.Value!.ToString()));
            var (dark, light) = (Read("dark"), Read("light"));
            return dark.Count + light.Count == 0 ? null : (dark, light);
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>WCAG contrast ratio of two #rrggbb colors, 1 to 21 (4.5 or more reads well).</summary>
    public static double Contrast(string a, string b)
    {
        static double Channel(int v) { var c = v / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        static double Luminance(string hex)
        {
            var n = Convert.ToInt32(hex[1..], 16);
            return 0.2126 * Channel(n >> 16 & 255) + 0.7152 * Channel(n >> 8 & 255) + 0.0722 * Channel(n & 255);
        }
        if (!IsHex(a) || !IsHex(b)) return 21;
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <summary>Readable text on a color: near-black on light ones, white on dark ones.</summary>
    public static string TextOn(string hex) => Contrast(hex, "#111111") >= Contrast(hex, "#ffffff") ? "#111111" : "#ffffff";

    /// <summary>What hearth.applyTheme needs: the mode, both property sets and the custom accent.</summary>
    public static object ForJs(ThemeSettings t)
    {
        var p = For(t);
        return new
        {
            mode = t.Mode is "light" or "dark" ? t.Mode : "system",
            palette = p.Id,
            accent = IsHex(t.Accent) ? t.Accent : null,
            dark = p.Dark,
            light = p.Light,
        };
    }

    /// <summary>A stable string for "has the theme changed?" checks.</summary>
    public static string Key(ThemeSettings t) =>
        $"{t.Mode}|{t.Palette}|{t.Accent}|{string.Join(",", t.CustomDark.OrderBy(kv => kv.Key))}|{string.Join(",", t.CustomLight.OrderBy(kv => kv.Key))}";

    public static bool IsHex(string? s) =>
        s is { Length: 7 } && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);
}
