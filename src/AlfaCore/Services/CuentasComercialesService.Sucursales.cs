using AlfaCore.Models;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AlfaCore.Services;

/// <summary>
/// Sucursales de clientes (MA_CUENTASSUC), como el campo Sucursal de V_MA_Clientes.frm con
/// UsaSucursalCliente = SI: cada sucursal tiene sus propios datos (razón social, domicilio, CUIT, IVA,
/// condiciones) y su propia facturación automática (MA_CUENTAS_AUTOCPTES con SucursalCuenta = sucursal).
/// La carga de comprobantes factura cada sucursal aparte con esos datos (CargaComprobantesReceptor).
/// </summary>
public sealed partial class CuentasComercialesService
{
    public Task<IReadOnlyList<CuentaComercialSucursalDto>> GetSucursalesAsync(string codigo, CancellationToken ct = default)
        => ExecuteLoggedAsync("Clientes", "Sucursales", async token =>
        {
            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            if (!await TablaSucursalesExisteAsync(cn, null, token))
                return (IReadOnlyList<CuentaComercialSucursalDto>)[];
            var autocptes = await TablasFacturacionAutomaticaExistenAsync(cn, null, token);
            return (IReadOnlyList<CuentaComercialSucursalDto>)(await cn.QueryAsync<CuentaComercialSucursalDto>(new CommandDefinition($"""
                SELECT s.SUCURSAL AS Sucursal, ISNULL(s.RAZON_SOCIAL, '') AS RazonSocial, ISNULL(s.LOCALIDAD, '') AS Localidad,
                    CONVERT(bit, ISNULL(s.Dada_De_Baja, 0)) AS DadaDeBaja,
                    {(autocptes ? """
                        CONVERT(bit, CASE WHEN EXISTS (SELECT 1 FROM dbo.MA_CUENTAS_AUTOCPTES a
                            WHERE a.Cuenta = s.CODIGO AND a.SucursalCuenta = s.SUCURSAL AND ISNULL(a.Activo, 0) = 1) THEN 1 ELSE 0 END)
                        """ : "CONVERT(bit, 0)")} AS FacturacionAutomatica
                FROM dbo.MA_CUENTASSUC s
                WHERE LTRIM(RTRIM(s.CODIGO)) = @Codigo AND s.SUCURSAL > 0
                ORDER BY s.SUCURSAL;
                """, new { Codigo = codigo.Trim() }, cancellationToken: token))).ToList();
        }, "No se pudieron cargar las sucursales del cliente.", ct);

