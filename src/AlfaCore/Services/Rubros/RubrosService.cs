using System.Text;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services.Rubros;

public interface IRubrosService
{
    // ---- Administrar → Rubros (solo ALFA NET) ----
    Task<RubrosCatalogoDto> GetCatalogoAsync(CancellationToken ct = default);
    /// <summary>Alta o modificación de un rubro o grupo, con sus preguntas. Devuelve el IdRubro.</summary>
    Task<int> GuardarRubroAsync(RubroDto rubro, CancellationToken ct = default);
    Task GuardarGeneralesAsync(IReadOnlyList<RubroPreguntaDto> preguntas, CancellationToken ct = default);
    Task<IReadOnlyList<RubrosClienteFilaDto>> GetClientesAsync(string? buscar, CancellationToken ct = default);
    Task<RubrosClienteDto> GetClienteAsync(string idCliente, CancellationToken ct = default);
    Task GuardarClienteAsync(RubrosClienteDto cliente, CancellationToken ct = default);
    /// <summary>Lee el CUIT de la base, consulta sus actividades en ARCA y propone rubros. No graba nada.</summary>
    Task<RubroPropuestaDto> ProponerDesdeArcaAsync(int idBase, CancellationToken ct = default);

    // ---- uso (Asistente IA y lo que venga) ----
    /// <summary>Rubros de la base (los propios o, si no tiene, los del cliente), el principal primero. Vacío si no tiene.</summary>
    Task<IReadOnlyList<RubroDto>> GetRubrosDeBaseAsync(int idBase, CancellationToken ct = default);
    /// <summary>Preguntas sugeridas para la base según sus rubros (más las generales).</summary>
    Task<IReadOnlyList<string>> GetSugerenciasAsync(int idBase, bool veCostos, int maximo = 4, CancellationToken ct = default);
    /// <summary>Texto para las instrucciones de la IA: qué negocio es y qué importa. Null si la base no tiene rubro.</summary>
    Task<string?> GetContextoIaAsync(int idBase, CancellationToken ct = default);
    /// <summary>Familia del rubro principal de la base (BARES, COMERCIO, DISTRIBUIDORAS, SERVICIOS). Null si no tiene.</summary>
    Task<string?> GetFamiliaDeBaseAsync(int idBase, CancellationToken ct = default);
    /// <summary>
    /// Familia que corresponde a la actividad principal en ARCA del CUIT, con la descripción de esa actividad. Solo lectura
    /// (para la bienvenida del Asistente Alfa: "por tu actividad en ARCA parece Comercio"). Null si no se puede saber.
    /// </summary>
    Task<(string Familia, string Actividad)?> ProponerFamiliaAsync(string cuit, CancellationToken ct = default);
}

