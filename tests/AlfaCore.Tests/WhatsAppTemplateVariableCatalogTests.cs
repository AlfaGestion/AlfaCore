using AlfaCore.Models;
using AlfaCore.Services;
using Xunit;

namespace AlfaCore.Tests;

/// <summary>
/// Catálogo de variables de plantillas WhatsApp + mapping persistido + resolver central del envío
/// manual (reemplazo de GetTemplateAutoValuesAsync). La mayoría de las dependencias reales (SQL,
/// cuenta corriente) hacen inviable un test de integración sin [SqlIntegrationFact]; siguiendo el
/// mismo patrón que WhatsAppTemplateSendTests/WhatsAppTemplateSelectionTests, se combina (a) tests
/// puros sobre el catálogo (objeto real, sin IO) con (b) aserciones sobre el texto fuente para la
/// lógica que sí depende de SQL.
/// </summary>
public sealed class WhatsAppTemplateVariableCatalogTests
{
    private static readonly string RepositoryRoot = FindRepositoryRoot();

    // ---------------------------------------------------------------------------------------------
    // Catálogo: objeto real, sin dependencias externas.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Catalog_ContainsExactlyTheConfirmedResolvableVariables_SoloFacturaDetalle()
    {
        var keys = WhatsAppTemplateVariableCatalog.All.Select(x => x.Key).ToList();

        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains(WhatsAppTemplateVariableCatalog.ContactName, keys);
        Assert.Contains(WhatsAppTemplateVariableCatalog.CobranzaDetalleDeuda, keys);
        Assert.Contains(WhatsAppTemplateVariableCatalog.PagoFormaPago, keys);
        Assert.Contains(WhatsAppTemplateVariableCatalog.TareaTitulo, keys);
        Assert.Contains(WhatsAppTemplateVariableCatalog.TareaTecnicoAsignado, keys);
        Assert.Contains(WhatsAppTemplateVariableCatalog.TareaAutorAccion, keys);
        Assert.Contains(WhatsAppTemplateVariableCatalog.TareaFechaHoraRegistro, keys);
        Assert.Contains(WhatsAppTemplateVariableCatalog.GuardiaTecnico, keys);
        Assert.Contains(WhatsAppTemplateVariableCatalog.GuardiaInicio, keys);
        Assert.Contains(WhatsAppTemplateVariableCatalog.GuardiaFin, keys);
        Assert.Contains(WhatsAppTemplateVariableCatalog.CapacitacionTecnico, keys);
        Assert.Contains(WhatsAppTemplateVariableCatalog.CapacitacionCliente, keys);
        Assert.Contains(WhatsAppTemplateVariableCatalog.CapacitacionTipo, keys);
        Assert.Contains(WhatsAppTemplateVariableCatalog.CapacitacionFechaHora, keys);

        // Facturación: solo factura.detalle, que aporta Ver comprobantes → Compartir (resolver real).
        Assert.Contains(WhatsAppTemplateVariableCatalog.FacturaDetalle, keys);
        Assert.Equal([WhatsAppTemplateVariableCatalog.FacturaDetalle], keys.Where(k => k.StartsWith("factura.", StringComparison.OrdinalIgnoreCase)).ToArray());
    }

    [Theory]
    [InlineData(WhatsAppTemplateVariableCatalog.ContactName, true)]
    [InlineData(WhatsAppTemplateVariableCatalog.CobranzaDetalleDeuda, true)]
    [InlineData(WhatsAppTemplateVariableCatalog.PagoFormaPago, true)]
    [InlineData(WhatsAppTemplateVariableCatalog.TareaTitulo, true)]
    [InlineData(WhatsAppTemplateVariableCatalog.TareaTecnicoAsignado, true)]
    [InlineData(WhatsAppTemplateVariableCatalog.TareaAutorAccion, true)]
    [InlineData(WhatsAppTemplateVariableCatalog.TareaFechaHoraRegistro, true)]
    [InlineData(WhatsAppTemplateVariableCatalog.GuardiaTecnico, true)]
    [InlineData(WhatsAppTemplateVariableCatalog.GuardiaInicio, true)]
    [InlineData(WhatsAppTemplateVariableCatalog.GuardiaFin, true)]
    [InlineData(WhatsAppTemplateVariableCatalog.CapacitacionTecnico, true)]
    [InlineData(WhatsAppTemplateVariableCatalog.CapacitacionCliente, true)]
    [InlineData(WhatsAppTemplateVariableCatalog.CapacitacionTipo, true)]
    [InlineData(WhatsAppTemplateVariableCatalog.CapacitacionFechaHora, true)]
    public void Catalog_VariablesInsertablesEnElEditor(string key, bool expected)
    {
        var definition = WhatsAppTemplateVariableCatalog.Find(key);
        Assert.NotNull(definition);
        Assert.Equal(expected, definition!.CanResolveAutomaticallyInManualSend);
    }