    public Task<CuentaComercialSucursalDetalleDto?> GetSucursalAsync(string codigo, int sucursal, CancellationToken ct = default)
        => ExecuteLoggedAsync("Clientes", "Sucursal", async token =>
        {
            if (sucursal <= 0) throw new InvalidOperationException("Elegí una sucursal (1 o más); la 0 es el cliente principal.");
            // La sucursal hereda lo que no tiene en MA_CUENTASSUC (código, moneda, clasificación) del cliente principal.
            var principal = await GetByIdAsync(CuentaComercialTipo.Cliente, codigo, token);
            if (principal is null) return null;

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            if (!await TablaSucursalesExisteAsync(cn, null, token))
                throw new InvalidOperationException("Esta base no tiene la tabla de sucursales de clientes (MA_CUENTASSUC).");
            var fila = await cn.QuerySingleOrDefaultAsync<SucursalRow>(new CommandDefinition("""
                SELECT ISNULL(RAZON_SOCIAL, '') RazonSocial, ISNULL(CONTACTO, '') Contacto, ISNULL(CALLE, '') Calle, ISNULL(NUMERO, '') Numero,
                    ISNULL(PISO, '') Piso, ISNULL(DEPARTAMENTO, '') Departamento, ISNULL(CPOSTAL, '') CodigoPostal, ISNULL(LOCALIDAD, '') Localidad,
                    ISNULL(PROVINCIA, '') Provincia, ISNULL(PAIS, '') Pais, ISNULL(TELEFONO, '') Telefono, ISNULL(FAX, '') Fax,
                    ISNULL(MAIL, '') Mail, ISNULL(WEB, '') Web, ISNULL(DOCUMENTO_TIPO, '') DocumentoTipo, ISNULL(NUMERO_DOCUMENTO, '') NumeroDocumento,
                    ISNULL(IVA, '') Iva, ISNULL(CONVERT(nvarchar(max), OBSERVACIONES), '') Observaciones, CONVERT(decimal(19,4), Limite_Credito) LimiteCredito,
                    ISNULL(idCond_Cpra_Vta, '') Condicion, ISNULL(IdLista, '') Lista, CONVERT(smallint, Clase) Clase, ISNULL(IdVendedor, '') Vendedor,
                    ISNULL(CodigoImputacion, '') CodigoImputacion, ISNULL(LugarEntrega, '') LugarEntrega, ISNULL(CONVERT(nvarchar(max), DatosPago), '') DatosPago,
                    CONVERT(bit, ISNULL(ExentoIvaServicios, 0)) ExentoIvaServicios, CONVERT(bit, ISNULL(ExentoIvaArticulos, 0)) ExentoIvaArticulos,
                    CONVERT(bit, ISNULL(ExentoIVAOtros, 0)) ExentoIvaOtros, CONVERT(bit, ISNULL(Bloqueo, 0)) Bloqueado,
                    CONVERT(bit, ISNULL(Dada_De_Baja, 0)) DadaDeBaja, FechaHora_Grabacion Alta, FechaHora_Modificacion Modificacion
                FROM dbo.MA_CUENTASSUC WHERE LTRIM(RTRIM(CODIGO)) = @Codigo AND SUCURSAL = @Sucursal;
                """, new { Codigo = principal.Codigo.Trim(), Sucursal = sucursal }, cancellationToken: token));

            var detalle = principal;
            detalle.FacturacionAutomatica = await LoadFacturacionAutomaticaAsync(cn, principal.Codigo, token, sucursal);
            detalle.ClavePortal = string.Empty;
            detalle.Manual = string.Empty;
            detalle.NotaCuenta = string.Empty;
            if (fila is null)
            {
                // Alta como en el VB6 («Se dará de alta una nueva sucursal»): se parte de los datos del cliente.
                return new CuentaComercialSucursalDetalleDto { Sucursal = sucursal, Existe = false, Detalle = detalle };
            }

            detalle.RazonSocial = fila.RazonSocial.Trim(); detalle.Contacto = fila.Contacto.Trim();
            detalle.Calle = fila.Calle.Trim(); detalle.Numero = fila.Numero.Trim(); detalle.Piso = fila.Piso.Trim();
            detalle.Departamento = fila.Departamento.Trim(); detalle.CodigoPostal = fila.CodigoPostal.Trim();
            detalle.Localidad = fila.Localidad.Trim(); detalle.ProvinciaCodigo = fila.Provincia; detalle.PaisCodigo = fila.Pais;
            detalle.Telefono = fila.Telefono.Trim(); detalle.Fax = fila.Fax.Trim(); detalle.Mail = fila.Mail.Trim(); detalle.Web = fila.Web.Trim();
            detalle.DocumentoTipoCodigo = fila.DocumentoTipo; detalle.NumeroDocumento = fila.NumeroDocumento.Trim(); detalle.IvaCodigo = fila.Iva;
            detalle.Observaciones = fila.Observaciones; detalle.LimiteCredito = fila.LimiteCredito;
            detalle.CondicionComercialCodigo = fila.Condicion; detalle.ListaPrecioCodigo = fila.Lista; detalle.Clase = fila.Clase;
            detalle.VendedorCodigo = fila.Vendedor; detalle.CodigoImputacion = fila.CodigoImputacion.Trim();
            detalle.LugarEntrega = fila.LugarEntrega; detalle.DatosPago = fila.DatosPago;
            detalle.ExentoIvaServicios = fila.ExentoIvaServicios; detalle.ExentoIvaArticulos = fila.ExentoIvaArticulos;
            detalle.ExentoIvaOtros = fila.ExentoIvaOtros; detalle.Bloqueado = fila.Bloqueado;
            detalle.Activo = !fila.DadaDeBaja;
            detalle.FechaHoraGrabacion = fila.Alta; detalle.FechaHoraModificacion = fila.Modificacion;
            return new CuentaComercialSucursalDetalleDto { Sucursal = sucursal, Existe = true, DadaDeBaja = fila.DadaDeBaja, Detalle = detalle };
        }, "No se pudo cargar la sucursal del cliente.", ct);