/// <summary>
/// Rubros de negocio. El catálogo (grupos, rubros, contexto para la IA, códigos de actividad de ARCA y preguntas sugeridas) y
/// la asignación (por cliente, con rubros propios opcionales por base; uno principal y secundarios) viven en ALFA_CENTRAL y
/// los administra solo ALFA NET (SuperAdmin). Las tablas se crean solas la primera vez, con el catálogo inicial de
/// <see cref="RubrosSemilla"/>. Ver docs/modulos/rubros.md.
/// </summary>
public sealed class RubrosService(
    IConfiguration configuration,
    IAppUserSessionService usuario,
    IAppEventService events,
    ArcaPadronCentralService? padron = null) : IRubrosService
{
    private const string Modulo = "Rubros";
    private static int _esquemaListo;
    private static readonly SemaphoreSlim EsquemaLock = new(1, 1);

    private string? Central => configuration.GetConnectionString("AlfaCentral") is { Length: > 0 } cs ? cs : null;
    private string Quien => (usuario.CurrentUser?.UserName ?? string.Empty).Trim();

    private void ExigirAlfaNet()
    {
        if (usuario.CurrentUser?.SuperAdmin != true)
            throw new InvalidOperationException("Los rubros los administra ALFA NET.");
    }

    private async Task<SqlConnection> AbrirAsync(CancellationToken ct)
    {
        var cs = Central ?? throw new InvalidOperationException("Este servidor no tiene configurada la conexión central.");
        var cn = new SqlConnection(cs);
        await cn.OpenAsync(ct);
        await AsegurarEsquemaAsync(cn, ct);
        return cn;
    }

    // ---- catálogo ----------------------------------------------------------------------------------------------------

    public async Task<RubrosCatalogoDto> GetCatalogoAsync(CancellationToken ct = default)
    {
        ExigirAlfaNet();
        await using var cn = await AbrirAsync(ct);
        return await LeerCatalogoAsync(cn, soloActivos: false, ct);
    }

    private static async Task<RubrosCatalogoDto> LeerCatalogoAsync(SqlConnection cn, bool soloActivos, CancellationToken ct)
    {
        var rubros = (await cn.QueryAsync<RubroDto>(new CommandDefinition($"""
            SELECT IdRubro, Clave, IdPadre, Nombre, ISNULL(ContextoIa, N'') AS ContextoIa, ISNULL(ActividadesArca, N'') AS ActividadesArca, Orden, Activo
            FROM dbo.RUBRO {(soloActivos ? "WHERE Activo = 1" : "")} ORDER BY Orden, Nombre;
            """, cancellationToken: ct))).ToList();
        var preguntas = (await cn.QueryAsync<(int? IdRubro, int IdPregunta, string Texto, bool RequiereCostos, int Orden, bool Activa)>(new CommandDefinition($"""
            SELECT IdRubro, IdPregunta, Texto, RequiereCostos, Orden, Activa FROM dbo.RUBRO_PREGUNTA
            {(soloActivos ? "WHERE Activa = 1" : "")} ORDER BY Orden, IdPregunta;
            """, cancellationToken: ct))).ToList();
        RubroPreguntaDto Dto((int? IdRubro, int IdPregunta, string Texto, bool RequiereCostos, int Orden, bool Activa) p) =>
            new() { IdPregunta = p.IdPregunta, Texto = p.Texto, RequiereCostos = p.RequiereCostos, Orden = p.Orden, Activa = p.Activa };
        foreach (var r in rubros)
            r.Preguntas = preguntas.Where(p => p.IdRubro == r.IdRubro).Select(Dto).ToList();
        return new RubrosCatalogoDto { Rubros = rubros, Generales = preguntas.Where(p => p.IdRubro is null).Select(Dto).ToList() };
    }

    public async Task<int> GuardarRubroAsync(RubroDto rubro, CancellationToken ct = default)
    {
        ExigirAlfaNet();
        var nombre = (rubro.Nombre ?? string.Empty).Trim();
        if (nombre.Length == 0) throw new InvalidOperationException("Escribí el nombre del rubro.");
        if (nombre.Length > 100) throw new InvalidOperationException("El nombre es muy largo (máximo 100 caracteres).");
        var clave = NormalizarClave(string.IsNullOrWhiteSpace(rubro.Clave) ? nombre : rubro.Clave);
        if (clave.Length == 0) throw new InvalidOperationException("La clave tiene que tener letras o números.");
        var actividades = NormalizarActividades(rubro.ActividadesArca);
        var contexto = (rubro.ContextoIa ?? string.Empty).Trim();
        if (contexto.Length > 1000) throw new InvalidOperationException("El contexto para la IA es muy largo (máximo 1000 caracteres).");
        var preguntas = ValidarPreguntas(rubro.Preguntas);

        await using var cn = await AbrirAsync(ct);
        if (rubro.IdPadre is int padre)
        {
            var esGrupo = await cn.ExecuteScalarAsync<int?>(new CommandDefinition(
                "SELECT CASE WHEN IdPadre IS NULL THEN 1 ELSE 0 END FROM dbo.RUBRO WHERE IdRubro = @padre;", new { padre }, cancellationToken: ct));
            if (esGrupo != 1) throw new InvalidOperationException("El grupo elegido no existe o no es un grupo.");
            if (padre == rubro.IdRubro) throw new InvalidOperationException("Un rubro no puede ser su propio grupo.");
        }
        else if (rubro.IdRubro > 0 && await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                     "SELECT COUNT(*) FROM dbo.RUBRO WHERE IdPadre IS NULL AND IdRubro = @Id;", new { Id = rubro.IdRubro }, cancellationToken: ct)) == 0
                 && await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                     "SELECT COUNT(*) FROM dbo.RUBRO_ASIGNACION WHERE IdRubro = @Id;", new { Id = rubro.IdRubro }, cancellationToken: ct)) > 0)
            throw new InvalidOperationException("Este rubro está asignado a clientes: no se puede convertir en grupo.");
        if (await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM dbo.RUBRO WHERE Clave = @clave AND IdRubro <> @Id;", new { clave, Id = rubro.IdRubro }, cancellationToken: ct)) > 0)
            throw new InvalidOperationException($"Ya hay otro rubro con la clave «{clave}».");

        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        var id = rubro.IdRubro;
        var p = new { Id = id, clave, rubro.IdPadre, Nombre = nombre, Contexto = contexto, Actividades = actividades, rubro.Orden, rubro.Activo, Quien };
        if (id > 0)
        {
            if (await cn.ExecuteAsync(new CommandDefinition("""
                    UPDATE dbo.RUBRO SET Clave = @clave, IdPadre = @IdPadre, Nombre = @Nombre, ContextoIa = @Contexto, ActividadesArca = @Actividades,
                           Orden = @Orden, Activo = @Activo, FechaModificacion = GETDATE(), UsuarioModificacion = @Quien
                    WHERE IdRubro = @Id;
                    """, p, tx, cancellationToken: ct)) == 0)
                throw new InvalidOperationException("El rubro ya no existe. Actualizá la pantalla.");
        }
        else
        {
            id = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                INSERT INTO dbo.RUBRO (Clave, IdPadre, Nombre, ContextoIa, ActividadesArca, Orden, Activo, UsuarioModificacion)
                VALUES (@clave, @IdPadre, @Nombre, @Contexto, @Actividades, @Orden, @Activo, @Quien);
                SELECT CAST(SCOPE_IDENTITY() AS int);
                """, p, tx, cancellationToken: ct));
        }
        await ReemplazarPreguntasAsync(cn, tx, id, preguntas, ct);
        await tx.CommitAsync(ct);
        await events.LogAuditAsync(Modulo, "GuardarRubro", "RUBRO", id.ToString(), $"Rubro {nombre} grabado.",
            new { clave, rubro.IdPadre, actividades, rubro.Activo, Preguntas = preguntas.Count }, CancellationToken.None);
        return id;
    }

    public async Task GuardarGeneralesAsync(IReadOnlyList<RubroPreguntaDto> preguntas, CancellationToken ct = default)
    {
        ExigirAlfaNet();
        var lista = ValidarPreguntas(preguntas);
        await using var cn = await AbrirAsync(ct);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        await ReemplazarPreguntasAsync(cn, tx, null, lista, ct);
        await tx.CommitAsync(ct);
        await events.LogAuditAsync(Modulo, "GuardarGenerales", "RUBRO_PREGUNTA", "", "Preguntas generales grabadas.", new { Preguntas = lista.Count }, CancellationToken.None);
    }

    private static List<RubroPreguntaDto> ValidarPreguntas(IEnumerable<RubroPreguntaDto>? preguntas)
    {
        var lista = (preguntas ?? []).Where(q => !string.IsNullOrWhiteSpace(q.Texto)).ToList();
        foreach (var q in lista)
        {
            q.Texto = q.Texto.Trim();
            if (q.Texto.Length > 200) throw new InvalidOperationException($"La pregunta «{q.Texto[..40]}…» es muy larga (máximo 200 caracteres).");
        }
        return lista;
    }

    private static async Task ReemplazarPreguntasAsync(SqlConnection cn, SqlTransaction tx, int? idRubro, IReadOnlyList<RubroPreguntaDto> preguntas, CancellationToken ct)
    {
        await cn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM dbo.RUBRO_PREGUNTA WHERE (@IdRubro IS NULL AND IdRubro IS NULL) OR IdRubro = @IdRubro;", new { IdRubro = idRubro }, tx, cancellationToken: ct));
        var orden = 0;
        foreach (var q in preguntas)
            await cn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO dbo.RUBRO_PREGUNTA (IdRubro, Texto, RequiereCostos, Orden, Activa) VALUES (@IdRubro, @Texto, @RequiereCostos, @Orden, @Activa);
                """, new { IdRubro = idRubro, q.Texto, q.RequiereCostos, Orden = (++orden) * 10, q.Activa }, tx, cancellationToken: ct));
    }

    /// <summary>"Corralón de materiales" → "corralon-de-materiales".</summary>
    internal static string NormalizarClave(string texto)
    {
        var sb = new StringBuilder();
        foreach (var ch in (texto ?? string.Empty).Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            if (char.IsAsciiLetterOrDigit(ch)) sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var clave = sb.ToString().Trim('-');
        return clave.Length > 60 ? clave[..60].Trim('-') : clave;
    }

    /// <summary>"472110, 4752 ;x" → "472110,4752" (solo dígitos, sin repetidos).</summary>
    internal static string NormalizarActividades(string? texto)
    {
        var codigos = (texto ?? string.Empty).Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(c => new string(c.Where(char.IsDigit).ToArray())).Where(c => c.Length >= 2).Distinct().ToList();
        var r = string.Join(",", codigos);
        if (r.Length > 500) throw new InvalidOperationException("Hay demasiados códigos de actividad (máximo 500 caracteres).");
        return r;
    }

    // ---- clientes ----------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<RubrosClienteFilaDto>> GetClientesAsync(string? buscar, CancellationToken ct = default)
    {
        ExigirAlfaNet();
        var texto = (buscar ?? string.Empty).Trim();
        await using var cn = await AbrirAsync(ct);
        return (await cn.QueryAsync<RubrosClienteFilaDto>(new CommandDefinition("""
            SELECT TOP (200) LTRIM(RTRIM(c.idcliente)) AS IdCliente, ISNULL(c.nombre, N'') AS Nombre,
                   ISNULL((SELECT TOP (1) r.Nombre FROM dbo.RUBRO_ASIGNACION a JOIN dbo.RUBRO r ON r.IdRubro = a.IdRubro
                           WHERE a.IdCliente = LTRIM(RTRIM(c.idcliente)) AND a.IdBase = 0 AND a.Principal = 1), N'') AS Principal,
                   ISNULL(STUFF((SELECT N', ' + r.Nombre FROM dbo.RUBRO_ASIGNACION a JOIN dbo.RUBRO r ON r.IdRubro = a.IdRubro
                                 WHERE a.IdCliente = LTRIM(RTRIM(c.idcliente)) AND a.IdBase = 0 AND a.Principal = 0
                                 ORDER BY r.Nombre FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, N''), N'') AS Secundarios,
                   (SELECT COUNT(*) FROM dbo.bases b WHERE LTRIM(RTRIM(b.idcliente)) = LTRIM(RTRIM(c.idcliente))) AS Bases,
                   (SELECT COUNT(DISTINCT a.IdBase) FROM dbo.RUBRO_ASIGNACION a WHERE a.IdCliente = LTRIM(RTRIM(c.idcliente)) AND a.IdBase > 0) AS BasesPropias
            FROM dbo.clientes c
            WHERE ISNULL(c.idcliente, N'') <> N''
              AND (@Texto = N'' OR c.nombre LIKE @Patron OR c.idcliente LIKE @Patron
                   OR EXISTS (SELECT 1 FROM dbo.RUBRO_ASIGNACION a JOIN dbo.RUBRO r ON r.IdRubro = a.IdRubro
                              WHERE a.IdCliente = LTRIM(RTRIM(c.idcliente)) AND r.Nombre LIKE @Patron))
            ORDER BY c.nombre;
            """, new { Texto = texto, Patron = Dir.Tools.Parametros.Contiene(texto) }, cancellationToken: ct))).ToList();
    }

    public async Task<RubrosClienteDto> GetClienteAsync(string idCliente, CancellationToken ct = default)
    {
        ExigirAlfaNet();
        var id = (idCliente ?? string.Empty).Trim();
        await using var cn = await AbrirAsync(ct);
        var nombre = await cn.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT TOP (1) ISNULL(nombre, N'') FROM dbo.clientes WHERE LTRIM(RTRIM(idcliente)) = @id;", new { id }, cancellationToken: ct))
            ?? throw new InvalidOperationException("El cliente ya no existe. Actualizá el listado.");
        var asignaciones = (await cn.QueryAsync<(int IdBase, int IdRubro, bool Principal)>(new CommandDefinition(
            "SELECT IdBase, IdRubro, Principal FROM dbo.RUBRO_ASIGNACION WHERE IdCliente = @id;", new { id }, cancellationToken: ct))).ToList();
        RubroAsignacionDto De(int idBase) => new()
        {
            IdPrincipal = asignaciones.Where(a => a.IdBase == idBase && a.Principal).Select(a => (int?)a.IdRubro).FirstOrDefault(),
            Secundarios = asignaciones.Where(a => a.IdBase == idBase && !a.Principal).Select(a => a.IdRubro).ToList()
        };
        var bases = await cn.QueryAsync<(int Id, string Nombre)>(new CommandDefinition(
            "SELECT id, ISNULL(nombre, N'') FROM dbo.bases WHERE LTRIM(RTRIM(idcliente)) = @id ORDER BY nombre;", new { id }, cancellationToken: ct));
        return new RubrosClienteDto
        {
            IdCliente = id, Nombre = nombre, Cliente = De(0),
            Bases = bases.Select(b => new RubrosBaseDto
            {
                IdBase = b.Id, Nombre = b.Nombre, Propios = asignaciones.Any(a => a.IdBase == b.Id), Asignacion = De(b.Id)
            }).ToList()
        };
    }

    public async Task GuardarClienteAsync(RubrosClienteDto cliente, CancellationToken ct = default)
    {
        ExigirAlfaNet();
        var id = (cliente.IdCliente ?? string.Empty).Trim();
        await using var cn = await AbrirAsync(ct);
        var asignables = (await cn.QueryAsync<int>(new CommandDefinition(
            "SELECT IdRubro FROM dbo.RUBRO WHERE IdPadre IS NOT NULL;", cancellationToken: ct))).ToHashSet();
        var basesDelCliente = (await cn.QueryAsync<int>(new CommandDefinition(
            "SELECT id FROM dbo.bases WHERE LTRIM(RTRIM(idcliente)) = @id;", new { id }, cancellationToken: ct))).ToHashSet();

        var destinos = new List<(int IdBase, RubroAsignacionDto Asignacion)> { (0, cliente.Cliente) };
        foreach (var b in cliente.Bases)
        {
            if (!basesDelCliente.Contains(b.IdBase)) throw new InvalidOperationException($"La base {b.IdBase} no es de este cliente.");
            destinos.Add((b.IdBase, b.Propios ? b.Asignacion : new RubroAsignacionDto()));
        }
        foreach (var (idBase, a) in destinos)
        {
            Normalizar(a);
            if (a.Secundarios.Count > 0 && a.IdPrincipal is null)
                throw new InvalidOperationException("Elegí el rubro principal antes que los secundarios.");
            if ((a.IdPrincipal is int p && !asignables.Contains(p)) || a.Secundarios.Any(s => !asignables.Contains(s)))
                throw new InvalidOperationException("Solo se pueden asignar rubros, no grupos.");
            if (idBase > 0 && a.Vacia && cliente.Bases.First(b => b.IdBase == idBase).Propios)
                throw new InvalidOperationException($"La base {idBase} quedó con rubros propios pero sin ninguno elegido: elegí uno o que use los del cliente.");
        }

        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        await cn.ExecuteAsync(new CommandDefinition("DELETE FROM dbo.RUBRO_ASIGNACION WHERE IdCliente = @id;", new { id }, tx, cancellationToken: ct));
        foreach (var (idBase, a) in destinos)
            foreach (var (idRubro, principal) in a.Secundarios.Select(s => (s, false)).Prepend((a.IdPrincipal ?? 0, true)).Where(x => x.Item1 > 0))
                await cn.ExecuteAsync(new CommandDefinition("""
                    INSERT INTO dbo.RUBRO_ASIGNACION (IdCliente, IdBase, IdRubro, Principal, UsuarioModificacion) VALUES (@id, @idBase, @idRubro, @principal, @Quien);
                    """, new { id, idBase, idRubro, principal, Quien }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        await events.LogAuditAsync(Modulo, "AsignarRubros", "clientes", id, $"Rubros del cliente {id} grabados.",
            destinos.Select(d => new { d.IdBase, d.Asignacion.IdPrincipal, d.Asignacion.Secundarios }), CancellationToken.None);
    }

    /// <summary>Sin repetidos y el principal fuera de los secundarios.</summary>
    internal static void Normalizar(RubroAsignacionDto a) =>
        a.Secundarios = a.Secundarios.Where(s => s > 0 && s != a.IdPrincipal).Distinct().ToList();

    // ---- propuesta desde ARCA ----------------------------------------------------------------------------------------

    public async Task<RubroPropuestaDto> ProponerDesdeArcaAsync(int idBase, CancellationToken ct = default)
    {
        ExigirAlfaNet();
        if (padron is null || !padron.Disponible)
            throw new InvalidOperationException("Este servidor no tiene configurada la consulta central de ARCA.");
        await using var cn = await AbrirAsync(ct);
        var b = await cn.QuerySingleOrDefaultAsync<(string Server, string Db, string User, string Pass)>(new CommandDefinition("""
            SELECT ISNULL(dbserver, N''), ISNULL(dbname, N''), ISNULL(dbuser, N''), ISNULL(dbpassword, N'') FROM dbo.bases WHERE id = @idBase;
            """, new { idBase }, cancellationToken: ct));
        if (string.IsNullOrWhiteSpace(b.Server) || string.IsNullOrWhiteSpace(b.Db))
            throw new InvalidOperationException("La base no tiene servidor o nombre registrados.");

        string cuit;
        try
        {
            await using var cnBase = new SqlConnection(new SqlConnectionStringBuilder
            {
                DataSource = b.Server.Trim(), InitialCatalog = b.Db.Trim(), UserID = b.User.Trim(), Password = b.Pass,
                TrustServerCertificate = true, Encrypt = false, ConnectTimeout = 15, ApplicationName = "AlfaCore.Admin.Rubros", Pooling = false
            }.ConnectionString);
            await cnBase.OpenAsync(ct);
            cuit = ArcaPadronSoap.SoloDigitos(await CorreoSalienteService.LeerConfigAsync(cnBase, "CUIT", ct));
            if (cuit.Length != 11) cuit = ArcaPadronSoap.SoloDigitos(await CorreoSalienteService.LeerConfigAsync(cnBase, "WSFE_CUIT", ct));
        }
        catch (SqlException ex)
        {
            throw new InvalidOperationException($"No se pudo leer el CUIT de la base: {ex.Message}");
        }
        if (cuit.Length != 11)
            throw new InvalidOperationException("La base no tiene el CUIT de la empresa cargado (Configuración General → CUIT).");

        var persona = await padron.ConsultarCuitAsync(cuit, "AlfaCore/Admin/Rubros", Quien, ct, conActividades: true);
        var catalogo = await LeerCatalogoAsync(cn, soloActivos: true, ct);
        var asignacion = Proponer(persona.Actividades, catalogo.Rubros);
        var mensaje = persona.Actividades.Count == 0 ? "ARCA no informó actividades para este CUIT."
            : asignacion.Vacia ? "Ninguna actividad coincide con los códigos del catálogo: elegí los rubros a mano y, si querés, agregá el código al rubro."
            : "Revisá la propuesta y grabá.";
        return new RubroPropuestaDto { Cuit = cuit, RazonSocial = persona.RazonSocial, Actividades = persona.Actividades, Asignacion = asignacion, Mensaje = mensaje };
    }

    /// <summary>
    /// Para cada actividad (la principal primero) busca el rubro cuyo código coincide con más dígitos del principio. La primera
    /// actividad que coincide da el rubro principal y las demás, los secundarios.
    /// </summary>
    internal static RubroAsignacionDto Proponer(IEnumerable<ArcaActividadDto> actividades, IEnumerable<RubroDto> rubros)
    {
        var candidatos = rubros.Where(r => r.Activo && !r.EsGrupo)
            .SelectMany(r => r.ActividadesArca.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(c => (Rubro: r, Codigo: c)))
            .ToList();
        var r = new RubroAsignacionDto();
        foreach (var act in actividades.OrderBy(a => a.Orden))
        {
            var mejor = candidatos.Where(c => act.Codigo.StartsWith(c.Codigo, StringComparison.Ordinal))
                .OrderByDescending(c => c.Codigo.Length).ThenBy(c => c.Rubro.Orden).Select(c => c.Rubro).FirstOrDefault();
            if (mejor is null) continue;
            if (r.IdPrincipal is null) r.IdPrincipal = mejor.IdRubro;
            else if (mejor.IdRubro != r.IdPrincipal && !r.Secundarios.Contains(mejor.IdRubro)) r.Secundarios.Add(mejor.IdRubro);
        }
        return r;
    }

    // ---- uso -----------------------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<RubroDto>> GetRubrosDeBaseAsync(int idBase, CancellationToken ct = default)
        => (await LeerParaBaseAsync(idBase, ct)).Asignados;

    public async Task<string?> GetFamiliaDeBaseAsync(int idBase, CancellationToken ct = default)
    {
        var (asignados, catalogo) = await LeerParaBaseAsync(idBase, ct);
        return catalogo is null || asignados.Count == 0 ? null : Familia(asignados[0], catalogo.Rubros);
    }

    public async Task<(string Familia, string Actividad)?> ProponerFamiliaAsync(string cuit, CancellationToken ct = default)
    {
        cuit = ArcaPadronSoap.SoloDigitos(cuit);
        if (Central is null || padron is null || !padron.Disponible || cuit.Length != 11) return null;
        try
        {
            // El padrón guarda lo consultado y controla el límite diario: no se le pregunta a ARCA en cada ingreso.
            var persona = await padron.ConsultarCuitAsync(cuit, "AlfaCore/Ayuda/Bienvenida", Quien, ct, conActividades: true);
            await using var cn = await AbrirAsync(ct);
            var catalogo = await LeerCatalogoAsync(cn, soloActivos: true, ct);
            var propuesta = Proponer(persona.Actividades, catalogo.Rubros);
            if (propuesta.IdPrincipal is not int id || catalogo.Rubros.FirstOrDefault(r => r.IdRubro == id) is not { } rubro) return null;
            if (Familia(rubro, catalogo.Rubros) is not { } familia) return null;
            var actividad = persona.Actividades.OrderBy(a => a.Orden).FirstOrDefault(a => rubro.ActividadesArca.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(c => a.Codigo.StartsWith(c, StringComparison.Ordinal)))?.Descripcion ?? string.Empty;
            return (familia, actividad.Trim());
        }
        catch (InvalidOperationException)
        {
            // El servidor no tiene certificado o configuración del padrón: la bienvenida pregunta el rubro, no es un error.
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Sin ARCA la bienvenida pregunta el rubro: no frena a nadie.
            await events.LogErrorAsync(Modulo, "ProponerFamilia", ex, "No se pudo proponer el rubro desde ARCA.", ct: CancellationToken.None);
            return null;
        }
    }

    /// <summary>"grupo-comercio" (o un rubro de ese grupo) → "COMERCIO". Null si no es de una de las familias de la página de venta.</summary>
    internal static string? Familia(RubroDto rubro, IEnumerable<RubroDto> rubros)
    {
        var grupo = rubro.IdPadre is int padre ? rubros.FirstOrDefault(r => r.IdRubro == padre) : rubro;
        if (grupo is null) return null;
        var clave = grupo.Clave.Trim();
        if (clave.StartsWith("grupo-", StringComparison.OrdinalIgnoreCase)) clave = clave[6..];
        clave = clave.ToUpperInvariant();
        return VentaRubrosCatalogo.Familias.Any(f => f.Clave == clave) ? clave : null;
    }

    public async Task<IReadOnlyList<string>> GetSugerenciasAsync(int idBase, bool veCostos, int maximo = 4, CancellationToken ct = default)
    {
        var (asignados, catalogo) = await LeerParaBaseAsync(idBase, ct);
        return catalogo is null ? [] : Sugerencias(asignados, catalogo, veCostos, maximo);
    }

    public async Task<string?> GetContextoIaAsync(int idBase, CancellationToken ct = default)
    {
        var (asignados, catalogo) = await LeerParaBaseAsync(idBase, ct);
        return catalogo is null ? null : ContextoIa(asignados, catalogo);
    }

    /// <summary>Rubros asignados a la base (principal primero) y el catálogo activo. Sin central o con error: vacío (no frena a nadie).</summary>
    private async Task<(IReadOnlyList<RubroDto> Asignados, RubrosCatalogoDto? Catalogo)> LeerParaBaseAsync(int idBase, CancellationToken ct)
    {
        if (Central is null || idBase <= 0) return ([], null);
        try
        {
            await using var cn = await AbrirAsync(ct);
            var catalogo = await LeerCatalogoAsync(cn, soloActivos: true, ct);
            var filas = (await cn.QueryAsync<(int IdBase, int IdRubro, bool Principal)>(new CommandDefinition("""
                SELECT a.IdBase, a.IdRubro, a.Principal
                FROM dbo.RUBRO_ASIGNACION a JOIN dbo.bases b ON LTRIM(RTRIM(b.idcliente)) = a.IdCliente
                WHERE b.id = @idBase AND (a.IdBase = 0 OR a.IdBase = @idBase);
                """, new { idBase }, cancellationToken: ct))).ToList();
            // Si la base tiene rubros propios, reemplazan a los del cliente.
            var propios = filas.Where(f => f.IdBase == idBase).ToList();
            var elegidos = propios.Count > 0 ? propios : filas.Where(f => f.IdBase == 0).ToList();
            var porId = catalogo.Rubros.ToDictionary(r => r.IdRubro);
            var asignados = elegidos.OrderByDescending(f => f.Principal).ThenBy(f => porId.TryGetValue(f.IdRubro, out var r) ? r.Orden : 0)
                .Where(f => porId.ContainsKey(f.IdRubro)).Select(f => porId[f.IdRubro]).ToList();
            return (asignados, catalogo);
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            await events.LogErrorAsync(Modulo, "LeerRubrosBase", ex, "No se pudieron leer los rubros de la base.", new { idBase }, ct: CancellationToken.None);
            return ([], null);
        }
    }

    /// <summary>
    /// Elige las preguntas a sugerir: hasta 2 del rubro principal, 1 de cada secundario y el resto, en orden, de los mismos
    /// rubros, de sus grupos y de las generales. Sin el permiso de costos se saltean las que hablan de ganancia o margen.
    /// </summary>
    internal static List<string> Sugerencias(IReadOnlyList<RubroDto> asignados, RubrosCatalogoDto catalogo, bool veCostos, int maximo)
    {
        IEnumerable<string> De(IEnumerable<RubroPreguntaDto> preguntas) =>
            preguntas.Where(q => q.Activa && (veCostos || !q.RequiereCostos)).OrderBy(q => q.Orden).Select(q => q.Texto);
        var porId = catalogo.Rubros.ToDictionary(r => r.IdRubro);
        var grupos = asignados.Select(r => r.IdPadre is int g && porId.TryGetValue(g, out var p) ? p : null)
            .Where(g => g is not null).Select(g => g!).DistinctBy(g => g.IdRubro).ToList();

        var elegidas = new List<string>();
        void Sumar(IEnumerable<string> textos, int cuantas)
        {
            foreach (var t in textos)
            {
                if (elegidas.Count >= maximo || cuantas <= 0) return;
                if (elegidas.Contains(t, StringComparer.OrdinalIgnoreCase)) continue;
                elegidas.Add(t); cuantas--;
            }
        }
        if (asignados.Count > 0) Sumar(De(asignados[0].Preguntas), 2);
        foreach (var s in asignados.Skip(1)) Sumar(De(s.Preguntas), 1);
        foreach (var r in asignados) Sumar(De(r.Preguntas), maximo);
        foreach (var g in grupos) Sumar(De(g.Preguntas), maximo);
        Sumar(De(catalogo.Generales), maximo);
        return elegidas;
    }

    /// <summary>"Rubro del negocio: Corralones (principal); también Ferreterías." + el contexto de cada uno (o el de su grupo).</summary>
    internal static string? ContextoIa(IReadOnlyList<RubroDto> asignados, RubrosCatalogoDto catalogo)
    {
        if (asignados.Count == 0) return null;
        var porId = catalogo.Rubros.ToDictionary(r => r.IdRubro);
        var sb = new StringBuilder($"Rubro del negocio: {asignados[0].Nombre} (principal)");
        if (asignados.Count > 1) sb.Append("; también ").Append(string.Join(", ", asignados.Skip(1).Select(r => r.Nombre)));
        sb.Append('.');
        foreach (var texto in asignados.Select(r => r.ContextoIa.Length > 0 ? r.ContextoIa
                         : r.IdPadre is int g && porId.TryGetValue(g, out var p) ? p.ContextoIa : string.Empty)
                     .Where(t => t.Length > 0).Distinct())
            sb.Append(' ').Append(texto.Trim());
        var r = sb.ToString();
        return r.Length > 1500 ? r[..1500] : r;
    }

    // ---- esquema -------------------------------------------------------------------------------------------------------

    /// <summary>Tablas en ALFA_CENTRAL. Compatibility level 100.</summary>
    internal const string Esquema = """
        IF OBJECT_ID(N'dbo.RUBRO', N'U') IS NULL
            CREATE TABLE dbo.RUBRO
            (
                IdRubro int IDENTITY(1,1) NOT NULL,
                Clave nvarchar(60) NOT NULL,
                IdPadre int NULL,
                Nombre nvarchar(100) NOT NULL,
                ContextoIa nvarchar(1000) NULL,
                ActividadesArca nvarchar(500) NULL,
                Orden int NOT NULL CONSTRAINT DF_RUBRO_Orden DEFAULT (0),
                Activo bit NOT NULL CONSTRAINT DF_RUBRO_Activo DEFAULT (1),
                FechaModificacion datetime NOT NULL CONSTRAINT DF_RUBRO_Fecha DEFAULT (GETDATE()),
                UsuarioModificacion nvarchar(100) NULL,
                CONSTRAINT PK_RUBRO PRIMARY KEY CLUSTERED (IdRubro),
                CONSTRAINT UQ_RUBRO_Clave UNIQUE (Clave)
            );
        IF OBJECT_ID(N'dbo.RUBRO_PREGUNTA', N'U') IS NULL
            CREATE TABLE dbo.RUBRO_PREGUNTA
            (
                IdPregunta int IDENTITY(1,1) NOT NULL,
                IdRubro int NULL,
                Texto nvarchar(200) NOT NULL,
                RequiereCostos bit NOT NULL CONSTRAINT DF_RUBRO_PREGUNTA_Costos DEFAULT (0),
                Orden int NOT NULL CONSTRAINT DF_RUBRO_PREGUNTA_Orden DEFAULT (0),
                Activa bit NOT NULL CONSTRAINT DF_RUBRO_PREGUNTA_Activa DEFAULT (1),
                CONSTRAINT PK_RUBRO_PREGUNTA PRIMARY KEY CLUSTERED (IdPregunta)
            );
        IF OBJECT_ID(N'dbo.RUBRO_ASIGNACION', N'U') IS NULL
            CREATE TABLE dbo.RUBRO_ASIGNACION
            (
                IdCliente nvarchar(40) NOT NULL,
                -- 0 = el cliente (todas sus bases); > 0 = rubros propios de esa base, reemplazan a los del cliente.
                IdBase int NOT NULL,
                IdRubro int NOT NULL,
                Principal bit NOT NULL,
                FechaModificacion datetime NOT NULL CONSTRAINT DF_RUBRO_ASIGNACION_Fecha DEFAULT (GETDATE()),
                UsuarioModificacion nvarchar(100) NULL,
                CONSTRAINT PK_RUBRO_ASIGNACION PRIMARY KEY CLUSTERED (IdCliente, IdBase, IdRubro)
            );
        """;

    private async Task AsegurarEsquemaAsync(SqlConnection cn, CancellationToken ct)
    {
        if (Volatile.Read(ref _esquemaListo) == 1) return;
        await EsquemaLock.WaitAsync(ct);
        try
        {
            if (Volatile.Read(ref _esquemaListo) == 1) return;
            await cn.ExecuteAsync(new CommandDefinition(Esquema, cancellationToken: ct));
            if (await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.RUBRO;", cancellationToken: ct)) == 0)
                await SembrarAsync(cn, ct);
            Volatile.Write(ref _esquemaListo, 1);
        }
        finally { EsquemaLock.Release(); }
    }

    /// <summary>Carga el catálogo inicial (una sola vez, con la tabla vacía).</summary>
    private static async Task SembrarAsync(SqlConnection cn, CancellationToken ct)
    {
        var (grupos, hijos, generales) = RubrosSemilla.Armar();
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct);
        // Otro AlfaCore pudo sembrar entre el control y la transacción.
        if (await cn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM dbo.RUBRO WITH (UPDLOCK, HOLDLOCK);", transaction: tx, cancellationToken: ct)) > 0)
            return;
        async Task<int> Insertar(RubroDto r, int? padre)
        {
            var id = await cn.ExecuteScalarAsync<int>(new CommandDefinition("""
                INSERT INTO dbo.RUBRO (Clave, IdPadre, Nombre, ContextoIa, ActividadesArca, Orden, Activo, UsuarioModificacion)
                VALUES (@Clave, @Padre, @Nombre, @ContextoIa, @ActividadesArca, @Orden, 1, N'SEMILLA');
                SELECT CAST(SCOPE_IDENTITY() AS int);
                """, new { r.Clave, Padre = padre, r.Nombre, r.ContextoIa, r.ActividadesArca, r.Orden }, tx, cancellationToken: ct));
            await ReemplazarPreguntasAsync(cn, tx, id, r.Preguntas, ct);
            return id;
        }
        foreach (var g in grupos)
        {
            var idGrupo = await Insertar(g, null);
            foreach (var r in hijos[g.Clave]) await Insertar(r, idGrupo);
        }
        await ReemplazarPreguntasAsync(cn, tx, null, generales, ct);
        await tx.CommitAsync(ct);
    }
}
