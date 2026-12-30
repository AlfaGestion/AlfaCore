using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Bases del cliente en Asistencia remota: IP de WireGuard, base principal y que solo se vean desde ALFA NET.</summary>
public sealed class AsistenciaRemotaBasesReglasTests
{
    [Theory]
    [InlineData(@"10.8.0.245\ALFANET", "10.8.0.245")]
    [InlineData(@"10.8.0.245\sqlexpress", "10.8.0.245")]
    [InlineData("10.8.0.80,1433", "10.8.0.80")]
    [InlineData(" 10.8.0.31 ", "10.8.0.31")]
    [InlineData("tcp:10.8.0.40", "10.8.0.40")]
    [InlineData(@"CAJA-PC\SQLEXPRESS", "")]
    [InlineData("SERVER-ALFAVB6", "")]
    [InlineData("10.8.0", "")]
    [InlineData("", "")]
    public void ExtraerIp(string servidor, string esperada)
        => Assert.Equal(esperada, AsistenciaRemotaBasesReglas.ExtraerIp(servidor));

    [Theory]
    [InlineData("10.8.0.245", true)]
    [InlineData("192.168.1.99", false)]
    [InlineData("10.55.0.54", false)]
    [InlineData("", false)]
    public void EsWireGuard(string ip, bool esperado)
        => Assert.Equal(esperado, AsistenciaRemotaBasesReglas.EsWireGuard(ip));

    private static AsistenciaRemotaBaseDto Base(int id, string servidor, string nombre = "", string db = "ALFANET")
    {
        var ip = AsistenciaRemotaBasesReglas.ExtraerIp(servidor);
        return new AsistenciaRemotaBaseDto
        {
            IdBase = id, Servidor = servidor, Nombre = nombre, BaseDatos = db, Ip = ip,
            EsWireGuard = AsistenciaRemotaBasesReglas.EsWireGuard(ip)
        };
    }

    [Fact]
    public void ElegirPrincipal_SinMarca_PrefiereWireGuardSinPruebaYLaMasAntigua()
    {
        var bases = new[]
        {
            Base(10, @"CAJA-PC\SQLEXPRESS", "CAJA 1"),
            Base(20, @"10.8.0.10", "FERNANDEZ PRUEBA LISTAS", "FERNANDEZF2_PRUEBA_LISTAS"),
            Base(30, @"10.8.0.40\ALFANET", "DEPOSITO", "FERNANDEZF2"),
            Base(40, @"10.8.0.40\ALFANET", "OTRA", "FERNANDEZF3")
        };
        Assert.Equal(30, AsistenciaRemotaBasesReglas.ElegirPrincipal(bases, null)!.IdBase);
    }

    [Fact]
    public void ElegirPrincipal_RespetaLaMarcada_YSiYaNoExisteEligeSola()
    {
        var bases = new[] { Base(1, @"10.8.0.40\ALFANET"), Base(2, @"PC\SQLEXPRESS") };
        Assert.Equal(2, AsistenciaRemotaBasesReglas.ElegirPrincipal(bases, 2)!.IdBase);
        Assert.Equal(1, AsistenciaRemotaBasesReglas.ElegirPrincipal(bases, 99)!.IdBase);
        Assert.Null(AsistenciaRemotaBasesReglas.ElegirPrincipal([], null));
    }

    [Fact]
    public void ClaveDescripcion_NoRevelaLaClave()
    {
        Assert.Equal("igual al nombre de la base", new AsistenciaRemotaBaseDto { TieneClave = true, ClaveIgualBase = true }.ClaveDescripcion);
        Assert.Equal("otra clave", new AsistenciaRemotaBaseDto { TieneClave = true }.ClaveDescripcion);
        Assert.Equal("sin clave cargada", new AsistenciaRemotaBaseDto().ClaveDescripcion);
    }

    private const string Gestion = "Data Source=10.8.0.31;Initial Catalog=ALFANET2007;User ID=x;Password=y";

    [Theory]
    [InlineData("Data Source=10.8.0.31;Initial Catalog=ALFANET2007;User ID=a;Password=b", false, true)]
    [InlineData("Data Source=10.8.0.31;Initial Catalog=alfanet2007;User ID=a;Password=b", false, true)]
    [InlineData("Data Source=SERVER-DB;Initial Catalog=ALFANET2007;User ID=a;Password=b", false, false)]
    [InlineData("Data Source=SERVER-DB;Initial Catalog=ALFANET2007;User ID=a;Password=b", true, true)]
    [InlineData("Data Source=10.8.0.31;Initial Catalog=AW_112012824;User ID=a;Password=b", true, false)]
    [InlineData("", true, false)]
    public void EsBaseAlfaNet_SoloLaBaseDeAlfaGestion(string sesion, bool superAdmin, bool esperado)
        => Assert.Equal(esperado, AsistenciaRemotaBasesService.EsBaseAlfaNet(sesion, Gestion, superAdmin));
}
