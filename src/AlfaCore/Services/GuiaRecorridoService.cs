using AlfaCore.Common;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

public interface IGuiaRecorridoService
{
    Task<GuiaRecorrido> VerAsync(string guia, CancellationToken ct = default);
    /// <summary>Busca las direcciones de las paradas sin ubicar (y la salida). Las deja como aproximadas en <paramref name="r"/>, sin grabar. Devuelve cuántas encontró.</summary>
    Task<int> UbicarAsync(GuiaRecorrido r, CancellationToken ct = default);
    /// <summary>Busca una sola dirección. Si no aparece, <c>Centro</c> es el de la localidad, para acercar el mapa.</summary>
    Task<(GuiaPunto? Punto, GuiaPunto? Centro)> BuscarDireccionAsync(string domicilio, string localidad, GuiaPunto? cerca, CancellationToken ct = default);
    /// <summary>Graba la salida, el orden y las ubicaciones que cambiaron; con <paramref name="salidaHabitual"/>, también propone esa salida en las próximas guías.</summary>
    Task GrabarAsync(GuiaRecorrido r, bool salidaHabitual, CancellationToken ct = default);
    Task GrabarConfiguracionAsync(string claveMapa, int minutosParada, int velocidad, bool recibioObligatorio, CancellationToken ct = default);
}

