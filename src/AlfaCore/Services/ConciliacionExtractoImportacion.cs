using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using AlfaCore.ConciliacionBancaria.Application.Services;
using AlfaCore.ConciliacionBancaria.Domain.Enums;
using AlfaCore.ConciliacionBancaria.Infrastructure;
using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>El archivo (o todos sus movimientos) ya estaba importado: no hay nada nuevo para guardar.</summary>
public sealed class ConciliacionSinNovedadesException(string message) : InvalidOperationException(message);

/// <summary>
/// Importa, clasifica y propone coincidencias para un extracto ya leído, sin depender de la sesión web.
/// La usan la pantalla de Conciliación y el importador automático. No confirma la transacción: la decide quien llama.
/// </summary>
public static class ConciliacionExtractoImportacion
{
    public static async Task<ConciliacionResultado> GuardarAsync(SqlConnection cn, SqlTransaction tx, ConciliacionArchivo archivo,
        ConciliacionLectura lectura, BankSource banco, string cuenta, string user, CancellationToken token = default)
    {
        CommandDefinition Cmd(string sql,object? args=null)=>new(sql,args,tx,commandTimeout:120,cancellationToken:token);
        var valido=await cn.ExecuteScalarAsync<bool>(Cmd("""
            SELECT CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.MA_CUENTAS WHERE LTRIM(RTRIM(CODIGO))=@cuenta
                AND LTRIM(RTRIM(MEDIODEPAGO))='DB' AND ISNULL(Dada_De_Baja,0)=0 AND ISNULL(TITULO,0)=0) THEN 1 ELSE 0 END);
            """,new { cuenta=cuenta.Trim() }));
        if(!valido) throw new InvalidOperationException("Seleccioná una cuenta bancaria activa del plan de cuentas (medio de pago DB).");
        var hash=Convert.ToHexString(SHA256.HashData(archivo.Contenido));
        var previo=await cn.ExecuteScalarAsync<long?>(Cmd("""
            SELECT TOP (1) ImportacionId FROM dbo.BK_ImportacionExtracto WITH(UPDLOCK,HOLDLOCK)
            WHERE HashArchivo=@hash AND LTRIM(RTRIM(CuentaBanco))=@cuenta;
            """,new { hash,cuenta=cuenta.Trim() }));
        if(previo.HasValue) throw new ConciliacionSinNovedadesException($"Este archivo ya fue importado para esta cuenta: importación #{previo}. Abrila desde Importaciones recientes.");
        var id=await cn.ExecuteScalarAsync<long>(Cmd("""
            INSERT INTO dbo.BK_ImportacionExtracto(OrigenCodigo,ArchivoNombre,ArchivoRuta,HashArchivo,FechaImportacionUtc,UsuarioImportacion,CantidadMovimientos,ImporteTotal,EstadoProceso,CuentaBanco,Observaciones)
            OUTPUT INSERTED.ImportacionId VALUES(@banco,@nombre,'',@hash,SYSUTCDATETIME(),@user,0,0,'PROCESSING',@cuenta,@observaciones);
            """,new { banco=banco.ToString(),nombre=Path.GetFileName(archivo.Nombre),hash,user,cuenta=cuenta.Trim(),
                observaciones=archivo.FechaReferencia.HasValue ? $"Fecha de referencia confirmada: {archivo.FechaReferencia:yyyy-MM-dd}" : null }));
        if (!await cn.ExecuteScalarAsync<bool>(Cmd("SELECT CONVERT(bit,CASE WHEN COL_LENGTH('dbo.BK_ImportacionExtracto','ArchivoOriginal') IS NOT NULL THEN 1 ELSE 0 END)")))
            throw new InvalidOperationException("Ejecutá las actualizaciones de base de datos para conservar el archivo original antes de importar.");
        await cn.ExecuteAsync(Cmd("UPDATE dbo.BK_ImportacionExtracto SET ArchivoOriginal=@contenido WHERE ImportacionId=@id",new {id,contenido=archivo.Contenido}));
        int count=0,duplicates=0;
        decimal total=0;
        var occurrences=new Dictionary<string,int>();
        foreach(var m in lectura.Movimientos)
        {
            token.ThrowIfCancellationRequested();
            var baseKey=ConciliacionBancariaService.Huella(cuenta,banco,m);
            occurrences.TryGetValue(baseKey,out var ordinal);
            occurrences[baseKey]=++ordinal;
            // En Nación/Hipotecario/Patagonia/Galicia el comprobante se reutiliza para gastos e impuestos: no es un ID único de operación.
            var huella=string.IsNullOrWhiteSpace(m.ExternalReference)||banco is BankSource.Nacion or BankSource.Hipotecario or BankSource.Patagonia or BankSource.Galicia ? ConciliacionBancariaService.Hash(baseKey+"|"+ordinal) : baseKey;
            var exists=await cn.ExecuteScalarAsync<bool>(Cmd("""
                SELECT CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.BK_ExtractoMovimiento WITH(UPDLOCK,HOLDLOCK) WHERE HuellaWeb=@huella)
                THEN 1 ELSE 0 END);
                """,new { huella }));
            if(exists) { duplicates++; continue; }
            await cn.ExecuteAsync(Cmd("""
                INSERT INTO dbo.BK_ExtractoMovimiento(ImportacionId,OrigenCodigo,FechaMovimiento,FechaValor,ReferenciaExterna,DescripcionOriginal,Importe,Saldo,ContraparteNombre,ContraparteCuit,JsonOrigen,HuellaWeb)
                VALUES(@id,@banco,@MovementDate,@ValueDate,@ExternalReference,@Description,@Amount,@Balance,@CounterpartyName,@CounterpartyTaxId,@RawDataJson,@huella);
                """,new { id,banco=banco.ToString(),m.MovementDate,m.ValueDate,m.ExternalReference,m.Description,m.Amount,m.Balance,m.CounterpartyName,m.CounterpartyTaxId,m.RawDataJson,huella }));
            count++; total+=m.Amount;
        }
        if(count==0) throw new ConciliacionSinNovedadesException("Todos los movimientos del archivo ya están importados para esta cuenta.");
        var repo=new ConciliacionRepository(cn,tx);
        await new DeterministicClassificationService(repo).ClassifyImportAsync(id,token);
        var tolerancia=await cn.ExecuteScalarAsync<string?>(Cmd("""
            SELECT COALESCE(NULLIF(LTRIM(RTRIM(VALOR)),''),CONVERT(nvarchar(max),ValorAux))
            FROM dbo.TA_CONFIGURACION WHERE CLAVE='CONCILIACION-TOLERANCIA';
            """));
        if (!decimal.TryParse(tolerancia,NumberStyles.Number,CultureInfo.InvariantCulture,out var margen) || margen<0 || margen>100)
            throw new InvalidOperationException("Revisá CONCILIACION-TOLERANCIA en la configuración: debe ser un número entre 0 y 100 con punto decimal.");
        await new DeterministicMatchingService(repo,margen).GenerateMatchesAsync(id,token);
        await cn.ExecuteAsync(Cmd("""
            UPDATE dbo.BK_ImportacionExtracto SET CantidadMovimientos=@count,ImporteTotal=@total,EstadoProceso='IMPORTED' WHERE ImportacionId=@id;
            INSERT INTO dbo.BK_GeneracionAlfaLog(Accion,Resultado,Mensaje,Usuario) VALUES('IMPORTAR','OK',@mensaje,@user);
            """,new { count,total,id,user,mensaje=$"Importación #{id}: {count} movimientos; {duplicates} duplicados omitidos." }));
        return new ConciliacionResultado(id,count,duplicates,total);
    }
}
