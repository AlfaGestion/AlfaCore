namespace AlfaCore.Models;

public static class ParteHoraEstadoKeys
{
    public const string Borrador = "BORRADOR";
    public const string Presentado = "PRESENTADO";
    public const string Aprobado = "APROBADO";
    public const string Rechazado = "RECHAZADO";

    public static readonly string[] Editables = [Borrador, Presentado];
    public static readonly string[] All = [Borrador, Presentado, Aprobado, Rechazado];
}

public static class ParteHoraTipoTrabajoKeys
{
    public const string Soporte = "SOPORTE";
    public const string Desarrollo = "DESARROLLO";
    public const string Implementacion = "IMPLEMENTACION";
    public const string Capacitacion = "CAPACITACION";
    public const string Reunion = "REUNION";
    public const string Viaje = "VIAJE";
    public const string Interno = "INTERNO";

    public static readonly string[] All = [Soporte, Desarrollo, Implementacion, Capacitacion, Reunion, Viaje, Interno];
}

/// <summary>
/// De donde salio el parte. CLAUDE/CODEX los graba la API de soporte (sesiones de IA); los de
/// conversaciones y los cargados a mano no tienen Origen grabado y se distinguen por la descripcion.
/// </summary>
public static class ParteHoraOrigenKeys
{
    public const string Manual = "MANUAL";
    public const string Conversacion = "CONVERSACION";
    public const string Claude = "CLAUDE";
    public const string Codex = "CODEX";
    /// <summary>Filtro: Claude o Codex.</summary>
    public const string Ia = "IA";

    public static readonly string[] All = [Manual, Conversacion, Claude, Codex];
}

