using System.Globalization;

namespace AlfaCore.Services;

/// <summary>Un posible significado de lo tipeado en el campo Código. Se prueba en orden hasta que uno exista.</summary>
/// <param name="Codigo">Código de artículo o de barras a buscar.</param>
/// <param name="Cantidad">Cantidad implícita (cant*código o peso de balanza); null = la elige el operador.</param>
/// <param name="Precio">Precio/importe implícito del código de balanza; null = el de la lista.</param>
public sealed record CodigoVentaCandidato(string Codigo, decimal? Cantidad = null, decimal? Precio = null);

/// <summary>
/// Interpreta el texto del campo Código de la carga de ventas, como Alfa Gestión
/// (ModGlobal.bas ExisteArticulo): "cant*código", código de barras y código de balanza (TIPOEAN).
/// Es una rutina pura: no toca la base. El llamador prueba los candidatos en orden.
/// </summary>
public static class CargaComprobantesCodigoParser
{
    /// <param name="texto">Lo tipeado o leído con el lector.</param>
    /// <param name="tipoEan">Plantilla TIPOEAN (ej. 0CCCCCPPPPPP); vacío = no interpreta balanza.</param>
    /// <param name="decimalesEan">DECIMALESEAN 0..4: el importe/peso embebido se divide por 10^n.</param>
    public static IReadOnlyList<CodigoVentaCandidato> Interpretar(string? texto, string? tipoEan, int decimalesEan)
    {
        var codigo = (texto ?? "").Trim();
        if (codigo.Length == 0) return [];
        decimal? cantidad = null;
        var posibleBalanza = true;
        var asterisco = codigo.IndexOf('*');
        // Legacy: Len >= 3 y lo anterior al * es un número distinto de 0 → es la cantidad y NO es de balanza.
        if (asterisco >= 0 && codigo.Length >= 3 && Numero(codigo[..asterisco]) is { } c && c != 0)
        {
            cantidad = c;
            codigo = codigo[(asterisco + 1)..].Trim();
            posibleBalanza = false;
            if (codigo.Length == 0) return [];
        }
        var resultado = new List<CodigoVentaCandidato> { new(codigo, cantidad) };
        if (posibleBalanza && Balanza(codigo, tipoEan, decimalesEan) is { } decodificado)
            resultado.Add(decodificado);
        return resultado;
    }

