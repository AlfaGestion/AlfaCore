using System.Text;
using AlfaCore.ConciliacionBancaria.Domain.Enums;
using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

public sealed class ProvinciaExcelFechasTests
{
    private static readonly DateTime Esperada = new(2026, 12, 14);

    // .xls ficticio en BIFF2 (el formato binario de Excel más simple), para recorrer el mismo
    // camino de lectura que un .xls real sin guardar extractos en el repositorio.
    // Cada fecha puede ser texto o DateTime (celda de fecha de Excel). La primera queda en la fila 3.
    private static ConciliacionArchivo Xls(params object[] fechas)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        void Registro(int tipo, params byte[] datos)
        {
            w.Write((ushort)tipo); w.Write((ushort)datos.Length); w.Write(datos);
        }
        byte[] Celda(int fila, int col, int formato, byte[] valor) =>
            [.. BitConverter.GetBytes((ushort)fila), .. BitConverter.GetBytes((ushort)col), (byte)formato, 0, 0, .. valor];
        void Texto(int fila, int col, string texto) =>
            Registro(0x0004, Celda(fila, col, 0, [(byte)texto.Length, .. Encoding.Latin1.GetBytes(texto)]));
        void Numero(int fila, int col, double numero, int formato = 0) =>
            Registro(0x0003, Celda(fila, col, formato, BitConverter.GetBytes(numero)));

        Registro(0x0009, 2, 0, 0x10, 0);                                     // BOF de hoja
        foreach (var formato in new[] { "General", "dd/mm/yyyy" })           // FORMAT 0 y 1
            Registro(0x001E, [(byte)formato.Length, .. Encoding.ASCII.GetBytes(formato)]);
        Registro(0x0043, 0, 0, 0, 0);                                        // XF 0: general
        Registro(0x0043, 0, 0, 1, 0);                                        // XF 1: fecha

        Texto(0, 0, "Banco Provincia de Buenos Aires - Detalle de movimientos");
        string[] columnas = ["Número Secuencia", "Fecha", "Importe", "Saldo", "Descripción"];
        for (var col = 0; col < columnas.Length; col++) Texto(1, col, columnas[col]);
        for (var i = 0; i < fechas.Length; i++)
        {
            var fila = i + 2;
            Texto(fila, 0, "900001");
            if (fechas[i] is DateTime fecha) Numero(fila, 1, fecha.ToOADate(), 1);
            else Texto(fila, 1, (string)fechas[i]);
            Numero(fila, 2, -1234.56);
            Numero(fila, 3, 5000.25);
            Texto(fila, 4, "MOVIMIENTO FICTICIO");
        }
        Registro(0x000A);                                                    // EOF
        w.Flush();
        return new("provincia_ficticio.xls", ms.ToArray());
    }

    private static Task<ConciliacionLectura> Leer(ConciliacionArchivo archivo) =>
        new ConciliacionExtractoLector().LeerAsync(archivo, BankSource.Provincia);

    [Theory]
    [InlineData("14-dic-2026")]
    [InlineData("14-dic.-2026")]
    [InlineData("14 DIC 2026")]
    [InlineData("14/Dic/2026")]
    [InlineData("14/12/2026")]
    [InlineData("14-dic-2026 10:35")]
    public async Task AceptaMesAbreviadoYFechaNumerica(string texto)
        => Assert.Equal(Esperada, Assert.Single((await Leer(Xls(texto))).Movimientos).MovementDate.Date);

    [Fact]
    public async Task AceptaCeldaDeFechaDeExcel()
        => Assert.Equal(Esperada, Assert.Single((await Leer(Xls(Esperada))).Movimientos).MovementDate);

    [Theory]
    [InlineData("ene", 1)]
    [InlineData("feb", 2)]
    [InlineData("mar", 3)]
    [InlineData("abr", 4)]
    [InlineData("may", 5)]
    [InlineData("jun", 6)]
    [InlineData("jul", 7)]
    [InlineData("ago", 8)]
    [InlineData("sep", 9)]
    [InlineData("sep.", 9)]
    [InlineData("sept", 9)]
    [InlineData("sept.", 9)]
    [InlineData("oct", 10)]
    [InlineData("nov", 11)]
    [InlineData("dic", 12)]
    public async Task ReconoceLosDoceMeses(string mes, int numero)
        => Assert.Equal(new DateTime(2026, numero, 3),
            Assert.Single((await Leer(Xls($"3-{mes}-2026"))).Movimientos).MovementDate);

    [Fact]
    public async Task ElMismoMovimientoEnAmbosFormatosTieneLaMismaHuellaDeDuplicado()
    {
        var conMes = Assert.Single((await Leer(Xls("14-dic-2026"))).Movimientos);
        var numerica = Assert.Single((await Leer(Xls("14/12/2026"))).Movimientos);
        var celda = Assert.Single((await Leer(Xls(Esperada))).Movimientos);

        var huella = ConciliacionBancariaService.Huella("1", BankSource.Provincia, numerica);
        Assert.Equal(huella, ConciliacionBancariaService.Huella("1", BankSource.Provincia, conMes));
        Assert.Equal(huella, ConciliacionBancariaService.Huella("1", BankSource.Provincia, celda));
        Assert.Equal((-1234.56m, (decimal?)5000.25m, "900001"),
            (conMes.Amount, conMes.Balance, conMes.ExternalReference));
    }

    [Theory]
    [InlineData("31-feb-2026")]
    [InlineData("14-xyz-2026")]
    public async Task FechaInvalidaInformaLaFila(string texto)
    {
        // Cinco filas válidas antes: la inválida queda en la fila 8 de la planilla.
        var archivo = Xls("14-dic-2026", "14-dic-2026", "14-dic-2026", "14-dic-2026", "14-dic-2026", texto);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Leer(archivo));
        Assert.Contains("La fila 8 ", error.Message);
        Assert.Contains(texto, error.Message);
    }
}
