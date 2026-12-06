using System.Globalization;
using AlfaCore.Models;

namespace AlfaCore.Services.ConsultasIa;

/// <summary>
/// Archivos adjuntos en Consultas con IA (2026-12-05): el usuario suelta un comprobante y pide qué hacer con él.
/// Cada acción reutiliza el lector y la pantalla que ya existen (no hay un segundo lector): se lee, se muestra un
/// resumen en el chat y se abre la pantalla de siempre con el borrador completo para revisar y grabar. La IA nunca
/// graba por su cuenta. Una acción solo se ofrece si el usuario puede entrar a esa pantalla (el menú ya resuelve
/// permiso + módulo contratado) y tiene los permisos propios de la acción.
/// Etapas: comprobantes de compra; extractos bancarios y liquidaciones de tarjeta; listas de costos de proveedor
/// (Costos > Nueva importación: al aplicar el lote, los precios van al borrador solo si la base usa PreciosArticulosPorBorrador).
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
    CompraCargaService compras,
    ConciliacionBancariaService bancos,
    ConciliacionTarjetasService tarjetas,
    ICostosService costos,
    ConsultasIaTraspasos traspasos,
    ISessionService sesiones,
    IAppUserSessionService usuarios) : IConsultasIaDocumentosService
{
    internal const string RutaCargaCompras = "/compras/carga";
    internal const string RutaConciliacionBancaria = "/caja-bancos/conciliacion-bancaria";
    internal const string RutaConciliacionTarjetas = "/caja-bancos/conciliacion-tarjetas";
    internal const string RutaCostosNueva = "/costos/nueva";
    private const string RutaCostos = "/costos";
    private const int MaxBytesCostos = 25 * 1024 * 1024;
    /// <summary>Mismo tope que las pantallas de conciliación.</summary>
    private const int MaxBytesConciliacion = 20 * 1024 * 1024;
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
        if (await menu.GetNodeByRouteAsync(RutaConciliacionBancaria, ct) is not null)
            acciones.Add(new(ConsultasIaAccionesDocumento.ExtractoBancario, "Conciliar extracto bancario",
                "Extracto del banco (Excel, CSV o PDF): se lee y se abre la conciliación bancaria para elegir la cuenta y procesarlo.",
                "bi-bank", ".xlsx,.xls,.csv,.pdf"));
        if (await menu.GetNodeByRouteAsync(RutaConciliacionTarjetas, ct) is not null)
            acciones.Add(new(ConsultasIaAccionesDocumento.LiquidacionTarjeta, "Conciliar liquidación de tarjeta",
                "Liquidación de la tarjeta o del procesador (PDF o Excel): se lee, se sugiere la cuenta y se abre la conciliación de tarjetas.",
                "bi-credit-card", ".pdf,.xlsx"));
        if (await PuedeImportarCostosAsync(ct))
            acciones.Add(new(ConsultasIaAccionesDocumento.ListaCostos, "Importar lista de costos de proveedor",
                "Lista del proveedor (Excel, CSV o TXT): se detectan las columnas y el proveedor, y se abre Costos > Nueva importación para cruzarla con los artículos.",
                "bi-tags", ".xlsx,.csv,.txt"));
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
            ConsultasIaAccionesDocumento.ExtractoBancario => await ExtractoAsync(archivos, progreso, ct),
            ConsultasIaAccionesDocumento.LiquidacionTarjeta => await TarjetaAsync(archivos, progreso, ct),
            ConsultasIaAccionesDocumento.ListaCostos => await ListaCostosAsync(archivos, progreso, ct),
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

    // ---- extracto bancario y liquidación de tarjeta -------------------------------------------------------------
    // Se leen con el mismo lector de su pantalla para mostrar el resumen; el archivo pasa a la pantalla, que lo vuelve a
    // leer y deja al usuario confirmar banco, cuenta y sucursal antes de procesarlo (eso no lo decide la IA).
    private async Task<ConciliacionArchivo> UnArchivoAsync(IReadOnlyList<InterfacesCrearAdjuntoRequest> archivos, string ruta, string que, CancellationToken ct)
    {
        if (await menu.GetNodeByRouteAsync(ruta, ct) is null)
            throw new InvalidOperationException($"No tenés acceso a la {que}.");
        if (archivos.Count != 1)
            throw new InvalidOperationException("Adjuntá un solo archivo por vez.");
        var a = archivos[0];
        if (a.TamanoBytes > MaxBytesConciliacion)
            throw new InvalidOperationException("El archivo supera los 20 MB.");
        using var ms = new MemoryStream();
        await a.Contenido.CopyToAsync(ms, ct);
        return new(a.NombreArchivo, ms.ToArray());
    }

    private string Traspasar(ConciliacionArchivo archivo)
        => traspasos.Guardar(sesiones.GetActiveSession()?.BaseId, usuarios.CurrentUser?.UserName ?? string.Empty,
            new ConsultasIaArchivoTraspaso(archivo.Nombre, archivo.Contenido)).ToString("N");

    private async Task<ConsultasIaDocumentoResultadoDto> ExtractoAsync(IReadOnlyList<InterfacesCrearAdjuntoRequest> archivos, Func<string, Task>? progreso, CancellationToken ct)
    {
        var archivo = await UnArchivoAsync(archivos, RutaConciliacionBancaria, "conciliación bancaria", ct);
        if (progreso is not null) await progreso("Leyendo el extracto…");
        var lectura = await bancos.LeerAsync(archivo, null, ct);
        var datos = new List<(string, string)>
        {
            ("Banco", lectura.Banco?.ToString() ?? "No reconocido (lo elegís al abrir)"),
            ("Movimientos", lectura.Movimientos.Count.ToString("N0", Ar))
        };
        var avisos = new List<string>();
        if (lectura.Movimientos.Count > 0)
        {
            var fechas = lectura.Movimientos.Select(m => m.MovementDate).ToList();
            datos.Add(("Período", $"{fechas.Min():dd/MM/yyyy} al {fechas.Max():dd/MM/yyyy}"));
            datos.Add(("Ingresos", lectura.Movimientos.Where(m => m.Amount > 0).Sum(m => m.Amount).ToString("$ #,##0.00", Ar)));
            datos.Add(("Egresos", (-lectura.Movimientos.Where(m => m.Amount < 0).Sum(m => m.Amount)).ToString("$ #,##0.00", Ar)));
        }
        if (lectura.Banco is null) avisos.Add("No se reconoció el banco: elegilo en la pantalla y se vuelve a leer.");
        if (lectura.RequiereFechaReferencia) avisos.Add("El extracto no trae el año completo: confirmá la fecha de referencia en la pantalla.");
        if (!string.IsNullOrWhiteSpace(lectura.Mensaje)) avisos.Add(lectura.Mensaje.Trim());
        var id = Traspasar(archivo);
        return new()
        {
            Accion = ConsultasIaAccionesDocumento.ExtractoBancario, Archivos = archivo.Nombre, Leido = true,
            Titulo = "Extracto bancario leído", Datos = datos, Avisos = avisos,
            Ruta = $"{RutaConciliacionBancaria}?desdeIa={id}", TextoAbrir = "Elegir la cuenta y procesar en Conciliación bancaria"
        };
    }

    private async Task<ConsultasIaDocumentoResultadoDto> TarjetaAsync(IReadOnlyList<InterfacesCrearAdjuntoRequest> archivos, Func<string, Task>? progreso, CancellationToken ct)
    {
        var archivo = await UnArchivoAsync(archivos, RutaConciliacionTarjetas, "conciliación de tarjetas", ct);
        if (progreso is not null) await progreso("Leyendo la liquidación y buscando la cuenta…");
        var l = await tarjetas.LeerAsync(archivo, ct);
        var datos = new List<(string, string)>();
        if (l.Tarjeta.Length > 0 || l.Banco.Length > 0) datos.Add(("Tarjeta", string.Join(" · ", new[] { l.Tarjeta, l.Banco }.Where(x => x.Length > 0))));
        if (l.Comercio.Length > 0) datos.Add(("Comercio", l.Comercio));
        datos.Add(("Cupones", l.Detalles.Count.ToString("N0", Ar)));
        if (l.Detalles.Count > 0) datos.Add(("Período", $"{l.Detalles.Min(d => d.Fecha):dd/MM/yyyy} al {l.Detalles.Max(d => d.Fecha):dd/MM/yyyy}"));
        datos.Add(("Bruto", l.Bruto.ToString("$ #,##0.00", Ar)));
        datos.Add(("Neto a cobrar", l.Neto.ToString("$ #,##0.00", Ar)));
        var avisos = new List<string>();
        if (l.CuentaSugerida.Length > 0)
        {
            var candidata = l.Deteccion?.Candidatas.FirstOrDefault(c => c.Cuenta == l.CuentaSugerida);
            datos.Add(("Cuenta sugerida", candidata is null ? l.CuentaSugerida : $"{candidata.Cuenta} · {candidata.Descripcion} ({candidata.Coincidencias} coincidencias)"));
        }
        else avisos.Add("No se pudo sugerir la cuenta de tarjeta: elegila en la pantalla.");
        if (!l.DetalleCompleto) avisos.Add("La suma de los cupones no coincide con el total de la liquidación: revisala antes de importar.");
        avisos.AddRange(l.Avisos.Where(a => !string.IsNullOrWhiteSpace(a)));
        var id = Traspasar(archivo);
        return new()
        {
            Accion = ConsultasIaAccionesDocumento.LiquidacionTarjeta, Archivos = archivo.Nombre, Leido = true,
            Titulo = "Liquidación de tarjeta leída", Datos = datos, Avisos = avisos,
            Ruta = $"{RutaConciliacionTarjetas}?desdeIa={id}", TextoAbrir = "Confirmar la cuenta e importar en Conciliación de tarjetas"
        };
    }

    // ---- lista de costos del proveedor -------------------------------------------------------------------------
    // Se detectan las columnas con el mismo lector de Costos y se propone el perfil (proveedor) por el nombre del archivo.
    // La importación, el cruce con los artículos y la aplicación los hace el usuario en Costos: la IA no toca costos ni
    // precios. Al aplicar, Costos respeta PreciosArticulosPorBorrador (con SI los precios nuevos van al borrador).
    private async Task<bool> PuedeImportarCostosAsync(CancellationToken ct)
        => await menu.GetNodeByRouteAsync(RutaCostosNueva, ct) is not null || await menu.GetNodeByRouteAsync(RutaCostos, ct) is not null;

    private async Task<ConsultasIaDocumentoResultadoDto> ListaCostosAsync(IReadOnlyList<InterfacesCrearAdjuntoRequest> archivos, Func<string, Task>? progreso, CancellationToken ct)
    {
        if (!await PuedeImportarCostosAsync(ct))
            throw new InvalidOperationException("No tenés acceso a la importación de costos.");
        if (archivos.Count != 1)
            throw new InvalidOperationException("Adjuntá un solo archivo por vez.");
        var a = archivos[0];
        var extension = Path.GetExtension(a.NombreArchivo).ToLowerInvariant();
        if (extension is not ".xlsx" and not ".csv" and not ".txt")
            throw new InvalidOperationException("La importación de costos acepta Excel (.xlsx), CSV o TXT.");
        if (a.TamanoBytes > MaxBytesCostos)
            throw new InvalidOperationException("El archivo supera los 25 MB.");
        byte[] contenido;
        using (var ms = new MemoryStream())
        {
            await a.Contenido.CopyToAsync(ms, ct);
            contenido = ms.ToArray();
        }

        if (progreso is not null) await progreso("Leyendo la lista y buscando el proveedor…");
        var perfiles = await costos.GetProfilesAsync(ct);
        var perfil = PerfilPorNombreArchivo(perfiles, a.NombreArchivo);
        var ultimo = perfil is null ? await costos.GetLastUsedProfileIdAsync(ct) : null;
        CostosFileColumnsDto columnas;
        using (var ms = new MemoryStream(contenido))
            columnas = await costos.DetectFileColumnsAsync(a.NombreArchivo, ms, perfil?.SheetName ?? string.Empty, ct);

        var datos = new List<(string, string)>();
        var avisos = new List<string>();
        if (perfil is not null)
            datos.Add(("Proveedor", $"{perfil.ProviderName}{(perfil.ProviderAccount.Length > 0 ? $" ({perfil.ProviderAccount})" : "")}"));
        else
        {
            datos.Add(("Proveedor", "Sin reconocer por el nombre del archivo"));
            avisos.Add(perfiles.Count == 0
                ? "No hay perfiles de importación: crealo en Costos > Perfiles para ese proveedor."
                : ultimo is int id && perfiles.FirstOrDefault(p => p.Id == id) is { } u
                    ? $"Se propone el último perfil usado ({u.ProviderName}); cambialo en la pantalla si no es ese proveedor."
                    : "Elegí el perfil del proveedor en la pantalla.");
        }
        if (columnas.Detected)
        {
            datos.Add(("Columnas", string.Join(", ", columnas.AllColumns.Select(c => c.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Take(8))));
            var costo = columnas.PriceCandidates.FirstOrDefault(c => c.ColIndex == columnas.DefaultPriceColIndex);
            if (costo is not null) datos.Add(("Columna de costo", costo.Name));
            if (columnas.PriceCandidates.Count > 1)
                avisos.Add($"La lista tiene {columnas.PriceCandidates.Count} columnas de precio ({string.Join(", ", columnas.PriceCandidates.Select(c => c.Name))}): confirmá cuál es el costo.");
        }
        else
            avisos.Add("No se detectó la fila de títulos con descripción y precio: revisá el archivo o el perfil (hoja, rango).");
        avisos.Add("Los costos no se cambian hasta que confirmes los artículos y apliques el lote en Costos; ahí se pueden deshacer.");

        var traspaso = traspasos.Guardar(sesiones.GetActiveSession()?.BaseId, usuarios.CurrentUser?.UserName ?? string.Empty,
            new ConsultasIaArchivoTraspaso(a.NombreArchivo, contenido)).ToString("N");
        return new()
        {
            Accion = ConsultasIaAccionesDocumento.ListaCostos, Archivos = a.NombreArchivo, Leido = true,
            Titulo = "Lista de costos del proveedor", Datos = datos, Avisos = avisos,
            Ruta = $"{RutaCostosNueva}?desdeIa={traspaso}{(perfil is null ? "" : $"&perfil={perfil.Id}")}",
            TextoAbrir = "Importar y revisar en Costos"
        };
    }

    /// <summary>Perfil cuyo proveedor aparece en el nombre del archivo (todas sus palabras de 3 o más letras, o su
    /// cuenta como palabra suelta). Si coincide más de uno o ninguno, no se propone: lo elige el usuario.</summary>
    internal static CostosProfileDto? PerfilPorNombreArchivo(IReadOnlyList<CostosProfileDto> perfiles, string archivo)
    {
        var nombre = ConsultasIaPresupuestoService.Palabras(Path.GetFileNameWithoutExtension(archivo).Replace('_', ' '));
        if (nombre.Count == 0) return null;
        var genericas = new HashSet<string>(StringComparer.Ordinal) { "SA", "SRL", "SAS", "SAIC", "SACI", "CIA", "HNOS", "DE", "LA", "EL", "LOS", "LAS", "Y" };
        var candidatos = perfiles.Where(p =>
        {
            var palabras = ConsultasIaPresupuestoService.Palabras(p.ProviderName).Where(w => w.Length >= 3 && !genericas.Contains(w)).ToList();
            return (palabras.Count > 0 && palabras.All(nombre.Contains))
                   || (p.ProviderAccount.Trim().Length >= 3 && nombre.Contains(p.ProviderAccount.Trim().ToUpperInvariant()));
        }).ToList();
        return candidatos.Count == 1 ? candidatos[0] : null;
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
