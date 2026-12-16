using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>Configuración de la burbuja del Asistente Alfa (TA_CONFIGURACION, grupo AYUDA).</summary>
public sealed record AsistenteConfig(bool Habilitada,IReadOnlyList<string> RutasOcultas,string SoporteWhatsapp,
    bool TipsHabilitados=true,int TipsCadaDias=AsistenteAyudaService.TipsCadaDiasPorDefecto)
{
    public static AsistenteConfig PorDefecto { get; }=new(true,AsistenteAyudaService.ParsearRutas(AsistenteAyudaService.RutasOcultasPorDefecto),"");
    /// <summary>Pantallas sin burbuja. "/x" oculta esa pantalla y las de abajo; "=/x" sólo esa (la bandeja de
    /// Conversaciones, donde taparía el botón de enviar, pero no su configuración).</summary>
    public bool OcultaEn(string ruta)
    {
        var r=AyudaIaService.RutaRelativa(ruta);
        return RutasOcultas.Any(o=>o.StartsWith('=') ? r==o[1..] : r==o || r.StartsWith(o+"/",StringComparison.Ordinal));
    }
}

/// <summary>Una tarea de "Primeros pasos". <see cref="Guia"/> es la clave de <see cref="AyudaGuias"/>.</summary>
public sealed record AsistentePrimerPaso(string Clave,string Titulo,string Detalle,bool Hecho,string Guia);

/// <summary>De dónde sale el rubro de la bienvenida: así no se le pregunta al cliente lo que ya se sabe.</summary>
public enum AsistenteOrigenRubro { Ninguno, Demo, Asignado, Arca }

/// <summary>
/// Lo que la burbuja necesita para la bienvenida: la familia del negocio (null si no se sabe), de dónde salió, un detalle
/// para mostrar (la actividad de ARCA o el negocio de la demo) y qué tareas ya están hechas según los datos.
/// </summary>
public sealed record AsistenteRecorridoInfo(string? Familia,AsistenteOrigenRubro Origen,string Detalle,IReadOnlySet<string> HechasPorDatos)
{
    public static AsistenteRecorridoInfo Vacio { get; }=new(null,AsistenteOrigenRubro.Ninguno,"",new HashSet<string>());
}

/// <summary>
/// Lo que la burbuja sabe del usuario al entrar (2026-12-16). <see cref="Valores"/> es lo que recuerda de él
/// (ALFACORE_AYUDA_USUARIO): "vista", "oculta", "rubro", "hechos", "tips", "tip-fecha"... <see cref="Registrado"/>: ya
/// tenía datos guardados (si no, se suben los que quedaron en el navegador de la versión anterior).
/// <see cref="EmpresaEnUso"/>: la empresa ya trabaja con el sistema (no se ofrecen primeros pasos ni se pregunta el rubro).
/// <see cref="UsuarioNuevo"/>: el usuario empezó a entrar después que los demás (un empleado nuevo en una empresa en uso).
/// </summary>
public sealed record AsistenteUsuarioInfo(IReadOnlyDictionary<string,string> Valores,bool Registrado,bool EmpresaEnUso,bool EsDemo,bool UsuarioNuevo)
{
    public static AsistenteUsuarioInfo Vacio { get; }=new(new Dictionary<string,string>(),true,false,false,false);
    public string Valor(string clave)=>Valores.TryGetValue(clave,out var v) ? v : "";
}

/// <summary>
/// Datos de la burbuja del Asistente Alfa (2026-12-11): su configuración y qué primeros pasos ya hizo la empresa
/// (hay artículos, hay comprobantes de venta, hay logo). Solo lectura. Si algo falla, la burbuja sigue andando
/// con los valores por defecto y los pasos sin tildar.
/// </summary>
public interface IAsistenteAyudaService
{
    Task<AsistenteConfig> ConfigAsync(CancellationToken ct=default);
    Task<IReadOnlyList<AsistentePrimerPaso>> PrimerosPasosAsync(CancellationToken ct=default);
    Task<AsistenteRecorridoInfo> RecorridoAsync(CancellationToken ct=default);
    /// <summary>Lo que se recuerda del usuario y cómo es la empresa; anota el día de hoy como día de uso.</summary>
    Task<AsistenteUsuarioInfo> UsuarioAsync(CancellationToken ct=default);
    /// <summary>Guarda (o borra, con null) un dato del usuario. Si falla, queda registrado y la burbuja sigue.</summary>
    Task GuardarUsuarioAsync(string clave,string? valor,CancellationToken ct=default);
}

