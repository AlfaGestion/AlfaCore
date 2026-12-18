using System.Text;
using AlfaCore.Models;
using Dapper;

namespace AlfaCore.Services;

/// <summary>
/// Arma la consulta de la ventana de consulta (sin base de datos, probada en VentanaConsultaSqlTests). Reproduce
/// Lib_FrmCons3 / ConsultaLike de Alfa Gestión:
/// <list type="bullet">
/// <item>La búsqueda general va contra la primera columna configurada y el código (clientes y proveedores, también
/// el documento).</item>
/// <item>Cada filtro de columna se suma a los anteriores ("búsqueda sobre búsqueda").</item>
/// <item>UsaConsultaLIKE = SI: contiene el texto y los espacios son comodín; si no, empieza con el texto y el * es
/// comodín.</item>
/// <item>Clientes: sin dados de baja y, si el usuario es vendedor (TA_USUARIOS.IdVendedor), solo sus clientes. Los
/// bloqueados se traen marcados: se ven pero no se pueden elegir.</item>
/// </list>
/// Solo se usan columnas que existen en la vista (lista blanca), así un nombre configurado nunca llega como SQL.
/// </summary>
public static class VentanaConsultaSql
{
    public sealed class Definicion
    {
        public string Tipo { get; init; } = string.Empty;
        public string Vista { get; init; } = string.Empty;
        public string CampoClave { get; init; } = string.Empty;
        public string CampoDescripcion { get; init; } = string.Empty;
        public IReadOnlyList<string> ColumnasPorDefecto { get; init; } = [];

        /// <summary>Además de la primera columna configurada, la búsqueda general mira estos campos.</summary>
        public IReadOnlyList<string> BusquedaGeneralExtra { get; init; } = [];

        public string? CampoBaja { get; init; }
        public string? CampoBloqueo { get; init; }
        public string? CampoVendedor { get; init; }
        public string? CampoPuntoPedido { get; init; }
    }

    public static readonly IReadOnlyDictionary<string, Definicion> Definiciones = new Dictionary<string, Definicion>(StringComparer.OrdinalIgnoreCase)
    {
        [VentanaConsultaTipo.Articulos] = new()
        {
            Tipo = VentanaConsultaTipo.Articulos,
            Vista = "V_MA_ARTICULOS",
            CampoClave = "IDARTICULO",
            CampoDescripcion = "DESCRIPCION",
            // Las del CONSULTAS.NTW de Alfa Gestión.
            ColumnasPorDefecto = ["DESCRIPCION", "IDARTICULO", "CodigoArtProveedor", "DescRubro", "FhUltimoCosto", "CODIGOBARRA"],
            BusquedaGeneralExtra = ["IDARTICULO", "CODIGOBARRA"],
            CampoPuntoPedido = "PUNTOPEDIDO"
        },
        [VentanaConsultaTipo.Clientes] = new()
        {
            Tipo = VentanaConsultaTipo.Clientes,
            Vista = "VT_CLIENTES",
            CampoClave = "CODIGO",
            CampoDescripcion = "RAZON_SOCIAL",
            ColumnasPorDefecto = ["RAZON_SOCIAL", "CODIGO", "CONTACTO", "CALLE", "CPOSTAL", "LOCALIDAD"],
            BusquedaGeneralExtra = ["CODIGO", "NUMERO_DOCUMENTO"],
            CampoBaja = "Dada_De_Baja",
            CampoBloqueo = "BLOQUEO",
            CampoVendedor = "IDVENDEDOR"
        },
        [VentanaConsultaTipo.Proveedores] = new()
        {
            Tipo = VentanaConsultaTipo.Proveedores,
            Vista = "VT_PROVEEDORES",
            CampoClave = "CODIGO",
            CampoDescripcion = "RAZON_SOCIAL",
            ColumnasPorDefecto = ["RAZON_SOCIAL", "CODIGO", "NUMERO_DOCUMENTO", "LOCALIDAD"],
            BusquedaGeneralExtra = ["CODIGO", "NUMERO_DOCUMENTO"],
            CampoBaja = "Dada_De_Baja",
            CampoBloqueo = "BLOQUEO"
        }
    };

    public static Definicion Def(string tipo)
        => Definiciones.TryGetValue((tipo ?? string.Empty).Trim(), out var d)
            ? d
            : throw new ArgumentException($"Tipo de consulta desconocido: {tipo}.", nameof(tipo));

