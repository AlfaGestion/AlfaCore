using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>Configuración de la burbuja del Asistente Alfa (TA_CONFIGURACION, grupo AYUDA).</summary>
public sealed record AsistenteConfig(bool Habilitada,IReadOnlyList<string> RutasOcultas,string SoporteWhatsapp)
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

/// <summary>
/// Datos de la burbuja del Asistente Alfa (2026-12-11): su configuración y qué primeros pasos ya hizo la empresa
/// (hay artículos, hay comprobantes de venta, hay logo). Solo lectura. Si algo falla, la burbuja sigue andando
/// con los valores por defecto y los pasos sin tildar.
/// </summary>
public interface IAsistenteAyudaService
{
    Task<AsistenteConfig> ConfigAsync(CancellationToken ct=default);
    Task<IReadOnlyList<AsistentePrimerPaso>> PrimerosPasosAsync(CancellationToken ct=default);
}

public sealed class AsistenteAyudaService(ISessionService sessionService,IConfiguration configuration,IAppModeService appMode,
    IConfiguracionGeneralService configuracionGeneral,IAppEventService eventos) : IAsistenteAyudaService
{
    internal const string ClaveHabilitada="AYUDA_BURBUJA_HABILITADA";
    internal const string ClaveRutasOcultas="AYUDA_BURBUJA_RUTAS_OCULTAS";
    internal const string ClaveSoporteWhatsapp="AYUDA_SOPORTE_WHATSAPP";
    internal const string RutasOcultasPorDefecto="=/conversaciones";

    private string ConnectionString => TenantConnectionGuard.Resolve(sessionService,configuration,appMode,"Ayuda");

    public async Task<AsistenteConfig> ConfigAsync(CancellationToken ct=default)
    {
        const string sql="""
            IF OBJECT_ID(N'dbo.TA_CONFIGURACION', N'U') IS NOT NULL
                SELECT UPPER(LTRIM(RTRIM(CLAVE))) AS Clave, LTRIM(RTRIM(ISNULL(VALOR, ''))) AS Valor
                FROM dbo.TA_CONFIGURACION
                WHERE UPPER(LTRIM(RTRIM(CLAVE))) IN (@Habilitada, @Rutas, @Soporte);
            """;
        try
        {
            await using var cn=new SqlConnection(ConnectionString);
            var filas=(await cn.QueryAsync<(string Clave,string Valor)>(new CommandDefinition(sql,
                new {Habilitada=ClaveHabilitada,Rutas=ClaveRutasOcultas,Soporte=ClaveSoporteWhatsapp},cancellationToken:ct)))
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
        var habilitada=!valores.TryGetValue(ClaveHabilitada,out var h) || !(h.Equals("N",StringComparison.OrdinalIgnoreCase) || h=="0" || h.Equals("NO",StringComparison.OrdinalIgnoreCase));
        var rutas=ParsearRutas(valores.TryGetValue(ClaveRutasOcultas,out var r) ? r : RutasOcultasPorDefecto);
        var soporte=new string((valores.TryGetValue(ClaveSoporteWhatsapp,out var s) ? s : "").Where(char.IsDigit).ToArray());
        return new(habilitada,rutas,soporte);
    }

    internal static IReadOnlyList<string> ParsearRutas(string valor)
        => valor.Split(';',',').Select(x=>x.Trim()).Where(x=>x.Length>0)
            .Select(x=>x.StartsWith('=') ? "="+AyudaIaService.RutaRelativa(x[1..]) : AyudaIaService.RutaRelativa(x))
            .Where(x=>x!="/" && x!="=/").Distinct().ToArray();

    public async Task<IReadOnlyList<AsistentePrimerPaso>> PrimerosPasosAsync(CancellationToken ct=default)
    {
        // Vistas de lectura de siempre de Alfa Gestión; si una base no las tiene, el paso queda sin tildar.
        const string sql="""
            DECLARE @Articulos int, @Ventas int;
            SET @Articulos = 0; SET @Ventas = 0;
            IF OBJECT_ID(N'dbo.V_MA_ARTICULOS') IS NOT NULL
                IF EXISTS (SELECT 1 FROM dbo.V_MA_ARTICULOS) SET @Articulos = 1;
            IF OBJECT_ID(N'dbo.V_MV_CPTE') IS NOT NULL
                IF EXISTS (SELECT 1 FROM dbo.V_MV_CPTE) SET @Ventas = 1;
            SELECT @Articulos AS Articulos, @Ventas AS Ventas;
            """;
        var (articulos,ventas,logo)=(false,false,false);
        try
        {
            await using var cn=new SqlConnection(ConnectionString);
            var fila=await cn.QuerySingleAsync<(int Articulos,int Ventas)>(new CommandDefinition(sql,cancellationToken:ct));
            (articulos,ventas)=(fila.Articulos==1,fila.Ventas==1);
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {
            await eventos.LogErrorAsync("Ayuda","AsistentePrimerosPasos",ex,"No se pudo revisar los primeros pasos del Asistente Alfa.");
        }
        try { logo=(await configuracionGeneral.GetLogoInfoAsync(ct)).TieneLogo; }
        catch(Exception ex) when(ex is not OperationCanceledException) { /* ya quedó registrado por ConfiguracionGeneralService */ }
        return [
            new("articulo","Cargá tus artículos","Lo que vendés, con su precio.",articulos,"articulo"),
            new("logo","Subí el logo de tu empresa","Así tus facturas salen con tu marca.",logo,"logo"),
            new("impresion","Elegí cómo se imprime la factura","Hoja A4 o ticketera: armá el diseño.",false,"impresion"),
            new("facturar","Hacé tu primera factura","Te acompaño paso a paso.",ventas,"facturar")];
    }
}