public sealed class AsistenteAyudaService(ISessionService sessionService,IConfiguration configuration,IAppModeService appMode,
    IConfiguracionGeneralService configuracionGeneral,IAppEventService eventos,
    AlfaCore.Services.Rubros.IRubrosService? rubros=null,IVentaDemoService? demos=null,IAppUserSessionService? usuarios=null) : IAsistenteAyudaService
{
    internal const string ClaveHabilitada="AYUDA_BURBUJA_HABILITADA";
    internal const string ClaveRutasOcultas="AYUDA_BURBUJA_RUTAS_OCULTAS";
    internal const string ClaveSoporteWhatsapp="AYUDA_SOPORTE_WHATSAPP";
    internal const string RutasOcultasPorDefecto="=/conversaciones";
    internal const string ClaveEnUsoComprobantes="AYUDA_EMPRESA_EN_USO_COMPROBANTES";
    internal const string ClaveTipsHabilitados="AYUDA_TIPS_HABILITADOS";
    internal const string ClaveTipsCadaDias="AYUDA_TIPS_CADA_DIAS";
    internal const int EnUsoComprobantesPorDefecto=30;
    internal const int TipsCadaDiasPorDefecto=2;
    /// <summary>Un usuario que empezó a entrar estos días después del primero de la empresa es "nuevo".</summary>
    internal const int DiasUsuarioNuevo=3;

    private string ConnectionString => TenantConnectionGuard.Resolve(sessionService,configuration,appMode,"Ayuda");

    public async Task<AsistenteConfig> ConfigAsync(CancellationToken ct=default)
    {
        const string sql="""
            IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
                SELECT UPPER(LTRIM(RTRIM(CLAVE))) AS Clave, LTRIM(RTRIM(ISNULL(VALOR, ''))) AS Valor
                FROM dbo.TA_CONFIGURACION
                WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN (@Habilitada, @Rutas, @Soporte, @Tips, @TipsDias);
            """;
        try
        {
            await using var cn=new SqlConnection(ConnectionString);
            var filas=(await cn.QueryAsync<(string Clave,string Valor)>(new CommandDefinition(sql,
                new {Habilitada=ClaveHabilitada,Rutas=ClaveRutasOcultas,Soporte=ClaveSoporteWhatsapp,Tips=ClaveTipsHabilitados,TipsDias=ClaveTipsCadaDias},cancellationToken:ct)))
                .GroupBy(f=>f.Clave).ToDictionary(g=>g.Key,g=>g.First().Valor);
            return Desde(filas);
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {
            await eventos.LogErrorAsync("Ayuda","AsistenteConfig",ex,"No se pudo leer la configuración del Asistente Alfa.");
            return AsistenteConfig.PorDefecto;
        }
    }

    internal static AsistenteConfig Desde(IReadOnlyDictionary<string,string> valores)
    {
        var habilitada=!valores.TryGetValue(ClaveHabilitada,out var h) || !EsNo(h);
        var rutas=ParsearRutas(valores.TryGetValue(ClaveRutasOcultas,out var r) ? r : RutasOcultasPorDefecto);
        var soporte=new string((valores.TryGetValue(ClaveSoporteWhatsapp,out var s) ? s : "").Where(char.IsDigit).ToArray());
        var tips=!valores.TryGetValue(ClaveTipsHabilitados,out var t) || !EsNo(t);
        var cada=valores.TryGetValue(ClaveTipsCadaDias,out var d) && int.TryParse(d,out var n) && n>=0 ? Math.Min(n,365) : TipsCadaDiasPorDefecto;
        return new(habilitada,rutas,soporte,tips,cada);
    }

    private static bool EsNo(string v)=>v.Equals("N",StringComparison.OrdinalIgnoreCase) || v=="0" || v.Equals("NO",StringComparison.OrdinalIgnoreCase);

    internal static IReadOnlyList<string> ParsearRutas(string valor)
        => valor.Split(';',',').Select(x=>x.Trim()).Where(x=>x.Length>0)
            .Select(x=>x.StartsWith('=') ? "="+AyudaIaService.RutaRelativa(x[1..]) : AyudaIaService.RutaRelativa(x))
            .Where(x=>x!="/" && x!="=/").Distinct().ToArray();

    public async Task<IReadOnlyList<AsistentePrimerPaso>> PrimerosPasosAsync(CancellationToken ct=default)
        => (await PasosYDatosAsync(ct)).Pasos;

    // Lo que ya está hecho según los datos de la base. Una base nueva trae de fábrica el artículo "*" y la cuenta de
    // consumidor final: esos no cuentan. Vistas y tablas de siempre de Alfa Gestión; si una base no las tiene, queda sin tildar.
    private async Task<(IReadOnlyList<AsistentePrimerPaso> Pasos,IReadOnlySet<string> Hechas)> PasosYDatosAsync(CancellationToken ct)
    {
        const string sql="""
            DECLARE @Articulos int, @Ventas int, @Clientes int, @Mostrador int, @Salon int;
            SET @Articulos = 0; SET @Ventas = 0; SET @Clientes = 0; SET @Mostrador = 0; SET @Salon = 0;
            IF OBJECT_ID(N'dbo.V_MA_ARTICULOS') IS NOT NULL
                IF EXISTS (SELECT 1 FROM dbo.V_MA_ARTICULOS WHERE LTRIM(RTRIM(ISNULL(IDARTICULO, ''))) NOT IN ('', '*')) SET @Articulos = 1;
            IF OBJECT_ID(N'dbo.V_MV_CPTE') IS NOT NULL
                IF EXISTS (SELECT 1 FROM dbo.V_MV_CPTE) SET @Ventas = 1;
            IF OBJECT_ID(N'dbo.VT_CLIENTES') IS NOT NULL
                IF EXISTS (SELECT 1 FROM dbo.VT_CLIENTES WHERE ISNULL(TITULO, 0) = 0
                           AND UPPER(ISNULL(RAZON_SOCIAL, '')) NOT LIKE '%CONSUMIDOR%FINAL%') SET @Clientes = 1;
            IF OBJECT_ID(N'dbo.POS_PUNTOVENTA') IS NOT NULL
            BEGIN
                IF EXISTS (SELECT 1 FROM dbo.POS_PUNTOVENTA WHERE ACTIVO = 1 AND MODO IN ('MOSTRADOR', 'MOSTRADOR_PRODUCCION')) SET @Mostrador = 1;
                IF EXISTS (SELECT 1 FROM dbo.POS_PUNTOVENTA WHERE ACTIVO = 1 AND MODO = 'SALON') SET @Salon = 1;
            END
            SELECT @Articulos AS Articulos, @Ventas AS Ventas, @Clientes AS Clientes, @Mostrador AS Mostrador, @Salon AS Salon;
            """;
        var (articulos,ventas,clientes,mostrador,salon,logo)=(false,false,false,false,false,false);
        try
        {
            await using var cn=new SqlConnection(ConnectionString);
            var fila=await cn.QuerySingleAsync<(int Articulos,int Ventas,int Clientes,int Mostrador,int Salon)>(new CommandDefinition(sql,cancellationToken:ct));
            (articulos,ventas,clientes,mostrador,salon)=(fila.Articulos==1,fila.Ventas==1,fila.Clientes==1,fila.Mostrador==1,fila.Salon==1);
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {
            await eventos.LogErrorAsync("Ayuda","AsistentePrimerosPasos",ex,"No se pudo revisar los primeros pasos del Asistente Alfa.");
        }
        try { logo=(await configuracionGeneral.GetLogoInfoAsync(ct)).TieneLogo; }
        catch(Exception ex) when(ex is not OperationCanceledException) { /* ya quedó registrado por ConfiguracionGeneralService */ }
        IReadOnlyList<AsistentePrimerPaso> pasos=[
            new("articulo","Cargá tus artículos","Lo que vendés, con su precio.",articulos,"articulo"),
            new("logo","Subí el logo de tu empresa","Así tus facturas salen con tu marca.",logo,"logo"),
            new("impresion","Elegí cómo se imprime la factura","Hoja A4 o ticketera: armá el diseño.",false,"impresion"),
            new("facturar","Hacé tu primera factura","Te acompaño paso a paso.",ventas,"facturar")];
        var hechas=pasos.Where(p=>p.Hecho).Select(p=>p.Clave).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(clientes)hechas.Add("cliente");
        if(mostrador)hechas.Add(AyudaRecorridos.PuntoVenta);
        if(salon)hechas.Add(AyudaRecorridos.Salon);
        return (pasos,hechas);
    }

    public async Task<AsistenteRecorridoInfo> RecorridoAsync(CancellationToken ct=default)
    {
        var (_,hechas)=await PasosYDatosAsync(ct);
        var idBase=sessionService.GetActiveSession()?.BaseId ?? 0;
        try
        {
            // 1) Entró por una demo de la página de venta: ya eligió el rubro ahí.
            if(demos is not null && usuarios?.CurrentUser?.CentralLogin is { Length: >0 } login
                && await demos.GetDemoPorLoginAsync(login,ct) is { } demo && AyudaRecorridos.Obtener(demo.Familia) is not null)
                // La demo ya trae datos de ejemplo: igual se muestran todas las tareas, para conocer el sistema;
                // sólo se da por hecho lo que hace falta antes (el punto de venta que la demo ya tiene armado).
                return new(demo.Familia.ToUpperInvariant(),AsistenteOrigenRubro.Demo,demo.NegocioEjemplo,
                    hechas.Where(AyudaRecorridos.EsPrevio).ToHashSet(StringComparer.OrdinalIgnoreCase));
            if(rubros is null || idBase<=0)return AsistenteRecorridoInfo.Vacio with { HechasPorDatos=hechas };
            // 2) ALFA NET ya le cargó el rubro.
            if(await rubros.GetFamiliaDeBaseAsync(idBase,ct) is { } familia)
                return new(familia,AsistenteOrigenRubro.Asignado,"",hechas);
            // 3) Se propone por la actividad del CUIT en ARCA (hay que confirmarlo con un toque). Una empresa que ya usa
            //    el sistema no necesita el recorrido: si lo pide, elige el rubro ella (no se deduce nada).
            if(!await EmpresaEnUsoAsync(ct) && await CuitAsync(ct) is { Length: 11 } cuit && await rubros.ProponerFamiliaAsync(cuit,ct) is { } propuesta)
                return new(propuesta.Familia,AsistenteOrigenRubro.Arca,propuesta.Actividad,hechas);
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {
            await eventos.LogErrorAsync("Ayuda","AsistenteRecorrido",ex,"No se pudo saber el rubro para la bienvenida del Asistente Alfa.");
        }
        return AsistenteRecorridoInfo.Vacio with { HechasPorDatos=hechas };
    }

    // ---- Lo que se recuerda de cada usuario (2026-12-16) ----
    internal const string TablaUsuario="ALFACORE_AYUDA_USUARIO";
    internal const string ClavePrimerDia="primer-dia";
    internal const string ClaveUltimoDia="ultimo-dia";
    internal const string ClaveDias="dias";
    private static readonly HashSet<string> ClavesDeUso=new(StringComparer.OrdinalIgnoreCase){ClavePrimerDia,ClaveUltimoDia,ClaveDias};
    private bool? _enUso;

    private string? UsuarioActual
    {
        get
        {
            var u=(usuarios?.CurrentUser?.UserName ?? "").Trim().ToUpperInvariant();
            return u.Length==0 ? null : u.Length>50 ? u[..50] : u;
        }
    }

    /// <summary>
    /// La empresa ya trabaja con el sistema: tiene al menos <see cref="ClaveEnUsoComprobantes"/> comprobantes de venta
    /// y compra entre los dos. Se cuenta con TOP, sin recorrer la tabla entera. Si no se puede saber, se la trata como nueva.
    /// </summary>
    private async Task<bool> EmpresaEnUsoAsync(CancellationToken ct)
    {
        if(_enUso is { } ya)return ya;
        try
        {
            await using var cn=new SqlConnection(ConnectionString);
            var valor=await cn.ExecuteScalarAsync<string?>(new CommandDefinition("""
                IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
                    SELECT TOP 1 LTRIM(RTRIM(ISNULL(VALOR, ''))) FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = @Clave;
                """,new {Clave=ClaveEnUsoComprobantes},cancellationToken:ct));
            var minimo=int.TryParse(valor,out var n) && n>0 ? Math.Min(n,100000) : EnUsoComprobantesPorDefecto;
            // TOP con un número fijo (no variable): compatibility level 80.
            var sql=$"""
                DECLARE @Ventas int, @Compras int;
                SET @Ventas = 0; SET @Compras = 0;
                IF OBJECT_ID(N'dbo.V_MV_CPTE') IS NOT NULL
                    SELECT @Ventas = COUNT(*) FROM (SELECT TOP {minimo} 1 AS X FROM dbo.V_MV_CPTE) v;
                IF OBJECT_ID(N'dbo.C_MV_Cpte') IS NOT NULL
                    SELECT @Compras = COUNT(*) FROM (SELECT TOP {minimo} 1 AS X FROM dbo.C_MV_Cpte) c;
                SELECT @Ventas + @Compras;
                """;
            var total=await cn.ExecuteScalarAsync<int>(new CommandDefinition(sql,cancellationToken:ct));
            _enUso=total>=minimo;
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {
            await eventos.LogErrorAsync("Ayuda","AsistenteEmpresaEnUso",ex,"No se pudo saber si la empresa ya usa el sistema.");
            _enUso=false;
        }
        return _enUso.Value;
    }

    private async Task<bool> EsDemoAsync(CancellationToken ct)
    {
        if(demos is null || usuarios?.CurrentUser?.CentralLogin is not { Length: >0 } login)return false;
        try { return await demos.GetDemoPorLoginAsync(login,ct) is not null; }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {
            await eventos.LogErrorAsync("Ayuda","AsistenteDemo",ex,"No se pudo saber si el usuario entró por una demo.");
            return false;
        }
    }

    public async Task<AsistenteUsuarioInfo> UsuarioAsync(CancellationToken ct=default)
    {
        var enUso=await EmpresaEnUsoAsync(ct);
        var demo=await EsDemoAsync(ct);
        if(UsuarioActual is not { } usuario)return AsistenteUsuarioInfo.Vacio with { EmpresaEnUso=enUso,EsDemo=demo };
        try
        {
            await using var cn=new SqlConnection(ConnectionString);
            var hay=await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                $"SELECT CASE WHEN OBJECT_ID(N'dbo.{TablaUsuario}', N'U') IS NULL THEN 0 ELSE 1 END;",cancellationToken:ct));
            // Sin la tabla (la actualización todavía no corrió) la burbuja sigue como antes, sin recordar nada nuevo.
            if(hay==0)return AsistenteUsuarioInfo.Vacio with { EmpresaEnUso=enUso,EsDemo=demo };
            var valores=(await cn.QueryAsync<(string Clave,string? Valor)>(new CommandDefinition(
                    $"SELECT LTRIM(RTRIM(Clave)), Valor FROM dbo.{TablaUsuario} WHERE Usuario = @Usuario;",new {Usuario=usuario},cancellationToken:ct)))
                .GroupBy(f=>f.Clave,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First().Valor ?? "",StringComparer.OrdinalIgnoreCase);
            var registrado=valores.Keys.Any(k=>!ClavesDeUso.Contains(k));

            // Días de uso: el primero y cuántos, para saber quién recién empieza.
            var hoy=DateTime.Today.ToString("yyyy-MM-dd");
            if(!valores.TryGetValue(ClavePrimerDia,out var primero) || primero.Length==0)
            {
                primero=hoy;
                await GuardarAsync(cn,usuario,ClavePrimerDia,hoy,ct);
                valores[ClavePrimerDia]=hoy;
            }
            if(!valores.TryGetValue(ClaveUltimoDia,out var ultimo) || ultimo!=hoy)
            {
                var dias=(int.TryParse(valores.GetValueOrDefault(ClaveDias),out var d) ? d : 0)+1;
                await GuardarAsync(cn,usuario,ClaveUltimoDia,hoy,ct);
                await GuardarAsync(cn,usuario,ClaveDias,dias.ToString(),ct);
                valores[ClaveUltimoDia]=hoy;
                valores[ClaveDias]=dias.ToString();
            }
            var inicio=await cn.ExecuteScalarAsync<string?>(new CommandDefinition(
                $"SELECT MIN(Valor) FROM dbo.{TablaUsuario} WHERE Clave = @Clave;",new {Clave=ClavePrimerDia},cancellationToken:ct));
            return new(valores,registrado,enUso,demo,EsUsuarioNuevo(primero,inicio));
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {
            await eventos.LogErrorAsync("Ayuda","AsistenteUsuario",ex,"No se pudo leer lo que el Asistente Alfa recuerda del usuario.");
            return AsistenteUsuarioInfo.Vacio with { EmpresaEnUso=enUso,EsDemo=demo };
        }
    }

    /// <summary>
    /// Nuevo: empezó a entrar unos días después que el primer usuario de la empresa. Los que ya usaban el sistema
    /// cuando llegó la burbuja aparecen todos el primer día, así que no cuentan como nuevos.
    /// </summary>
    internal static bool EsUsuarioNuevo(string? primerDiaUsuario,string? primerDiaEmpresa)
        => DateTime.TryParse(primerDiaUsuario,out var usuario) && DateTime.TryParse(primerDiaEmpresa,out var empresa)
           && usuario>=empresa.AddDays(DiasUsuarioNuevo);

    public async Task GuardarUsuarioAsync(string clave,string? valor,CancellationToken ct=default)
    {
        clave=(clave ?? "").Trim();
        if(UsuarioActual is not { } usuario || clave.Length is 0 or >50)return;
        try
        {
            await using var cn=new SqlConnection(ConnectionString);
            await GuardarAsync(cn,usuario,clave,valor,ct);
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {
            await eventos.LogErrorAsync("Ayuda","AsistenteUsuarioGuardar",ex,$"No se pudo guardar «{clave}» del Asistente Alfa.");
        }
    }

    private static Task GuardarAsync(SqlConnection cn,string usuario,string clave,string? valor,CancellationToken ct)
    {
        var sql=valor is null
            ? $"""
              IF OBJECT_ID(N'dbo.{TablaUsuario}', N'U') IS NOT NULL
                  DELETE FROM dbo.{TablaUsuario} WHERE Usuario = @Usuario AND Clave = @Clave;
              """
            : $"""
              IF OBJECT_ID(N'dbo.{TablaUsuario}', N'U') IS NOT NULL
              BEGIN
                  UPDATE dbo.{TablaUsuario} SET Valor = @Valor, FechaHora = GETDATE() WHERE Usuario = @Usuario AND Clave = @Clave;
                  IF @@ROWCOUNT = 0
                      INSERT INTO dbo.{TablaUsuario} (Usuario, Clave, Valor, FechaHora) VALUES (@Usuario, @Clave, @Valor, GETDATE());
              END
              """;
        return cn.ExecuteAsync(new CommandDefinition(sql,
            new {Usuario=usuario,Clave=clave,Valor=valor is { Length: >2000 } ? valor[..2000] : valor},cancellationToken:ct));
    }

    private async Task<string?> CuitAsync(CancellationToken ct)
    {
        const string sql="""
            IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
                SELECT TOP 1 LTRIM(RTRIM(ISNULL(VALOR, ''))) FROM dbo.TA_CONFIGURACION
                WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN (N'CUIT', N'WSFE_CUIT') AND LTRIM(RTRIM(ISNULL(VALOR, ''))) <> N''
                ORDER BY CASE WHEN UPPER(LTRIM(RTRIM(CLAVE))) = N'CUIT' THEN 0 ELSE 1 END;
            """;
        await using var cn=new SqlConnection(ConnectionString);
        var valor=await cn.ExecuteScalarAsync<string?>(new CommandDefinition(sql,cancellationToken:ct));
        return valor is null ? null : new string(valor.Where(char.IsDigit).ToArray());
    }
}