    public Task SaveSucursalAsync(string codigo, int sucursal, CuentaComercialSaveRequest request, bool dadaDeBaja, CancellationToken ct = default)
        => ExecuteLoggedAsync("Clientes", "GuardarSucursal", async token =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (sucursal <= 0) throw new InvalidOperationException("Elegí una sucursal (1 o más); la 0 es el cliente principal.");
            var f = NormalizeRequest(request);
            var errores = new List<string>();
            if (string.IsNullOrWhiteSpace(f.RazonSocial)) errores.Add("la razón social");
            var digitos = new string(f.NumeroDocumento.Where(char.IsAsciiDigit).ToArray());

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync(token);
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(token);
            if (!await TablaSucursalesExisteAsync(cn, tx, token))
                throw new InvalidOperationException("Esta base no tiene la tabla de sucursales de clientes (MA_CUENTASSUC).");
            var cuenta = await cn.ExecuteScalarAsync<string?>(new CommandDefinition(
                "SELECT TOP (1) CODIGO FROM dbo.VT_CLIENTES WHERE LTRIM(RTRIM(CODIGO)) = @Codigo;",
                new { Codigo = codigo.Trim() }, tx, cancellationToken: token))
                ?? throw new InvalidOperationException("El cliente ya no existe en la base activa.");

            // Mismos códigos (con el relleno de cada tabla) que la grabación del cliente principal.
            var documentoTipo = await ResolverCodigoTablaAsync(cn, tx, "TA_TIPODOCUMENTO", "CODIGO", f.DocumentoTipoCodigo, "1", token);
            var esCuit = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM dbo.TA_TIPODOCUMENTO WHERE LTRIM(RTRIM(CODIGO)) = @Codigo AND UPPER(REPLACE(REPLACE(DESCRIPCION,'.',''),' ','')) LIKE '%CUIT%';",
                new { Codigo = documentoTipo.Trim() }, tx, cancellationToken: token)) > 0;
            if (esCuit && !CuentasComercialesValidator.IsValidCuit(digitos)) errores.Add("un CUIT válido");
            if (errores.Count > 0)
                throw new InvalidOperationException($"Para guardar la sucursal completá {string.Join(" y ", errores)}.");

            var p = new DynamicParameters();
            p.Add("Codigo", cuenta); p.Add("Sucursal", sucursal);
            p.Add("RazonSocial", Recortar(f.RazonSocial, 100)); p.Add("Contacto", DbNullable(f.Contacto));
            p.Add("Calle", DbNullable(f.Calle)); p.Add("Numero", DbNullable(f.Numero)); p.Add("Piso", DbNullable(f.Piso));
            p.Add("Departamento", DbNullable(f.Departamento)); p.Add("CodigoPostal", DbNullable(f.CodigoPostal));
            p.Add("Localidad", DbNullable(f.Localidad));
            p.Add("Provincia", await ResolverCodigoTablaAsync(cn, tx, "TA_ESTADOS", "CODIGO", f.ProvinciaCodigo, "1", token));
            p.Add("Pais", await ResolverCodigoTablaAsync(cn, tx, "TA_PAISES", "CODIGO", f.PaisCodigo, "1", token));
            p.Add("Telefono", DbNullable(f.Telefono)); p.Add("Fax", DbNullable(f.Fax)); p.Add("Mail", DbNullable(f.Mail));
            p.Add("Web", DbNullable(f.Web)); p.Add("DocumentoTipo", documentoTipo); p.Add("NumeroDocumento", DbNullable(f.NumeroDocumento));
            p.Add("Iva", await ResolverCodigoTablaAsync(cn, tx, "TA_CONDIVA", "CODIGO", f.IvaCodigo, "1", token));
            p.Add("Observaciones", DbNullable(Recortar(f.Observaciones, 400))); p.Add("LimiteCredito", f.LimiteCredito ?? 0m);
            p.Add("Condicion", await ResolverCodigoTablaAsync(cn, tx, "V_TA_Cpra_Vta", "IDCond_Cpra_Vta", f.CondicionComercialCodigo, "1", token));
            p.Add("Lista", string.IsNullOrWhiteSpace(f.ListaPrecioCodigo) ? DBNull.Value
                : await ResolverCodigoTablaAsync(cn, tx, "V_MA_PRECIOSCAB", "IdLista", f.ListaPrecioCodigo, "", token));
            p.Add("Clase", f.Clase ?? (short)1);
            p.Add("Vendedor", string.IsNullOrWhiteSpace(f.VendedorCodigo) ? DBNull.Value
                : await ResolverCodigoTablaAsync(cn, tx, "V_TA_VENDEDORES", "IdVendedor", f.VendedorCodigo, "", token));
            p.Add("CodigoImputacion", DbNullable(f.CodigoImputacion)); p.Add("LugarEntrega", DbNullable(Recortar(f.LugarEntrega, 400)));
            p.Add("DatosPago", DbNullable(Recortar(f.DatosPago, 300)));
            p.Add("ExentoIvaServicios", f.ExentoIvaServicios); p.Add("ExentoIvaArticulos", f.ExentoIvaArticulos);
            p.Add("ExentoIvaOtros", f.ExentoIvaOtros); p.Add("Bloqueo", f.Bloqueado); p.Add("DadaDeBaja", dadaDeBaja);

            var existe = await cn.ExecuteScalarAsync<int>(new CommandDefinition(
                "SELECT COUNT(*) FROM dbo.MA_CUENTASSUC WHERE LTRIM(RTRIM(CODIGO)) = LTRIM(RTRIM(@Codigo)) AND SUCURSAL = @Sucursal;",
                p, tx, cancellationToken: token)) > 0;
            const string valores = """
                RAZON_SOCIAL = @RazonSocial, CONTACTO = @Contacto, CALLE = @Calle, NUMERO = @Numero, PISO = @Piso, DEPARTAMENTO = @Departamento,
                CPOSTAL = @CodigoPostal, LOCALIDAD = @Localidad, PROVINCIA = @Provincia, PAIS = @Pais, TELEFONO = @Telefono, FAX = @Fax,
                MAIL = @Mail, WEB = @Web, DOCUMENTO_TIPO = @DocumentoTipo, NUMERO_DOCUMENTO = @NumeroDocumento, IVA = @Iva,
                OBSERVACIONES = @Observaciones, Limite_Credito = @LimiteCredito, idCond_Cpra_Vta = @Condicion, IdLista = @Lista, Clase = @Clase,
                IdVendedor = @Vendedor, CodigoImputacion = @CodigoImputacion, LugarEntrega = @LugarEntrega, DatosPago = @DatosPago,
                ExentoIvaServicios = @ExentoIvaServicios, ExentoIvaArticulos = @ExentoIvaArticulos, ExentoIVAOtros = @ExentoIvaOtros,
                Bloqueo = @Bloqueo, Dada_De_Baja = @DadaDeBaja, FechaHora_Modificacion = GETDATE()
                """;
            await cn.ExecuteAsync(new CommandDefinition(existe
                ? $"UPDATE dbo.MA_CUENTASSUC SET {valores} WHERE LTRIM(RTRIM(CODIGO)) = LTRIM(RTRIM(@Codigo)) AND SUCURSAL = @Sucursal;"
                // Alta como el VB6: misma cuenta, TipoVista CL; el resto de los datos los completa la ficha.
                : $"""
                  INSERT INTO dbo.MA_CUENTASSUC (CODIGO, SUCURSAL, RAZON_SOCIAL, TipoVista, ExentoIvaServicios, ExentoIvaArticulos, ExentoIVAOtros, FechaHora_Grabacion)
                  VALUES (@Codigo, @Sucursal, @RazonSocial, 'CL', @ExentoIvaServicios, @ExentoIvaArticulos, @ExentoIvaOtros, GETDATE());
                  UPDATE dbo.MA_CUENTASSUC SET {valores} WHERE CODIGO = @Codigo AND SUCURSAL = @Sucursal;
                  """, p, tx, cancellationToken: token));

            if (request.FacturacionAutomatica is { } config && await TablasFacturacionAutomaticaExistenAsync(cn, tx, token))
                await SaveFacturacionAutomaticaAsync(cn, tx, cuenta, config, token, sucursal);
            await tx.CommitAsync(token);
        }, "No se pudo guardar la sucursal del cliente.", ct);

    private static string Recortar(string? valor, int largo)
    {
        var texto = (valor ?? string.Empty).Trim();
        return texto.Length > largo ? texto[..largo] : texto;
    }

    private static async Task<bool> TablaSucursalesExisteAsync(SqlConnection cn, SqlTransaction? tx, CancellationToken ct)
        => await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT CASE WHEN OBJECT_ID(N'dbo.MA_CUENTASSUC', N'U') IS NOT NULL THEN 1 ELSE 0 END;",
            transaction: tx, cancellationToken: ct)) == 1;

    private sealed class SucursalRow
    {
        public string RazonSocial { get; set; } = ""; public string Contacto { get; set; } = ""; public string Calle { get; set; } = "";
        public string Numero { get; set; } = ""; public string Piso { get; set; } = ""; public string Departamento { get; set; } = "";
        public string CodigoPostal { get; set; } = ""; public string Localidad { get; set; } = ""; public string Provincia { get; set; } = "";
        public string Pais { get; set; } = ""; public string Telefono { get; set; } = ""; public string Fax { get; set; } = "";
        public string Mail { get; set; } = ""; public string Web { get; set; } = ""; public string DocumentoTipo { get; set; } = "";
        public string NumeroDocumento { get; set; } = ""; public string Iva { get; set; } = ""; public string Observaciones { get; set; } = "";
        public decimal? LimiteCredito { get; set; } public string Condicion { get; set; } = ""; public string Lista { get; set; } = "";
        public short? Clase { get; set; } public string Vendedor { get; set; } = ""; public string CodigoImputacion { get; set; } = "";
        public string LugarEntrega { get; set; } = ""; public string DatosPago { get; set; } = "";
        public bool ExentoIvaServicios { get; set; } public bool ExentoIvaArticulos { get; set; } public bool ExentoIvaOtros { get; set; }
        public bool Bloqueado { get; set; } public bool DadaDeBaja { get; set; }
        public DateTime? Alta { get; set; } public DateTime? Modificacion { get; set; }
    }
}
