using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Facturación automática por sucursal del cliente (MA_CUENTASSUC) y vista de clientes.</summary>
public class FacturacionAutomaticaSucursalesTests
{
    [Theory]
    [InlineData("112010729", 0, "112010729")]
    [InlineData(" 112010729 ", 2, "112010729#2")]
    public void Clave_PrincipalEsLaCuentaYSucursalLleva_Numeral(string cuenta, int sucursal, string esperada)
        => Assert.Equal(esperada, CargaComprobantesFacturacionAutomatica.Clave(cuenta, sucursal));

    [Theory]
    [InlineData("112010729", "112010729", 0)]
    [InlineData("112010729#2", "112010729", 2)]
    [InlineData("112010729#0", "112010729#0", 0)]
    [InlineData("112010729#x", "112010729#x", 0)]
    public void LeerClave_SeparaCuentaYSucursal(string clave, string cuenta, int sucursal)
        => Assert.Equal((cuenta, sucursal), CargaComprobantesFacturacionAutomatica.LeerClave(clave));

    [Fact]
    public void Fila_ClaveIncluyeLaSucursal()
    {
        var fila = new CargaComprobantesFacturacionAutomaticaFila { Cuenta = "112010729", SucursalCuenta = 2 };
        Assert.Equal("112010729#2", fila.Clave);
        fila.SucursalCuenta = 0;
        Assert.Equal("112010729", fila.Clave);
    }

    [Fact]
    public void Receptor_PrincipalUsaVtClientesYSucursalSuperponeMaCuentasSuc()
    {
        Assert.Equal("dbo.VT_CLIENTES", CargaComprobantesReceptor.Fuente(0));
        var sucursal = CargaComprobantesReceptor.Fuente(2);
        Assert.Contains("dbo.MA_CUENTASSUC", sucursal);
        Assert.Contains("@SucursalCuenta", sucursal);
        // Columnas que leen el planificador, el grabador y el emisor electrónico.
        foreach (var columna in new[] { "CODIGO", "CTACODIGO", "RAZON_SOCIAL", "NUMERO_DOCUMENTO", "DOCUMENTO_TIPO", "IVA",
                     "idCond_Cpra_Vta", "IdMotivoVta", "BLOQUEO", "Dada_De_Baja", "ExentoIvaArticulos", "Limite_Credito", "MAIL" })
            Assert.Contains(columna, sucursal);
    }

    [Fact]
    public void Problemas_DetectaMailCuitUnidadYSucursal()
    {
        var fila = new FacturacionAutomaticaVistaFilaDto
        {
            Sucursal = 2, SucursalInvalida = true, UnidadNegocio = "", MailReceptor = "",
            DocumentoTipo = "C.U.I.T.", DocumentoNumero = "2036684875"
        };
        Assert.Equal(["sucursal 2 dada de baja, bloqueada o inexistente", "sin unidad de negocio", "sin mail", "CUIT inválido"], fila.Problemas);
    }

    [Fact]
    public void Problemas_ConsumidorFinalSinDocumentoNoEsProblema()
    {
        var fila = new FacturacionAutomaticaVistaFilaDto
        {
            UnidadNegocio = "3", MailReceptor = "a@b.com", DocumentoTipo = "D.N.I.", DocumentoNumero = "0"
        };
        Assert.Empty(fila.Problemas);
        fila.DocumentoTipo = "C.U.I.T."; fila.DocumentoNumero = "20-11581313-8";
        Assert.Empty(fila.Problemas);
    }

    [Fact]
    public void TotalConIva_SumaElIvaLiquidado()
    {
        var fila = new FacturacionAutomaticaVistaFilaDto { Total = 166942.15m, Iva = 35057.85m, TC = "FC" };
        Assert.Equal(202000m, fila.TotalConIva);
        Assert.False(fila.EsProforma);
        fila.TC = "FP ";
        Assert.True(fila.EsProforma);
    }
}