public sealed class PartesHorasFilters
{
    public string Texto { get; set; } = string.Empty;
    public DateTime? FechaDesde { get; set; } = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
    public DateTime? FechaHasta { get; set; } = DateTime.Today;
    public string ClienteCodigo { get; set; } = string.Empty;
    public string IdTecnico { get; set; } = string.Empty;
    public string Usuario { get; set; } = string.Empty;
    public string Estado { get; set; } = string.Empty;
    public string TipoTrabajo { get; set; } = string.Empty;
    public string Origen { get; set; } = string.Empty;
    public long? IdTicket { get; set; }
    public bool SoloFacturables { get; set; }
    public bool SoloExcedentes { get; set; }
    public int PageNumber { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

public class ParteHoraGridItemDto
{
    public long IdParteHora { get; set; }
    public DateTime Fecha { get; set; }
    public string ClienteCodigo { get; set; } = string.Empty;
    public string ClienteNombre { get; set; } = string.Empty;
    public long? IdTicket { get; set; }
    public string TicketCodigo { get; set; } = string.Empty;
    public string TicketTitulo { get; set; } = string.Empty;
    public string IdTecnico { get; set; } = string.Empty;
    public string TecnicoNombre { get; set; } = string.Empty;
    public string Usuario { get; set; } = string.Empty;
    public string TipoTrabajo { get; set; } = string.Empty;
    public int Minutos { get; set; }
    public decimal Horas => Minutos / 60m;
    public bool Facturable { get; set; }
    public bool Excedente { get; set; }
    public string Estado { get; set; } = ParteHoraEstadoKeys.Borrador;
    public string Descripcion { get; set; } = string.Empty;
    public string Origen { get; set; } = ParteHoraOrigenKeys.Manual;
    public DateTime FechaHoraAlta { get; set; }
}

public sealed class ParteHoraDetailDto : ParteHoraGridItemDto
{
    public int? IdContacto { get; set; }
    public string ContactoNombre { get; set; } = string.Empty;
    public decimal? CostoHora { get; set; }
    public string UsuarioAprobacion { get; set; } = string.Empty;
    public DateTime? FechaHoraAprobacion { get; set; }
    public DateTime? FechaHoraModificacion { get; set; }
}

public sealed class ParteHoraSaveRequest
{
    public long? IdParteHora { get; set; }
    public DateTime Fecha { get; set; } = DateTime.Today;
    public string ClienteCodigo { get; set; } = string.Empty;
    public int? IdContacto { get; set; }
    public long? IdTicket { get; set; }
    public string IdTecnico { get; set; } = string.Empty;
    public string Usuario { get; set; } = string.Empty;
    public string TipoTrabajo { get; set; } = ParteHoraTipoTrabajoKeys.Soporte;
    public int Minutos { get; set; } = 60;
    public bool Facturable { get; set; } = true;
    public bool Excedente { get; set; }
    public string Estado { get; set; } = ParteHoraEstadoKeys.Borrador;
    public string Descripcion { get; set; } = string.Empty;
    public string UsuarioAccion { get; set; } = string.Empty;
    /// <summary>
    /// Deja la linea "HORAS" en la actividad del ticket. La API de soporte la apaga cuando reenvia
    /// un parte que ya existe (la sesion de IA lo actualiza varias veces) para no repetirla.
    /// </summary>
    public bool RegistrarActividadTicket { get; set; } = true;
    /// <summary>
    /// Tramo horario real del trabajo (opcional). Lo graban el cierre de conversaciones y la API de
    /// soporte; sirve para avisar cuando dos partes del mismo cliente se superponen.
    /// </summary>
    public DateTime? FechaHoraDesde { get; set; }
    public DateTime? FechaHoraHasta { get; set; }
}

/// <summary>
/// Parte ya cargado (no anulado ni rechazado) cuyo tramo horario se cruza con otro tramo del mismo cliente.
/// </summary>
public sealed class ParteHoraSuperpuestoDto
{
    public long IdParteHora { get; set; }
    public string IdTecnico { get; set; } = string.Empty;
    public string TecnicoNombre { get; set; } = string.Empty;
    public string Origen { get; set; } = string.Empty;
    public string Estado { get; set; } = string.Empty;
    public int Minutos { get; set; }
    public DateTime FechaHoraDesde { get; set; }
    public DateTime FechaHoraHasta { get; set; }
    public string Descripcion { get; set; } = string.Empty;
}

public static class ParteHoraSuperposicion
{
    /// <summary>
    /// Minutos del tramo [desde, hasta] que ya cubren otros tramos. Une los tramos que se pisan
    /// entre si para no descontar dos veces el mismo minuto.
    /// </summary>
    public static int MinutosCubiertos(DateTime desde, DateTime hasta, IEnumerable<(DateTime Desde, DateTime Hasta)> tramos)
    {
        if (hasta <= desde)
            return 0;

        var recortados = tramos
            .Select(t => (Desde: t.Desde < desde ? desde : t.Desde, Hasta: t.Hasta > hasta ? hasta : t.Hasta))
            .Where(t => t.Hasta > t.Desde)
            .OrderBy(t => t.Desde)
            .ToList();

        var total = TimeSpan.Zero;
        DateTime? actualDesde = null;
        var actualHasta = DateTime.MinValue;
        foreach (var t in recortados)
        {
            if (actualDesde is null)
            {
                actualDesde = t.Desde;
                actualHasta = t.Hasta;
            }
            else if (t.Desde <= actualHasta)
            {
                if (t.Hasta > actualHasta)
                    actualHasta = t.Hasta;
            }
            else
            {
                total += actualHasta - actualDesde.Value;
                actualDesde = t.Desde;
                actualHasta = t.Hasta;
            }
        }

        if (actualDesde is not null)
            total += actualHasta - actualDesde.Value;

        return (int)Math.Round(total.TotalMinutes, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Minutos que conviene cargar: lo sugerido menos lo que ya esta cubierto (nunca negativo).
    /// </summary>
    public static int MinutosSinCubrir(int minutosSugeridos, int minutosCubiertos)
        => Math.Max(0, minutosSugeridos - Math.Max(0, minutosCubiertos));
}

public sealed class ParteHoraClienteConfigDto
{
    public string ClienteCodigo { get; set; } = string.Empty;
    public string ClienteNombre { get; set; } = string.Empty;
    public int HorasIncluidasMes { get; set; }
    public int ToleranciaMinutos { get; set; }
    public bool Activa { get; set; } = true;
    public string Observaciones { get; set; } = string.Empty;
}

public sealed class ParteHoraResumenClienteDto
{
    public string ClienteCodigo { get; set; } = string.Empty;
    public string ClienteNombre { get; set; } = string.Empty;
    public int MinutosTrabajados { get; set; }
    public int MinutosFacturables { get; set; }
    public int MinutosExcedentes { get; set; }
    public int MinutosIncluidos { get; set; }
    public int ToleranciaMinutos { get; set; }
    public decimal CostoInterno { get; set; }
    public int Tickets { get; set; }
}

public sealed class ParteHoraResumenTecnicoDto
{
    public string IdTecnico { get; set; } = string.Empty;
    public string TecnicoNombre { get; set; } = string.Empty;
    public int MinutosTrabajados { get; set; }
    public int MinutosFacturables { get; set; }
    public decimal CostoInterno { get; set; }
}

public sealed class ParteHoraDashboardDto
{
    public int MinutosTrabajados { get; set; }
    public int MinutosFacturables { get; set; }
    public int MinutosExcedentes { get; set; }
    public int PartesPendientes { get; set; }
    public List<ParteHoraResumenClienteDto> Clientes { get; set; } = [];
    public List<ParteHoraResumenTecnicoDto> Tecnicos { get; set; } = [];
}

public sealed class ParteHoraTicketOptionDto
{
    public long IdTicket { get; set; }
    public int Numero { get; set; }
    public string CodigoVisible { get; set; } = string.Empty;
    public string Titulo { get; set; } = string.Empty;
    public string ClienteCodigo { get; set; } = string.Empty;
    public string ClienteNombre { get; set; } = string.Empty;
}

public sealed class ParteHoraPersonaOptionDto
{
    public string Tipo { get; set; } = string.Empty;
    public int? IdContacto { get; set; }
    public string Usuario { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string Celular { get; set; } = string.Empty;
    public string ClienteCodigo { get; set; } = string.Empty;
    public string ClienteNombre { get; set; } = string.Empty;
    public string Direccion { get; set; } = string.Empty;
}

public sealed class ParteHoraLookupDto
{
    public List<ParteHoraLookupOptionDto> Tecnicos { get; set; } = [];
    public List<string> Estados { get; set; } = ParteHoraEstadoKeys.All.ToList();
    public List<string> TiposTrabajo { get; set; } = ParteHoraTipoTrabajoKeys.All.ToList();
}

public sealed class ParteHoraLookupOptionDto
{
    public string Codigo { get; set; } = string.Empty;
    public string Titulo { get; set; } = string.Empty;
    public string Subtitulo { get; set; } = string.Empty;
}
