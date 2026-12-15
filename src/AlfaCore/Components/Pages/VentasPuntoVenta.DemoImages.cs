namespace AlfaCore.Components.Pages;

public partial class VentasPuntoVenta
{
    private static readonly IReadOnlyDictionary<string, string> BazarDemoImages =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["BAZ001"] = ".webp",
            ["BAZ003"] = ".webp",
            ["BAZ005"] = ".webp",
            ["BAZ006"] = ".webp",
            ["BAZ101"] = ".webp",
            ["BAZ102"] = ".webp",
            ["BAZ103"] = ".webp",
            ["BAZ104"] = ".webp",
            ["BAZ105"] = ".webp",
            ["BAZ106"] = ".webp",
            ["BAZ107"] = ".webp",
            ["BAZ202"] = ".webp",
            ["BAZ204"] = ".webp",
            ["BAZ301"] = ".webp",
            ["BAZ302"] = ".webp",
            ["BAZ303"] = ".webp",
            ["BAZ304"] = ".webp",
            ["BAZ305"] = ".webp",
            ["BAZ307"] = ".webp",
            ["BAZ308"] = ".png"
        };

    private static bool TryGetBazarDemoImageUrl(string idArticulo, out string imageUrl)
    {
        var code = (idArticulo ?? string.Empty).Trim();
        if (BazarDemoImages.TryGetValue(code, out var extension))
        {
            imageUrl = $"/images/demos/bazar/{code}{extension}";
            return true;
        }

        imageUrl = string.Empty;
        return false;
    }
}
