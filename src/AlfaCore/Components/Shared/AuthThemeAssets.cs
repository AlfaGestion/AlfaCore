namespace AlfaCore.Components.Shared;

public static class AuthThemeAssets
{
    public static string GetLoginLogo(bool isDarkTheme)
        => isDarkTheme
            ? "/logos/LogoGrandeAzul.png"
            : "/logos/LogoGrandeAzulClaro.png"; // azul sobre fondo claro (antes LogoGrandeNegro.png)
}
