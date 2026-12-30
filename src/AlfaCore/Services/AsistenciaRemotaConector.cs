using AlfaCore.Models;
using Microsoft.JSInterop;

namespace AlfaCore.Services;

/// <summary>
/// Conectarse a un equipo desde cualquier pantalla (Asistencia remota, panel de Conversaciones): pide la clave
/// (queda registrado), la copia al portapapeles y abre el programa con su link (anydesk:, rustdesk://, teamviewer10://).
/// La clave nunca va dentro del link. Escritorio remoto se resuelve con un .rdp (<see cref="ArchivoRdp"/>).
/// </summary>
public sealed class AsistenciaRemotaConector(IAsistenciaRemotaService svc, IAppUiOperationService uiOps, IJSRuntime js)
{
    /// <summary>Ruta de la pantalla con el cliente (y opcionalmente el equipo y el ticket) ya elegidos.</summary>
    public static string RutaPantalla(IRouteContextService route, string codigoCliente, string? equipo = null, long? idTicket = null)
    {
        var ruta = route.BuildRoute("/tickets/asistencia-remota") + "?cliente=" + Uri.EscapeDataString(codigoCliente.Trim());
        if (!string.IsNullOrWhiteSpace(equipo))
            ruta += "&equipo=" + Uri.EscapeDataString(equipo.Trim());
        if (idTicket is > 0)
            ruta += "&ticket=" + idTicket.Value;
        return ruta;
    }

    public static string SoloId(string? id) => new((id ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray());

    public static string UriPrograma(string programa, string id)
    {
        var limpio = SoloId(id);
        return programa switch
        {
            AsistenciaRemotaProgramas.AnyDesk => "anydesk:" + limpio,
            AsistenciaRemotaProgramas.TeamViewer => "teamviewer10://control?device=" + Uri.EscapeDataString(limpio),
            AsistenciaRemotaProgramas.RustDesk => "rustdesk://connection/new/" + Uri.EscapeDataString(limpio),
            _ => string.Empty
        };
    }

    public static string ArchivoRdp(AsistenciaRemotaEquipoDto equipo)
    {
        var contenido = $"full address:s:{equipo.EscritorioRemoto.Trim()}\r\nadministrative session:i:1\r\nprompt for credentials:i:1\r\nscreen mode id:i:2\r\n";
        return "data:application/x-rdp;charset=utf-8," + Uri.EscapeDataString(contenido);
    }

    public static string NombreArchivoRdp(AsistenciaRemotaEquipoDto equipo)
        => new string(equipo.Nombre.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray()) + ".rdp";

    public static int? TicketParaRegistro(long? idTicket) => idTicket is > 0 and <= int.MaxValue ? (int)idTicket.Value : null;

    /// <summary>Devuelve el mensaje para mostrar (éxito, aviso o error) o null si no hay nada que decir.</summary>
    public async Task<AppUiMessage?> ConectarAsync(string codigoCliente, AsistenciaRemotaEquipoDto equipo, string programa, bool puedeVerClaves, long? idTicket = null)
    {
        var id = SoloId(equipo.Id(programa));
        var uri = UriPrograma(programa, id);
        if (id.Length == 0 || uri.Length == 0)
            return null;

        var ticket = TicketParaRegistro(idTicket);
        var copiada = false;
        if (equipo.TieneClave(programa) && puedeVerClaves)
        {
            var r = await uiOps.RunAsync(() => svc.ObtenerClaveAsync(codigoCliente, equipo.Nombre, programa, AsistenciaRemotaAcciones.Conectar, ticket), "No se pudo obtener la clave.");
            if (!r.Success)
                return r.Feedback;
            copiada = !string.IsNullOrEmpty(r.Value) && await CopiarAsync(r.Value);
        }
        else
        {
            await uiOps.RunAsync(() => svc.RegistrarConexionAsync(codigoCliente, equipo.Nombre, programa, ticket), "No se pudo registrar la conexión.");
        }

        try
        {
            await js.InvokeVoidAsync("open", uri, "_self");
        }
        catch (JSException)
        {
            return Aviso($"No se pudo abrir {AsistenciaRemotaProgramas.Nombre(programa)}. ¿Está instalado en esta computadora?");
        }

        return copiada
            ? Exito($"Abriendo {AsistenciaRemotaProgramas.Nombre(programa)}. La clave quedó copiada: pegala con Ctrl+V cuando la pida.")
            : null;
    }

    public Task RegistrarRdpAsync(string codigoCliente, AsistenciaRemotaEquipoDto equipo, long? idTicket = null)
        => uiOps.RunAsync(() => svc.RegistrarConexionAsync(codigoCliente, equipo.Nombre, AsistenciaRemotaProgramas.EscritorioRemoto, TicketParaRegistro(idTicket)),
            "No se pudo registrar la conexión.");

    public async Task<bool> CopiarAsync(string texto)
    {
        try
        {
            await js.InvokeVoidAsync("navigator.clipboard.writeText", texto);
            return true;
        }
        catch (JSException)
        {
            return false;
        }
    }

    public static AppUiMessage Exito(string mensaje) => new() { Severity = AppUiFeedbackSeverity.Success, Message = mensaje };
    public static AppUiMessage Aviso(string mensaje) => new() { Severity = AppUiFeedbackSeverity.Warning, Message = mensaje };
}