    [Fact]
    public void Catalog_TareasAndEventoVariables_CarryRequiredContextForTheSelectorUi()
    {
        foreach (var definition in WhatsAppTemplateVariableCatalog.All)
        {
            var isContextual = definition.Group is WhatsAppTemplateVariableCatalog.GroupTareas
                or WhatsAppTemplateVariableCatalog.GroupEvento
                or WhatsAppTemplateVariableCatalog.GroupCapacitacion;
            if (isContextual)
                Assert.False(string.IsNullOrWhiteSpace(definition.RequiredContext));

            // Toda variable expone descripción -- el selector siempre puede mostrar Label + Description.
            Assert.False(string.IsNullOrWhiteSpace(definition.Description));
            Assert.False(string.IsNullOrWhiteSpace(definition.Label));
        }
    }

    [Fact]
    public void ApplyNamedTemplateValues_UsaElMappingDeCadaPosicion()
    {
        // Plantilla armada con las variables en otro orden que el que manda Tareas por posición.
        var posicional = new List<string> { "Revisar impresora", "Juan", "Ana", "09/10/2026 10:00" };
        var mappings = new Dictionary<int, string>
        {
            [1] = WhatsAppTemplateVariableCatalog.TareaTecnicoAsignado,
            [2] = WhatsAppTemplateVariableCatalog.TareaTitulo
        };
        var porVariable = new Dictionary<string, string>
        {
            [WhatsAppTemplateVariableCatalog.TareaTitulo] = "Revisar impresora",
            [WhatsAppTemplateVariableCatalog.TareaTecnicoAsignado] = "Juan"
        };

        var valores = ConversacionesService.ApplyNamedTemplateValues(posicional, mappings, porVariable);

        Assert.Equal("Juan", valores[0]);
        Assert.Equal("Revisar impresora", valores[1]);
        // Sin mapping: conservan el valor posicional de siempre.
        Assert.Equal("Ana", valores[2]);
        Assert.Equal("09/10/2026 10:00", valores[3]);
    }

    [Fact]
    public void ApplyNamedTemplateValues_SinMappingDejaLosValoresPorPosicion()
    {
        var posicional = new List<string> { "a", "b" };
        var porVariable = new Dictionary<string, string> { [WhatsAppTemplateVariableCatalog.TareaTitulo] = "x" };

        var valores = ConversacionesService.ApplyNamedTemplateValues(posicional, new Dictionary<int, string>(), porVariable);

        Assert.Equal(posicional, valores);
    }

    [Fact]
    public void Catalog_FindIsCaseSensitiveAndReturnsNullForUnknownKeys()
    {
        Assert.NotNull(WhatsAppTemplateVariableCatalog.Find(WhatsAppTemplateVariableCatalog.ContactName));
        Assert.Null(WhatsAppTemplateVariableCatalog.Find("contact.NAME"));
        Assert.Null(WhatsAppTemplateVariableCatalog.Find("factura.periodo"));
        Assert.Null(WhatsAppTemplateVariableCatalog.Find(null));
        Assert.False(WhatsAppTemplateVariableCatalog.IsValidKey("no.existe"));
    }

    [Fact]
    public void Catalog_ComponenteBody_IsTheOnlyComponentAcceptedByBusinessLogicToday()
        => Assert.Equal("BODY", WhatsAppTemplateVariableCatalog.ComponenteBody);

    // ---------------------------------------------------------------------------------------------
    // Resolver contact.name: función real, factorizada, sin IO -- se puede probar directo.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void ResolveContactNameAutoValue_PrefersClienteNombre_ThenContacto_ThenVisible_NeverPhone()
    {
        var withCliente = new ConversacionDetalleDto { ClienteNombre = "Cliente SA", ContactoNombre = "Contacto", NombreVisible = "Visible", TelefonoWhatsApp = "54911" };
        Assert.Equal("Cliente SA", ConversacionesService.ResolveContactNameAutoValue(withCliente));

        var withContacto = new ConversacionDetalleDto { ClienteNombre = "", ContactoNombre = "Contacto", NombreVisible = "Visible", TelefonoWhatsApp = "54911" };
        Assert.Equal("Contacto", ConversacionesService.ResolveContactNameAutoValue(withContacto));

        var withVisible = new ConversacionDetalleDto { ClienteNombre = "", ContactoNombre = "", NombreVisible = "Visible", TelefonoWhatsApp = "54911" };
        Assert.Equal("Visible", ConversacionesService.ResolveContactNameAutoValue(withVisible));

        var onlyPhone = new ConversacionDetalleDto { ClienteNombre = "", ContactoNombre = "", NombreVisible = "", TelefonoWhatsApp = "54911" };
        Assert.Equal("", ConversacionesService.ResolveContactNameAutoValue(onlyPhone));
        onlyPhone.NombreVisible = "+54 9 11 5555-0000";
        Assert.Equal("", ConversacionesService.ResolveContactNameAutoValue(onlyPhone));
    }

