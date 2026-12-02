using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// Guardado por sección de Configuración → Automatización / Asistente IA (2026-10-05): cada pantalla
/// graba solo sus claves. La unión de todas las secciones tiene que seguir siendo exactamente el
/// conjunto de claves que se grababa antes en un solo guardado.
/// </summary>
public sealed class ConversacionesAutomatizacionSeccionesTests
{
    private static readonly string[] ClavesHistoricas =
    [
        "CONV_AUTOMATIZACIONES_ACTIVO", "CONV_AUTOMATIZACIONES_MENSAJE", "CONV_AUTOMATIZACIONES_DIAS",
        "CONV_AUTOMATIZACIONES_HORA_DESDE", "CONV_AUTOMATIZACIONES_HORA_HASTA",
        "CONV_BIENVENIDA_ACTIVO", "CONV_BIENVENIDA_MENSAJE",
        "CONV_BOT_ACTIVO", "CONV_BOT_SOLO_SIN_ASIGNAR", "CONV_BOT_PALABRAS_ESCALADO", "CONV_BOT_MAX_RESPUESTAS",
        "CONV_BOT_SOLO_FUERA_HORARIO", "CONV_BOT_ESPERA_MINUTOS", "CONV_BOT_AGRUPAR_SEGUNDOS",
        "CONV_BOT_CANALES", "CONV_BOT_GENERA_TICKET", "CONV_BOT_TICKET_ETIQUETA", "CONV_BOT_WEB_PIDE_DATOS",
        "CONV_BOT_TICKET_CRITERIO", "CONV_BOT_PAUSA_TECNICO_HORAS", "CONV_BOT_CONTEXTO_HORAS", "CONV_ASISTENTE_MODELO",
        "CONV_AUTOCIERRE_ACTIVO", "CONV_AUTOCIERRE_HORAS_AVISO", "CONV_AUTOCIERRE_HORAS_CIERRE",
        "CONV_AUTOCIERRE_MENSAJE_AVISO", "CONV_AUTOCIERRE_MENSAJE_CIERRE",
        "CONV_SLA_ACTIVO", "CONV_SLA_HORAS_RECORDATORIO", "CONV_SLA_HORAS_REASIGNAR",
        "CONV_ASISTENTE_FUERA_HORARIO", "CONV_ASISTENTE_URGENCIA_PALABRAS", "CONV_ASISTENTE_URGENCIA_TEMPLATE",
        "CONV_ASISTENTE_URGENCIA_TECNICOS", "CONV_ASISTENTE_USA_KNOWLEDGE",
        "CONV_ASISTENTE_HERRAMIENTA_PRECIOS", "CONV_ASISTENTE_HERRAMIENTA_SALDO_CLIENTE",
        "CONV_ASISTENTE_HERRAMIENTA_SALDO_PROVEEDOR", "CONV_ASISTENTE_HERRAMIENTA_PEDIDOS",
        "CONV_ASISTENTE_HERRAMIENTA_PORTAL_LINK", "CONV_ASISTENTE_AUTOGESTION_PORTAL", "CONV_ASISTENTE_TRANSCRIBE_AUDIOS",
        "CONV_ASISTENTE_LEE_IMAGENES", "CONV_ASISTENTE_PORTAL_ACCESO_DIRECTO", "CONV_ASISTENTE_HERRAMIENTA_TOMAR_PEDIDOS",
        "CONV_ASISTENTE_HERRAMIENTA_ALTA_CLIENTES", "CONV_ASISTENTE_IDENTIFICA_POR_TELEFONO",
        "CONV_ASISTENTE_CONFIRMA_IDENTIDAD",
        CatalogoPrecioConsumidorSetting.Clave,
        "CONV_INFORME_INSTRUCCIONES",
        "CONV_ENCUESTA_ACTIVA", "CONV_ENCUESTA_PREGUNTA", "CONV_ENCUESTA_DIAS_ENTRE"
    ];

    private static readonly ConversacionAutomatizacionSeccion[] SeccionesIndividuales =
    [
        ConversacionAutomatizacionSeccion.Horario,
        ConversacionAutomatizacionSeccion.Bienvenida,
        ConversacionAutomatizacionSeccion.Asistente,
        ConversacionAutomatizacionSeccion.AutoCierre,
        ConversacionAutomatizacionSeccion.Sla,
        ConversacionAutomatizacionSeccion.Informe,
        ConversacionAutomatizacionSeccion.Encuesta
    ];

    private static string[] Claves(ConversacionAutomatizacionSeccion secciones)
        => ConversacionesConfigService.BuildAutomatizacionesItems(new ConversacionAutomatizacionesConfigDto(), secciones)
            .Select(x => x.Clave)
            .ToArray();

    [Fact]
    public void SeLeenTodasLasClavesQueSeGraban()
    {
        // Antes la lectura tenía su propia lista a mano: la encuesta, CONV_BOT_CANALES,
        // CONV_BOT_GENERA_TICKET y CONV_BOT_WEB_PIDE_DATOS se guardaban pero nunca se leían.
        var grabadas = Claves(ConversacionAutomatizacionSeccion.Todas).Select(x => x.ToUpperInvariant()).ToHashSet();
        Assert.Subset(ConversacionesConfigService.AutomatizacionesClavesLeidas.ToHashSet(), grabadas);
        Assert.Contains("CONV_ENCUESTA_ACTIVA", ConversacionesConfigService.AutomatizacionesClavesLeidas);
        Assert.Contains("CONV_BOT_GENERA_TICKET", ConversacionesConfigService.AutomatizacionesClavesLeidas);
    }

    [Fact]
    public void Todas_GrabaExactamenteLasClavesHistoricas()
    {
        var claves = Claves(ConversacionAutomatizacionSeccion.Todas);

        Assert.Equal(claves.Length, claves.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(
            ClavesHistoricas.OrderBy(x => x, StringComparer.Ordinal),
            claves.OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void CadaClavePerteneceAUnaSolaSeccion()
    {
        var porSeccion = SeccionesIndividuales.SelectMany(Claves).ToArray();

        Assert.Equal(porSeccion.Length, porSeccion.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(
            ClavesHistoricas.OrderBy(x => x, StringComparer.Ordinal),
            porSeccion.OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void Asistente_IncluyeHerramientasYPrecioConsumidor_PeroNoHorario()
    {
        var claves = Claves(ConversacionAutomatizacionSeccion.Asistente);

        Assert.Contains("CONV_BOT_ACTIVO", claves);
        Assert.Contains("CONV_ASISTENTE_HERRAMIENTA_PRECIOS", claves);
        Assert.Contains(CatalogoPrecioConsumidorSetting.Clave, claves);
        Assert.DoesNotContain("CONV_AUTOMATIZACIONES_MENSAJE", claves);
        Assert.DoesNotContain("CONV_INFORME_INSTRUCCIONES", claves);
    }

    [Fact]
    public void Horario_NoTocaClavesDelAsistente()
    {
        var claves = Claves(ConversacionAutomatizacionSeccion.Horario);

        Assert.Equal(5, claves.Length);
        Assert.All(claves, clave => Assert.StartsWith("CONV_AUTOMATIZACIONES_", clave));
    }

    [Fact]
    public void Ninguna_NoGrabaNada()
        => Assert.Empty(Claves(ConversacionAutomatizacionSeccion.Ninguna));
}
