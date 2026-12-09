using System.Text.Json;
using System.Text.Json.Serialization;

namespace LunaDrome.Core.Models;

/// <summary>
/// A shareable LunaDrome theme (#44): a small JSON file with the colors for every surface, an
/// accent and optionally a background. Only "background" is required - every other color left
/// out is worked out from it the same way the Custom theme does.
/// <code>
/// { "format": "lunadrome-theme", "version": 1, "name": "Nightfall", "author": "you",
///   "colors": { "background": "#1E1E2E", "accent": "#CBA6F7", "text": "#CDD6F4" },
///   "backgroundStyle": "Glow", "backgroundStrength": 30 }
/// </code>
/// </summary>
public class ThemeFile
{
    public const string FormatName = "lunadrome-theme";

    public string Format { get; set; } = FormatName;
    public int Version { get; set; } = 1;
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public string Description { get; set; } = "";
    public ThemeFileColors Colors { get; set; } = new();

    /// <summary>Plain / Glow / Stars / NowPlaying; null keeps the user's own background choice.</summary>
    public string? BackgroundStyle { get; set; }
    public int? BackgroundStrength { get; set; }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>The theme in <paramref name="json"/>, or null with the reason in <paramref name="error"/>.</summary>
    public static ThemeFile? Parse(string json, out string? error)
    {
        try
        {
            var theme = JsonSerializer.Deserialize<ThemeFile>(json, Options);
            if (theme == null)
                error = "the file is empty";
            else if (!string.Equals(theme.Format, FormatName, StringComparison.OrdinalIgnoreCase))
                error = $"it isn't a LunaDrome theme (\"format\" should be \"{FormatName}\")";
            else if (string.IsNullOrWhiteSpace(theme.Name))
                error = "it has no \"name\"";
            else if (!IsColor(theme.Colors.Background))
                error = "\"colors.background\" must be a color like \"#1E1E2E\"";
            else
            {
                error = null;
                return theme;
            }
        }
        catch (JsonException ex)
        {
            error = $"it isn't valid JSON ({ex.Message})";
        }
        return null;
    }

    public static bool IsColor(string? value) =>
        value is { Length: 7 or 9 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);
}

/// <summary>"#RRGGBB" (or "#AARRGGBB") per role; null = derived from the background.</summary>
public class ThemeFileColors
{
    public string Background { get; set; } = "#1A1B1E";
    public string? Panel { get; set; }
    public string? Raised { get; set; }
    public string? Hover { get; set; }
    public string? Border { get; set; }
    public string? Text { get; set; }
    public string? TextSecondary { get; set; }
    public string? Accent { get; set; }
    public string? OnAccent { get; set; }
}
