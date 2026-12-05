using System.Globalization;
using AlfaCore.Models;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Archivos adjuntos en Consultas con IA (2026-12-05): el usuario suelta un comprobante y pide qué hacer con él.
/// Cada acción reutiliza el lector y la pantalla que ya existen (no hay un segundo lector): se lee, se muestra un
/// resumen en el chat y se abre la pantalla de siempre con el borrador completo para revisar y grabar. La IA nunca
/// graba por su cuenta. Una acción solo se ofrece si el usuario puede entrar a esa pantalla (el menú ya resuelve
/// permiso + módulo contratado) y tiene los permisos propios de la acción.
/// Etapa 1: comprobantes de compra. Próximas: extractos bancarios, liquidaciones de tarjeta, listas de precios.
/// </summary>
public interface IConsultasIaDocumentosService
{
    Task<IReadOnlyList<ConsultasIaAccionDocumentoDto>> GetAccionesAsync(CancellationToken ct = default);
    Task<ConsultasIaDocumentoResultadoDto> ProcesarAsync(string accion, IReadOnlyList<InterfacesCrearAdjuntoRequest> archivos,
        Func<string, Task>? progreso, CancellationToken ct = default);
}

public sealed class ConsultasIaDocumentosService(
    IConsultasIaService consultas,
    IMenuService menu,
    IPermissionService permisos,
    CompraCargaService compras) : IConsultasIaDocumentosService
{
    internal const string RutaCargaCompras = "/compras/carga";
    /// <summary>Recepción documental: el lector de compras sube ahí el archivo antes de leerlo.</summary>
    private const string PermisoRecepcion = "D016004";
    internal const int MaxArchivos = 5;
    private static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");

    public async Task<IReadOnlyList<ConsultasIaAccionDocumentoDto>> GetAccionesAsync(CancellationToken ct = default)
    {
        var acciones = new List<ConsultasIaAccionDocumentoDto>();
        if (await PuedeCargarComprasAsync(ct))
            acciones.Add(new(ConsultasIaAccionesDocumento.CargarCompra, "Cargar comprobante de compra",
                "Factura, nota de crédito o débito, remito u orden de compra de un proveedor (PDF o foto).",
                "bi-receipt", ".pdf,.jpg,.jpeg,.png,.webp,image/*"));
        return acciones;
    }

    public async Task<ConsultasIaDocumentoResultadoDto> ProcesarAsync(string accion, IReadOnlyList<InterfacesCrearAdjuntoRequest> archivos,
        Func<string, Task>? progreso, CancellationToken ct = default)
    {
        await consultas.ControlarAccesoAsync(ct);
        if (archivos.Count is 0 or > MaxArchivos)
            throw new InvalidOperationException($"Adjuntá entre 1 y {MaxArchivos} archivos.");
        return accion switch
        {
            ConsultasIaAccionesDocumento.CargarCompra => await CargarCompraAsync(archivos, progreso, ct),
            _ => throw new InvalidOperationException("Esa acción no está disponible.")
        };
    }

    private async Task<bool> PuedeCargarComprasAsync(CancellationToken ct)
        => await menu.GetNodeByRouteAsync(RutaCargaCompras, ct) is not null && await permisos.HasAccessAsync(PermisoRecepcion, ct);

    // ---- comprobante de compra -----------------------------------------------------------------------------------
    private async Task<ConsultasIaDocumentoResultadoDto> CargarCompraAsync(IReadOnlyList<InterfacesCrearAdjuntoRequest> archivos,
        Func<string, Task>? progreso, CancellationToken ct)
    {
        if (!await PuedeCargarComprasAsync(ct))
            throw new InvalidOperationException("No tenés acceso a la carga de comprobantes de compra.");

        // Los archivos de un mismo envío son páginas del mismo comprobante (como «soltar» en Carga de compras).
        var lectura = await compras.LeerArchivosAsync(archivos, progreso, null, ct, unSoloComprobante: true);
        var nombres = string.Join(", ", archivos.Select(a => a.NombreArchivo));
        var leido = lectura.FirstOrDefault(r => r.Leido);
        if (leido is null)
            return new()
            {
                Accion = ConsultasIaAccionesDocumento.CargarCompra,
                Archivos = nombres,
                Mensaje = string.Join(" ", lectura.Select(r => r.Mensaje).Where(m => m.Length > 0).DefaultIfEmpty("La IA no pudo leer el documento."))
                          + " Quedó en Recepción documental para reintentarlo.",
                IdDocumento = lectura.FirstOrDefault()?.Documento,
                Ruta = RutaCargaCompras,
                TextoAbrir = "Ir a Carga de compras"
            };

        if (progreso is not null) await progreso("Armando el borrador de la compra…");
        var origen = await compras.OrigenAsync(leido.Documento, null, ct);
        var b = origen.Borrador;
        var datos = new List<(string, string)>();
        var avisos = new List<string>();

        var proveedor = b.Proveedor;
        if (b.Proveedor.Length > 0)
        {
            try { proveedor = $"{(await compras.ProveedorAsync(b.Proveedor, null, ct)).Nombre} ({b.Proveedor})"; }
            catch (Exception ex) when (ex is AppUserFacingException or InvalidOperationException) { avisos.Add($"El proveedor {b.Proveedor} que se reconoció no se puede usar; elegilo en la carga."); }
        }
        else avisos.Add("No se reconoció el proveedor: elegilo (o dalo de alta) en la carga.");
        datos.Add(("Proveedor", proveedor.Length > 0 ? proveedor : "Sin reconocer"));

        datos.Add(("Comprobante", b.Tipo.Length == 0
            ? "Tipo sin reconocer (lo elegís al abrir)"
            : $"{NombreTipo(b.Tipo)} {b.Letra} {Numero(b.Sucursal, b.Numero)}".Trim()));
        datos.Add(("Fecha", b.Fecha.ToString("dd/MM/yyyy", Ar)));
        if (b.TotalDocumento is decimal total) datos.Add(("Total", total.ToString("$ #,##0.00", Ar)));

        if (origen.Renglones is { Count: > 0 } renglones)
        {
            var reconocidos = renglones.Count(r => r.Resuelto);
            datos.Add(("Renglones", $"{renglones.Count} leídos, {reconocidos} con artículo reconocido"));
            if (reconocidos < renglones.Count)
                avisos.Add($"{renglones.Count - reconocidos} renglón(es) sin artículo: los elegís en la carga.");
        }
        else if (b.Lineas.Count > 0)
            datos.Add(("Renglones", $"{b.Lineas.Count} imputados a cuentas"));

        if (origen.Existente is { } ya)
            avisos.Insert(0, $"Ojo: este comprobante ya está registrado ({ya.Tipo} {ya.Comprobante} del {ya.Fecha:dd/MM/yyyy}, {ya.Total.ToString("$ #,##0.00", Ar)}, cargado por {ya.Usuario}).");
        avisos.AddRange(origen.Avisos.Where(a => !string.IsNullOrWhiteSpace(a)));

        return new()
        {
            Accion = ConsultasIaAccionesDocumento.CargarCompra,
            Archivos = nombres,
            Leido = true,
            Mensaje = leido.Mensaje,
            IdDocumento = leido.Documento,
            Titulo = "Comprobante de compra leído",
            Datos = datos,
            Avisos = avisos,
            Ruta = $"{RutaCargaCompras}?documento={leido.Documento}",
            TextoAbrir = "Revisar y grabar en Carga de compras"
        };
    }

    internal static string NombreTipo(string tipo) => tipo switch
    {
        "FCC" => "Factura",
        "NCC" => "Nota de crédito",
        "NDC" => "Nota de débito",
        "RMC" => "Remito",
        "OC" => "Orden de compra",
        _ => tipo
    };

    private static string Numero(string sucursal, string numero)
        => sucursal.Length == 0 && numero.Length == 0 ? "" : $"{sucursal.PadLeft(5, '0')}-{numero.PadLeft(8, '0')}";
}
