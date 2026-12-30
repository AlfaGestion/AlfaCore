using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// El formato de conexiones lo comparte la Mesa de Ayuda VB6 (frmConfiguracionCuenta.CnnABM): lo que AlfaCore graba
/// tiene que seguir leyéndose igual desde allá.
/// </summary>
public sealed class AsistenciaRemotaFormatoLegacyTests
{
    private const string Conn =
        "SERVER01¦111 222 333;tvclave¦1700634978;anyclave¦1326066565;rustclave¦10.8.0.46;\r\n" +
        "PC CAJA¦;¦987654321;¦;¦;\r\n";

    [Fact]
    public void LeerConexiones_SeparaIdsYClaves()
    {
        var lineas = AsistenciaRemotaFormatoLegacy.LeerConexiones(Conn);

        Assert.Equal(2, lineas.Count);
        var s = lineas[0];
        Assert.Equal("SERVER01", s.Nombre);
        Assert.Equal("111 222 333", s.TeamViewerId);
        Assert.Equal("tvclave", s.TeamViewerClave);
        Assert.Equal("1700634978", s.AnyDeskId);
        Assert.Equal("anyclave", s.AnyDeskClave);
        Assert.Equal("1326066565", s.RustDeskId);
        Assert.Equal("rustclave", s.RustDeskClave);
        Assert.Equal("10.8.0.46", s.EscritorioRemoto);
        Assert.Equal("987654321", lineas[1].AnyDeskId);
        Assert.Equal(string.Empty, lineas[1].AnyDeskClave);
    }

    [Fact]
    public void FormatearLinea_EsElMismoFormatoQueElVb6()
    {
        var linea = AsistenciaRemotaFormatoLegacy.LeerConexiones(Conn)[0];
        Assert.Equal("SERVER01¦111 222 333;tvclave¦1700634978;anyclave¦1326066565;rustclave¦10.8.0.46;",
            AsistenciaRemotaFormatoLegacy.FormatearLinea(linea));
    }

    [Fact]
    public void ReemplazarConexion_CambiaSoloEseEquipoSinDistinguirMayusculas()
    {
        var nueva = new AsistenciaRemotaFormatoLegacy.Linea { Nombre = "PC CAJA", AnyDeskId = "555", AnyDeskClave = "x" };

        var texto = AsistenciaRemotaFormatoLegacy.ReemplazarConexion(Conn, "pc caja", nueva);

        var lineas = AsistenciaRemotaFormatoLegacy.LeerConexiones(texto);
        Assert.Equal(2, lineas.Count);
        Assert.Equal("tvclave", lineas[0].TeamViewerClave);
        Assert.Equal("555", lineas[1].AnyDeskId);
        Assert.StartsWith("SERVER01¦111 222 333;tvclave¦", texto);
    }

    [Fact]
    public void ReemplazarConexion_SinOriginalAgregaAlFinal()
    {
        var texto = AsistenciaRemotaFormatoLegacy.ReemplazarConexion(Conn, string.Empty,
            new AsistenciaRemotaFormatoLegacy.Linea { Nombre = "NUEVA", EscritorioRemoto = "192.168.1.10" });

        var lineas = AsistenciaRemotaFormatoLegacy.LeerConexiones(texto);
        Assert.Equal(3, lineas.Count);
        Assert.Equal("NUEVA", lineas[2].Nombre);
        Assert.EndsWith("\r\n", texto);
    }

    [Fact]
    public void Notas_SeReemplazanPorEquipo()
    {
        var sep = AsistenciaRemotaFormatoLegacy.SeparadorNotas;
        var crudo = $"SERVER01¦usuario admin{sep}PC CAJA¦impresora fiscal{sep}";

        var texto = AsistenciaRemotaFormatoLegacy.ReemplazarNotas(crudo, "PC CAJA", "PC CAJA", "nueva nota");
        var notas = AsistenciaRemotaFormatoLegacy.LeerNotas(texto);

        Assert.Equal("usuario admin", notas["SERVER01"]);
        Assert.Equal("nueva nota", notas["pc caja"]);
        Assert.Equal(2, notas.Count);
    }

    [Fact]
    public void TextoARtf_EscapaYConservaAcentos()
    {
        var rtf = AsistenciaRemotaFormatoLegacy.TextoARtf("Clave {sa}\r\nContraseña");

        Assert.StartsWith(@"{\rtf1\ansi\ansicpg1252", rtf);
        Assert.Contains(@"Clave \{sa\}\par", rtf);
        Assert.Contains(@"Contrase\'f1a", rtf);
        Assert.Equal("Clave {sa}\nContraseña", TextoEnriquecidoCompat.NormalizarComoTextoPlano(rtf).Replace("\r\n", "\n").Trim());
    }

    [Fact]
    public void NombreServidor_SaleDelValorDeNombreServer()
    {
        Assert.Equal("SERVER01", AsistenciaRemotaFormatoLegacy.NombreServidorDesdeValor("SERVER01 | FERNANDEZFERNANDO"));
    }
}
