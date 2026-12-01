namespace AlfaCore.Services;

/// <summary>
/// Datos del receptor de un comprobante de ventas. Sucursal 0 = el cliente (VT_CLIENTES) tal cual.
/// Una sucursal (MA_CUENTASSUC, config UsaSucursalCliente) factura con sus propios datos, como V_mv_vta
/// cuando se informa SucursalCuenta: razón social, domicilio, documento, condición de IVA y de venta de la
/// sucursal. Un dato vacío en la sucursal toma el del cliente principal; bloqueo y baja valen los de ambos.
/// Las consultas que usan <see cref="Fuente"/> con sucursal deben pasar el parámetro @SucursalCuenta.
/// </summary>
public static class CargaComprobantesReceptor
{
    public static string Fuente(int sucursalCuenta) => sucursalCuenta <= 0 ? "dbo.VT_CLIENTES" : FuenteSucursal;

    private static string Texto(string campo) => $"COALESCE(NULLIF(LTRIM(RTRIM(s.{campo})),''),cl.{campo}) {campo}";

    private static readonly string FuenteSucursal = $"""
        (SELECT cl.CODIGO, cl.CTACODIGO, s.SUCURSAL SucursalCuenta,
            {Texto("RAZON_SOCIAL")}, {Texto("CONTACTO")}, {Texto("CALLE")}, {Texto("NUMERO")}, {Texto("TELEFONO")},
            {Texto("LOCALIDAD")}, {Texto("PROVINCIA")}, {Texto("CPOSTAL")}, {Texto("DOCUMENTO_TIPO")}, {Texto("NUMERO_DOCUMENTO")},
            {Texto("IVA")}, {Texto("idCond_Cpra_Vta")}, {Texto("IdMotivoVta")}, {Texto("IdVendedor")}, {Texto("MAIL")},
            {Texto("IdLista")}, {Texto("ZONA")}, {Texto("RETIBR_IdRetencion")}, {Texto("RETIBR_IdRetencionOnLine")},
            {Texto("RETIVA_IdRetencion")}, {Texto("RETGAN_IdRetencion")},
            ISNULL(s.Clase, cl.Clase) Clase,
            CONVERT(bit, CASE WHEN ISNULL(cl.BLOQUEO,0)<>0 OR ISNULL(s.Bloqueo,0)<>0 THEN 1 ELSE 0 END) BLOQUEO,
            CONVERT(bit, CASE WHEN ISNULL(cl.Dada_De_Baja,0)<>0 OR ISNULL(s.Dada_De_Baja,0)<>0 THEN 1 ELSE 0 END) Dada_De_Baja,
            CONVERT(bit, ISNULL(s.ExentoIvaArticulos, cl.ExentoIvaArticulos)) ExentoIvaArticulos,
            ISNULL(s.Limite_Credito, cl.Limite_Credito) Limite_Credito,
            ISNULL(s.Descuento, cl.Descuento) Descuento
         FROM dbo.VT_CLIENTES cl
         JOIN dbo.MA_CUENTASSUC s ON LTRIM(RTRIM(s.CODIGO)) = LTRIM(RTRIM(cl.CODIGO)) AND s.SUCURSAL = @SucursalCuenta)
        """;
}