    /// <summary>Decodifica un código de balanza; null si no parece uno o no hay plantilla configurada.</summary>
    public static CodigoVentaCandidato? Balanza(string codigo, string? tipoEan, int decimalesEan)
    {
        var plantilla = (tipoEan ?? "").Trim().ToUpperInvariant();
        if (plantilla.Length == 0 || !EsPosibleBalanza(codigo)) return null;

        var id = codigo;
        var desde = 2;
        var signo = 1;
        if (id.Length == 13 && id[0] == '-') { id = id[1..]; desde = 1; signo = -1; }
        if (id.Length == 13 && id[0] == '0') { desde = 2; signo = 1; }
        if (id.Length == 14 && id[0] == '-') { id = id[1..]; desde = 2; signo = -1; }
        if (id.Length == 12) desde = 1;

        var dec = decimalesEan switch { 1 => 10m, 2 => 100m, 3 => 1000m, 4 => 10000m, _ => 1m };
        decimal? cant = null, precio = null;
        string? art;
        decimal N(int inicio, int largo) => Numero(Mid(id, inicio, largo)) ?? 0m;

        switch (plantilla)
        {
            case "2CCCCCTTTTTT0":
                if (id.Length == 12) precio = N(6, 6) / dec; else if (id.Length == 13) precio = N(7, 6) / dec;
                art = Mid(id, desde, 5); cant = signo; precio *= signo; break;
            case "0CCCCCPPPPPP":
                cant = N(desde + 5, 6) / 1000m * signo; art = Mid(id, desde, 5); break;
            case "0CCCCCTTTTT":
                if (id.Length is 12 or 13) precio = N(5 + desde + 1, 5) / dec;
                art = Mid(id, desde + 1, 5); cant = signo; precio *= signo; break;
            case "CCCCCTTTTTT":
                if (id.Length == 12) precio = N(5 + desde, 6) / dec; else if (id.Length == 13) precio = N(6 + desde, 5) / dec;
                art = Mid(id, desde, 5); cant = signo; precio *= signo; break;
            case "CCCC0TTTTTT":
                art = Mid(id, desde, 4); cant = signo; break;
            case "CCCCCCTTTTT":
                cant = signo; precio = N(6 + desde, 5) / dec; art = Mid(id, desde, 6); break;
            case "CCCCC0PPPPP":
                art = Mid(id, desde, 4); break;
            case "CCCCC0QQQQQ":
                art = Mid(id, desde, 5); break;
            case "CCCCCCPPPPP":
                cant = N(6 + desde, 5) / 1000m * signo; art = Mid(id, desde, 6); break;
            case "CCCCCTTTTT":
                cant = signo; precio = N(6 + desde, 5) / dec; art = Mid(id, 1 + desde, 5); break;
            case "CCCCTTTTT":
                cant = signo; precio = N(6 + desde, 5) / dec; art = Mid(id, 2 + desde, 4); break;
            case "CCCCCCQQQQQ":
                // Legacy multiplica el código por el signo (queda inexistente si es negativo); acá el signo va a la cantidad.
                cant = N(6 + desde, 5) / dec * signo; art = Mid(id, desde, 6); break;
            case "00CCCCPPPPP":
                cant = N(6 + desde, 5) / 1000m * signo; art = Mid(id, desde + 2, 4); break;
            case "00CCCCQQQQQ":
                cant = N(6 + desde, 5) / dec * signo; art = Mid(id, desde + 2, 4); break;
            case "0CCCCCPPPPP":
                cant = N(6 + desde, 5) / 1000m * signo; art = Mid(id, desde + 1, 5); break;
            case "0CCCCCQQQQQ":
                cant = N(6 + desde, 5) / dec * signo; art = Mid(id, desde + 1, 5); break;
            case "7CCCPPPPPP":
                cant = N(6 + desde, 5) / 1000m * signo; art = Mid(id, desde + 1, 3); break;
            case "CCCCCPPPPPP":
                cant = N(6 + desde, 5) / 1000m * signo; art = Mid(id, desde + 1, 5); break;
            default:
                return null; // plantilla no reconocida: se busca el código tal cual
        }
        art = art.Trim();
        if (art.Length == 0) return null;
        return new CodigoVentaCandidato(art, cant is 0 ? null : cant, precio is null or 0 ? null : precio);
    }

    /// <summary>Misma condición del legacy para considerar un código como "de balanza".</summary>
    public static bool EsPosibleBalanza(string codigo)
    {
        var id = codigo.Trim();
        if (id.Length > 12 && id.StartsWith("77", StringComparison.Ordinal)) return false;
        if ((id.Length >= 12 && id.IndexOf('-', Math.Min(1, id.Length)) > 0)
            || id.Contains('.') || id.Contains('/') || id.Contains('$') || id.Contains('*')
            || (id.Length > 1 && id.IndexOf('-', 1) > 0)) return false;
        if (!EsNumerico(id)) return false;
        return (id.Length == 13 && id[0] == '2')
            || (id.Length == 14 && id.StartsWith("-2", StringComparison.Ordinal))
            || (id.Length == 12 && id[0] == '0')
            || (id.Length == 13 && id.StartsWith("-0", StringComparison.Ordinal))
            || (id.Length == 13 && id[0] == '0')
            || (id.Length == 13 && id[0] == '7')
            || id.Length == 12;
    }

    private static bool EsNumerico(string s)
    {
        var inicio = s.StartsWith('-') ? 1 : 0;
        return s.Length > inicio && s.Skip(inicio).All(char.IsAsciiDigit);
    }

    /// <summary>Mid$ de VB: posición 1-based, tolerante a pasarse del largo.</summary>
    private static string Mid(string s, int inicio, int largo)
    {
        if (inicio < 1 || inicio > s.Length) return "";
        return s.Substring(inicio - 1, Math.Min(largo, s.Length - inicio + 1));
    }

    private static decimal? Numero(string texto)
        => decimal.TryParse(texto.Trim().Replace(',', '.'), NumberStyles.Number | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out var n) ? n : null;
}