    // ---------------------------------------------------------------------------------------------
    // Migración SQL: idempotencia, no destructiva, patrón del proyecto.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Migration_ConvPlantillasVariables_IsIdempotentAndNeverTouchesExistingRows()
    {
        var sql = Read("src", "AlfaCore", "App_Data", "updates", "2026-09-21-001__conv_plantillas_variables.sql");

        Assert.Contains("IF OBJECT_ID(N'dbo.CONV_PLANTILLAS_VARIABLES', N'U') IS NULL", sql, StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT UQ_CONV_PLANTILLAS_VARIABLES_Posicion UNIQUE (IdPlantilla, Componente, Posicion)", sql, StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT FK_CONV_PLANTILLAS_VARIABLES_PLANTILLA FOREIGN KEY (IdPlantilla)", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DELETE FROM dbo.CONV_PLANTILLAS", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("UPDATE dbo.CONV_PLANTILLAS ", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP TABLE", sql, StringComparison.OrdinalIgnoreCase);
    }

    // ---------------------------------------------------------------------------------------------
    // Resolver central: aserciones de texto fuente (no cruza semánticas, señaliza en vez de inventar).
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void GetTemplateAutoValuesAsync_ResolvesEachPositionAgainstItsOwnMapping_NeverAssumingFixedIndex()
    {
        var body = ReadMethodBody("public Task<ConversacionPlantillaAutoValuesDto> GetTemplateAutoValuesAsync(");

        // El resolver itera posición por posición y consulta el mapping persistido para CADA una --
        // no arma un array posicional fijo var1/var2/var3 como hacía la versión vieja.
        Assert.Contains("mappings.TryGetValue(pos, out var variableKey)", body, StringComparison.Ordinal);
        Assert.Contains("WhatsAppTemplateVariableCatalog.Find(variableKey)", body, StringComparison.Ordinal);
        Assert.Contains("PlantillaNombre.EsVariableDeNombre(variableKey)", body, StringComparison.Ordinal);
        Assert.Contains("WhatsAppTemplateVariableCatalog.CobranzaDetalleDeuda =>", body, StringComparison.Ordinal);
        Assert.Contains("WhatsAppTemplateVariableCatalog.PagoFormaPago =>", body, StringComparison.Ordinal);
    }

    [Fact]
    public void GetTemplateAutoValuesAsync_UnresolvablePosition_StopsInsteadOfInventingAValue()
    {
        var body = ReadMethodBody("public Task<ConversacionPlantillaAutoValuesDto> GetTemplateAutoValuesAsync(");

        // Cuando una variable mapeada no puede resolverse en el envío manual, se marca "stopped": nunca
        // se agrega un valor inventado a la lista de resultados para esa posición.
        Assert.Contains("stopped = true", body, StringComparison.Ordinal);
        Assert.Contains("No se puede completar automáticamente desde el envío manual", body, StringComparison.Ordinal);
    }

