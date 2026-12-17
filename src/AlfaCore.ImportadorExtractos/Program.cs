using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlfaCore.ConciliacionBancaria.Domain.Enums;
using AlfaCore.Models;
using AlfaCore.Services;
using Dapper;
using Microsoft.Data.SqlClient;

// Importador desatendido de extractos bancarios.
//   (sin argumentos)  importa, clasifica y propone coincidencias
//   --simular         hace lo mismo y al final deshace todo
//   --guardar-clave   lee la clave SQL por la entrada estándar y la guarda cifrada para este usuario de Windows
Console.OutputEncoding = Encoding.UTF8;
var carpeta = AppContext.BaseDirectory;
var rutaClave = Path.Combine(carpeta, "clave.bin");
var rutaLog = Path.Combine(carpeta, "importador.log");

void Anotar(string texto)
{
    Console.WriteLine(texto);
    File.AppendAllText(rutaLog, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {texto}{Environment.NewLine}");
}

if (args.Contains("--guardar-clave"))
{
    var clave = Console.ReadLine()?.Trim();
    if (string.IsNullOrEmpty(clave)) { Console.Error.WriteLine("No se recibió ninguna clave."); return 2; }
    File.WriteAllBytes(rutaClave, ProtectedData.Protect(Encoding.UTF8.GetBytes(clave), null, DataProtectionScope.CurrentUser));
    Console.WriteLine("Clave guardada.");
    return 0;
}

var simular = args.Contains("--simular");
try
{
    var config = JsonSerializer.Deserialize<Configuracion>(File.ReadAllText(Path.Combine(carpeta, "importador.json")),
        new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? throw new InvalidOperationException("importador.json está vacío.");
    var conexion = new SqlConnectionStringBuilder
    {
        DataSource = config.Servidor,
        InitialCatalog = config.Base,
        UserID = config.UsuarioSql,
        Password = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(rutaClave), null, DataProtectionScope.CurrentUser)),
        TrustServerCertificate = true,
        ApplicationName = "AlfaCore Importador de extractos"
    };

    await using var cn = new SqlConnection(conexion.ConnectionString);
    await cn.OpenAsync();
    if (await cn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.TA_USUARIOS WHERE LTRIM(RTRIM(NOMBRE))=@u", new { u = config.UsuarioAlfa }) == 0)
        throw new InvalidOperationException($"El usuario '{config.UsuarioAlfa}' no existe en la base {config.Base}.");

    Anotar($"=== {(simular ? "SIMULACIÓN (no se guarda nada)" : "Importación")} en {config.Servidor} / {config.Base} ===");
    var lector = new ConciliacionExtractoLector();
    var desde = DateTime.Today.AddDays(-Math.Max(0, config.DiasHaciaAtras));
    var errores = 0;
    // En simulación todo va en una sola transacción, así se ve cuánto se repite entre archivos.
    await using var simulacion = simular ? (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.ReadCommitted) : null;

    foreach (var fuente in config.Fuentes)
    {
        var banco = Enum.Parse<BankSource>(fuente.Banco, ignoreCase: true);
        var archivos = Directory.Exists(fuente.Carpeta)
            ? new DirectoryInfo(fuente.Carpeta).GetFiles()
                .Where(f => f.Extension.ToLowerInvariant() is ".xlsx" or ".xls" or ".csv" && !f.Name.StartsWith("~$") && f.LastWriteTime >= desde)
                .OrderBy(f => f.LastWriteTime).ToList()
            : [];
        if (archivos.Count == 0)
        {
            errores++;
            Anotar($"{banco}: ATENCIÓN, no hay archivos desde el {desde:dd/MM} en {fuente.Carpeta}. Revisá la descarga.");
            continue;
        }

        foreach (var archivo in archivos)
        {
            var etiqueta = $"{banco} · {archivo.Name}";
            try
            {
                var contenido = new ConciliacionArchivo(archivo.Name, await File.ReadAllBytesAsync(archivo.FullName));
                var lectura = await lector.LeerAsync(contenido, banco);
                if (lectura.RequiereFechaReferencia || lectura.Banco != banco || lectura.Movimientos.Count == 0)
                    throw new InvalidOperationException(lectura.Mensaje);

                var tx = simulacion ?? (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable);
                try
                {
                    if (simular) tx.Save("archivo");
                    var r = await ConciliacionExtractoImportacion.GuardarAsync(cn, tx, contenido, lectura, banco, fuente.Cuenta, config.UsuarioAlfa);
                    var resumen = await cn.QueryAsync<(string Tipo, int Cantidad)>("""
                        SELECT c.TipoMovimiento,COUNT(*) FROM dbo.BK_ExtractoMovimiento m
                        JOIN dbo.BK_MovimientoClasificado c ON c.MovimientoId=m.MovimientoId
                        WHERE m.ImportacionId=@id GROUP BY c.TipoMovimiento ORDER BY c.TipoMovimiento
                        """, new { id = r.ImportacionId }, tx);
                    if (!simular) await tx.CommitAsync();
                    Anotar($"{etiqueta}: {(simular ? "entrarían" : $"importación #{r.ImportacionId},")} {r.Movimientos} nuevos de {lectura.Movimientos.Count} leídos " +
                           $"({r.Duplicados} ya estaban), neto {r.Total:N2}. {string.Join(", ", resumen.Select(x => $"{x.Tipo}: {x.Cantidad}"))}");
                }
                catch
                {
                    if (simular) tx.Rollback("archivo");
                    throw;
                }
                finally { if (!simular) await tx.DisposeAsync(); }
            }
            catch (ConciliacionSinNovedadesException)
            {
                Anotar($"{etiqueta}: sin novedades.");
            }
            catch (Exception ex)
            {
                errores++;
                Anotar($"{etiqueta}: ERROR. {ex.Message}");
            }
        }
    }

    // Recibos: solo coincidencias sin dudas. En simulación se muestran aunque estén desactivados.
    if (config.ConfirmarSeguras || simular)
    {
        Anotar($"--- Cobranzas seguras{(simular && !config.ConfirmarSeguras ? " (desactivadas en la configuración)" : "")} ---");
        var candidatos = await CobranzasService.CandidatosAutomaticosAsync(cn, simulacion,
            DateTime.Today.AddDays(-Math.Max(0, config.DiasCobranzas)));
        if (candidatos.Count == 0) Anotar("No hay ingresos pendientes con coincidencia exacta.");
        foreach (var id in candidatos)
        {
            var tx = simulacion ?? (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                if (simular) tx.Save("cobranza");
                var c = await CobranzasService.CobrarSiEsSeguraAsync(cn, tx, id, config.UsuarioAlfa);
                if (!simular) await tx.CommitAsync();
                Anotar(c.Recibo is null
                    ? $"Queda para revisar · cliente {c.Cliente} · {c.Importe:N2}: {c.Motivo}."
                    : $"{(simular ? "Se cobraría" : $"Recibo CB {c.Recibo.Comprobante}")} · {c.Cliente} · {c.Importe:N2} · cancela {c.Factura}");
            }
            catch (Exception ex)
            {
                if (simular) tx.Rollback("cobranza");
                errores++;
                Anotar($"Movimiento {id}: no se pudo cobrar. {ex.Message}");
            }
            finally { if (!simular) await tx.DisposeAsync(); }
        }
    }

    if (simulacion is not null) await simulacion.RollbackAsync();
    Anotar(errores == 0 ? "Terminado sin errores." : $"Terminado con {errores} problema(s).");
    return errores == 0 ? 0 : 1;
}
catch (Exception ex)
{
    Anotar($"ERROR: {ex.Message}");
    return 2;
}

internal sealed record Configuracion(string Servidor, string Base, string UsuarioSql, string UsuarioAlfa, int DiasHaciaAtras, List<Fuente> Fuentes,
    bool ConfirmarSeguras = false, int DiasCobranzas = 7);
internal sealed record Fuente(string Banco, string Carpeta, string Cuenta);