/// <summary>
/// Recorrido de una guía de carga: punto de salida, paradas en el orden que eligió el usuario y su ubicación. Las coordenadas confirmadas
/// del domicilio principal se comparten con la app de pedidos en MA_CUENTASADIC (X = latitud, Y = longitud).
/// </summary>
public sealed class GuiaRecorridoService(ISessionService sessions, IAppUserSessionService users, IPermissionService permissions, IAppEventService events,
    IGuiaCargaService guias, IUbicadorDirecciones ubicador, IConfiguration configuracion) : LogisticaEjecutor(sessions, users, permissions, events), IGuiaRecorridoService
{
    internal const string ClaveMapa = "LOGISTICA_GOOGLE_MAPS_KEY", ClaveMinutos = "LOGISTICA_RECORRIDO_MINUTOS", ClaveVelocidad = "LOGISTICA_RECORRIDO_KMH", ClaveRecibio = "LOGISTICA_RECIBIO_OBLIGATORIO";
    private const string FaltaActualizar = "Falta actualizar la base para los recorridos (ALFACORE_LOGISTICA_RECORRIDO). Reiniciá AlfaCore para aplicar la actualización.";

    private Task<T> Correr<T>(string accion, Func<SqlConnection, Task<T>> f, CancellationToken ct) => EjecutarAsync(GuiaCargaService.MenuKey, accion, f, ct);

    // ── Lectura, compartida con la guía y sus reportes ──────────────────────────────────────────

    private sealed class FilaSalida { public string Domicilio { get; set; } = ""; public string Localidad { get; set; } = ""; public double? Latitud { get; set; } public double? Longitud { get; set; } public bool Vuelve { get; set; } public int HoraSalida { get; set; } }
    private static GuiaSalida Salida(FilaSalida f) => new() { Domicilio = f.Domicilio, Localidad = f.Localidad, Punto = GuiaRecorridoCalculo.Punto(f.Latitud, f.Longitud), Vuelve = f.Vuelve, Hora = f.HoraSalida };

    /// <summary>Orden grabado de las paradas de la guía (clave de parada → posición); vacío si no tiene recorrido.</summary>
    private static async Task<Dictionary<string, int>> OrdenAsync(SqlConnection cn, string guia, CancellationToken ct)
        => !await ExisteTablaAsync(cn, null, "ALFACORE_LOGISTICA_RECORRIDO_PARADA", ct) ? []
            : (await cn.QueryAsync<(string Cuenta, string Domicilio, int Orden)>(Cmd("SELECT Cuenta, ClaveDomicilio, Orden FROM dbo.ALFACORE_LOGISTICA_RECORRIDO_PARADA WHERE IdComprobante = @guia;", new { guia }, null, ct)))
                .ToDictionary(x => $"{x.Cuenta}|{x.Domicilio}", x => x.Orden);

    /// <summary>Si la guía tiene recorrido, numera sus comprobantes por parada y los pone en orden de entrega.</summary>
    internal static async Task OrdenarAsync(SqlConnection cn, GuiaDetalle d, CancellationToken ct)
    {
        var orden = await OrdenAsync(cn, d.Comprobante, ct);
        if (orden.Count == 0) return;
        var paradas = GuiaRecorridoCalculo.Ordenar(GuiaRecorridoCalculo.Paradas(d.Comprobantes), orden);
        for (var i = 0; i < paradas.Count; i++) foreach (var c in paradas[i].Comprobantes) c.Parada = i + 1;
        d.TieneRecorrido = true;
        d.Comprobantes = paradas.SelectMany(p => p.Comprobantes).Concat(d.Comprobantes.Where(c => c.Compra)).ToList();
    }

    internal static async Task<GuiaRecorrido> LeerAsync(SqlConnection cn, GuiaDetalle d, CancellationToken ct)
    {
        var r = new GuiaRecorrido { Guia = d, Paradas = GuiaRecorridoCalculo.Ordenar(GuiaRecorridoCalculo.Paradas(d.Comprobantes), await OrdenAsync(cn, d.Comprobante, ct)) };
        await CargarUbicacionesAsync(cn, r.Paradas, ct);
        var cfg = (await cn.QueryAsync<(string Clave, string Valor)>(Cmd("SELECT UPPER(LTRIM(RTRIM(CLAVE))), LTRIM(RTRIM(ISNULL(VALOR,''))) FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN (@ClaveMinutos,@ClaveVelocidad,@ClaveRecibio);",
            new { ClaveMinutos, ClaveVelocidad, ClaveRecibio }, null, ct))).ToLookup(x => x.Clave, x => x.Valor);
        if (int.TryParse(cfg[ClaveMinutos].FirstOrDefault(), out var minutos) && minutos is >= 0 and <= 240) r.MinutosParada = minutos;
        if (int.TryParse(cfg[ClaveVelocidad].FirstOrDefault(), out var kmh) && kmh is >= 5 and <= 120) r.Velocidad = kmh;
        r.RecibioObligatorio = string.Equals(cfg[ClaveRecibio].FirstOrDefault(), "SI", StringComparison.OrdinalIgnoreCase);
        // Las tablas de horarios vienen en un script posterior al del recorrido.
        if (!await ExisteTablaAsync(cn, null, "ALFACORE_LOGISTICA_ENTREGA_HORARIO", ct)) return r;
        await CargarEntregasAsync(cn, r.Paradas, ct);
        var fijas = (await cn.QueryAsync<(string Cuenta, string Domicilio)>(Cmd("SELECT Cuenta, ClaveDomicilio FROM dbo.ALFACORE_LOGISTICA_RECORRIDO_PARADA WHERE IdComprobante = @g AND Fija = 1;", new { g = d.Comprobante }, null, ct)))
            .Select(x => $"{x.Cuenta}|{x.Domicilio}").ToHashSet();
        foreach (var p in r.Paradas) p.Fija = fijas.Contains(p.Clave);
        if (await cn.QueryFirstOrDefaultAsync<FilaSalida>(Cmd("SELECT Domicilio, Localidad, Latitud, Longitud, Vuelve, HoraSalida FROM dbo.ALFACORE_LOGISTICA_RECORRIDO WHERE IdComprobante = @g;", new { g = d.Comprobante }, null, ct)) is { } f)
            (r.Grabado, r.Salida) = (true, Salida(f));
        await GuiaSeguimientoDatos.CargarAsync(cn, r, ct);
        return r;
    }

    private sealed class Ficha
    {
        public string Cuenta { get; set; } = ""; public string Calle { get; set; } = ""; public string Numero { get; set; } = ""; public string Localidad { get; set; } = "";
        public string LugarEntrega { get; set; } = ""; public string Telefono { get; set; } = ""; public double? X { get; set; } public double? Y { get; set; }
    }

    private static async Task CargarUbicacionesAsync(SqlConnection cn, IReadOnlyList<GuiaParada> paradas, CancellationToken ct)
    {
        foreach (var lote in paradas.Select(p => p.Cuenta).Distinct().Chunk(500))
        {
            var fichas = (await cn.QueryAsync<Ficha>(Cmd("""
                SELECT LTRIM(RTRIM(CODIGO)) Cuenta, ISNULL(CALLE,'') Calle, ISNULL(NUMERO,'') Numero, ISNULL(LOCALIDAD,'') Localidad, LTRIM(RTRIM(ISNULL(LugarEntrega,''))) LugarEntrega, LTRIM(RTRIM(ISNULL(TELEFONO,''))) Telefono, X, Y
                FROM dbo.MA_CUENTASADIC WHERE CODIGO IN @lote;
                """, new { lote }, null, ct))).GroupBy(f => f.Cuenta).ToDictionary(g => g.Key, g => g.First());
            var propias = !await ExisteTablaAsync(cn, null, "ALFACORE_LOGISTICA_UBICACION", ct) ? []
                : (await cn.QueryAsync<(string Cuenta, string Domicilio, double Lat, double Lng, bool Confirmada)>(Cmd(
                    "SELECT Cuenta, ClaveDomicilio, Latitud, Longitud, Confirmada FROM dbo.ALFACORE_LOGISTICA_UBICACION WHERE Cuenta IN @lote;", new { lote }, null, ct)))
                    .ToDictionary(u => $"{u.Cuenta}|{u.Domicilio}");
            var cuentas = lote.ToHashSet();
            foreach (var p in paradas.Where(p => cuentas.Contains(p.Cuenta)))
            {
                if (fichas.GetValueOrDefault(p.Cuenta) is { } f)
                {
                    var domicilio = GuiaRecorridoCalculo.Domicilio(f.Calle, f.Numero);
                    // Un comprobante sin domicilio se entrega en el de la ficha.
                    if (p.Domicilio.Length == 0) { p.Domicilio = domicilio; if (p.Localidad.Length == 0) p.Localidad = f.Localidad.Trim(); }
                    // El comprobante guarda la calle con o sin el número, según de dónde venga.
                    var clave = GuiaRecorridoCalculo.Clave(p.Domicilio, p.Localidad);
                    p.Principal = GuiaRecorridoCalculo.Normalizar(domicilio).Length > 0
                        && (clave == GuiaRecorridoCalculo.Clave(domicilio, f.Localidad) || clave == GuiaRecorridoCalculo.Clave(f.Calle, f.Localidad));
                    (p.LugarEntrega, p.Telefono) = (f.LugarEntrega, f.Telefono);
                    if (p.Principal && GuiaRecorridoCalculo.Punto(f.X, f.Y) is { } xy) (p.Punto, p.Confirmada) = (xy, true);
                }
                if (propias.TryGetValue(p.Clave, out var u) && (u.Confirmada || p.Punto is null)) (p.Punto, p.Confirmada) = (GuiaRecorridoCalculo.Punto(u.Lat, u.Lng), u.Confirmada);
            }
        }
    }

    private static async Task CargarEntregasAsync(SqlConnection cn, IReadOnlyList<GuiaParada> paradas, CancellationToken ct)
    {
        foreach (var lote in paradas.Select(p => p.Cuenta).Distinct().Chunk(500))
        {
            var datos = (await cn.QueryAsync<(string Cuenta, string Domicilio, int? Minutos, string Indicaciones)>(Cmd(
                "SELECT Cuenta, ClaveDomicilio, CONVERT(int,Minutos), Indicaciones FROM dbo.ALFACORE_LOGISTICA_ENTREGA WHERE Cuenta IN @lote;", new { lote }, null, ct))).ToDictionary(x => $"{x.Cuenta}|{x.Domicilio}");
            var horarios = (await cn.QueryAsync<(string Cuenta, string Domicilio, int Dia, int Desde, int Hasta)>(Cmd(
                "SELECT Cuenta, ClaveDomicilio, CONVERT(int,Dia), CONVERT(int,Desde), CONVERT(int,Hasta) FROM dbo.ALFACORE_LOGISTICA_ENTREGA_HORARIO WHERE Cuenta IN @lote ORDER BY Dia, Desde;", new { lote }, null, ct)))
                .ToLookup(x => $"{x.Cuenta}|{x.Domicilio}", x => new GuiaHorario(x.Dia, x.Desde, x.Hasta));
            var cuentas = lote.ToHashSet();
            foreach (var p in paradas.Where(p => cuentas.Contains(p.Cuenta)))
            {
                if (datos.TryGetValue(p.Clave, out var e)) (p.Minutos, p.Indicaciones) = (e.Minutos, e.Indicaciones);
                p.Horarios = horarios[p.Clave].ToList();
            }
        }
    }

    private string ClaveGeneral => configuracion["GoogleMaps:ApiKey"]?.Trim() ?? "";

    // ── Pantalla ────────────────────────────────────────────────────────────────────────────────

    public async Task<GuiaRecorrido> VerAsync(string guia, CancellationToken ct = default)
    {
        var d = await guias.VerAsync(guia, ct);
        return await Correr("Ver recorrido", async cn =>
        {
            var r = await LeerAsync(cn, d, ct);
            var cfg = (await cn.QueryAsync<(string Clave, string Valor)>(Cmd("""
                SELECT UPPER(LTRIM(RTRIM(CLAVE))), LTRIM(RTRIM(ISNULL(VALOR,''))) FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN (@ClaveMapa,'UNIDADDEMEDIDA_BL');
                """, new { ClaveMapa }, null, ct))).ToLookup(x => x.Clave, x => x.Valor);
            r.BultosPorCantidad = (cfg["UNIDADDEMEDIDA_BL"].FirstOrDefault() ?? "").Length == 0;
            (r.ClaveMapaPropia, r.ClaveMapaGeneral) = (cfg[ClaveMapa].FirstOrDefault(v => v.Length > 0) ?? "", ClaveGeneral);
            if (r.ClaveMapaPropia == r.ClaveMapaGeneral) r.ClaveMapaPropia = "";
            // Los repartos salen siempre del mismo depósito: una salida habitual para toda la empresa (Unidad vacía).
            if (await ExisteTablaAsync(cn, null, "ALFACORE_LOGISTICA_ENTREGA_HORARIO", ct)
                && await cn.QueryFirstOrDefaultAsync<FilaSalida>(Cmd("SELECT Domicilio, Localidad, Latitud, Longitud, Vuelve, HoraSalida FROM dbo.ALFACORE_LOGISTICA_SALIDA WHERE Unidad = '';", null, null, ct)) is { } f)
            {
                r.TieneSalidaHabitual = true;
                if (!r.Grabado) r.Salida = Salida(f);
            }
            if (d.Chofer.Length > 0)
                r.CelularChofer = (await cn.ExecuteScalarAsync<string?>(Cmd("SELECT TOP 1 TEL_CELULAR FROM dbo.MA_CHOFERES WHERE LTRIM(RTRIM(CODIGO)) = @c;", new { c = d.Chofer.Trim() }, null, ct)))?.Trim() ?? "";
            return r;
        }, ct);
    }

    public Task<int> UbicarAsync(GuiaRecorrido r, CancellationToken ct = default) => Correr("Ubicar direcciones", async _ =>
    {
        try
        {
            var encontradas = 0;
            if (r.Salida.Punto is null && await ubicador.UbicarAsync(r.Salida.Domicilio, r.Salida.Localidad, null, ct) is { } s) { r.Salida.Punto = s; encontradas++; }
            // De a pocas a la vez: es un servicio público.
            foreach (var lote in r.Paradas.Where(p => p.Punto is null).Chunk(4))
            {
                var puntos = await Task.WhenAll(lote.Select(p => ubicador.UbicarAsync(p.Domicilio, p.Localidad, r.Salida.Punto, ct)));
                foreach (var (p, punto) in lote.Zip(puntos))
                    if (punto is not null) { (p.Punto, p.Confirmada, p.Modificada) = (punto, false, true); encontradas++; }
            }
            return encontradas;
        }
        catch (Exception ex) when (SinServicio(ex, ct)) { throw Regla(NoResponden); }
    }, ct);

    private const string NoResponden = "Los servicios de direcciones no responden. Probá más tarde o ubicá las paradas a mano.";
    private static bool SinServicio(Exception ex, CancellationToken ct) => ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested;

    public Task<(GuiaPunto? Punto, GuiaPunto? Centro)> BuscarDireccionAsync(string domicilio, string localidad, GuiaPunto? cerca, CancellationToken ct = default) => Correr("Buscar dirección", async _ =>
    {
        try
        {
            if (await ubicador.UbicarAsync(domicilio, localidad, cerca, ct) is { } p) return ((GuiaPunto?)p, (GuiaPunto?)null);
            var (_, lugar, provincia) = GuiaRecorridoCalculo.DireccionCompleta(domicilio, localidad);
            return (null, await ubicador.UbicarLocalidadAsync($"{lugar}, {provincia}", ct));
        }
        catch (Exception ex) when (SinServicio(ex, ct)) { throw Regla(NoResponden); }
    }, ct);

    public Task GrabarAsync(GuiaRecorrido r, bool salidaHabitual, CancellationToken ct = default) => Correr("Grabar recorrido", async cn =>
    {
        if (!await ExisteTablaAsync(cn, null, "ALFACORE_LOGISTICA_ENTREGA_HORARIO", ct)) throw Regla(FaltaActualizar);
        if (r.Paradas.Count == 0) throw Regla("La guía no tiene entregas para armar un recorrido.");
        if (r.Salida.Hora is < 0 or >= 1440) throw Regla("La hora de salida no es válida.");
        foreach (var p in r.Paradas.Where(p => p.EntregaModificada))
            if (GuiaRecorridoOptimizador.Validar(p.Horarios) is { Length: > 0 } mal) throw Regla($"{p.Nombre}: {mal}");
        var guia = r.Guia.Comprobante; var usuario = Corto(Usuario, 50);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        await GuiaCargaService.BloquearGuiaAsync(cn, tx, guia, ct);
        var salida = new
        {
            guia, unidad = "", domicilio = Corto(r.Salida.Domicilio, 100), localidad = Corto(r.Salida.Localidad, 100),
            lat = r.Salida.Punto?.Lat, lng = r.Salida.Punto?.Lng, r.Salida.Vuelve, hora = r.Salida.Hora, usuario
        };
        await cn.ExecuteAsync(Cmd("""
            DELETE dbo.ALFACORE_LOGISTICA_RECORRIDO_PARADA WHERE IdComprobante = @guia;
            DELETE dbo.ALFACORE_LOGISTICA_RECORRIDO WHERE IdComprobante = @guia;
            INSERT INTO dbo.ALFACORE_LOGISTICA_RECORRIDO (IdComprobante, Domicilio, Localidad, Latitud, Longitud, Vuelve, HoraSalida, Usuario) VALUES (@guia, @domicilio, @localidad, @lat, @lng, @Vuelve, @hora, @usuario);
            """, salida, tx, ct));
        if (salidaHabitual)
            await cn.ExecuteAsync(Cmd("""
                DELETE dbo.ALFACORE_LOGISTICA_SALIDA WHERE Unidad = @unidad;
                INSERT INTO dbo.ALFACORE_LOGISTICA_SALIDA (Unidad, Domicilio, Localidad, Latitud, Longitud, Vuelve, HoraSalida, Usuario) VALUES (@unidad, @domicilio, @localidad, @lat, @lng, @Vuelve, @hora, @usuario);
                """, salida, tx, ct));
        await cn.ExecuteAsync(Cmd("INSERT INTO dbo.ALFACORE_LOGISTICA_RECORRIDO_PARADA (IdComprobante, Cuenta, ClaveDomicilio, Orden, Fija) VALUES (@guia, @Cuenta, @ClaveDomicilio, @orden, @Fija);",
            r.Paradas.Select((p, i) => new { guia, p.Cuenta, p.ClaveDomicilio, orden = i + 1, p.Fija }).ToList(), tx, ct));
        foreach (var p in r.Paradas.Where(p => p.Modificada && p.Punto is not null))
        {
            var u = new { p.Cuenta, p.ClaveDomicilio, lat = p.Punto!.Lat, lng = p.Punto.Lng, p.Confirmada, usuario };
            // Una aproximada no pisa lo que otro usuario confirmó mientras tanto.
            await cn.ExecuteAsync(Cmd("""
                UPDATE dbo.ALFACORE_LOGISTICA_UBICACION SET Latitud = @lat, Longitud = @lng, Confirmada = @Confirmada, Usuario = @usuario, FechaHora = GETDATE()
                WHERE Cuenta = @Cuenta AND ClaveDomicilio = @ClaveDomicilio AND (@Confirmada = 1 OR Confirmada = 0);
                IF @@ROWCOUNT = 0 AND NOT EXISTS (SELECT 1 FROM dbo.ALFACORE_LOGISTICA_UBICACION WHERE Cuenta = @Cuenta AND ClaveDomicilio = @ClaveDomicilio)
                    INSERT INTO dbo.ALFACORE_LOGISTICA_UBICACION (Cuenta, ClaveDomicilio, Latitud, Longitud, Confirmada, Usuario) VALUES (@Cuenta, @ClaveDomicilio, @lat, @lng, @Confirmada, @usuario);
                """, u, tx, ct));
            if (p is { Confirmada: true, Principal: true })
                await cn.ExecuteAsync(Cmd("UPDATE dbo.MA_CUENTASADIC SET X = @lat, Y = @lng WHERE CODIGO = @Cuenta;", u, tx, ct));
        }
        foreach (var p in r.Paradas.Where(p => p.EntregaModificada))
        {
            await cn.ExecuteAsync(Cmd("""
                DELETE dbo.ALFACORE_LOGISTICA_ENTREGA_HORARIO WHERE Cuenta = @Cuenta AND ClaveDomicilio = @ClaveDomicilio;
                DELETE dbo.ALFACORE_LOGISTICA_ENTREGA WHERE Cuenta = @Cuenta AND ClaveDomicilio = @ClaveDomicilio;
                INSERT INTO dbo.ALFACORE_LOGISTICA_ENTREGA (Cuenta, ClaveDomicilio, Minutos, Indicaciones, Usuario) VALUES (@Cuenta, @ClaveDomicilio, @minutos, @indicaciones, @usuario);
                """, new { p.Cuenta, p.ClaveDomicilio, minutos = p.Minutos is { } x ? Math.Clamp(x, 0, 480) : (int?)null, indicaciones = Corto(p.Indicaciones, 200), usuario }, tx, ct));
            await cn.ExecuteAsync(Cmd("INSERT INTO dbo.ALFACORE_LOGISTICA_ENTREGA_HORARIO (Cuenta, ClaveDomicilio, Dia, Desde, Hasta) VALUES (@Cuenta, @ClaveDomicilio, @Dia, @Desde, @Hasta);",
                p.Horarios.Select(h => new { p.Cuenta, p.ClaveDomicilio, h.Dia, h.Desde, h.Hasta }).ToList(), tx, ct));
        }
        await tx.CommitAsync(ct);
        return true;
    }, ct);

    public Task GrabarConfiguracionAsync(string claveMapa, int minutosParada, int velocidad, bool recibioObligatorio, CancellationToken ct = default) => Correr("Grabar configuración", cn =>
    {
        if (minutosParada is < 0 or > 240) throw Regla("Los minutos por parada van de 0 a 240.");
        if (velocidad is < 5 or > 120) throw Regla("La velocidad promedio va de 5 a 120 km/h.");
        // La general no se copia en la base: si después cambia en el servidor, esta base seguiría con la vieja.
        var propia = claveMapa.Trim(); if (propia == ClaveGeneral) propia = "";
        return cn.ExecuteAsync(Cmd("""
            UPDATE dbo.TA_CONFIGURACION SET VALOR = @valor WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @clave;
            IF @@ROWCOUNT = 0 INSERT INTO dbo.TA_CONFIGURACION (GRUPO, CLAVE, VALOR) VALUES (N'LOGISTICA', @clave, @valor);
            """, new[] { (ClaveMapa, Corto(propia, 100)), (ClaveMinutos, minutosParada.ToString()), (ClaveVelocidad, velocidad.ToString()), (ClaveRecibio, recibioObligatorio ? "SI" : "NO") }.Select(x => new { clave = x.Item1, valor = x.Item2 }).ToList(), null, ct));
    }, ct);
}