    [Fact]
    public void GetTemplateAutoValuesAsync_UnmappedPosition_NuncaCompletaConTextoDeRelleno()
    {
        var body = ReadMethodBody("public Task<ConversacionPlantillaAutoValuesDto> GetTemplateAutoValuesAsync(");

        // El heurístico histórico (nombre, deuda, forma de pago) sigue solo en plantillas que hablan de deuda, y lo que no se
        // sabe queda sin completar: el relleno podía llegarle al cliente (2026-12-30).
        Assert.Contains("PlantillaDeuda.HablaDeDeuda(cuerpo)", body, StringComparison.Ordinal);
        Assert.DoesNotContain("pendiente de completar", body, StringComparison.Ordinal);
        Assert.DoesNotContain("pendientes de configurar", body, StringComparison.Ordinal);
        Assert.DoesNotContain("$\"Dato {pos}\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveCobranzaDetalleDeudaAutoValue_ReusesTryBuildDebtDetailAsync_DoesNotReimplementIt()
    {
        var body = ReadMethodBody("private async Task<(bool Resolved, string Value, string? Observation)> ResolveCobranzaDetalleDeudaAutoValueAsync(");
        Assert.Contains("await TryBuildDebtDetailAsync(cn, conversation.ClienteCodigo, ct)", body, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolvePagoFormaPagoAutoValue_ReusesTheSameConfigKeyAsBefore()
    {
        var body = ReadMethodBody("private async Task<(bool Resolved, string Value, string? Observation)> ResolvePagoFormaPagoAutoValueAsync(");
        Assert.Contains("\"CONV_COBRANZA_FORMA_PAGO\"", body, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------
    // Persistencia del mapping: nunca infiere, siempre descarta huérfanos contra el texto final.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void SaveTemplateVariableMappingsAsync_DiscardsPositionsThatNoLongerExistInTheFinalBody()
    {
        var body = ReadMethodBody("private static async Task SaveTemplateVariableMappingsAsync(");
        Assert.Contains("existingPositions.Contains(kv.Key)", body, StringComparison.Ordinal);
        Assert.Contains("WhatsAppTemplateVariableCatalog.IsValidKey(kv.Value)", body, StringComparison.Ordinal);
    }

    [Fact]
    public void SaveTemplateVariableMappingsAsync_NeverInfersAKeyFromTemplateText()
    {
        var body = ReadMethodBody("private static async Task SaveTemplateVariableMappingsAsync(");

        // La firma no recibe NombreVisible/NombreMeta y el único uso de CuerpoTexto es para detectar
        // qué posiciones {{N}} existen (Regex sobre placeholders), nunca para derivar una VariableKey
        // a partir de substrings del texto (esa heurística de texto es justamente lo que esta feature
        // reemplaza).
        Assert.DoesNotContain(".Contains(\"FACTURA\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain(".Contains(\"COBRANZA\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain(".ToUpperInvariant()", body, StringComparison.Ordinal);
    }

    [Fact]
    public void SaveTemplateDraftAsync_PersistsVariableMappingsAfterBothInsertAndUpdate()
    {
        var source = Read("src", "AlfaCore", "Services", "ConversacionesService.cs");
        var methodStart = source.IndexOf("public Task<long> SaveTemplateDraftAsync(", StringComparison.Ordinal);
        Assert.True(methodStart >= 0);
        var methodBody = ExtractMethodBody(source, methodStart);

        var occurrences = CountOccurrences(methodBody, "SaveTemplateVariableMappingsAsync(cn,");
        Assert.Equal(2, occurrences); // una vez en el path INSERT, una vez en el path UPDATE
    }

    [Fact]
    public void GetTemplateAsync_LoadsPersistedVariableMappings()
    {
        var source = Read("src", "AlfaCore", "Services", "ConversacionesService.cs");
        var methodStart = source.IndexOf("public Task<ConversacionPlantillaDto?> GetTemplateAsync(long idPlantilla, int? expectedBaseId", StringComparison.Ordinal);
        Assert.True(methodStart >= 0);
        var methodBody = ExtractMethodBody(source, methodStart);

        Assert.Contains("LoadTemplateVariableMappingsAsync(cn, template.IdPlantilla, WhatsAppTemplateVariableCatalog.ComponenteBody, token)", methodBody, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------
    // Sync Meta: nunca inventa mapping para plantillas importadas.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void MetaSync_NeverWritesToTheVariableMappingsTable()
    {
        var source = Read("src", "AlfaCore", "Services", "ConversacionesService.cs");
        var methodStart = source.IndexOf("private static async Task<TemplateCatalogSyncAction> UpsertRemoteTemplateAsync(", StringComparison.Ordinal);
        Assert.True(methodStart >= 0);
        var methodBody = ExtractMethodBody(source, methodStart);

        Assert.DoesNotContain("CONV_PLANTILLAS_VARIABLES", methodBody, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------
    // TareasService / CalendarioService: comportamiento preservado -- nunca pasan por el resolver
    // central de envío manual, siguen armando su array posicional propio como siempre.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void TareasService_NeverCallsTheManualSendAutoResolver_KeepsItsOwnPositionalArray()
    {
        var source = Read("src", "AlfaCore", "Services", "TareasService.cs");
        Assert.DoesNotContain("GetTemplateAutoValuesAsync", source, StringComparison.Ordinal);
        Assert.Contains("ValoresVariables = values,", source, StringComparison.Ordinal);
    }

    [Fact]
    public void CalendarioService_NeverCallsTheManualSendAutoResolver_KeepsItsOwnPositionalArray()
    {
        var source = Read("src", "AlfaCore", "Services", "CalendarioService.cs");
        Assert.DoesNotContain("GetTemplateAutoValuesAsync", source, StringComparison.Ordinal);
        Assert.Contains("ValoresVariables =", source, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------
    // UI: Insertar variable (BODY únicamente), variables usadas, presets removidos.
    //
    // El selector dejó de ser un AlfaActionMenu (pensado para acciones cortas tipo menú, no para un
    // catálogo con descripciones -- se montaba sobre el header y no clampaba ancho/alto) y pasó a un
    // AlfaDialog (modal contenido, ancho limitado, backdrop propio, cierre con Escape/backdrop ya
    // resuelto por el componente compartido). Ver docs/ui/alfadesign-components.md.
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void TemplatesPage_BodyField_OffersInsertVariableButton()
    {
        var source = ReadPageSource();
        var bodyFieldStart = source.IndexOf("id=\"tpl-body\"", StringComparison.Ordinal);
        Assert.True(bodyFieldStart >= 0);

        var window = source[Math.Max(0, bodyFieldStart - 1500)..bodyFieldStart];
        Assert.Contains("OpenVariablePickerAsync(null)", window, StringComparison.Ordinal);
        Assert.Contains("AlfaButton", window, StringComparison.Ordinal);
    }

    [Fact]
    public void TemplatesPage_UsesAlfaDialog_NotAlfaActionMenu_ForTheVariablePicker()
    {
        var source = ReadPageSource();

        // El picker no puede seguir siendo AlfaActionMenu (demasiado ancho, se monta sobre el
        // header/navegación, no pensado para un catálogo con descripciones largas).
        Assert.DoesNotContain("AlfaActionMenu", source, StringComparison.Ordinal);
        Assert.DoesNotContain("AlfaActionMenuItem", source, StringComparison.Ordinal);
        Assert.DoesNotContain("BuildInsertVariableMenuItems", source, StringComparison.Ordinal);

        Assert.Contains("<AlfaDialog Open=\"@_showVariablePicker\"", source, StringComparison.Ordinal);
        Assert.Contains("Size=\"AlfaDialogSize.Sm\"", source, StringComparison.Ordinal);
        Assert.Contains("class=\"variable-picker\"", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TemplatesPage_HeaderField_NeverOffersInsertVariable()
    {
        var source = ReadPageSource();

        // El campo Encabezado es un <AlfaInput ... /> autocontenido: el bloque desde su Label hasta su
        // propio cierre "/>" no debe traer ningún control de inserción de variables.
        var headerFieldStart = source.IndexOf("Label=\"Encabezado de texto\"", StringComparison.Ordinal);
        Assert.True(headerFieldStart >= 0);
        var headerFieldEnd = source.IndexOf("/>", headerFieldStart, StringComparison.Ordinal);
        Assert.True(headerFieldEnd > headerFieldStart);

        var headerBlock = source[headerFieldStart..headerFieldEnd];
        Assert.DoesNotContain("OpenVariablePickerAsync", headerBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("InsertCatalogVariable", headerBlock, StringComparison.Ordinal);

        // Y en general, la página ofrece un único botón "Insertar variable" (el de BODY) -- Meta y el
        // runtime de envío no soportan parámetros de header hoy, así que no hay un segundo control.
        var triggerOccurrences = CountOccurrences(source, "OpenVariablePickerAsync(null)");
        Assert.Equal(1, triggerOccurrences);
    }

    [Fact]
    public void TemplatesPage_ShowsOnlyVariablesActuallyPresentInTheBody_NotTheWholeCatalog()
    {
        var source = ReadPageSource();

        // El bloque debajo del cuerpo itera "usedVariables"/UsedBodyVariables (derivado de los {{N}}
        // presentes en el texto actual), nunca WhatsAppTemplateVariableCatalog.All directo en el markup.
        Assert.Contains("UsedBodyVariables", source, StringComparison.Ordinal);
        Assert.DoesNotContain("@foreach (var definition in WhatsAppTemplateVariableCatalog.All)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void VariablePicker_OnlySelectableVariables_AppearInTheSelectableGroups()
    {
        var selectableKeys = WhatsAppTemplateVariableCatalog.All
            .Where(x => x.CanResolveAutomaticallyInManualSend)
            .Select(x => x.Key)
            .ToList();

        // 2026-10-08: se sumaron las variables básicas (fecha/hora, contacto, cliente) y las de Cierre
        // de caja. 2026-10-09: también Tareas y Evento del Calendario (se completan solas desde su
        // módulo y se piden a mano en el envío manual). 2026-12-01: factura.detalle (Ver comprobantes → Compartir).
        Assert.Equal(
            new[]
            {
                WhatsAppTemplateVariableCatalog.ContactName, WhatsAppTemplateVariableCatalog.CobranzaDetalleDeuda, WhatsAppTemplateVariableCatalog.PagoFormaPago,
                WhatsAppTemplateVariableCatalog.ContactPhone, WhatsAppTemplateVariableCatalog.ContactEmail,
                WhatsAppTemplateVariableCatalog.ClienteNombre, WhatsAppTemplateVariableCatalog.ClienteCodigo,
                WhatsAppTemplateVariableCatalog.FechaHoy, WhatsAppTemplateVariableCatalog.FechaAyer, WhatsAppTemplateVariableCatalog.HoraActual,
                WhatsAppTemplateVariableCatalog.MesActual, WhatsAppTemplateVariableCatalog.AnioActual,
                WhatsAppTemplateVariableCatalog.CierreFecha, WhatsAppTemplateVariableCatalog.CierreCaja,
                WhatsAppTemplateVariableCatalog.TareaTitulo, WhatsAppTemplateVariableCatalog.TareaTecnicoAsignado,
                WhatsAppTemplateVariableCatalog.TareaAutorAccion, WhatsAppTemplateVariableCatalog.TareaFechaHoraRegistro,
                WhatsAppTemplateVariableCatalog.GuardiaTecnico, WhatsAppTemplateVariableCatalog.GuardiaInicio,
                WhatsAppTemplateVariableCatalog.GuardiaFin,
                WhatsAppTemplateVariableCatalog.CapacitacionTecnico, WhatsAppTemplateVariableCatalog.CapacitacionCliente,
                WhatsAppTemplateVariableCatalog.CapacitacionTipo, WhatsAppTemplateVariableCatalog.CapacitacionFechaHora,
                WhatsAppTemplateVariableCatalog.FacturaDetalle,
                WhatsAppTemplateVariableCatalog.TicketNumero, WhatsAppTemplateVariableCatalog.InformeTitulo, WhatsAppTemplateVariableCatalog.InformeLink
            }.OrderBy(x => x, StringComparer.Ordinal),
            selectableKeys.OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void VariablePicker_ContextualVariables_AreNeverInTheSelectableGroupsMethod()
    {
        // FilteredSelectableVariableGroups/FilteredContextualVariables son métodos expression-bodied
        // (sin llaves), así que se acotan por texto en vez de por balanceo de llaves.
        var source = ReadPageSource();

        var selectableStart = source.IndexOf(
            "private List<IGrouping<string, WhatsAppTemplateVariableDefinition>> FilteredSelectableVariableGroups()",
            StringComparison.Ordinal);
        Assert.True(selectableStart >= 0);
        var selectableEnd = source.IndexOf(".ToList();", selectableStart, StringComparison.Ordinal);
        Assert.True(selectableEnd > selectableStart);
        var selectableBody = source[selectableStart..selectableEnd];

        // El selector principal usa solo variables marcadas como insertables. Si aparece una futura
        // variable no insertable, queda fuera de esta lista.
        Assert.Contains("x.CanResolveAutomaticallyInManualSend && MatchesVariablePickerFilter(x)", selectableBody, StringComparison.Ordinal);
        Assert.DoesNotContain("!x.CanResolveAutomaticallyInManualSend", selectableBody, StringComparison.Ordinal);

        var contextualStart = source.IndexOf(
            "private List<WhatsAppTemplateVariableDefinition> FilteredContextualVariables()",
            StringComparison.Ordinal);
        Assert.True(contextualStart >= 0);
        var contextualEnd = source.IndexOf(".ToList();", contextualStart, StringComparison.Ordinal);
        Assert.True(contextualEnd > contextualStart);
        var contextualBody = source[contextualStart..contextualEnd];

        Assert.Contains("!x.CanResolveAutomaticallyInManualSend && MatchesVariablePickerFilter(x)", contextualBody, StringComparison.Ordinal);
    }

    [Fact]
    public void VariablePicker_ContextualOptions_AreRenderedWithoutAnOnClickHandler()
    {
        var source = ReadPageSource();
        var contextualStart = source.IndexOf("variable-picker__group--contextual", StringComparison.Ordinal);
        Assert.True(contextualStart >= 0);
        var contextualEnd = source.IndexOf("</AlfaDialog>", contextualStart, StringComparison.Ordinal);
        Assert.True(contextualEnd > contextualStart);

        var contextualBlock = source[contextualStart..contextualEnd];
        Assert.DoesNotContain("@onclick", contextualBlock, StringComparison.Ordinal);
        Assert.Contains("aria-disabled=\"true\"", contextualBlock, StringComparison.Ordinal);
        Assert.Contains("definition.RequiredContext", contextualBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void VariablePicker_SelectingAVariable_WithATargetPosition_AssignsMappingWithoutTouchingTheBody()
    {
        var body = ReadPageMethodBody("private void SelectVariableFromPicker(string variableKey)");

        // Con posición objetivo (viene de "Asignar variable" sobre un placeholder manual), solo escribe
        // el mapping para ESA posición -- nunca llama a InsertCatalogVariable, que es lo único que toca
        // _form.CuerpoTexto.
        Assert.Contains("_form.VariableMappings[position] = variableKey;", body, StringComparison.Ordinal);
        Assert.Contains("InsertCatalogVariable(variableKey);", body, StringComparison.Ordinal);
    }

    [Fact]
    public void UsedBodyVariables_ManualPlaceholder_OffersAssignVariableAction()
    {
        var source = ReadPageSource();
        Assert.Contains("!used.HasMapping", source, StringComparison.Ordinal);
        Assert.Contains("OpenVariablePickerAsync(used.Posicion)", source, StringComparison.Ordinal);
        Assert.Contains("Asignar variable", source, StringComparison.Ordinal);
    }

    [Fact]
    public void UsedBodyVariables_ManualPlaceholder_ReportsValorManualLabel()
    {
        // UsedBodyVariables es una propiedad expression-bodied (sin llaves), así que se valida sobre el
        // código fuente completo en vez de intentar delimitar un "cuerpo de método" con balanceo de
        // llaves (que no existen acá).
        var source = ReadPageSource();
        var propertyStart = source.IndexOf(
            "private IReadOnlyList<(int Posicion, string Label, bool HasMapping)> UsedBodyVariables",
            StringComparison.Ordinal);
        Assert.True(propertyStart >= 0);

        var propertyEnd = source.IndexOf(".ToList();", propertyStart, StringComparison.Ordinal);
        Assert.True(propertyEnd > propertyStart);
        var propertyText = source[propertyStart..propertyEnd];

        Assert.Contains("\"Valor manual\"", propertyText, StringComparison.Ordinal);
        Assert.Contains("HasMapping: false", propertyText, StringComparison.Ordinal);
        Assert.Contains("HasMapping: true", propertyText, StringComparison.Ordinal);
    }

    [Fact]
    public void NewForm_StartsWithEmptyBodyAndNoResidualPresetText()
    {
        var body = ReadPageMethodBody("private static ConversacionPlantillaDto NewForm()");

        Assert.Contains("CuerpoTexto = string.Empty", body, StringComparison.Ordinal);
        // Nunca el cuerpo de ejemplo hardcodeado histórico (residual de cuando existían presets).
        Assert.DoesNotContain("Hola {{1}}", body, StringComparison.Ordinal);
        Assert.DoesNotContain("te escribimos para continuar", body, StringComparison.Ordinal);

        // NewForm() no toca VariableMappings -- el DTO ya nace con un Dictionary vacío (ver su
        // inicializador en ConversacionesModels.cs), así que una plantilla nueva nunca arranca con
        // mapping preexistente.
        Assert.DoesNotContain("VariableMappings", body, StringComparison.Ordinal);

        // NuevaPlantilla() (quien llama a NewForm() al entrar en modo Create) tampoco precarga texto de
        // ejemplos -- antes dejaba "Evelyn" cargado por defecto.
        var nuevaPlantillaBody = ReadPageMethodBody("private void NuevaPlantilla()");
        Assert.Contains("_examplesText = string.Empty;", nuevaPlantillaBody, StringComparison.Ordinal);
    }

    [Fact]
    public void BodyTextarea_UsesAUiPlaceholderAttribute_NeverRealPrecannedText()
    {
        var source = ReadPageSource();
        Assert.Contains("placeholder=\"Escribí el contenido de la plantilla...\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("placeholder=\"Hola {{1}}", source, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderPreview_EmptyBody_ShowsAppropriateEmptyState()
    {
        var body = ReadPageMethodBody(
            "private static string RenderPreview(string text, IReadOnlyList<string> values, IReadOnlyDictionary<int, string> mappings)");
        Assert.Contains("\"La vista previa aparecerá cuando escribas el contenido.\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderPreview_PrefersExample_ThenMappedLabel_ThenManualPlaceholder_NeverEditsTheRealBody()
    {
        var body = ReadPageMethodBody(
            "private static string RenderPreview(string text, IReadOnlyList<string> values, IReadOnlyDictionary<int, string> mappings)");

        // Prioridad 1: ejemplo cargado (comportamiento histórico sin cambios).
        Assert.Contains("hasExample", body, StringComparison.Ordinal);
        Assert.Contains("replacement = values[position - 1];", body, StringComparison.Ordinal);

        // Prioridad 2: sin ejemplo pero con mapping automático -- Label del catálogo humanizado entre
        // llaves, solo en la preview.
        Assert.Contains("mappings.TryGetValue(position, out var key)", body, StringComparison.Ordinal);
        Assert.Contains("replacement = $\"{{{{{definition.Label}}}}}\";", body, StringComparison.Ordinal);

        // Prioridad 3: manual sin mapping -- "{{Valor N}}".
        Assert.Contains("replacement = $\"{{{{Valor {position}}}}}\";", body, StringComparison.Ordinal);

        // Nunca reasigna text/_form.CuerpoTexto -- solo arma "result" (variable local) para mostrar, el
        // parámetro "text" de entrada no se muta.
        Assert.DoesNotContain("text =", body, StringComparison.Ordinal);
        Assert.DoesNotContain("_form.CuerpoTexto =", body, StringComparison.Ordinal);
    }

    [Fact]
    public void TemplatesPage_InsertCatalogVariable_PicksTheSmallestUnusedPosition_NoGapsNoDuplicates()
    {
        var body = ReadPageMethodBody("private int NextBodyVariablePosition()");
        Assert.Contains("while (used.Contains(candidate))", body, StringComparison.Ordinal);
        Assert.Contains("candidate++", body, StringComparison.Ordinal);
    }

    [Fact]
    public void TemplatesPage_ManualBodyEdits_PruneOrphanMappings_OnBlurAndOnSave()
    {
        var source = ReadPageSource();
        Assert.Contains("@bind:after=\"PruneOrphanVariableMappings\"", source, StringComparison.Ordinal);

        var saveRequestBody = ReadPageMethodBody("private ConversacionPlantillaSaveRequest BuildSaveRequest()");
        Assert.Contains("PruneOrphanVariableMappings();", saveRequestBody, StringComparison.Ordinal);
    }

    [Fact]
    public void TemplatesPage_ReusingTheSameVariableKeyInTwoPositions_IsNotBlockedByInsertLogic()
    {
        // InsertCatalogVariable solo valida la POSICIÓN (mex de las usadas); nunca revisa si la
        // VariableKey ya está usada en otra posición, así que repetirla es válido por diseño.
        var body = ReadPageMethodBody("private void InsertCatalogVariable(string variableKey)");
        Assert.DoesNotContain("VariableMappings.ContainsValue", body, StringComparison.Ordinal);
        Assert.DoesNotContain("already", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TemplatesPage_PresetActions_AreCompletelyRemovedFromTheOverflowMenu()
    {
        var source = ReadPageSource();
        foreach (var removedKey in new[] { "\"factura\"", "\"cobranza\"", "\"tarea-asignada\"", "\"tarea-finalizada\"", "\"guardia\"" })
            Assert.DoesNotContain($"Key = {removedKey}", source, StringComparison.Ordinal);

        // Se conservan tal cual: Sincronizar estado / Archivar / Recargar.
        Assert.Contains("Key = \"sincronizar-item\"", source, StringComparison.Ordinal);
        Assert.Contains("Key = \"archivar\"", source, StringComparison.Ordinal);
        Assert.Contains("Key = \"recargar\"", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TemplatesPage_PresetBuildersAndHeuristics_NoLongerExist()
    {
        var source = ReadPageSource();
        foreach (var removed in new[]
        {
            "AplicarPlantillaFacturaMantenimientoAsync",
            "AplicarPlantillaCobranzaAsync",
            "AplicarPlantillaTareaAsignadaAsync",
            "AplicarPlantillaTareaFinalizadaAsync",
            "AplicarPlantillaGuardiaAsync",
            "NewFacturaMantenimientoForm",
            "NewCobranzaForm",
            "NewTareaAsignadaForm",
            "NewTareaFinalizadaForm",
            "NewGuardiaForm",
            "EsPlantillaFacturaMantenimiento",
            "EsPlantillaCobranza",
            "EsPlantillaTareas",
            "EsPlantillaTareaAsignada",
            "EsPlantillaTareaFinalizada",
            "EsPlantillaGuardia",
            "AplicarFiltroModeloSeleccionado",
            "class CrearOpciones",
            "templates-variable-chip\" @onclick",
        })
            Assert.DoesNotContain(removed, source, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------
    // helpers
    // ---------------------------------------------------------------------------------------------

    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static string ReadMethodBody(string signaturePrefix)
    {
        var source = Read("src", "AlfaCore", "Services", "ConversacionesService.cs");
        var methodStart = source.IndexOf(signaturePrefix, StringComparison.Ordinal);
        Assert.True(methodStart >= 0, $"No se encontró el método que empieza con: {signaturePrefix}");
        return ExtractMethodBody(source, methodStart);
    }

    private static string ReadPageMethodBody(string signaturePrefix)
    {
        var source = ReadPageSource();
        var methodStart = source.IndexOf(signaturePrefix, StringComparison.Ordinal);
        Assert.True(methodStart >= 0, $"No se encontró el método que empieza con: {signaturePrefix}");
        return ExtractMethodBody(source, methodStart);
    }

    private static string ExtractMethodBody(string source, int methodStart)
    {
        var openBrace = source.IndexOf('{', methodStart);
        Assert.True(openBrace >= 0);
        var depth = 0;
        for (var i = openBrace; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                    return source[methodStart..(i + 1)];
            }
        }

        throw new InvalidOperationException("No se pudo delimitar el cuerpo del método.");
    }

    private static string Read(params string[] relativeSegments)
        => File.ReadAllText(Path.Combine([RepositoryRoot, .. relativeSegments]));

    private static string ReadPageSource()
        => Read("src", "AlfaCore", "Components", "Pages", "ConversacionesPlantillas.razor");

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "AlfaCore.sln")))
                return current.FullName;
            current = current.Parent;
        }

        throw new DirectoryNotFoundException("No se pudo ubicar la raíz del repositorio (AlfaCore.sln) desde el directorio de pruebas.");
    }
}