    /// <summary>Columna real de la vista: nombre tal como está en la base y si es fecha.</summary>
    public sealed record Campo(string Nombre, bool EsFecha);

    // ---------------------------------------------------------------------------------------------
    // Configuración: "CAMPO:ancho|CAMPO:ancho" en TA_CONFIGURACION CONSULTA-<TIPO>-COLUMNAS
    // ---------------------------------------------------------------------------------------------

    public static string ClaveColumnas(string tipo) => $"CONSULTA-{Def(tipo).Tipo}-COLUMNAS";

    public static List<VentanaConsultaColumna> ParsearColumnas(string? valor)
    {
        var r = new List<VentanaConsultaColumna>();
        foreach (var parte in (valor ?? string.Empty).Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = parte.IndexOf(':');
            var campo = (i < 0 ? parte : parte[..i]).Trim();
            var ancho = i < 0 ? 0 : int.TryParse(parte[(i + 1)..], out var a) ? a : 0;
            if (campo.Length > 0 && !r.Any(c => c.Campo.Equals(campo, StringComparison.OrdinalIgnoreCase)))
                r.Add(new VentanaConsultaColumna { Campo = campo, Ancho = Math.Clamp(ancho, 0, 1200) });
        }
        return r;
    }

    public static string SerializarColumnas(IEnumerable<VentanaConsultaColumna> columnas)
        => string.Join("|", columnas.Select(c => c.Ancho > 0 ? $"{c.Campo}:{c.Ancho}" : c.Campo));

    /// <summary>Columnas que se usan: las configuradas que existen en la vista (con el nombre real); si no queda
    /// ninguna, las de Alfa Gestión por defecto que existan.</summary>
    public static (List<VentanaConsultaColumna> Columnas, bool PorDefecto) ResolverColumnas(Definicion def, IReadOnlyList<VentanaConsultaColumna> configuradas,
        IReadOnlyDictionary<string, Campo> disponibles)
    {
        var validas = configuradas
            .Where(c => disponibles.ContainsKey(c.Campo))
            .Select(c => new VentanaConsultaColumna { Campo = disponibles[c.Campo].Nombre, Ancho = c.Ancho })
            .ToList();
        if (validas.Count > 0)
            return (validas, false);
        var defecto = def.ColumnasPorDefecto
            .Where(disponibles.ContainsKey)
            .Select(c => new VentanaConsultaColumna { Campo = disponibles[c].Nombre })
            .ToList();
        if (defecto.Count == 0 && disponibles.ContainsKey(def.CampoClave))
            defecto.Add(new VentanaConsultaColumna { Campo = disponibles[def.CampoClave].Nombre });
        return (defecto, true);
    }

    // ---------------------------------------------------------------------------------------------
    // Patrones LIKE
    // ---------------------------------------------------------------------------------------------

    /// <summary>Escapa los comodines de SQL Server con corchetes ([%], [_], [[]).</summary>
    public static string EscaparLike(string texto)
    {
        var sb = new StringBuilder(texto.Length + 8);
        foreach (var ch in texto)
        {
            sb.Append(ch switch
            {
                '[' => "[[]",
                '%' => "[%]",
                '_' => "[_]",
                _ => ch.ToString()
            });
        }
        return sb.ToString();
    }

    /// <summary>Contiene: %texto% con los espacios como comodín (como Alfa con UsaConsultaLIKE). Empieza con: texto%
    /// con el * como comodín (como Alfa sin UsaConsultaLIKE).</summary>
    public static string Patron(string texto, bool contiene)
    {
        var t = (texto ?? string.Empty).Trim();
        if (contiene)
        {
            var partes = t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(EscaparLike);
            return "%" + string.Join("%", partes) + "%";
        }
        return string.Join("%", t.Split('*').Select(EscaparLike)) + "%";
    }

    // ---------------------------------------------------------------------------------------------
    // Consulta
    // ---------------------------------------------------------------------------------------------

    public sealed class Consulta
    {
        public string Sql { get; init; } = string.Empty;
        public DynamicParameters Parametros { get; init; } = new();
        public List<VentanaConsultaColumna> Columnas { get; init; } = [];

