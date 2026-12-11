using AlfaCore.Models;
using AlfaCore.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace AlfaCore.Components.Pages;

// Botonera táctil: distribución gráfica por punto de venta y su modo edición sobre la misma pantalla de venta.
public partial class VentasPuntoVenta
{
    private const int MaximoArticulosPorGrupo = 500;
    private const int LugaresLibresAlEditar = 6;

    [Inject] private PosBotoneraService BotoneraSvc { get; set; } = default!;

    private sealed record Celda<T>(int Posicion, T? Item) where T : class;

    private sealed class EdicionBotonera
    {
        /// <summary>Grillas abiertas durante la edición; solo las modificadas se guardan.</summary>
        public Dictionary<string, List<string?>> Grillas { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, IReadOnlyList<string>> Bases { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Modificados { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Cambios de color sin guardar (null = volver al color heredado).</summary>
        public Dictionary<string, int?> Colores { get; } = new();
        public Stack<Action> Historial { get; } = new();
        public bool HayCambios => Modificados.Count > 0 || Colores.Count > 0;
    }

    private bool _puedeEditarBotonera;
    private EdicionBotonera? _edicion;
    private Dictionary<string, List<PosBoton>> _botonera = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<PuntoVentaRubroDto> _rubrosBase = [];
    private Dictionary<string, PuntoVentaRubroDto> _rubrosPorId = new(StringComparer.OrdinalIgnoreCase);
    private List<string?>? _grillaArticulos;
    private readonly Dictionary<string, PuntoVentaArticleDto> _articulosGrilla = new(StringComparer.OrdinalIgnoreCase);
    private (string Tipo, int Posicion)? _botonElegido;
    private (string Tipo, int Posicion, string? Codigo)? _botonOpciones;
    private bool _mostrarCopiaBotonera;
    private bool _copiaSobreActual;
    private bool _guardandoBotonera;
    private string? _avisoBotonera;
    private DotNetObjectReference<VentasPuntoVenta>? _botoneraRef;
    private PosVistaConfig _vista = new();
    private Dictionary<string, int> _coloresGuardados = [];
    private Dictionary<string, int> _colores = [];
    private bool _mostrarVista;

    private bool EnTopPropio => _vista.TopPropio && _filters.IdRubro == PuntoVentaCatalogoKeys.Top;
    private string EtiquetaTop => _vista.TopPropio ? "TOP propio" : "TOP";

    private int CantidadTop => !_vista.TopPropio ? _topConfiguradoCount
        : _edicion?.Grillas.TryGetValue(PosBotonera.GrupoTopPropio, out var abierta) == true ? abierta.Count(x => x is not null)
        : IdsTopPropio().Count;

    private bool HayBotonTop => CantidadTop > 0 || (_edicion is not null && _vista.TopPropio);

    private List<string> IdsTopPropio()
        => _botonera.GetValueOrDefault(PosBotonera.GrupoTopPropio)?.Where(x => x.Posicion is not null).Select(x => x.Codigo).ToList() ?? [];

    private async Task IniciarBotoneraAsync()
    {
        _rubrosBase = _rubros;
        _rubrosPorId = _rubros.ToDictionary(x => x.IdRubro.Trim(), StringComparer.OrdinalIgnoreCase);
        if (_idPuntoVentaActual <= 0)
            return;

        try
        {
            // Incluye los rubros que un usuario haya puesto en una tecla aunque no sean de la configuración del punto de venta.
            foreach (var rubro in await PuntoVentaSvc.GetRubrosAsync(0))
                _rubrosPorId.TryAdd(rubro.IdRubro.Trim(), rubro);
            _puedeEditarBotonera = await BotoneraSvc.PuedeEditarAsync();
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "No se pudo preparar la botonera táctil.");
        }
        await LeerBotoneraAsync();
    }

    /// <summary>Qué se abre al entrar: lo elegido para el punto de venta o, si no, el Top cuando existe.</summary>
    private void AplicarPantallaInicial()
    {
        if (!string.IsNullOrWhiteSpace(_filters.IdRubro) || _grupoActual is not null)
            return;
        var inicial = _vista.PantallaInicial;
        if (inicial == PosVistaConfig.InicialTodos)
            return;
        if (PorGrupos && _grupos.FirstOrDefault(x => PosGrupos.Clave(x.Id).Equals(inicial, StringComparison.OrdinalIgnoreCase)) is { } grupo)
            _grupoActual = grupo.Id;
        else if (inicial.Length > 0 && _rubrosPorId.ContainsKey(inicial))
        {
            _filters.IdRubro = inicial;
            _grupoActual = _grupos.FirstOrDefault(x => x.Rubros.Contains(inicial, StringComparer.OrdinalIgnoreCase))?.Id;
        }
        else if (CantidadTop > 0)
            _filters.IdRubro = PuntoVentaCatalogoKeys.Top;
        else if (PorGrupos)
            _grupoActual = GrillaGrupos().FirstOrDefault(x => x is not null);
    }

    /// <summary>Se relee en cada cambio de grupo para tomar lo que haya guardado otra terminal.</summary>
    private async Task LeerBotoneraAsync()
    {
        if (_idPuntoVentaActual <= 0 || _edicion is not null)
            return;
        try
        {
            var diseno = await BotoneraSvc.GetDisenoAsync(_idPuntoVentaActual);
            _botonera = diseno.Grupos;
            _vista = diseno.Vista;
            _coloresGuardados = diseno.Colores;
            _gruposConfigurados = diseno.GruposRubros;
            RecalcularGrupos();
            RecalcularColores();
        }
        catch (Exception ex)
        {
            // Sin la distribución se vende igual, con el orden automático.
            Logger.LogWarning(ex, "No se pudo leer la distribución de la botonera.");
        }
        _rubros = GrillaRubrosPlana().Where(x => x is not null && _rubrosPorId.ContainsKey(x)).Select(x => _rubrosPorId[x!]).ToList();
    }

    /// <summary>Fila de rubros que se está viendo: la del grupo abierto o la general.</summary>
    private List<string?> GrillaRubros()
        => GrillaDe(ClaveBarraRubros(), GrupoSeleccionado?.Rubros ?? IdsRubrosBase());

    private IEnumerable<Celda<PuntoVentaRubroDto>> CeldasRubros()
    {
        var grilla = GrillaRubros();
        var total = grilla.Count + (_edicion is null ? 0 : LugaresLibresAlEditar);
        for (var i = 0; i < total; i++)
        {
            var codigo = i < grilla.Count ? grilla[i] : null;
            yield return new(i, codigo is null ? null : _rubrosPorId.GetValueOrDefault(codigo));
        }
    }

    private IEnumerable<Celda<PuntoVentaArticleDto>> CeldasArticulos()
    {
        if (_grillaArticulos is null)
            return _catalog.Articulos.Select((x, i) => new Celda<PuntoVentaArticleDto>(i, x));

        var total = _grillaArticulos.Count + (_edicion is null ? 0 : LugaresLibresAlEditar);
        return Enumerable.Range(0, total).Select(i =>
        {
            var codigo = i < _grillaArticulos.Count ? _grillaArticulos[i] : null;
            return new Celda<PuntoVentaArticleDto>(i, codigo is null ? null : _articulosGrilla.GetValueOrDefault(codigo));
        });
    }

    /// <summary>Grupo con distribución propia que se está viendo (clave de guardado): Top o un rubro, sin búsqueda ni familia.</summary>
    private string? GrupoArticulosActual()
        => _idPuntoVentaActual > 0
           && !string.IsNullOrWhiteSpace(_filters.IdRubro)
           && string.IsNullOrWhiteSpace(_filters.Texto)
           && string.IsNullOrWhiteSpace(_filters.IdFamilia)
            ? EnTopPropio ? PosBotonera.GrupoTopPropio : _filters.IdRubro.Trim()
            : null;

    private bool RubroEnBotonera(string idRubro)
        => GrillaRubros().Contains(idRubro.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Arma el grupo actual según la distribución. Devuelve false si corresponde el catálogo común.</summary>
    private async Task<bool> CargarGrillaArticulosAsync()
    {
        _grillaArticulos = null;
        _articulosGrilla.Clear();
        var grupo = GrupoArticulosActual();
        var topPropio = grupo == PosBotonera.GrupoTopPropio;
        if (grupo is null || (_edicion is null && !topPropio && !_botonera.ContainsKey(grupo)))
            return false;

        var articulos = new List<PuntoVentaArticleDto>();
        PuntoVentaCatalogDto pagina;
        var numero = 1;
        do
        {
            var filtros = BuildCatalogFilters(numero++);
            filtros.TamanioPagina = 100;
            if (topPropio)
                filtros.Codigos = [];   // la lista propia no tiene base: todo sale de lo guardado
            pagina = await PuntoVentaSvc.SearchArticulosAsync(filtros, _cuentaCliente);
            articulos.AddRange(pagina.Articulos);
        }
        while (pagina.TieneMasResultados && articulos.Count < MaximoArticulosPorGrupo);

        if (pagina.TieneMasResultados)
        {
            if (_edicion is not null)
                _avisoBotonera = $"Este grupo tiene más de {MaximoArticulosPorGrupo} artículos: no se puede distribuir a mano.";
            return false;
        }

        // Para el TOP general, la fuente de verdad del orden es la lista cargada en
        // Administración. Reordenar también en memoria evita que una diferencia de
        // orden del motor SQL o de la paginación vuelva a mostrarlo distinto.
        if (!topPropio && grupo == PosBotonera.GrupoTop && _topConfigurado.Count > 0)
        {
            var porCodigo = articulos.ToDictionary(x => x.IdArticulo.Trim(), StringComparer.OrdinalIgnoreCase);
            articulos = _topConfigurado
                .Select(x => porCodigo.GetValueOrDefault(x.IdArticulo.Trim()))
                .Where(x => x is not null)
                .Cast<PuntoVentaArticleDto>()
                .ToList();
        }

        var baseGrupo = articulos.Select(x => x.IdArticulo.Trim()).ToList();
        List<string?> grilla;
        if (!topPropio && grupo == PosBotonera.GrupoTop)
        {
            // El TOP general tiene un orden funcional propio: es el orden cargado
            // en Administración → Cargar artículos destacados (GOUR_TOPVTAS).
            // La distribución histórica @TOP@ no debe volver a ordenarlo.
            grilla = baseGrupo.Select(x => (string?)x).ToList();
        }
        else if (_edicion is null)
        {
            grilla = PosBotonera.Armar(baseGrupo, _botonera.GetValueOrDefault(grupo));
        }
        else
        {
            if (!_edicion.Grillas.TryGetValue(grupo, out var abierta))
            {
                abierta = PosBotonera.Armar(baseGrupo, _botonera.GetValueOrDefault(grupo));
                _edicion.Grillas[grupo] = abierta;
                _edicion.Bases[grupo] = baseGrupo;
            }
            grilla = abierta;
        }

        if (topPropio && _topConfigurado.Count > 0)
            grilla = OrdenarTopSegunCatalogo(grilla);

        foreach (var articulo in articulos)
            _articulosGrilla[articulo.IdArticulo.Trim()] = articulo;
        await CompletarArticulosAsync(grilla);

        _grillaArticulos = grilla;
        _catalog = new PuntoVentaCatalogDto
        {
            Articulos = grilla.Where(x => x is not null && _articulosGrilla.ContainsKey(x)).Select(x => _articulosGrilla[x!]).ToList(),
            ListaPrecioActual = pagina.ListaPrecioActual,
            NombreListaPrecioActual = pagina.NombreListaPrecioActual,
            ClasePrecioActual = pagina.ClasePrecioActual,
            ClasePrecioOfertaActual = pagina.ClasePrecioOfertaActual,
            UsaPrecioFallback = pagina.UsaPrecioFallback,
            TieneMasResultados = false,
            PaginaActual = 1
        };
        return true;
    }

    private List<string?> OrdenarTopSegunCatalogo(IReadOnlyList<string?> grilla)
    {
        var posiciones = _topConfigurado
            .Select((x, i) => (Codigo: x.IdArticulo.Trim(), Posicion: i))
            .ToDictionary(x => x.Codigo, x => x.Posicion, StringComparer.OrdinalIgnoreCase);

        return grilla
            .Select((codigo, indice) => (codigo, indice))
            .Where(x => !string.IsNullOrWhiteSpace(x.codigo))
            .OrderBy(x => posiciones.TryGetValue(x.codigo!.Trim(), out var posicion) ? posicion : int.MaxValue)
            .ThenBy(x => x.indice)
            .Select(x => x.codigo)
            .ToList();
    }

    /// <summary>Trae los artículos puestos a mano que no pertenecen al grupo.</summary>
    private async Task CompletarArticulosAsync(IEnumerable<string?> grilla)
    {
        var faltan = grilla.Where(x => x is not null && !_articulosGrilla.ContainsKey(x)).Select(x => x!).ToList();
        foreach (var lote in faltan.Chunk(100))
        {
            var resultado = await PuntoVentaSvc.SearchArticulosAsync(
                new PuntoVentaCatalogFiltersDto { Codigos = lote, IdPuntoVenta = _idPuntoVentaActual, TamanioPagina = 100 }, _cuentaCliente);
            foreach (var articulo in resultado.Articulos)
                _articulosGrilla[articulo.IdArticulo.Trim()] = articulo;
        }
    }

    // ------------------------------------------------------------ modo edición

    private async Task EntrarEdicionBotoneraAsync()
    {
        if (!_puedeEditarBotonera || _idPuntoVentaActual <= 0 || _edicion is not null)
            return;

        await LeerBotoneraAsync();
        _showLayoutPanel = false;
        _avisoBotonera = null;
        _filters.Texto = string.Empty;
        _filters.IdFamilia = string.Empty;
        _edicion = new EdicionBotonera();
        if (string.IsNullOrWhiteSpace(_filters.IdRubro) && GrupoSeleccionado is null)
        {
            if (HayBotonTop)
                _filters.IdRubro = PuntoVentaCatalogoKeys.Top;
            else if (PorGrupos)
                _grupoActual = GrillaGrupos().FirstOrDefault(x => x is not null);
            else
                _filters.IdRubro = GrillaRubros().FirstOrDefault(x => x is not null) ?? string.Empty;
        }

        _botoneraRef ??= DotNetObjectReference.Create(this);
        await Js.InvokeVoidAsync("alfaPosBotonera.activar", _botoneraRef);
        await LoadCatalogAsync();
    }

    private async Task SalirEdicionBotoneraAsync()
    {
        _edicion = null;
        _botonElegido = null;
        _botonOpciones = null;
        _mostrarCopiaBotonera = false;
        _mostrarVista = false;
        _mostrarGrupos = false;
        RecalcularColores();
        try { await Js.InvokeVoidAsync("alfaPosBotonera.desactivar"); } catch (JSDisconnectedException) { }
        await LoadCatalogAsync();
    }

    private async Task GuardarBotoneraAsync()
    {
        if (_edicion is not { } edicion || _guardandoBotonera)
            return;
        try
        {
            _guardandoBotonera = true;
            _avisoBotonera = null;
            var grupos = edicion.Modificados.ToDictionary(
                g => g, g => PosBotonera.AFilas(edicion.Grillas[g], edicion.Bases[g]), StringComparer.OrdinalIgnoreCase);
            await BotoneraSvc.GuardarAsync(_idPuntoVentaActual, grupos, edicion.Colores);
            await SalirEdicionBotoneraAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or AppUserFacingException)
        {
            _avisoBotonera = ex.Message;
        }
        finally
        {
            _guardandoBotonera = false;
        }
    }

    private async Task CerrarCopiaBotoneraAsync()
    {
        _mostrarCopiaBotonera = false;
        // Si se copió sobre este punto de venta, el borrador quedó viejo (no tenía cambios): se sale de la edición.
        if (!_copiaSobreActual)
            return;
        _copiaSobreActual = false;
        await SalirEdicionBotoneraAsync();
    }

    private string GrupoDe(string tipo)
        => tipo switch { "R" => ClaveBarraRubros(), "G" => PosGrupos.Barra, _ => GrupoArticulosActual() ?? string.Empty };

    private async Task CambiarGrillaAsync(string tipo, Func<List<string?>, List<string?>> cambio)
    {
        if (_edicion is not { } edicion)
            return;
        var grupo = GrupoDe(tipo);
        if (!edicion.Grillas.TryGetValue(grupo, out var actual))
            return;

        var nueva = cambio(actual);
        _botonElegido = null;
        if (nueva.SequenceEqual(actual))
            return;
        var estabaModificado = edicion.Modificados.Contains(grupo);
        edicion.Historial.Push(() =>
        {
            edicion.Grillas[grupo] = actual;
            if (!estabaModificado)
                edicion.Modificados.Remove(grupo);
        });
        edicion.Grillas[grupo] = nueva;
        edicion.Modificados.Add(grupo);
        if (tipo == "A")
        {
            await CompletarArticulosAsync(nueva);
            _grillaArticulos = nueva;
        }
    }

    private async Task DeshacerBotoneraAsync()
    {
        if (_edicion is not { } edicion || !edicion.Historial.TryPop(out var paso))
            return;
        paso();
        RecalcularColores();
        _botonElegido = null;
        await LoadCatalogAsync();
    }

    private async Task TocarArticuloAsync(PuntoVentaArticleDto? articulo, int posicion)
    {
        if (_edicion is null)
        {
            if (articulo is not null)
                await AddToCart(articulo);
            return;
        }
        // En edición, tocar nunca vende: elige el botón y el siguiente toque es el destino.
        if (_grillaArticulos is null)
            return;
        if (_botonElegido is { Tipo: "A" } elegido)
            await CambiarGrillaAsync("A", g => PosBotonera.Mover(g, elegido.Posicion, posicion));
        else if (articulo is not null)
            _botonElegido = ("A", posicion);
        else
            AbrirOpcionesBoton("A", posicion);
    }

    private async Task TocarRubroAsync(PuntoVentaRubroDto? rubro, int posicion)
    {
        if (_edicion is not null)
        {
            if (_botonElegido is { Tipo: "R" } elegido)
            {
                await CambiarGrillaAsync("R", g => PosBotonera.Mover(g, elegido.Posicion, posicion));
                return;
            }
            _botonElegido = null;
            if (rubro is null)
            {
                AbrirOpcionesBoton("R", posicion);
                return;
            }
        }
        if (rubro is not null)
            await SeleccionarRubroAsync(rubro.IdRubro);
    }

    private void AbrirOpcionesBoton(string tipo, int posicion)
    {
        if (_edicion is null || (tipo == "A" && _grillaArticulos is null))
            return;
        if (tipo == "G")
        {
            // Los grupos se mueven; su nombre, color y rubros se cambian con «Grupos…».
            var grupos = GrillaGrupos();
            _botonElegido = posicion < grupos.Count && grupos[posicion] is not null ? ("G", posicion) : null;
            return;
        }
        var grilla = tipo == "R" ? GrillaRubros() : _grillaArticulos!;
        _botonElegido = null;
        _botonOpciones = (tipo, posicion, posicion < grilla.Count ? grilla[posicion] : null);
    }

    [JSInvokable]
    public Task BotonOpciones(string tipo, int posicion)
        => InvokeAsync(() => { AbrirOpcionesBoton(tipo, posicion); StateHasChanged(); });

    [JSInvokable]
    public Task BotonMovido(string tipo, int desde, int hasta)
        => InvokeAsync(async () => { await CambiarGrillaAsync(tipo, g => PosBotonera.Mover(g, desde, hasta)); StateHasChanged(); });

    private async Task ReemplazarBotonAsync(string codigo)
    {
        if (_botonOpciones is not { } boton)
            return;
        _botonOpciones = null;
        _avisoBotonera = null;
        if (boton.Tipo == "A" && EnTopPropio && boton.Codigo is null && _grillaArticulos is { } grilla
            && !grilla.Contains(codigo, StringComparer.OrdinalIgnoreCase) && grilla.Count(x => x is not null) >= _vista.TopCapacidad)
        {
            _avisoBotonera = $"El Top de este puesto admite {_vista.TopCapacidad} artículos.";
            return;
        }
        await CambiarGrillaAsync(boton.Tipo, g => PosBotonera.Reemplazar(g, boton.Posicion, codigo));
    }

    /// <summary>
    /// Completa el Top propio con lo que más aparece en los tickets (según el criterio del Top), ordenado por
    /// rubro. No mueve lo que ya está puesto.
    /// </summary>
    private async Task SugerirTopAsync()
    {
        if (_edicion is null || !EnTopPropio || _grillaArticulos is not { } grilla)
            return;
        try
        {
            _avisoBotonera = null;
            var presentes = grilla.Where(x => x is not null).Select(x => x!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var cupo = _vista.TopCapacidad - presentes.Count;
            if (cupo <= 0)
            {
                _avisoBotonera = $"El Top ya tiene los {_vista.TopCapacidad} artículos.";
                return;
            }
            var orden = _rubrosBase.Select((x, i) => (Id: x.IdRubro.Trim(), i)).ToDictionary(x => x.Id, x => x.i, StringComparer.OrdinalIgnoreCase);
            var sugeridos = (await PosConfigSvc.DetectarTopArticulosAsync(1000))
                .Where(x => orden.ContainsKey(x.IdRubro) && !presentes.Contains(x.IdArticulo))
                .Take(cupo)
                .OrderBy(x => orden[x.IdRubro]).ThenBy(x => x.Descripcion)
                .Select(x => x.IdArticulo)
                .ToList();
            if (sugeridos.Count == 0)
            {
                _avisoBotonera = "No hay más artículos vendidos para sugerir.";
                return;
            }
            await CambiarGrillaAsync("A", g => PosBotonera.Sugerir(g, sugeridos, _vista.TopCapacidad));
        }
        catch (Exception ex) when (ex is InvalidOperationException or AppUserFacingException)
        {
            _avisoBotonera = ex.Message;
        }
    }

    private async Task<IReadOnlyList<string>> IdsTopGeneralAsync()
    {
        var ids = new List<string>();
        PuntoVentaCatalogDto pagina;
        var numero = 1;
        do
        {
            pagina = await PuntoVentaSvc.SearchArticulosAsync(new PuntoVentaCatalogFiltersDto
            {
                IdRubro = PuntoVentaCatalogoKeys.Top, IdPuntoVenta = _idPuntoVentaActual, TamanioPagina = 100, Pagina = numero++
            }, _cuentaCliente);
            ids.AddRange(pagina.Articulos.Select(x => x.IdArticulo.Trim()));
        }
        while (pagina.TieneMasResultados && ids.Count < MaximoArticulosPorGrupo);
        return ids;
    }

    private async Task CerrarVistaAsync(bool guardado)
    {
        _mostrarVista = false;
        if (!guardado)
            return;
        // No había cambios sin guardar: se reabre la edición para ver las opciones nuevas.
        await SalirEdicionBotoneraAsync();
        await EntrarEdicionBotoneraAsync();
        // Recién activada la navegación por grupos, lo que sigue es armarlos.
        if (_vista.NavegarPorGrupos && _gruposConfigurados.Count == 0)
            _mostrarGrupos = true;
    }

    // ------------------------------------------------------------ colores y presentación

    private void RecalcularColores()
    {
        _colores = new Dictionary<string, int>(_coloresGuardados);
        if (_edicion is null)
            return;
        foreach (var (clave, color) in _edicion.Colores)
        {
            if (color is { } valor)
                _colores[clave] = valor;
            else
                _colores.Remove(clave);
        }
    }

    private string RubroStyle(PuntoVentaRubroDto rubro)
        => PosColores.Estilo(PosColores.DeRubro(_colores, rubro.IdRubro, rubro.Color));

    private int? ColorDeArticulo(PuntoVentaArticleDto articulo)
        => PosColores.DeArticulo(_colores, articulo.IdArticulo, articulo.IdRubro,
            _rubrosPorId.GetValueOrDefault(articulo.IdRubro.Trim())?.Color);

    private string ArticuloStyle(PuntoVentaArticleDto articulo)
        => _vista.Presentacion == PosPresentacion.Actual ? string.Empty : PosColores.Estilo(ColorDeArticulo(articulo));

    private string ClaseArticulo(PuntoVentaArticleDto articulo)
    {
        var clase = _vista.MostrarFotos ? string.Empty : "pos-product--sin-foto";
        if (_vista.Presentacion != PosPresentacion.Actual && ColorDeArticulo(articulo) is not null)
            clase += _vista.Presentacion == PosPresentacion.Color ? " pos-product--color" : " pos-product--franja";
        return clase;
    }

    private int? ColorDelBoton(string tipo, string codigo)
    {
        if (tipo == "R")
            return PosColores.DeRubro(_colores, codigo, _rubrosPorId.GetValueOrDefault(codigo)?.Color);
        return _articulosGrilla.TryGetValue(codigo, out var articulo) ? ColorDeArticulo(articulo) : null;
    }

    private bool TieneColorPropio(string tipo, string codigo) => _colores.ContainsKey(PosColores.Clave(tipo, codigo));

    /// <summary>Cambia o quita (null) el color propio del botón abierto; queda en el borrador hasta guardar.</summary>
    private void CambiarColorBoton(int? color)
    {
        if (_edicion is not { } edicion || _botonOpciones is not { Codigo: { } codigo } boton)
            return;
        _botonOpciones = null;
        var clave = PosColores.Clave(boton.Tipo, codigo);
        var habia = edicion.Colores.TryGetValue(clave, out var anterior);
        edicion.Historial.Push(() =>
        {
            if (habia)
                edicion.Colores[clave] = anterior;
            else
                edicion.Colores.Remove(clave);
        });
        edicion.Colores[clave] = color;
        RecalcularColores();
    }

    private async Task QuitarBotonAsync()
    {
        if (_botonOpciones is not { } boton)
            return;
        _botonOpciones = null;
        await CambiarGrillaAsync(boton.Tipo, g => PosBotonera.Quitar(g, boton.Posicion));
    }

    private void ElegirBotonParaMover()
    {
        if (_botonOpciones is { } boton)
            _botonElegido = (boton.Tipo, boton.Posicion);
        _botonOpciones = null;
    }

    private string ClaseBoton(string tipo, int posicion)
        => _botonElegido is { } b && b.Tipo == tipo && b.Posicion == posicion ? "is-elegido" : string.Empty;
}
