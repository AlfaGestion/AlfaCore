using System.Reflection;
using System.Text.RegularExpressions;
using AlfaCore.Dir.Tools;
using ModelContextProtocol.Server;
using Xunit;

namespace AlfaCore.Mcp.Tests;

/// <summary>Reglas de seguridad de las herramientas y del script de vistas de soporte (update 2026-11-30-041).</summary>
public class SoporteToolsTests
{
    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "AlfaCore", "App_Data", "updates"))) return d.FullName;
        throw new InvalidOperationException("No se encontró la raíz del repo.");
    }

    private static string ScriptSoporte() =>
        File.ReadAllText(Path.Combine(RepoRoot(), "src", "AlfaCore", "App_Data", "updates", "2026-11-30-041__ia_mcp_soporte.sql"));

    [Fact]
    public void Todas_las_herramientas_son_de_solo_lectura_y_tienen_titulo()
    {
        var herramientas = typeof(SoporteTools).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods())
            .Select(m => (Metodo: m, Attr: m.GetCustomAttribute<McpServerToolAttribute>()))
            .Where(x => x.Attr is not null)
            .ToList();
        Assert.Contains(herramientas, x => x.Attr!.Name == "soporte_resumen");
        foreach (var (metodo, attr) in herramientas)
        {
            Assert.True(attr!.ReadOnly, $"{attr.Name} debe ser ReadOnly");
            Assert.False(string.IsNullOrWhiteSpace(attr.Title), $"{attr.Name} necesita Title");
        }
        Assert.Equal(herramientas.Count, herramientas.Select(x => x.Attr!.Name).Distinct().Count());
    }

    [Fact]
    public void El_script_de_soporte_crea_las_seis_vistas_y_es_compatible_con_bases_viejas()
    {
        var s = ScriptSoporte();
        foreach (var v in new[] { "vw_Tickets", "vw_TicketsHistorial", "vw_Conversaciones", "vw_ConversacionesMensajes", "vw_Encuestas", "vw_PartesHoras" })
            Assert.Contains($"CREATE VIEW dir.{v}\n", s.Replace("\r\n", "\n"));
        // Compatibilidad 80/100 y sin depender de QUOTED_IDENTIFIER (metodos XML).
        foreach (var prohibido in new[] { "THROW", "OPENJSON", "STRING_SPLIT", "STRING_AGG", ".value(" })
            Assert.DoesNotContain(prohibido, s, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Las_vistas_de_soporte_no_exponen_telefonos_tokens_adjuntos_ni_costos()
    {
        var s = ScriptSoporte();
        // Columnas que nunca deben salir en el SELECT de una vista (pueden aparecer solo en comentarios).
        var sinComentarios = Regex.Replace(s, "--.*", "");
        foreach (var col in new[] { "TelefonoWhatsApp", "AccessToken", "RefreshToken", "PayloadJson", "ArchivoContenido", "CostoHora", "FotoPerfilUrl", "IdentificadorExterno" })
            Assert.DoesNotContain(col, sinComentarios, StringComparison.OrdinalIgnoreCase);
        // El chat interno del equipo no es atencion al cliente.
        Assert.Equal(2, Regex.Matches(sinComentarios, "<> N''INTERNO''").Count);
        // Los textos dependen de IA_MCP_SOPORTE_TEXTOS.
        Assert.Contains("IA_MCP_SOPORTE_TEXTOS", sinComentarios);
    }
}
