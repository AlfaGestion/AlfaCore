using System.Globalization;

namespace AlfaCore.Services;

public static class PosPresentacion
{
    /// <summary>El botón de artículo de siempre.</summary>
    public const string Actual = "ACTUAL";
    public const string Color = "COLOR";
    public const string Franja = "FRANJA";
}

/// <summary>Opciones de vista de un punto de venta. Los valores por defecto son el comportamiento de siempre.</summary>
public sealed record PosVistaConfig
{
    public const string InicialTodos = "@TODOS@";

    public string Presentacion { get; init; } = PosPresentacion.Actual;
    public bool MostrarFotos { get; init; } = true;
    public bool BuscarEnTodo { get; init; }
    /// <summary>Fila de grupos y, debajo, los rubros del grupo; si no, solo rubros.</summary>
    public bool NavegarPorGrupos { get; init; }
    /// <summary>El punto de venta tiene su lista Top; si no, usa la general (compartida con Alfa Gestión).</summary>
    public bool TopPropio { get; init; }
    public int TopCapacidad { get; init; } = 40;
    /// <summary>Vacío = como siempre (Top si existe). @TOP@, @TODOS@ o un código de rubro.</summary>
    public string PantallaInicial { get; init; } = string.Empty;
    /// <summary>0 = según el ancho de la pantalla.</summary>
    public int ColumnasArticulos { get; init; }
    public int ColumnasRubros { get; init; }

    public PosVistaConfig Normalizada()
    {
        var presentacion = (Presentacion ?? string.Empty).Trim().ToUpperInvariant();
        return this with
        {
            Presentacion = presentacion is PosPresentacion.Color or PosPresentacion.Franja ? presentacion : PosPresentacion.Actual,
            TopCapacidad = Math.Clamp(TopCapacidad <= 0 ? 40 : TopCapacidad, 1, 200),
            PantallaInicial = (PantallaInicial ?? string.Empty).Trim(),
            ColumnasArticulos = ColumnasArticulos <= 0 ? 0 : Math.Clamp(ColumnasArticulos, 2, 12),
            ColumnasRubros = ColumnasRubros <= 0 ? 0 : Math.Clamp(ColumnasRubros, 2, 12)
        };
    }
}

/// <summary>
/// Colores de la botonera. Se guardan como en V_TA_Rubros.COLOR (color de Windows: rojo en el byte bajo).
/// </summary>
public static class PosColores
{
    public const string TipoRubro = "R";
    public const string TipoArticulo = "A";

    public static string Clave(string tipo, string codigo) => $"{tipo}|{(codigo ?? string.Empty).Trim().ToUpperInvariant()}";

    /// <summary>Excepción del artículo, excepción del rubro o color del maestro de rubros; null si no hay ninguno.</summary>
    public static int? DeArticulo(IReadOnlyDictionary<string, int> excepciones, string idArticulo, string idRubro, int? colorMaestro)
        => excepciones.TryGetValue(Clave(TipoArticulo, idArticulo), out var propio) ? propio : DeRubro(excepciones, idRubro, colorMaestro);

    public static int? DeRubro(IReadOnlyDictionary<string, int> excepciones, string idRubro, int? colorMaestro)
        => excepciones.TryGetValue(Clave(TipoRubro, idRubro), out var propio) ? propio
            : colorMaestro is > 0 ? colorMaestro : null;

    /// <summary>Variables CSS del botón, con texto oscuro o claro según el fondo. Vacío si no hay color.</summary>
    public static string Estilo(int? color)
    {
        if (color is not { } valor || valor < 0)
            return string.Empty;
        var (rojo, verde, azul) = Componentes(valor);
        var texto = (rojo * 299 + verde * 587 + azul * 114) / 1000 >= 150 ? "#172033" : "#ffffff";
        return $"--rubro-color: rgb({rojo}, {verde}, {azul}); --rubro-text: {texto};";
    }

    public static string AHtml(int color)
    {
        var (rojo, verde, azul) = Componentes(color);
        return $"#{rojo:x2}{verde:x2}{azul:x2}";
    }

    public static int? DesdeHtml(string? html)
    {
        var texto = (html ?? string.Empty).Trim().TrimStart('#');
        return texto.Length == 6 && int.TryParse(texto, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF)
            : null;
    }

    private static (int Rojo, int Verde, int Azul) Componentes(int color)
        => (color & 0xFF, (color >> 8) & 0xFF, (color >> 16) & 0xFF);
}
