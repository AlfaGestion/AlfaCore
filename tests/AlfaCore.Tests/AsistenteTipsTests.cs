using System.Text.RegularExpressions;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>Asistente Alfa (2026-12-16): los "¿Sabías que…?" y lo que se recuerda de cada usuario.</summary>
public sealed class AsistenteTipsTests
{
    private static readonly DateTime Hoy = new(2026, 12, 16);

    [Fact]
    public void CadaTipVaEnUnaPantallaQueExisteYSuGuiaTambien()
    {
        var rutas = Directory.GetFiles(Path.Combine(RaizRepo(), "src", "AlfaCore", "Components"), "*.razor", SearchOption.AllDirectories)
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "@page \"([^\"{]+)\"").Select(m => m.Groups[1].Value.TrimEnd('/')))
            .Select(r => r.Length == 0 ? "/" : r).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(AyudaTips.Todos.Count, AyudaTips.Todos.Select(t => t.Clave).Distinct().Count());
        foreach (var tip in AyudaTips.Todos)
        {
            Assert.StartsWith("¿Sabías que", tip.Texto);
            Assert.False(string.IsNullOrWhiteSpace(tip.Detalle));
            foreach (var ruta in tip.Rutas.Where(r => r != "*"))
                Assert.Contains(ruta.TrimStart('='), rutas);
            if (tip.Guia is not null) Assert.NotNull(AyudaGuias.Obtener(tip.Guia));
        }
    }

    [Fact]
    public void ElTipDeLaPantallaVaAntesQueElGeneralYNoSeRepite()
    {
        var primero = AyudaTips.Elegir("https://x/ALFANET/106/clientes", [], "", 2, Hoy, asistenteIa: true, haceTareas: true);
        Assert.Equal("clientes-arca", primero?.Clave);
        var segundo = AyudaTips.Elegir("/clientes", ["clientes-arca"], "", 2, Hoy, true, true);
        Assert.Equal("clientes-excel", segundo?.Clave);
        Assert.Equal("recordatorios", AyudaTips.Elegir("/clientes", ["clientes-arca", "clientes-excel"], "", 2, Hoy, true, true)?.Clave);
        Assert.Equal("ia-datos", AyudaTips.Elegir("/clientes", ["clientes-arca"], "", 2, Hoy, true, false)?.Clave);
    }

    [Fact]
    public void SinTareasNiModuloNoOfreceLoQueNoPuedeHacer()
    {
        var tips = AyudaTips.DePantalla("/articulos", asistenteIa: false, haceTareas: false);
        Assert.Empty(tips);
        Assert.DoesNotContain(AyudaTips.DePantalla("/clientes", false, false), t => t.PideTareas || t.PideAsistenteIa);
        Assert.Contains(AyudaTips.DePantalla("/articulos", true, true), t => t.Clave == "articulos-excel");
    }

    [Fact]
    public void EsperaLosDiasConfiguradosEntreUnDatoYOtro()
    {
        Assert.Null(AyudaTips.Elegir("/clientes", [], "2026-12-15", 2, Hoy, true, true));
        Assert.NotNull(AyudaTips.Elegir("/clientes", [], "2026-12-14", 2, Hoy, true, true));
        Assert.NotNull(AyudaTips.Elegir("/clientes", [], "2026-12-16", 0, Hoy, true, true));
    }

    [Fact]
    public void CuandoYaVioTodos_RepiteElMasViejoCadaUnaSemana()
    {
        var vistos = AyudaTips.DePantalla("/clientes", true, true).Select(t => t.Clave).Reverse().ToArray();
        Assert.Null(AyudaTips.Elegir("/clientes", vistos, "2026-12-14", 1, Hoy, true, true));
        Assert.Equal(vistos[0], AyudaTips.Elegir("/clientes", vistos, "2026-12-09", 1, Hoy, true, true)?.Clave);
    }

    [Fact]
    public void ElTicketSoloSeOfreceAQuienVeTickets()
    {
        Assert.DoesNotContain(AyudaTips.DePantalla("/clientes", true, true, []), t => t.Clave == "tickets-crear");
        Assert.DoesNotContain(AlfaCore.Services.ConsultasIa.AlfiCapacidades.Para(true, []), c => c.Ruta.Length > 0);
        Assert.Contains(AlfaCore.Services.ConsultasIa.AlfiCapacidades.Para(true, []), c => c.Titulo == "Crear un recordatorio");
        Assert.Empty(AlfaCore.Services.ConsultasIa.AlfiCapacidades.Para(false, []));
    }

    [Fact]
    public void LosDatosDeInicioSoloVanEnInicio()
    {
        Assert.Contains(AyudaTips.DePantalla("https://x/ALFANET/106", false, false), t => t.Clave == "inicio-buscador");
        Assert.DoesNotContain(AyudaTips.DePantalla("/clientes", false, false), t => t.Clave == "inicio-buscador");
    }

    [Fact]
    public void LaConfiguracionDeLosDatosSeLeeDeLaBase()
    {
        var porDefecto = AsistenteAyudaService.Desde(new Dictionary<string, string>());
        Assert.True(porDefecto.TipsHabilitados);
        Assert.Equal(1, porDefecto.TipsCadaDias);
        var cargada = AsistenteAyudaService.Desde(new Dictionary<string, string>
        {
            [AsistenteAyudaService.ClaveTipsHabilitados] = "N",
            [AsistenteAyudaService.ClaveTipsCadaDias] = "7"
        });
        Assert.False(cargada.TipsHabilitados);
        Assert.Equal(7, cargada.TipsCadaDias);
    }

    [Fact]
    public void ElScriptCreaLaTablaPorUsuarioYLasClaves()
    {
        var sql = File.ReadAllText(Path.Combine(RaizRepo(), "src", "AlfaCore", "App_Data", "updates", "2026-12-16-091__ayuda_asistente_usuario.sql"));
        Assert.Contains("CREATE TABLE dbo.ALFACORE_AYUDA_USUARIO", sql);
        Assert.DoesNotContain("AYUDA_EMPRESA_EN_USO", sql);
        foreach (var clave in new[] { AsistenteAyudaService.ClaveTipsHabilitados, AsistenteAyudaService.ClaveTipsCadaDias })
            Assert.Contains($"N'{clave}'", sql);
        Assert.DoesNotMatch(@"(INSERT\s+INTO|UPDATE|DELETE\s+FROM)\s+(dbo\.)?TA_(MENU|TAREAS)\b", sql);
    }

    private static string RaizRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AlfaCore.sln")) && !Directory.Exists(Path.Combine(dir.FullName, "src", "AlfaCore")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
