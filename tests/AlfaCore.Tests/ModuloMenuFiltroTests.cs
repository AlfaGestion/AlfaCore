using AlfaCore.Models;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ModuloMenuFiltroTests
{
    private static readonly Dictionary<string, string> Padres = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CLIENTES"] = "ARCHIVOS",
        ["ARTICULOS"] = "ARCHIVOS",
        ["MOVIMIENTOS"] = "STOCK",
        ["AJUSTES"] = "MOVIMIENTOS",
        ["COMPRAS"] = "MENU",
        ["ARCHIVOS"] = "MENU",
        ["STOCK"] = "MENU"
    };

    [Theory]
    [InlineData("CLIENTES", true)]
    [InlineData("articulos", true)]
    [InlineData("AJUSTES", true)]
    [InlineData("COMPRAS", false)]
    [InlineData("ARCHIVOS", false)]
    public void PaqueteActivoOtorgaLasOpcionesTildadasYSusDescendientes(string clave, bool esperado)
    {
        var filtro = new ModuloMenuFiltroDto
        {
            MenuKeysDefinidos = { "CLIENTES", "MOVIMIENTOS" },
            OpcionesIncluidasActivas = { "CLIENTES", "ARTICULOS", "STOCK" }
        };

        Assert.Equal(esperado, filtro.PermiteClave(clave, Padres));
    }

    [Fact]
    public void RaicesHistoricasConservanElLimiteDeUnModuloAnidado()
    {
        var filtro = new ModuloMenuFiltroDto
        {
            MenuKeysDefinidos = { "ARCHIVOS", "CLIENTES" },
            MenuKeysActivos = { "ARCHIVOS" }
        };

        Assert.True(filtro.PermiteClave("ARTICULOS", Padres));
        Assert.False(filtro.PermiteClave("CLIENTES", Padres));
    }
}