        /// <summary>Alias de las columnas auxiliares en el resultado.</summary>
        public const string AliasClave = "__Clave";
        public const string AliasDescripcion = "__Descripcion";
        public const string AliasPuntoPedido = "__PuntoPedido";
        public const string AliasBloqueado = "__Bloqueado";
        public static string AliasColumna(int i) => $"__C{i}";
    }

    public static Consulta Armar(Definicion def, IReadOnlyList<VentanaConsultaColumna> columnas, IReadOnlyList<VentanaConsultaFiltro> filtros,
        IReadOnlyDictionary<string, Campo> disponibles, bool contiene, int tope, string? vendedor)
    {
        if (!disponibles.ContainsKey(def.CampoClave))
            throw new InvalidOperationException($"La vista {def.Vista} no tiene la columna {def.CampoClave}.");

        string Col(string campo) => $"[{disponibles[campo].Nombre}]";
        string Texto(string campo) => disponibles[campo].EsFecha
            ? $"CONVERT(nvarchar(30), {Col(campo)}, 103)"
            : $"CONVERT(nvarchar(4000), {Col(campo)})";

        var usadas = columnas.Where(c => disponibles.ContainsKey(c.Campo)).ToList();
        if (usadas.Count == 0)
            usadas = [new VentanaConsultaColumna { Campo = disponibles[def.CampoClave].Nombre }];

        var parametros = new DynamicParameters();
        var select = new List<string> { $"LTRIM(RTRIM({Texto(def.CampoClave)})) AS [{Consulta.AliasClave}]" };
        select.Add(disponibles.ContainsKey(def.CampoDescripcion)
            ? $"LTRIM(RTRIM(ISNULL({Texto(def.CampoDescripcion)}, ''))) AS [{Consulta.AliasDescripcion}]"
            : $"'' AS [{Consulta.AliasDescripcion}]");
        if (def.CampoPuntoPedido is { } pp && disponibles.ContainsKey(pp))
            select.Add($"{Col(pp)} AS [{Consulta.AliasPuntoPedido}]");
        if (def.CampoBloqueo is { } bl && disponibles.ContainsKey(bl))
            select.Add($"CONVERT(bit, ISNULL({Col(bl)}, 0)) AS [{Consulta.AliasBloqueado}]");
        for (var i = 0; i < usadas.Count; i++)
            select.Add($"{Col(usadas[i].Campo)} AS [{Consulta.AliasColumna(i)}]");

        var where = new List<string>();
        if (def.CampoBaja is { } baja && disponibles.ContainsKey(baja))
            where.Add($"ISNULL({Col(baja)}, 0) = 0");
        if (!string.IsNullOrWhiteSpace(vendedor) && def.CampoVendedor is { } cv && disponibles.ContainsKey(cv))
        {
            where.Add($"LTRIM(RTRIM({Col(cv)})) = @Vendedor");
            parametros.Add("Vendedor", vendedor.Trim());
        }

        var n = 0;
        foreach (var f in filtros.Where(f => !string.IsNullOrWhiteSpace(f.Texto)))
        {
            var nombre = $"F{n++}";
            parametros.Add(nombre, Patron(f.Texto, contiene));
            if (string.IsNullOrWhiteSpace(f.Campo))
            {
                // Primera columna configurada (como Alfa) y siempre también la descripción o razón social: si alguien pone
                // el código primero, "al" igual tiene que encontrar "Alfajor" (2026-12-18).
                var campos = new[] { usadas[0].Campo, def.CampoDescripcion }.Concat(def.BusquedaGeneralExtra)
                    .Where(disponibles.ContainsKey)
                    .Select(c => disponibles[c].Nombre)
                    .Distinct(StringComparer.OrdinalIgnoreCase);
                where.Add("(" + string.Join(" OR ", campos.Select(c => $"{Texto(c)} LIKE @{nombre}")) + ")");
            }
            else if (disponibles.ContainsKey(f.Campo))
            {
                where.Add($"{Texto(f.Campo)} LIKE @{nombre}");
            }
        }

        parametros.Add("Tope", Math.Clamp(tope, 1, 5000) + 1);
        var sql = $"SELECT TOP (@Tope) {string.Join(", ", select)} FROM dbo.[{def.Vista}] WITH (NOLOCK)"
            + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : string.Empty)
            + $" ORDER BY {Col(usadas[0].Campo)};";
        return new Consulta { Sql = sql, Parametros = parametros, Columnas = usadas };
    }
}
