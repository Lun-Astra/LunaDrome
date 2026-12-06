using LunaDrome.Core.Models;

namespace LunaDrome.Controls;

/// <summary>
/// The theme store's designer themes (#44): well-known editor/terminal palettes as theme files,
/// so they work exactly like a theme someone imports. Colors follow each palette's published
/// values (background / mantle / surface steps, text, a signature accent).
/// </summary>
public static class ThemeLibrary
{
    private static ThemeFile T(string name, string author, string description, string bg, string panel, string raised,
        string hover, string border, string text, string textSecondary, string accent, string onAccent,
        string? backgroundStyle = null, int? strength = null) => new()
    {
        Name = name,
        Author = author,
        Description = description,
        Colors = new ThemeFileColors
        {
            Background = bg, Panel = panel, Raised = raised, Hover = hover, Border = border,
            Text = text, TextSecondary = textSecondary, Accent = accent, OnAccent = onAccent,
        },
        BackgroundStyle = backgroundStyle,
        BackgroundStrength = strength,
    };

    public static readonly IReadOnlyList<ThemeFile> All = new[]
    {
        T("Catppuccin Mocha", "after Catppuccin", "Soft pastel dark with a mauve accent.",
          "#1E1E2E", "#181825", "#313244", "#45475A", "#585B70", "#CDD6F4", "#A6ADC8", "#CBA6F7", "#1E1E2E"),
        T("Catppuccin Latte", "after Catppuccin", "The light Catppuccin flavour.",
          "#EFF1F5", "#E6E9EF", "#CCD0DA", "#BCC0CC", "#ACB0BE", "#4C4F69", "#6C6F85", "#8839EF", "#EFF1F5"),
        T("Gruvbox", "after gruvbox", "Warm retro browns with a golden accent.",
          "#282828", "#1D2021", "#3C3836", "#504945", "#665C54", "#EBDBB2", "#A89984", "#FABD2F", "#282828"),
        T("Tokyo Night", "after Tokyo Night", "Deep blue night with neon-blue highlights.",
          "#1A1B26", "#16161E", "#24283B", "#292E42", "#3B4261", "#C0CAF5", "#9AA5CE", "#7AA2F7", "#1A1B26"),
        T("Rosé Pine", "after Rosé Pine", "Muted purples with a soft rose accent.",
          "#191724", "#13111E", "#26233A", "#2A273F", "#393552", "#E0DEF4", "#908CAA", "#EBBCBA", "#191724"),
        T("Everforest", "after Everforest", "Calm forest greens, easy on the eyes.",
          "#2D353B", "#232A2E", "#343F44", "#3D484D", "#475258", "#D3C6AA", "#9DA9A0", "#A7C080", "#2D353B"),
        T("Kanagawa", "after Kanagawa", "Ink and wave blues from Hokusai's print.",
          "#1F1F28", "#16161D", "#2A2A37", "#363646", "#54546D", "#DCD7BA", "#A6A69C", "#7E9CD8", "#1F1F28"),
        T("One Dark", "after Atom One Dark", "The classic editor dark.",
          "#282C34", "#21252B", "#2C313A", "#333842", "#3E4451", "#ABB2BF", "#7F848E", "#61AFEF", "#282C34"),
        T("Synthwave '84", "after SynthWave '84", "Neon pink on dusk purple, with a glow.",
          "#262335", "#1E1A2E", "#34294F", "#3B3359", "#495495", "#FFFFFF", "#B6B1C9", "#FF7EDB", "#262335", "Glow", 35),
        T("Monokai Pro", "after Monokai Pro", "Charcoal with a warm yellow.",
          "#2D2A2E", "#221F22", "#403E41", "#4A474B", "#5B595C", "#FCFCFA", "#939293", "#FFD866", "#2D2A2E"),
        T("Ayu Mirage", "after ayu", "Dusky blue-grey with an amber accent.",
          "#1F2430", "#1A1F29", "#242936", "#2B3140", "#33415E", "#CCCAC2", "#8A9199", "#FFCC66", "#1F2430"),
        T("GitHub Dark", "after GitHub", "GitHub's dark mode, crisp and neutral.",
          "#0D1117", "#010409", "#161B22", "#21262D", "#30363D", "#E6EDF3", "#8D96A0", "#2F81F7", "#FFFFFF"),
        T("Solarized Dark", "after Solarized", "The Solarized dark base with its yellow.",
          "#002B36", "#00212B", "#073642", "#0B4250", "#2A4F5A", "#EEE8D5", "#93A1A1", "#B58900", "#002B36"),
    };
}
