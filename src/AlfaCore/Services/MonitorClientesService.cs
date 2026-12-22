using System.Globalization;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <inheritdoc cref="IMonitorClientesService"/>
public sealed class MonitorClientesService(
    IConfiguration configuration,
    ICentralClientesService centralClientes,
    IAppEventService appEvents,
    ILogger<MonitorClientesService> logger) : IMonitorClientesService
{
    internal const string TipoReporte = "REPORTE";
    internal const string TipoBackupNube = "BACKUP_NUBE";
    internal const string TipoDisco = "DISCO";
    private const int MaxItemsPorReporte = 500;

    // El esquema se verifica una sola vez por proceso.
    private static volatile bool _esquemaListo;
    private static readonly SemaphoreSlim EsquemaLock = new(1, 1);

    private static readonly string[] FormatosFecha =
    [
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd"
    ];

    private string? ConnectionString => configuration.GetConnectionString("AlfaGestion");

    public bool Disponible => !string.IsNullOrWhiteSpace(ConnectionString);

    public bool EsBaseDelChat(string? connectionString)
    {
        if (!Disponible || string.IsNullOrWhiteSpace(connectionString))
            return false;
        try
        {
            var chat = new SqlConnectionStringBuilder(ConnectionString);
            var otra = new SqlConnectionStringBuilder(connectionString);
            return string.Equals(chat.DataSource.Trim(), otra.DataSource.Trim(), StringComparison.OrdinalIgnoreCase)
                && string.Equals(chat.InitialCatalog.Trim(), otra.InitialCatalog.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    public async Task<MonitorReporteResultado> RegistrarReporteAsync(MonitorReporteRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var licencia = request.LicenciaPrincipal.Trim();
        var dbServidor = Recortar(request.DbServidor, 128);
        var dbNombre = Recortar(request.DbNombre, 128);
        if (string.IsNullOrWhiteSpace(licencia))
            throw new InvalidOperationException("Falta licenciaPrincipal.");
        if (string.IsNullOrWhiteSpace(dbServidor) || string.IsNullOrWhiteSpace(dbNombre))
            throw new InvalidOperationException("Faltan dbServidor y/o dbNombre.");
        if (!Disponible)
            throw new InvalidOperationException("Esta instalación no tiene configurada la conexión AlfaGestion.");

        var cliente = await centralClientes.GetByLicenciaPrincipalAsync(licencia, ct).ConfigureAwait(false)
            ?? throw new KeyNotFoundException("licencia-inexistente");
        var clienteCodigo = Recortar(cliente.IdCliente, 15);

        // Desfase de reloj del equipo del cliente: las fechas del reporte se pasan a hora del servidor.
        // Al segundo: con milisegundos, el redondeo de datetime podía dejar las filas recién grabadas
        // "antes" de @Ahora y el DELETE de abajo las borraba.
        var ahora = DateTime.Now;
        ahora = ahora.AddTicks(-(ahora.Ticks % TimeSpan.TicksPerSecond));
        var desfase = TimeSpan.Zero;
        if (request.FechaHoraCliente is { } fechaCliente)
        {
            var diferencia = ahora - fechaCliente;
            if (diferencia.Duration() < TimeSpan.FromDays(7))
                desfase = diferencia;
        }

        try
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(ct).ConfigureAwait(false);
            await AsegurarEsquemaAsync(cn, ct).ConfigureAwait(false);

            var tiposValidos = (await cn.QueryAsync<string>(new CommandDefinition(
                    "SELECT LTRIM(RTRIM(Codigo)) FROM dbo.MON_CONTROL_TIPO;", cancellationToken: ct)).ConfigureAwait(false))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Normalizo y descarto lo que no corresponde: tipos desconocidos, REPORTE (lo calcula el
            // servidor) y destinos repetidos (gana el último).
            var items = request.Items
                .Take(MaxItemsPorReporte)
                .Select(i => new
                {
                    Tipo = Recortar(i.Tipo, 30).ToUpperInvariant(),
                    Destino = Recortar(i.Destino, 120),
                    UltimoOk = Corregir(i.UltimoOk, desfase),
                    UltimoIntento = Corregir(i.UltimoIntento, desfase),
                    Resultado = NullSiVacio(Recortar(i.Resultado, 15).ToUpperInvariant()),
                    Mensaje = NullSiVacio(Recortar(i.Mensaje, 500))
                })
                .Where(i => i.Tipo.Length > 0 && tiposValidos.Contains(i.Tipo) && !string.Equals(i.Tipo, TipoReporte, StringComparison.OrdinalIgnoreCase))
                .GroupBy(i => (i.Tipo, Destino: i.Destino.ToUpperInvariant()))
                .Select(g => g.Last())
                .ToList();

            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct).ConfigureAwait(false);

            var idOrigen = await cn.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
                """
                SELECT IdOrigen FROM dbo.MON_ORIGEN WITH (UPDLOCK, HOLDLOCK)
                WHERE ClienteCodigo = @ClienteCodigo AND DbServidor = @DbServidor AND DbNombre = @DbNombre;
                """,
                new { ClienteCodigo = clienteCodigo, DbServidor = dbServidor, DbNombre = dbNombre }, tx, cancellationToken: ct)).ConfigureAwait(false);

            var parametrosOrigen = new
            {
                ClienteCodigo = clienteCodigo,
                LicenciaPrincipal = Recortar(licencia, 40),
                DbServidor = dbServidor,
                DbNombre = dbNombre,
                HostCliente = NullSiVacio(Recortar(request.HostCliente, 128)),
                VersionSistema = NullSiVacio(Recortar(request.VersionSistema, 50)),
                DesfaseSegundos = (int)Math.Round(desfase.TotalSeconds),
                Ahora = ahora,
                IdOrigen = idOrigen ?? 0
            };

            if (idOrigen is null)
            {
                idOrigen = await cn.QuerySingleAsync<int>(new CommandDefinition(
                    """
                    INSERT INTO dbo.MON_ORIGEN (ClienteCodigo, LicenciaPrincipal, DbServidor, DbNombre, HostCliente, VersionSistema, DesfaseSegundos, PrimerReporte, UltimoReporte)
                    OUTPUT INSERTED.IdOrigen
                    VALUES (@ClienteCodigo, @LicenciaPrincipal, @DbServidor, @DbNombre, @HostCliente, @VersionSistema, @DesfaseSegundos, @Ahora, @Ahora);
                    """, parametrosOrigen, tx, cancellationToken: ct)).ConfigureAwait(false);
            }
            else
            {
                await cn.ExecuteAsync(new CommandDefinition(
                    """
                    UPDATE dbo.MON_ORIGEN
                    SET LicenciaPrincipal = @LicenciaPrincipal,
                        HostCliente = ISNULL(@HostCliente, HostCliente),
                        VersionSistema = ISNULL(@VersionSistema, VersionSistema),
                        DesfaseSegundos = @DesfaseSegundos,
                        UltimoReporte = @Ahora
                    WHERE IdOrigen = @IdOrigen;
                    """, parametrosOrigen, tx, cancellationToken: ct)).ConfigureAwait(false);
            }

            foreach (var item in items)
            {
                await cn.ExecuteAsync(new CommandDefinition(
                    """
                    UPDATE dbo.MON_ESTADO
                    SET UltimoOk = @UltimoOk, UltimoIntento = @UltimoIntento, Resultado = @Resultado,
                        Mensaje = @Mensaje, FechaReporte = @Ahora
                    WHERE IdOrigen = @IdOrigen AND TipoCodigo = @Tipo AND Destino = @Destino;
                    IF @@ROWCOUNT = 0
                        INSERT INTO dbo.MON_ESTADO (IdOrigen, TipoCodigo, Destino, UltimoOk, UltimoIntento, Resultado, Mensaje, FechaReporte)
                        VALUES (@IdOrigen, @Tipo, @Destino, @UltimoOk, @UltimoIntento, @Resultado, @Mensaje, @Ahora);
                    """,
                    new { IdOrigen = idOrigen.Value, item.Tipo, item.Destino, item.UltimoOk, item.UltimoIntento, item.Resultado, item.Mensaje, Ahora = ahora },
                    tx, cancellationToken: ct)).ConfigureAwait(false);
            }

            // Cada reporte trae la foto completa de los tipos que informa: lo que ya no vino de esos
            // tipos (un PDV dado de baja, una tarea borrada) se quita. Los tipos que no vinieron quedan.
            foreach (var tipo in items.Select(i => i.Tipo).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                await cn.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM dbo.MON_ESTADO WHERE IdOrigen = @IdOrigen AND TipoCodigo = @Tipo AND FechaReporte < @Ahora;",
                    new { IdOrigen = idOrigen.Value, Tipo = tipo, Ahora = ahora }, tx, cancellationToken: ct)).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);

            return new MonitorReporteResultado
            {
                ClienteCodigo = clienteCodigo,
                IdOrigen = idOrigen.Value,
                ItemsGrabados = items.Count,
                ItemsIgnorados = request.Items.Count - items.Count
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not InvalidOperationException)
        {
            await appEvents.LogErrorAsync("MonitorClientes", "RegistrarReporte", ex, "No se pudo grabar el reporte del monitor.",
                new { Licencia = licencia, DbServidor = dbServidor, DbNombre = dbNombre }, AppEventSeverity.Error, ct).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<MonitorTableroDto> GetTableroAsync(CancellationToken ct = default)
    {
        if (!Disponible)
            throw new InvalidOperationException("Esta instalación no tiene configurada la conexión AlfaGestion.");

        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        await AsegurarEsquemaAsync(cn, ct).ConfigureAwait(false);

        using var multi = await cn.QueryMultipleAsync(new CommandDefinition(
            """
            SELECT LTRIM(RTRIM(Codigo)) AS Codigo, Nombre, Descripcion, Medida, AvisoMinutos, CriticoMinutos, Orden, Activo
            FROM dbo.MON_CONTROL_TIPO;

            SELECT LTRIM(RTRIM(ClienteCodigo)) AS ClienteCodigo, LTRIM(RTRIM(TipoCodigo)) AS TipoCodigo, AvisoMinutos, CriticoMinutos, Desactivado
            FROM dbo.MON_CONTROL_CLIENTE;

            SELECT o.IdOrigen, LTRIM(RTRIM(o.ClienteCodigo)) AS ClienteCodigo,
                   ISNULL(LTRIM(RTRIM(c.RAZON_SOCIAL)), N'') AS RazonSocial,
                   ISNULL(LTRIM(RTRIM(c.Clasificacion)), N'') AS PrioridadCodigo,
                   ISNULL(LTRIM(RTRIM(cl.Descripcion)), N'') AS PrioridadDescripcion,
                   o.DbServidor, o.DbNombre, o.HostCliente, o.VersionSistema, o.UltimoReporte
            FROM dbo.MON_ORIGEN o
            OUTER APPLY (
                SELECT TOP (1) v.RAZON_SOCIAL, v.Clasificacion
                FROM dbo.VT_CLIENTES v
                WHERE LTRIM(RTRIM(v.CODIGO)) = LTRIM(RTRIM(o.ClienteCodigo))
            ) c
            LEFT JOIN dbo.TA_CLASIFICACIONES cl ON LTRIM(RTRIM(cl.Codigo)) = LTRIM(RTRIM(c.Clasificacion))
            WHERE o.Desactivado = 0;

            SELECT e.IdOrigen, LTRIM(RTRIM(e.TipoCodigo)) AS TipoCodigo, e.Destino, e.UltimoOk, e.UltimoIntento, e.Resultado, e.Mensaje
            FROM dbo.MON_ESTADO e
            INNER JOIN dbo.MON_ORIGEN o ON o.IdOrigen = e.IdOrigen
            WHERE o.Desactivado = 0;

            SELECT IdOrigen, LTRIM(RTRIM(TipoCodigo)) AS TipoCodigo, Destino, TomadoPor, TomadoFecha, SilenciadoHasta, SilenciadoPor, Nota,
                   RevisionManualPor, RevisionManualFecha
            FROM dbo.MON_SEGUIMIENTO;

            SELECT IdOrigen, LTRIM(RTRIM(TipoCodigo)) AS TipoCodigo FROM dbo.MON_CONTROL_ORIGEN;

            SELECT LTRIM(RTRIM(Clave)) AS Clave, Valor FROM dbo.MON_CONFIG
            WHERE Clave IN (N'REVISION_MANUAL_TEXTOS', N'REVISION_MANUAL_CONTROLES');
            """, cancellationToken: ct)).ConfigureAwait(false);

        var tipos = (await multi.ReadAsync<MonitorTipoControlDto>().ConfigureAwait(false)).ToList();
        var limites = (await multi.ReadAsync<LimiteCliente>().ConfigureAwait(false)).ToList();
        var origenes = (await multi.ReadAsync<OrigenFila>().ConfigureAwait(false)).ToList();
        var estados = (await multi.ReadAsync<EstadoFila>().ConfigureAwait(false)).ToList();
        var seguimientos = (await multi.ReadAsync<SeguimientoFila>().ConfigureAwait(false)).ToList();
        var apagados = (await multi.ReadAsync<(int IdOrigen, string TipoCodigo)>().ConfigureAwait(false))
            .Select(a => (a.IdOrigen, Tipo: a.TipoCodigo.ToUpperInvariant()))
            .ToHashSet();
        var revision = (await multi.ReadAsync<(string Clave, string? Valor)>().ConfigureAwait(false))
            .ToDictionary(x => x.Clave, x => x.Valor ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        if (tipos.Any(t => t.Activo && (string.Equals(t.Codigo, TipoBackupNube, StringComparison.OrdinalIgnoreCase)
                                        || string.Equals(t.Codigo, TipoDisco, StringComparison.OrdinalIgnoreCase))))
            estados.AddRange(await EstadosBackupNubeAsync(origenes, ct).ConfigureAwait(false));

        var ahora = DateTime.Now;
        var filas = Evaluar(ahora, tipos, limites, origenes, estados, apagados);
        AplicarSeguimiento(filas, seguimientos, ahora);
        MonitorRevisionManual.Detectar(filas,
            MonitorRevisionManual.Textos(revision.TryGetValue(MonitorRevisionManual.ClaveTextos, out var textos) ? textos : MonitorRevisionManual.TextosPorDefecto),
            MonitorRevisionManual.Controles(revision.TryGetValue(MonitorRevisionManual.ClaveControles, out var controles) ? controles : MonitorRevisionManual.ControlesPorDefecto));
        return new MonitorTableroDto
        {
            FechaHora = ahora,
            Tipos = tipos.OrderBy(t => t.Orden).ToList(),
            Filas = filas
        };
    }

    /// <summary>
    /// BACKUP_NUBE: el control BACKUP mira msdb (el backup SQL se hizo), pero no si se subió. EM_Backup informa
    /// el resultado de la subida a ALFA_CENTRAL.ALFACORE_BACKUPS_CONTROL (OK / ADVERTENCIA = backup local
    /// correcto pero falló la subida / ERROR). Se toma el último informe y el último OK de cada base.
    /// Solo aparecen las bases que informaron algo en los últimos 60 días.
    /// DISCO: del mismo último informe sale el espacio libre de C: y del disco del backup.
    /// </summary>
    private async Task<List<EstadoFila>> EstadosBackupNubeAsync(IReadOnlyList<OrigenFila> origenes, CancellationToken ct)
    {
        var central = configuration.GetConnectionString("AlfaCentral");
        if (string.IsNullOrWhiteSpace(central) || origenes.Count == 0)
            return [];

        try
        {
            await using var cn = new SqlConnection(central);
            await cn.OpenAsync(ct).ConfigureAwait(false);
            var informes = await cn.QueryAsync<InformeBackupNube>(new CommandDefinition(
                """
                WITH b AS (
                    SELECT LTRIM(RTRIM(IdCliente)) AS IdCliente, LTRIM(RTRIM(DbServidor)) AS DbServidor,
                           LTRIM(RTRIM(DbNombre)) AS DbNombre, Resultado, Mensaje, FechaHoraRecepcion,
                           EspacioLibreDiscoGB, EspacioTotalDiscoGB, EspacioLibreDiscoBckGB, EspacioTotalDiscoBckGB,
                           ROW_NUMBER() OVER (PARTITION BY IdCliente, DbServidor, DbNombre ORDER BY FechaHoraRecepcion DESC, IdControl DESC) AS Nro,
                           MAX(CASE WHEN Resultado = N'OK' THEN FechaHoraRecepcion END)
                               OVER (PARTITION BY IdCliente, DbServidor, DbNombre) AS UltimoOk
                    FROM dbo.ALFACORE_BACKUPS_CONTROL
                    WHERE FechaHoraRecepcion >= DATEADD(DAY, -60, GETDATE())
                )
                SELECT IdCliente, DbServidor, DbNombre, Resultado, Mensaje,
                       FechaHoraRecepcion AS UltimoIntento, UltimoOk,
                       EspacioLibreDiscoGB, EspacioTotalDiscoGB, EspacioLibreDiscoBckGB, EspacioTotalDiscoBckGB
                FROM b
                WHERE Nro = 1;
                """, commandTimeout: 30, cancellationToken: ct)).ConfigureAwait(false);

            return CruzarBackupNube(origenes, informes.ToList());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Monitor de Clientes: no se pudo leer ALFACORE_BACKUPS_CONTROL de ALFA_CENTRAL.");
            return [];
        }
    }

    internal sealed class InformeBackupNube
    {
        public string IdCliente { get; init; } = string.Empty;
        public string DbServidor { get; init; } = string.Empty;
        public string DbNombre { get; init; } = string.Empty;
        public string? Resultado { get; init; }
        public string? Mensaje { get; init; }
        public DateTime? UltimoIntento { get; init; }
        public DateTime? UltimoOk { get; init; }
        public decimal? EspacioLibreDiscoGB { get; init; }
        public decimal? EspacioTotalDiscoGB { get; init; }
        public decimal? EspacioLibreDiscoBckGB { get; init; }
        public decimal? EspacioTotalDiscoBckGB { get; init; }
    }

    internal static List<EstadoFila> CruzarBackupNube(IReadOnlyList<OrigenFila> origenes, IReadOnlyList<InformeBackupNube> informes)
    {
        static string Clave(string cliente, string servidor, string nombre)
            => $"{cliente.Trim()}|{servidor.Trim()}|{nombre.Trim()}".ToUpperInvariant();

        var porClave = informes
            .GroupBy(i => Clave(i.IdCliente, i.DbServidor, i.DbNombre))
            .ToDictionary(g => g.Key, g => g.OrderByDescending(i => i.UltimoIntento).First());

        var estados = new List<EstadoFila>();
        foreach (var o in origenes)
        {
            if (!porClave.TryGetValue(Clave(o.ClienteCodigo, o.DbServidor, o.DbNombre), out var i))
                continue;
            estados.Add(new EstadoFila
            {
                IdOrigen = o.IdOrigen,
                TipoCodigo = TipoBackupNube,
                Destino = string.Empty,
                UltimoOk = i.UltimoOk,
                UltimoIntento = i.UltimoIntento,
                Resultado = i.Resultado?.Trim().ToUpperInvariant(),
                Mensaje = Recortar(i.Mensaje, 500)
            });

            // Espacio en disco: C: y el disco del backup (si es el mismo disco, una sola fila)
            if (i.EspacioTotalDiscoGB is > 0)
                estados.Add(Disco(o.IdOrigen, "C:", i.EspacioLibreDiscoGB, i.EspacioTotalDiscoGB, i.UltimoIntento));
            var mismoDisco = i.EspacioLibreDiscoBckGB == i.EspacioLibreDiscoGB && i.EspacioTotalDiscoBckGB == i.EspacioTotalDiscoGB;
            if (i.EspacioTotalDiscoBckGB is > 0 && !mismoDisco)
                estados.Add(Disco(o.IdOrigen, "Disco del backup", i.EspacioLibreDiscoBckGB, i.EspacioTotalDiscoBckGB, i.UltimoIntento));
        }
        return estados;

        static EstadoFila Disco(int idOrigen, string destino, decimal? libre, decimal? total, DateTime? fecha) => new()
        {
            IdOrigen = idOrigen,
            TipoCodigo = TipoDisco,
            Destino = destino,
            UltimoOk = fecha,
            UltimoIntento = fecha,
            LibreGB = libre,
            TotalGB = total
        };
    }

    internal const string ClientesSinReporteSql = """
        SELECT DISTINCT LTRIM(RTRIM(c.CODIGO)) AS ClienteCodigo,
               ISNULL(LTRIM(RTRIM(c.RAZON_SOCIAL)), N'') AS RazonSocial,
               ISNULL(LTRIM(RTRIM(c.Clasificacion)), N'') AS Clasificacion,
               ISNULL(LTRIM(RTRIM(cl.Descripcion)), N'') AS ClasificacionDescripcion
        FROM dbo.VT_CLIENTES c
        LEFT JOIN dbo.TA_CLASIFICACIONES cl ON LTRIM(RTRIM(cl.Codigo)) = LTRIM(RTRIM(c.Clasificacion))
        WHERE ISNULL(c.Dada_De_Baja, 0) = 0 AND ISNULL(c.TITULO, 0) = 0
          AND LTRIM(RTRIM(ISNULL(c.CODIGO, N''))) <> N''
          AND NOT EXISTS (
              SELECT 1 FROM dbo.MON_ORIGEN o
              WHERE LTRIM(RTRIM(o.ClienteCodigo)) = LTRIM(RTRIM(c.CODIGO))
          )
        ORDER BY RazonSocial, ClienteCodigo;
        """;

    public async Task<IReadOnlyList<MonitorClienteSinReporteDto>> GetClientesSinReporteAsync(CancellationToken ct = default)
    {
        try
        {
            await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
            return (await cn.QueryAsync<MonitorClienteSinReporteDto>(new CommandDefinition(
                ClientesSinReporteSql, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            await appEvents.LogErrorAsync("MonitorClientes", "ClientesSinReporte", ex,
                "No se pudieron consultar los clientes sin reporte del monitor.", ct: ct).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<IReadOnlyList<MonitorBaseConfigDto>> GetBasesConfigAsync(CancellationToken ct = default)
    {
        try
        {
            await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
            using var multi = await cn.QueryMultipleAsync(new CommandDefinition(
                $"""
                SELECT o.IdOrigen, LTRIM(RTRIM(o.ClienteCodigo)) AS ClienteCodigo,
                       ISNULL(LTRIM(RTRIM(c.RAZON_SOCIAL)), N'') AS RazonSocial,
                       ISNULL(LTRIM(RTRIM(c.Clasificacion)), N'') AS PrioridadCodigo,
                       ISNULL(ab.Estado, N'') AS EstadoAbono,
                       o.DbServidor, o.DbNombre, o.HostCliente, o.VersionSistema, o.UltimoReporte,
                       CASE WHEN o.Desactivado = 0 THEN 1 ELSE 0 END AS Controlada
                FROM dbo.MON_ORIGEN o
                OUTER APPLY (
                    SELECT TOP (1) v.RAZON_SOCIAL, v.Clasificacion
                    FROM dbo.VT_CLIENTES v
                    WHERE LTRIM(RTRIM(v.CODIGO)) = LTRIM(RTRIM(o.ClienteCodigo))
                ) c
                {ClienteAtencionSql.AbonoApply("o.ClienteCodigo", "ab")}
                ORDER BY ISNULL(c.RAZON_SOCIAL, o.ClienteCodigo), o.ClienteCodigo, o.DbNombre;

                SELECT IdOrigen, LTRIM(RTRIM(TipoCodigo)) AS TipoCodigo FROM dbo.MON_CONTROL_ORIGEN;
                """, commandTimeout: 30, cancellationToken: ct)).ConfigureAwait(false);

            var bases = (await multi.ReadAsync<MonitorBaseConfigDto>().ConfigureAwait(false)).ToList();
            var apagados = (await multi.ReadAsync<(int IdOrigen, string TipoCodigo)>().ConfigureAwait(false)).ToLookup(a => a.IdOrigen);
            foreach (var b in bases)
                foreach (var a in apagados[b.IdOrigen])
                    b.ControlesApagados.Add(a.TipoCodigo);
            return bases;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            await appEvents.LogErrorAsync("MonitorClientes", "BasesConfig", ex,
                "No se pudo cargar la configuración de controles por base.", ct: ct).ConfigureAwait(false);
            throw;
        }
    }

    public async Task GuardarControlBaseAsync(int idOrigen, string? tipoCodigo, bool controlar, string usuario, CancellationToken ct = default)
    {
        if (idOrigen <= 0)
            throw new InvalidOperationException("Falta la base.");
        var user = Recortar(usuario, 80);
        if (user.Length == 0)
            throw new InvalidOperationException("Falta el usuario.");
        var tipo = Recortar(tipoCodigo, 30).ToUpperInvariant();

        await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
        int filas;
        if (tipo.Length == 0)
        {
            filas = await cn.ExecuteAsync(new CommandDefinition(
                "UPDATE dbo.MON_ORIGEN SET Desactivado = @Desactivado WHERE IdOrigen = @IdOrigen;",
                new { IdOrigen = idOrigen, Desactivado = !controlar }, cancellationToken: ct)).ConfigureAwait(false);
        }
        else if (controlar)
        {
            filas = await cn.ExecuteAsync(new CommandDefinition(
                "DELETE FROM dbo.MON_CONTROL_ORIGEN WHERE IdOrigen = @IdOrigen AND TipoCodigo = @Tipo;",
                new { IdOrigen = idOrigen, Tipo = tipo }, cancellationToken: ct)).ConfigureAwait(false);
            filas = 1;
        }
        else
        {
            filas = await cn.ExecuteAsync(new CommandDefinition(
                """
                IF EXISTS (SELECT 1 FROM dbo.MON_ORIGEN WHERE IdOrigen = @IdOrigen)
                   AND EXISTS (SELECT 1 FROM dbo.MON_CONTROL_TIPO WHERE LTRIM(RTRIM(Codigo)) = @Tipo)
                   AND NOT EXISTS (SELECT 1 FROM dbo.MON_CONTROL_ORIGEN WITH (UPDLOCK, HOLDLOCK) WHERE IdOrigen = @IdOrigen AND TipoCodigo = @Tipo)
                    INSERT INTO dbo.MON_CONTROL_ORIGEN (IdOrigen, TipoCodigo, UsuarioModificacion) VALUES (@IdOrigen, @Tipo, @Usuario);
                """,
                new { IdOrigen = idOrigen, Tipo = tipo, Usuario = user }, cancellationToken: ct)).ConfigureAwait(false);
            filas = 1;
        }

        if (filas == 0)
            throw new InvalidOperationException("La base no existe.");

        await appEvents.LogAuditAsync("MonitorClientes", "ControlBase", "MON_CONTROL_ORIGEN",
            $"{idOrigen}|{tipo}", controlar ? "Control de base activado." : "Control de base desactivado.",
            new { IdOrigen = idOrigen, Tipo = tipo.Length == 0 ? "BASE" : tipo, Controlar = controlar, Usuario = user }, ct).ConfigureAwait(false);
    }

    public async Task GuardarSeguimientoAsync(MonitorSeguimientoRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.IdOrigen <= 0 || string.IsNullOrWhiteSpace(request.TipoCodigo))
            throw new InvalidOperationException("Falta la fila del monitor.");
        var usuario = Recortar(request.Usuario, 80);
        if (usuario.Length == 0)
            throw new InvalidOperationException("Falta el usuario.");

        await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
        await cn.ExecuteAsync(new CommandDefinition(
            """
            IF NOT EXISTS (SELECT 1 FROM dbo.MON_SEGUIMIENTO WITH (UPDLOCK, HOLDLOCK)
                           WHERE IdOrigen = @IdOrigen AND TipoCodigo = @TipoCodigo AND Destino = @Destino)
                INSERT INTO dbo.MON_SEGUIMIENTO (IdOrigen, TipoCodigo, Destino, UsuarioModificacion)
                VALUES (@IdOrigen, @TipoCodigo, @Destino, @Usuario);

            UPDATE dbo.MON_SEGUIMIENTO
            SET TomadoPor = CASE WHEN @Tomar IS NULL THEN TomadoPor WHEN @Tomar = 1 THEN @Usuario ELSE NULL END,
                TomadoFecha = CASE WHEN @Tomar IS NULL THEN TomadoFecha WHEN @Tomar = 1 THEN GETDATE() ELSE NULL END,
                SilenciadoHasta = CASE WHEN @CambiarSilencio = 1 THEN @SilenciarHasta ELSE SilenciadoHasta END,
                SilenciadoPor = CASE WHEN @CambiarSilencio = 1 THEN CASE WHEN @SilenciarHasta IS NULL THEN NULL ELSE @Usuario END ELSE SilenciadoPor END,
                Nota = CASE WHEN @CambiarNota = 1 THEN @Nota ELSE Nota END,
                RevisionManualPor = CASE WHEN @RevisionManual IS NULL THEN RevisionManualPor WHEN @RevisionManual = 1 THEN @Usuario ELSE NULL END,
                RevisionManualFecha = CASE WHEN @RevisionManual IS NULL THEN RevisionManualFecha WHEN @RevisionManual = 1 THEN GETDATE() ELSE NULL END,
                FechaModificacion = GETDATE(),
                UsuarioModificacion = @Usuario
            WHERE IdOrigen = @IdOrigen AND TipoCodigo = @TipoCodigo AND Destino = @Destino;

            DELETE FROM dbo.MON_SEGUIMIENTO
            WHERE IdOrigen = @IdOrigen AND TipoCodigo = @TipoCodigo AND Destino = @Destino
              AND TomadoPor IS NULL AND Nota IS NULL AND RevisionManualPor IS NULL
              AND (SilenciadoHasta IS NULL OR SilenciadoHasta <= GETDATE());
            """,
            new
            {
                request.IdOrigen,
                TipoCodigo = Recortar(request.TipoCodigo, 30).ToUpperInvariant(),
                Destino = Recortar(request.Destino, 120),
                Usuario = usuario,
                request.Tomar,
                request.RevisionManual,
                CambiarSilencio = request.CambiarSilencio,
                request.SilenciarHasta,
                CambiarNota = request.CambiarNota,
                Nota = NullSiVacio(Recortar(request.Nota, 500))
            }, cancellationToken: ct)).ConfigureAwait(false);

        await appEvents.LogAuditAsync("MonitorClientes", "Seguimiento", "MON_SEGUIMIENTO",
            MonitorClave.Armar(request.IdOrigen, request.TipoCodigo, request.Destino), "Seguimiento del monitor actualizado.",
            new { request.Tomar, request.RevisionManual, request.CambiarSilencio, request.SilenciarHasta, request.CambiarNota, Usuario = usuario }, ct).ConfigureAwait(false);
    }

    public async Task<int> LimpiarSeguimientosAsync(MonitorTableroDto tablero, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tablero);
        var conProblema = tablero.Filas
            .Where(f => f.Estado != MonitorEstado.Ok)
            .Select(f => f.Clave)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
        var seguimientos = (await cn.QueryAsync<SeguimientoFila>(new CommandDefinition(
            "SELECT IdOrigen, LTRIM(RTRIM(TipoCodigo)) AS TipoCodigo, Destino, TomadoPor, TomadoFecha, SilenciadoHasta, SilenciadoPor, Nota, RevisionManualPor, RevisionManualFecha FROM dbo.MON_SEGUIMIENTO;",
            cancellationToken: ct)).ConfigureAwait(false)).ToList();

        var tocados = 0;
        foreach (var s in seguimientos)
        {
            var resuelta = !conProblema.Contains(MonitorClave.Armar(s.IdOrigen, s.TipoCodigo, s.Destino));
            var silencioVencido = s.SilenciadoHasta is null || s.SilenciadoHasta <= tablero.FechaHora;
            var parametros = new { s.IdOrigen, s.TipoCodigo, s.Destino };

            if (resuelta && silencioVencido)
            {
                tocados += await cn.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM dbo.MON_SEGUIMIENTO WHERE IdOrigen = @IdOrigen AND TipoCodigo = @TipoCodigo AND Destino = @Destino;",
                    parametros, cancellationToken: ct)).ConfigureAwait(false);
            }
            else if (resuelta && (s.TomadoPor is not null || s.Nota is not null || s.RevisionManualPor is not null))
            {
                tocados += await cn.ExecuteAsync(new CommandDefinition(
                    """
                    UPDATE dbo.MON_SEGUIMIENTO SET TomadoPor = NULL, TomadoFecha = NULL, Nota = NULL,
                           RevisionManualPor = NULL, RevisionManualFecha = NULL, FechaModificacion = GETDATE()
                    WHERE IdOrigen = @IdOrigen AND TipoCodigo = @TipoCodigo AND Destino = @Destino;
                    """, parametros, cancellationToken: ct)).ConfigureAwait(false);
            }
            else if (!resuelta && silencioVencido && s.SilenciadoHasta is not null && s.TomadoPor is null && s.Nota is null && s.RevisionManualPor is null)
            {
                tocados += await cn.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM dbo.MON_SEGUIMIENTO WHERE IdOrigen = @IdOrigen AND TipoCodigo = @TipoCodigo AND Destino = @Destino;",
                    parametros, cancellationToken: ct)).ConfigureAwait(false);
            }
        }

        return tocados;
    }

    public async Task<MonitorAvisoConfigDto> GetAvisoConfigAsync(CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
        var valores = (await cn.QueryAsync<(string Clave, string? Valor)>(new CommandDefinition(
                "SELECT LTRIM(RTRIM(Clave)), Valor FROM dbo.MON_CONFIG;", cancellationToken: ct)).ConfigureAwait(false))
            .ToDictionary(x => x.Clave, x => (x.Valor ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase);

        string V(string clave) => valores.TryGetValue(clave, out var v) ? v : string.Empty;

        return new MonitorAvisoConfigDto
        {
            Activo = !string.Equals(V("AVISO_ACTIVO"), "NO", StringComparison.OrdinalIgnoreCase),
            Prioridades = V("AVISO_PRIORIDADES"),
            RepetirMinutos = int.TryParse(V("AVISO_REPETIR_MINUTOS"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) && r >= 0 ? r : 120,
            UsuariosPush = V("AVISO_USUARIOS_PUSH"),
            IdHilo = long.TryParse(V("AVISO_ID_HILO"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) && h > 0 ? h : null,
            UltimoEnvio = ParsearFecha(V("AVISO_ULTIMO_ENVIO")),
            UltimaFirma = V("AVISO_ULTIMA_FIRMA"),
            Forzar = V("AVISO_FORZAR") == "1",
            BackupIdHilo = long.TryParse(V("BACKUP_ID_HILO"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bh) && bh > 0 ? bh : null,
            BackupFirma = V("BACKUP_FIRMA")
        };
    }

    public async Task<IReadOnlyList<string>> GetUsuariosPushAsync(string sistema, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sistema)) return [];
        try
        {
            await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
            // Las bases antiguas pueden no tener Activo o EsGrupo.
            var columnas = (await cn.QueryAsync<string>(new CommandDefinition(
                "SELECT name FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.TA_USUARIOS');",
                cancellationToken: ct)).ConfigureAwait(false)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (columnas.Count == 0) return [];
            var sql = $"""
                SELECT DISTINCT LTRIM(RTRIM(NOMBRE))
                FROM dbo.TA_USUARIOS
                WHERE UPPER(LTRIM(RTRIM(SISTEMA))) = @Sistema
                  AND LTRIM(RTRIM(ISNULL(NOMBRE, N''))) <> N''
                  {(columnas.Contains("Activo") ? "AND ISNULL(Activo, 1) = 1" : string.Empty)}
                  {(columnas.Contains("EsGrupo") ? "AND ISNULL(EsGrupo, 0) = 0" : string.Empty)}
                ORDER BY 1;
                """;
            return (await cn.QueryAsync<string>(new CommandDefinition(sql,
                new { Sistema = sistema.Trim().ToUpperInvariant() }, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            await appEvents.LogErrorAsync("MonitorClientes", "UsuariosPush", ex,
                "No se pudieron cargar los usuarios centrales para los avisos push.", ct: ct).ConfigureAwait(false);
            throw;
        }
    }

    public async Task GuardarAvisoConfigAsync(MonitorAvisoConfigDto config, string usuario, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        var prioridades = string.Join(",", config.PrioridadesLista.Select(p => Recortar(p, 10)).Distinct(StringComparer.OrdinalIgnoreCase));
        var usuarios = string.Join(",", config.UsuariosPushLista.Select(u => Recortar(u, 80)).Distinct(StringComparer.OrdinalIgnoreCase));

        await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
        await GrabarConfigAsync(cn, new Dictionary<string, string>
        {
            ["AVISO_ACTIVO"] = config.Activo ? "SI" : "NO",
            ["AVISO_PRIORIDADES"] = prioridades,
            ["AVISO_REPETIR_MINUTOS"] = Math.Clamp(config.RepetirMinutos, 0, 10080).ToString(CultureInfo.InvariantCulture),
            ["AVISO_USUARIOS_PUSH"] = usuarios
        }, Recortar(usuario, 80), ct).ConfigureAwait(false);

        await appEvents.LogAuditAsync("MonitorClientes", "AvisoConfig", "MON_CONFIG", "AVISO",
            "Configuración de avisos del monitor actualizada.",
            new { config.Activo, Prioridades = prioridades, config.RepetirMinutos, UsuariosPush = usuarios, Usuario = usuario }, ct).ConfigureAwait(false);
    }

    public async Task GuardarAvisoEstadoAsync(MonitorAvisoConfigDto config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
        await GrabarConfigAsync(cn, new Dictionary<string, string>
        {
            ["AVISO_ID_HILO"] = config.IdHilo?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            ["AVISO_ULTIMO_ENVIO"] = config.UltimoEnvio?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? string.Empty,
            ["AVISO_ULTIMA_FIRMA"] = config.UltimaFirma.Length > 1000 ? config.UltimaFirma[..1000] : config.UltimaFirma,
            ["AVISO_FORZAR"] = config.Forzar ? "1" : "0",
            ["BACKUP_ID_HILO"] = config.BackupIdHilo?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            ["BACKUP_FIRMA"] = config.BackupFirma.Length > 1000 ? config.BackupFirma[..1000] : config.BackupFirma
        }, "MONITOR", ct).ConfigureAwait(false);
    }

    public async Task SolicitarAvisoAhoraAsync(string usuario, CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
        await GrabarConfigAsync(cn, new Dictionary<string, string> { ["AVISO_FORZAR"] = "1" }, Recortar(usuario, 80), ct).ConfigureAwait(false);
    }

    // ---- AlfaActualizacion_Monitor ---------------------------------------------------------

    public async Task<int> PublicarActualizacionAsync(string version, string archivoRemoto, string sha256, long tamanioBytes,
        string? notas, string usuario, CancellationToken ct = default)
    {
        var v = Recortar(version, 30);
        var archivo = Recortar(archivoRemoto, 300).Replace('\\', '/');
        var hash = Recortar(sha256, 64).ToLowerInvariant();
        if (!EsVersionValida(v))
            throw new InvalidOperationException("La versión tiene que tener el formato AAAAMMDD-NN (ej. 20261029-01).");
        if (archivo.Length == 0 || archivo.Contains("..", StringComparison.Ordinal))
            throw new InvalidOperationException("Falta la ruta del archivo en AlfaArchivos.");
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit))
            throw new InvalidOperationException("El SHA-256 tiene que tener 64 caracteres hexadecimales.");
        if (tamanioBytes <= 0)
            throw new InvalidOperationException("Falta el tamaño del archivo.");

        await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
        var id = await cn.QuerySingleAsync<int>(new CommandDefinition(
            """
            UPDATE dbo.MON_ACTUALIZACION
            SET ArchivoRemoto = @Archivo, Sha256 = @Hash, TamanioBytes = @Tamanio, Notas = @Notas
            WHERE Version = @Version;
            IF @@ROWCOUNT = 0
                INSERT INTO dbo.MON_ACTUALIZACION (Version, ArchivoRemoto, Sha256, TamanioBytes, Notas, UsuarioAlta)
                VALUES (@Version, @Archivo, @Hash, @Tamanio, @Notas, @Usuario);
            SELECT IdVersion FROM dbo.MON_ACTUALIZACION WHERE Version = @Version;
            """,
            new { Version = v, Archivo = archivo, Hash = hash, Tamanio = tamanioBytes, Notas = NullSiVacio(Recortar(notas, 500)), Usuario = Recortar(usuario, 80) },
            cancellationToken: ct)).ConfigureAwait(false);

        await appEvents.LogAuditAsync("MonitorClientes", "PublicarActualizacion", "MON_ACTUALIZACION", id.ToString(CultureInfo.InvariantCulture),
            "Versión de AlfaActualizacion_Monitor publicada.", new { Version = v, Archivo = archivo, TamanioBytes = tamanioBytes }, ct).ConfigureAwait(false);
        return id;
    }

    public async Task<IReadOnlyList<MonitorActualizacionDto>> GetActualizacionesAsync(CancellationToken ct = default)
    {
        await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
        return (await cn.QueryAsync<MonitorActualizacionDto>(new CommandDefinition(
            """
            SELECT a.IdVersion, a.Version, a.ArchivoRemoto, a.Sha256, a.TamanioBytes, a.Notas, a.Liberacion, a.ClientesPrueba,
                   a.FechaAlta, a.UsuarioAlta, a.FechaLiberacion, a.UsuarioLiberacion,
                   (SELECT COUNT(*) FROM dbo.MON_ESTADO e INNER JOIN dbo.MON_ORIGEN o ON o.IdOrigen = e.IdOrigen
                    WHERE o.Desactivado = 0 AND e.TipoCodigo = N'ACTUALIZACION' AND e.Destino = a.Version) AS Instalaciones
            FROM dbo.MON_ACTUALIZACION a
            ORDER BY a.Version DESC;
            """, cancellationToken: ct)).ConfigureAwait(false)).ToList();
    }

    public async Task<IReadOnlyList<MonitorInstalacionDto>> GetInstalacionesAsync(string version, CancellationToken ct = default)
    {
        var ver = (version ?? string.Empty).Trim();
        if (ver.Length == 0) return [];
        await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
        return (await cn.QueryAsync<MonitorInstalacionDto>(new CommandDefinition(
            """
            SELECT LTRIM(RTRIM(o.ClienteCodigo)) AS ClienteCodigo,
                   ISNULL(LTRIM(RTRIM(c.RAZON_SOCIAL)), N'') AS RazonSocial,
                   o.LicenciaPrincipal, o.DbServidor, o.DbNombre, o.HostCliente,
                   e.Resultado, e.FechaReporte
            FROM dbo.MON_ESTADO e
            INNER JOIN dbo.MON_ORIGEN o ON o.IdOrigen = e.IdOrigen
            OUTER APPLY (
                SELECT TOP (1) v.RAZON_SOCIAL
                FROM dbo.VT_CLIENTES v
                WHERE LTRIM(RTRIM(v.CODIGO)) = LTRIM(RTRIM(o.ClienteCodigo))
            ) c
            WHERE o.Desactivado = 0 AND e.TipoCodigo = N'ACTUALIZACION' AND e.Destino = @Version
            ORDER BY e.FechaReporte DESC;
            """, new { Version = ver }, cancellationToken: ct)).ConfigureAwait(false)).ToList();
    }

    public async Task CambiarLiberacionAsync(int idVersion, string liberacion, string? clientesPrueba, string usuario, CancellationToken ct = default)
    {
        var lib = (liberacion ?? string.Empty).Trim().ToUpperInvariant();
        if (!MonitorLiberacion.Valores.Contains(lib))
            throw new InvalidOperationException("Liberación inválida.");
        var prueba = string.Join(",", (clientesPrueba ?? string.Empty)
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => Recortar(c, 15))
            .Distinct(StringComparer.OrdinalIgnoreCase));
        if (lib == MonitorLiberacion.Prueba && prueba.Length == 0)
            throw new InvalidOperationException("Para liberar a prueba hay que indicar al menos un código de cliente.");

        await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
        var filas = await cn.ExecuteAsync(new CommandDefinition(
            """
            UPDATE dbo.MON_ACTUALIZACION
            SET Liberacion = @Liberacion, ClientesPrueba = @Prueba, FechaLiberacion = GETDATE(), UsuarioLiberacion = @Usuario
            WHERE IdVersion = @IdVersion;
            """, new { IdVersion = idVersion, Liberacion = lib, Prueba = NullSiVacio(Recortar(prueba, 500)), Usuario = Recortar(usuario, 80) },
            cancellationToken: ct)).ConfigureAwait(false);
        if (filas == 0)
            throw new InvalidOperationException("La versión no existe.");

        await appEvents.LogAuditAsync("MonitorClientes", "LiberarActualizacion", "MON_ACTUALIZACION", idVersion.ToString(CultureInfo.InvariantCulture),
            "Liberación de AlfaActualizacion_Monitor cambiada.", new { Liberacion = lib, ClientesPrueba = prueba, Usuario = usuario }, ct).ConfigureAwait(false);
    }

    public async Task<MonitorActualizacionPendienteDto?> GetActualizacionPendienteAsync(string licenciaPrincipal, string? versionInstalada, CancellationToken ct = default)
    {
        var licencia = (licenciaPrincipal ?? string.Empty).Trim();
        if (licencia.Length == 0)
            throw new InvalidOperationException("Falta licenciaPrincipal.");
        var cliente = await centralClientes.GetByLicenciaPrincipalAsync(licencia, ct).ConfigureAwait(false)
            ?? throw new KeyNotFoundException("licencia-inexistente");
        var codigo = Recortar(cliente.IdCliente, 15);

        await using var cn = await AbrirAsync(ct).ConfigureAwait(false);
        var prioridad = await cn.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(
            "SELECT TOP (1) LTRIM(RTRIM(Clasificacion)) FROM dbo.VT_CLIENTES WHERE LTRIM(RTRIM(CODIGO)) = @Codigo;",
            new { Codigo = codigo }, cancellationToken: ct)).ConfigureAwait(false);
        var versiones = (await cn.QueryAsync<MonitorActualizacionDto>(new CommandDefinition(
            """
            SELECT IdVersion, Version, ArchivoRemoto, Sha256, TamanioBytes, Liberacion, ClientesPrueba
            FROM dbo.MON_ACTUALIZACION WHERE Liberacion <> N'NADIE';
            """, cancellationToken: ct)).ConfigureAwait(false)).ToList();

        var elegida = ElegirActualizacion(versiones, codigo, prioridad, versionInstalada);
        return elegida is null
            ? null
            : new MonitorActualizacionPendienteDto
            {
                Version = elegida.Version,
                ArchivoRemoto = elegida.ArchivoRemoto,
                Sha256 = elegida.Sha256,
                TamanioBytes = elegida.TamanioBytes
            };
    }

    /// <summary>Formato de versión: AAAAMMDD-NN. Así el orden alfabético es el orden de publicación.</summary>
    internal static bool EsVersionValida(string? version)
        => version is { Length: 11 } v && v[8] == '-' && v[..8].All(char.IsAsciiDigit) && v[9..].All(char.IsAsciiDigit);

    /// <summary>La versión más nueva que le corresponde al cliente y que es posterior a la instalada.</summary>
    internal static MonitorActualizacionDto? ElegirActualizacion(IEnumerable<MonitorActualizacionDto> versiones,
        string clienteCodigo, string? prioridad, string? versionInstalada)
    {
        var instalada = EsVersionValida(versionInstalada?.Trim()) ? versionInstalada!.Trim() : string.Empty;
        var esPrioritario = prioridad?.Trim() is "1" or "2";
        return versiones
            .Where(v => EsVersionValida(v.Version))
            .Where(v => string.CompareOrdinal(v.Version, instalada) > 0)
            .Where(v =>
            {
                var lib = (v.Liberacion ?? string.Empty).Trim().ToUpperInvariant();
                if (lib == MonitorLiberacion.Nadie)
                    return false;
                if (v.ClientesPruebaLista.Contains(clienteCodigo.Trim(), StringComparer.OrdinalIgnoreCase))
                    return true;
                return lib == MonitorLiberacion.Todos || (lib == MonitorLiberacion.P1P2 && esPrioritario);
            })
            .OrderByDescending(v => v.Version, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static async Task GrabarConfigAsync(SqlConnection cn, IReadOnlyDictionary<string, string> valores, string usuario, CancellationToken ct)
    {
        foreach (var (clave, valor) in valores)
        {
            await cn.ExecuteAsync(new CommandDefinition(
                """
                UPDATE dbo.MON_CONFIG SET Valor = @Valor, FechaModificacion = GETDATE(), UsuarioModificacion = @Usuario WHERE Clave = @Clave;
                IF @@ROWCOUNT = 0
                    INSERT INTO dbo.MON_CONFIG (Clave, Valor, UsuarioModificacion) VALUES (@Clave, @Valor, @Usuario);
                """, new { Clave = clave, Valor = valor, Usuario = usuario }, cancellationToken: ct)).ConfigureAwait(false);
        }
    }

    private async Task<SqlConnection> AbrirAsync(CancellationToken ct)
    {
        if (!Disponible)
            throw new InvalidOperationException("Esta instalación no tiene configurada la conexión AlfaGestion.");
        var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        await AsegurarEsquemaAsync(cn, ct).ConfigureAwait(false);
        return cn;
    }

    internal sealed class SeguimientoFila
    {
        public int IdOrigen { get; init; }
        public string TipoCodigo { get; init; } = string.Empty;
        public string Destino { get; init; } = string.Empty;
        public string? TomadoPor { get; init; }
        public DateTime? TomadoFecha { get; init; }
        public DateTime? SilenciadoHasta { get; init; }
        public string? SilenciadoPor { get; init; }
        public string? Nota { get; init; }
        public string? RevisionManualPor { get; init; }
        public DateTime? RevisionManualFecha { get; init; }
    }

    internal static void AplicarSeguimiento(IReadOnlyList<MonitorFilaDto> filas, IReadOnlyList<SeguimientoFila> seguimientos, DateTime ahora)
    {
        var porClave = seguimientos
            .GroupBy(s => MonitorClave.Armar(s.IdOrigen, s.TipoCodigo, s.Destino), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var f in filas)
        {
            if (!porClave.TryGetValue(f.Clave, out var s))
                continue;
            f.TomadoPor = NullSiVacio(s.TomadoPor?.Trim());
            f.TomadoFecha = f.TomadoPor is null ? null : s.TomadoFecha;
            f.Nota = NullSiVacio(s.Nota?.Trim());
            f.RevisionManualPor = NullSiVacio(s.RevisionManualPor?.Trim());
            f.RevisionManualFecha = f.RevisionManualPor is null ? null : s.RevisionManualFecha;
            if (s.SilenciadoHasta is { } hasta && hasta > ahora)
            {
                f.Silenciado = true;
                f.SilenciadoHasta = hasta;
                f.SilenciadoPor = s.SilenciadoPor;
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Evaluación (sin base de datos, para poder probarla)
    // ---------------------------------------------------------------------------------------------

    internal sealed class LimiteCliente
    {
        public string ClienteCodigo { get; init; } = string.Empty;
        public string TipoCodigo { get; init; } = string.Empty;
        public int? AvisoMinutos { get; init; }
        public int? CriticoMinutos { get; init; }
        public bool Desactivado { get; init; }
    }

    internal sealed class OrigenFila
    {
        public int IdOrigen { get; init; }
        public string ClienteCodigo { get; init; } = string.Empty;
        public string RazonSocial { get; init; } = string.Empty;
        public string PrioridadCodigo { get; init; } = string.Empty;
        public string PrioridadDescripcion { get; init; } = string.Empty;
        public string DbServidor { get; init; } = string.Empty;
        public string DbNombre { get; init; } = string.Empty;
        public string? HostCliente { get; init; }
        public string? VersionSistema { get; init; }
        public DateTime UltimoReporte { get; init; }
    }

    internal sealed class EstadoFila
    {
        public int IdOrigen { get; init; }
        public string TipoCodigo { get; init; } = string.Empty;
        public string Destino { get; init; } = string.Empty;
        public DateTime? UltimoOk { get; init; }
        public DateTime? UltimoIntento { get; init; }
        public string? Resultado { get; init; }
        public string? Mensaje { get; init; }
        /// <summary>Solo DISCO: espacio libre y total en GB.</summary>
        public decimal? LibreGB { get; init; }
        public decimal? TotalGB { get; init; }
    }

    /// <summary>Controles cuyo dato no depende del reporte del Timer (lo informa EM_Backup a ALFA_CENTRAL).</summary>
    internal static bool TieneFuentePropia(string tipoCodigo)
        => string.Equals(tipoCodigo, TipoBackupNube, StringComparison.OrdinalIgnoreCase)
            || string.Equals(tipoCodigo, TipoDisco, StringComparison.OrdinalIgnoreCase);

    internal static IReadOnlyList<MonitorFilaDto> Evaluar(
        DateTime ahora,
        IReadOnlyList<MonitorTipoControlDto> tipos,
        IReadOnlyList<LimiteCliente> limites,
        IReadOnlyList<OrigenFila> origenes,
        IReadOnlyList<EstadoFila> estados,
        ISet<(int IdOrigen, string Tipo)>? controlesApagados = null)
    {
        bool Apagado(int idOrigen, string tipo)
            => controlesApagados is not null && controlesApagados.Contains((idOrigen, tipo.ToUpperInvariant()));

        var tiposPorCodigo = tipos.ToDictionary(t => t.Codigo, StringComparer.OrdinalIgnoreCase);
        var limitesPorClave = limites
            .GroupBy(l => (Cliente: l.ClienteCodigo.ToUpperInvariant(), Tipo: l.TipoCodigo.ToUpperInvariant()))
            .ToDictionary(g => g.Key, g => g.First());
        var estadosPorOrigen = estados.ToLookup(e => e.IdOrigen);
        var filas = new List<MonitorFilaDto>();

        foreach (var origen in origenes)
        {
            var reporteVencido = false;
            if (tiposPorCodigo.TryGetValue(TipoReporte, out var tipoReporte) && tipoReporte.Activo
                && !Desactivado(limitesPorClave, origen.ClienteCodigo, TipoReporte) && !Apagado(origen.IdOrigen, TipoReporte))
            {
                var (aviso, critico) = Limites(limitesPorClave, origen.ClienteCodigo, tipoReporte);
                var edad = ahora - origen.UltimoReporte;
                var estado = PorEdad(edad, aviso, critico);
                reporteVencido = estado != MonitorEstado.Ok;
                filas.Add(Fila(origen, tipoReporte, string.Empty, origen.UltimoReporte, origen.UltimoReporte, null, null, estado,
                    estado == MonitorEstado.Ok
                        ? $"Reportó hace {Duracion(edad)}"
                        : $"El sistema no reporta hace {Duracion(edad)}{TextoLimite(estado, aviso, critico)}"));
            }

            foreach (var e in estadosPorOrigen[origen.IdOrigen])
            {
                if (!tiposPorCodigo.TryGetValue(e.TipoCodigo, out var tipo) || !tipo.Activo
                    || Desactivado(limitesPorClave, origen.ClienteCodigo, tipo.Codigo) || Apagado(origen.IdOrigen, tipo.Codigo))
                    continue;

                MonitorEstado estado;
                string motivo;
                // BACKUP_NUBE y DISCO no los manda el Timer: los informa EM_Backup a ALFA_CENTRAL (2026-12-22).
                // Aunque el Timer no reporte, ese dato es real y se evalúa igual: un backup que sí se subió
                // no tiene que quedar tapado como "Sin datos".
                if (reporteVencido && !TieneFuentePropia(tipo.Codigo))
                {
                    estado = MonitorEstado.SinDatos;
                    motivo = "Sin datos nuevos: el sistema no está reportando";
                }
                else if (string.Equals(tipo.Medida, "RESULTADO", StringComparison.OrdinalIgnoreCase))
                {
                    (estado, motivo) = PorResultado(e.Resultado, e.UltimoIntento, ahora);
                }
                else if (string.Equals(tipo.Medida, "ESPACIO", StringComparison.OrdinalIgnoreCase))
                {
                    var (aviso, critico) = Limites(limitesPorClave, origen.ClienteCodigo, tipo);
                    (estado, motivo) = PorEspacio(e.LibreGB, e.TotalGB, e.UltimoIntento, aviso, critico);
                }
                else if (string.Equals(tipo.Medida, "VENCE", StringComparison.OrdinalIgnoreCase))
                {
                    var (aviso, critico) = Limites(limitesPorClave, origen.ClienteCodigo, tipo);
                    (estado, motivo) = PorVencimiento(e.UltimoOk, e.Resultado, ahora, aviso, critico);
                }
                else
                {
                    var (aviso, critico) = Limites(limitesPorClave, origen.ClienteCodigo, tipo);
                    if (e.UltimoOk is null)
                    {
                        estado = critico is null && aviso is null ? MonitorEstado.Ok : MonitorEstado.Critico;
                        motivo = "Nunca registró una ejecución correcta";
                    }
                    else
                    {
                        var edad = ahora - e.UltimoOk.Value;
                        estado = PorEdad(edad, aviso, critico);
                        motivo = estado == MonitorEstado.Ok
                            ? $"Último OK hace {Duracion(edad)}"
                            : $"Sin OK hace {Duracion(edad)}{TextoLimite(estado, aviso, critico)}";
                        if (estado == MonitorEstado.Ok && (EsError(e.Resultado)
                            || string.Equals(e.Resultado, "ADVERTENCIA", StringComparison.OrdinalIgnoreCase)))
                        {
                            estado = MonitorEstado.Aviso;
                            motivo = $"El último intento falló (último OK hace {Duracion(edad)})";
                        }
                    }
                }

                filas.Add(Fila(origen, tipo, e.Destino, e.UltimoOk, e.UltimoIntento, e.Resultado, e.Mensaje, estado, motivo));
            }
        }

        return filas
            .OrderBy(f => f.Estado)
            .ThenBy(f => string.IsNullOrEmpty(f.PrioridadCodigo) ? 1 : 0)
            .ThenBy(f => OrdenPrioridad(f.PrioridadCodigo))
            .ThenBy(f => f.RazonSocial, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(f => f.ClienteCodigo, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.DbNombre, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.TipoOrden)
            .ThenBy(f => f.Destino, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static MonitorFilaDto Fila(OrigenFila o, MonitorTipoControlDto tipo, string destino, DateTime? ultimoOk,
        DateTime? ultimoIntento, string? resultado, string? mensaje, MonitorEstado estado, string motivo)
        => new()
        {
            IdOrigen = o.IdOrigen,
            ClienteCodigo = o.ClienteCodigo,
            RazonSocial = string.IsNullOrWhiteSpace(o.RazonSocial) ? o.ClienteCodigo : o.RazonSocial,
            PrioridadCodigo = o.PrioridadCodigo,
            PrioridadDescripcion = o.PrioridadDescripcion,
            DbServidor = o.DbServidor,
            DbNombre = o.DbNombre,
            HostCliente = o.HostCliente,
            VersionSistema = o.VersionSistema,
            UltimoReporte = o.UltimoReporte,
            TipoCodigo = tipo.Codigo,
            TipoNombre = tipo.Nombre,
            TipoOrden = tipo.Orden,
            Medida = tipo.Medida,
            Destino = destino,
            UltimoOk = ultimoOk,
            UltimoIntento = ultimoIntento,
            Resultado = resultado,
            Mensaje = mensaje,
            Estado = estado,
            Motivo = motivo
        };

    private static (int? Aviso, int? Critico) Limites(
        IReadOnlyDictionary<(string Cliente, string Tipo), LimiteCliente> limites, string cliente, MonitorTipoControlDto tipo)
        => limites.TryGetValue((cliente.ToUpperInvariant(), tipo.Codigo.ToUpperInvariant()), out var propio)
            ? (propio.AvisoMinutos ?? tipo.AvisoMinutos, propio.CriticoMinutos ?? tipo.CriticoMinutos)
            : (tipo.AvisoMinutos, tipo.CriticoMinutos);

    private static bool Desactivado(IReadOnlyDictionary<(string Cliente, string Tipo), LimiteCliente> limites, string cliente, string tipo)
        => limites.TryGetValue((cliente.ToUpperInvariant(), tipo.ToUpperInvariant()), out var propio) && propio.Desactivado;

    internal static MonitorEstado PorEdad(TimeSpan edad, int? avisoMinutos, int? criticoMinutos)
    {
        if (criticoMinutos is > 0 && edad.TotalMinutes >= criticoMinutos.Value)
            return MonitorEstado.Critico;
        if (avisoMinutos is > 0 && edad.TotalMinutes >= avisoMinutos.Value)
            return MonitorEstado.Aviso;
        return MonitorEstado.Ok;
    }

    /// <summary>
    /// Espacio en disco: límites en GB libres (aviso / crítico del tipo o del cliente) y además
    /// 10% / 5% del total del disco.
    /// </summary>
    internal static (MonitorEstado, string) PorEspacio(decimal? libreGB, decimal? totalGB, DateTime? fecha, int? avisoGB, int? criticoGB)
    {
        if (libreGB is null || totalGB is not > 0)
            return (MonitorEstado.Aviso, "No se pudo leer el espacio del disco");

        var libre = libreGB.Value;
        var porcentaje = libre * 100m / totalGB.Value;
        var estado = (criticoGB is > 0 && libre < criticoGB.Value) || porcentaje < 5m ? MonitorEstado.Critico
            : (avisoGB is > 0 && libre < avisoGB.Value) || porcentaje < 10m ? MonitorEstado.Aviso
            : MonitorEstado.Ok;
        var es = CultureInfo.GetCultureInfo("es-AR");
        var texto = $"Libre {libre.ToString("0.#", es)} GB de {totalGB.Value.ToString("0", es)} GB ({porcentaje.ToString("0", es)}%)";
        if (fecha is { } f)
            texto += $", informado el {f.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture)}";
        return (estado, texto);
    }

    private static (MonitorEstado, string) PorResultado(string? resultado, DateTime? ultimoIntento, DateTime ahora)
    {
        var cuando = ultimoIntento is { } u ? $" (hace {Duracion(ahora - u)})" : string.Empty;
        if (EsError(resultado))
            return (MonitorEstado.Critico, $"La última ejecución terminó con error{cuando}");
        if (string.Equals(resultado, "ADVERTENCIA", StringComparison.OrdinalIgnoreCase))
            return (MonitorEstado.Aviso, $"La última ejecución terminó con advertencias{cuando}");
        return (MonitorEstado.Ok, ultimoIntento is null ? "Sin ejecuciones registradas" : $"Última ejecución correcta{cuando}");
    }

    /// <summary>
    /// Certificados y similares: <paramref name="vence"/> es la fecha de vencimiento y los límites son
    /// minutos antes de esa fecha. Si el sistema no pudo leerlo (sin archivo, ilegible) queda en aviso.
    /// </summary>
    internal static (MonitorEstado, string) PorVencimiento(DateTime? vence, string? resultado, DateTime ahora, int? avisoMinutos, int? criticoMinutos)
    {
        if (vence is null || EsError(resultado))
            return (MonitorEstado.Aviso, "No se pudo leer la fecha de vencimiento");

        var fecha = vence.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var falta = vence.Value - ahora;
        if (falta <= TimeSpan.Zero)
            return (MonitorEstado.Critico, $"Venció el {fecha} (hace {Duracion(-falta)})");
        if (criticoMinutos is > 0 && falta.TotalMinutes <= criticoMinutos.Value)
            return (MonitorEstado.Critico, $"Vence el {fecha} (en {Duracion(falta)})");
        if (avisoMinutos is > 0 && falta.TotalMinutes <= avisoMinutos.Value)
            return (MonitorEstado.Aviso, $"Vence el {fecha} (en {Duracion(falta)})");
        return (MonitorEstado.Ok, $"Vence el {fecha} (en {Duracion(falta)})");
    }

    private static bool EsError(string? resultado)
        => string.Equals(resultado, "ERROR", StringComparison.OrdinalIgnoreCase);

    private static string TextoLimite(MonitorEstado estado, int? aviso, int? critico)
        => estado switch
        {
            MonitorEstado.Critico when critico is > 0 => $"; límite {Duracion(TimeSpan.FromMinutes(critico.Value))}",
            MonitorEstado.Aviso when aviso is > 0 => $"; aviso desde {Duracion(TimeSpan.FromMinutes(aviso.Value))}",
            _ => string.Empty
        };

    private static int OrdenPrioridad(string codigo)
        => int.TryParse(codigo, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue;

    /// <summary>"45 min", "3 h 20 min", "2 d 4 h".</summary>
    internal static string Duracion(TimeSpan t)
    {
        if (t < TimeSpan.Zero)
            t = TimeSpan.Zero;
        if (t.TotalMinutes < 1)
            return "menos de 1 min";
        if (t.TotalHours < 1)
            return $"{(int)t.TotalMinutes} min";
        if (t.TotalDays < 1)
            return t.Minutes == 0 ? $"{(int)t.TotalHours} h" : $"{(int)t.TotalHours} h {t.Minutes} min";
        return t.Hours == 0 ? $"{(int)t.TotalDays} d" : $"{(int)t.TotalDays} d {t.Hours} h";
    }

    // ---------------------------------------------------------------------------------------------
    // Formato del reporte (texto simple para armarlo fácil desde VB6)
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Una línea por control: <c>TIPO|DESTINO|ULTIMO_OK|ULTIMO_INTENTO|RESULTADO|MENSAJE</c>, fechas
    /// <c>yyyy-MM-dd HH:mm:ss</c> (vacías si no hay). El mensaje es lo último y puede traer "|".
    /// </summary>
    public static IReadOnlyList<MonitorReporteItem> ParsearItems(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return [];

        var items = new List<MonitorReporteItem>();
        foreach (var linea in texto.Split('\n'))
        {
            var l = linea.TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(l))
                continue;
            var partes = l.Split('|', 6);
            items.Add(new MonitorReporteItem
            {
                Tipo = Parte(partes, 0),
                Destino = Parte(partes, 1),
                UltimoOk = ParsearFecha(Parte(partes, 2)),
                UltimoIntento = ParsearFecha(Parte(partes, 3)),
                Resultado = Parte(partes, 4),
                Mensaje = Parte(partes, 5)
            });
        }

        return items;
    }

    public static DateTime? ParsearFecha(string? texto)
        => !string.IsNullOrWhiteSpace(texto)
           && DateTime.TryParseExact(texto.Trim(), FormatosFecha, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha)
            ? fecha
            : null;

    private static string Parte(string[] partes, int indice)
        => indice < partes.Length ? partes[indice].Trim() : string.Empty;

    // ---------------------------------------------------------------------------------------------

    private async Task AsegurarEsquemaAsync(SqlConnection cn, CancellationToken ct)
    {
        if (_esquemaListo)
            return;

        await EsquemaLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_esquemaListo)
                return;

            var existe = await cn.ExecuteScalarAsync<int>(new CommandDefinition(MonitorClientesSchema.VerificacionSql, cancellationToken: ct)).ConfigureAwait(false);
            if (existe != 1)
            {
                await cn.ExecuteAsync(new CommandDefinition(MonitorClientesSchema.Script, commandTimeout: 120, cancellationToken: ct)).ConfigureAwait(false);
                logger.LogInformation("Se aplicó en la base central el esquema del Monitor de Clientes (MON_*).");
            }

            _esquemaListo = true;
        }
        finally
        {
            EsquemaLock.Release();
        }
    }

    private static DateTime? Corregir(DateTime? fecha, TimeSpan desfase)
        => fecha is { } f ? f + desfase : null;

    private static string Recortar(string? texto, int largo)
    {
        var t = (texto ?? string.Empty).Trim();
        return t.Length > largo ? t[..largo] : t;
    }

    private static string? NullSiVacio(string? texto)
        => string.IsNullOrWhiteSpace(texto) ? null : texto;
}
