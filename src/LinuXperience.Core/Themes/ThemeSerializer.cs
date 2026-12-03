using System.Text.Json;
using System.Text.Json.Serialization;

namespace LinuXperience.Core.Themes;

public static class ThemeSerializer
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string Serialize(ThemeDefinition theme) => JsonSerializer.Serialize(theme, Options);

    public static bool TryDeserialize(string json, out ThemeDefinition? theme, out string? error)
    {
        theme = null;
        error = null;
        try
        {
            var parsed = JsonSerializer.Deserialize<ThemeDefinition>(json, Options);
            if (parsed is null) { error = "theme.json is empty."; return false; }
            // JSON null values would otherwise leave non-nullable members null.
            parsed.Id ??= "";
            parsed.Name ??= "";
            parsed.Description ??= "";
            parsed.Author ??= "";
            parsed.Mode ??= "";
            parsed.Accent ??= "";
            parsed.Wallpaper ??= "";
            parsed.IconPack ??= "";
            parsed.CursorPack ??= "";
            parsed.Dock ??= new DockSpec();
            parsed.Dock.Position ??= "";
            parsed.Dock.Style ??= "";
            parsed.Typography ??= new TypographySpec();
            parsed.Typography.UiFont ??= "";
            parsed.Typography.MonoFont ??= "";
            theme = parsed;
            return true;
        }
        catch (JsonException ex)
        {
            error = "theme.json is not valid: " + ex.Message;
            return false;
        }
    }
}
