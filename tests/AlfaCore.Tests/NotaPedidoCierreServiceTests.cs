using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class NotaPedidoCierreServiceTests
{
    [Theory]
    [InlineData(null, 45)]
    [InlineData("", 45)]
    [InlineData("abc", 45)]
    [InlineData("-3", 45)]
    [InlineData("30", 30)]
    [InlineData(" 60 ", 60)]
    [InlineData("0", 0)]
    public void LosDiasDeCierreUsan45ComoValorPorDefecto(string? valor, int esperado)
        => Assert.Equal(esperado, NotaPedidoCierreService.ParseDias(valor));
}
