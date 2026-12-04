using AlfaCore.Models;
using AlfaCore.Services;

namespace AlfaCore.Components.Pages;

// Navegación por grupos y rubros: fila de grupos, fila de rubros del grupo y «Todos» ordenado por rubro.
public partial class VentasPuntoVenta
{
    private const int MaximoArticulosTodosGrupo = 1000;

    private IReadOnlyList<PosGrupo> _gruposConfigurados = [];
    private List<PosGrupo> _grupos = [];
    private string? _grupoActual;
    private bool _mostrarGrupos;

    private bool PorGrupos => _vista.NavegarPorGrupos && _grupos.Count > 0;

    private PosGrupo? GrupoSeleccionado
        => PorGrupos ? _grupos.FirstOrDefault(x => x.Id.Equals(_grupoActual, StringComparison.OrdinalIgnoreCase)) : null;

    /// <summary>Con grupos, la fila de rubros solo aparece dentro de uno: en el Top ese lugar queda para artículos.</summary>
    private bool FilaRubrosVisible => !PorGrupos || GrupoSeleccionado is not null;

    private List<string> IdsRubrosBase() => _rubrosBase.Select(x => x.IdRubro.Trim()).ToList();

    private void RecalcularGrupos() => _grupos = PosGrupos.Efectivos(_gruposConfigurados, IdsRubrosBase());

    private string ClaveBarraRubros() => GrupoSeleccionado is { } grupo ? PosGrupos.Clave(grupo.Id) : PosBotonera.GrupoRubros;

    /// <summary>Grilla de una clave: en edición se abre sobre el borrador la primera vez que se la muestra.</summary>
    private List<string?> GrillaDe(string clave, IReadOnlyList<string> baseGrupo)
    {
        if (_edicion is null)
            return PosBotonera.Armar(baseGrupo, _botonera.GetValueOrDefault(clave));
        if (!_edicion.Grillas.TryGetValue(clave, out var abierta))
        {
            abierta = PosBotonera.Armar(baseGrupo, _botonera.GetValueOrDefault(clave));
            _edicion.Grillas[clave] = abierta;
            _edicion.Bases[clave] = baseGrupo;
        }
        return abierta;
    }

    private List<string?> GrillaRubrosPlana() => GrillaDe(PosBotonera.GrupoRubros, IdsRubrosBase());

    private List<string?> GrillaGrupos() => GrillaDe(PosGrupos.Barra, _grupos.Select(x => x.Id).ToList());

    private IEnumerable<Celda<PosGrupo>> CeldasGrupos()
    {
        var grilla = GrillaGrupos();
        var total = grilla.Count + (_edicion is null ? 0 : 2);
        for (var i = 0; i < total; i++)
        {
            var id = i < grilla.Count ? grilla[i] : null;
            yield return new(i, id is null ? null : _grupos.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)));
        }
    }

    private async Task SeleccionarAsync(string? idGrupo, string idRubro)
    {
        if (string.Equals(_grupoActual, idGrupo, StringComparison.OrdinalIgnoreCase)
            && string.Equals(_filters.IdRubro, idRubro, StringComparison.OrdinalIgnoreCase))
            return;
        _grupoActual = idGrupo;
        _filters.IdRubro = idRubro;
        await LoadCatalogAsync();
    }

    /// <summary>Al elegir un grupo se abre su «Todos». En edición, si hay un grupo elegido para mover, es el destino.</summary>
    private async Task TocarGrupoAsync(PosGrupo? grupo, int posicion)
    {
        if (_edicion is not null && _botonElegido is { Tipo: "G" } elegido)
        {
            await CambiarGrillaAsync("G", g => PosBotonera.Mover(g, elegido.Posicion, posicion));
            return;
        }
        _botonElegido = null;
        if (grupo is not null)
            await SeleccionarAsync(grupo.Id, string.Empty);
    }

    private static string GrupoStyle(PosGrupo grupo) => PosColores.Estilo(grupo.Color);

    /// <summary>Vista «Todos» del grupo abierto. Devuelve false si corresponde otro catálogo.</summary>
    private async Task<bool> CargarTodosDelGrupoAsync()
    {
        if (GrupoSeleccionado is not { } grupo || !string.IsNullOrWhiteSpace(_filters.IdRubro)
            || !string.IsNullOrWhiteSpace(_filters.Texto) || !string.IsNullOrWhiteSpace(_filters.IdFamilia))
            return false;

        _grillaArticulos = null;
        _articulosGrilla.Clear();
        var rubros = GrillaDe(PosGrupos.Clave(grupo.Id), grupo.Rubros);
        var codigosRubro = rubros.Where(x => x is not null).Select(x => x!).ToList();

        var articulos = new List<PuntoVentaArticleDto>();
        PuntoVentaCatalogDto pagina;
        var numero = 1;
        do
        {
            var filtros = BuildCatalogFilters(numero++);
            filtros.IdRubros = codigosRubro;
            filtros.TamanioPagina = 100;
            pagina = await PuntoVentaSvc.SearchArticulosAsync(filtros, _cuentaCliente);
            articulos.AddRange(pagina.Articulos);
        }
        while (pagina.TieneMasResultados && articulos.Count < MaximoArticulosTodosGrupo);

        // Demasiados para ordenarlos de una vez: se listan paginados, como un catálogo común.
        if (pagina.TieneMasResultados)
            return false;

        foreach (var articulo in articulos)
            _articulosGrilla[articulo.IdArticulo.Trim()] = articulo;
        var porRubro = articulos.GroupBy(x => x.IdRubro.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.IdArticulo.Trim()).ToList(), StringComparer.OrdinalIgnoreCase);

        IReadOnlyList<string?>? GrillaDeRubro(string rubro)
        {
            if (_edicion?.Grillas.TryGetValue(rubro, out var editada) == true)
                return editada;
            return _botonera.TryGetValue(rubro, out var guardada)
                ? PosBotonera.Armar(porRubro.GetValueOrDefault(rubro) ?? [], guardada)
                : null;
        }

        var orden = PosGrupos.Todos(codigosRubro, porRubro, GrillaDeRubro);
        await CompletarArticulosAsync(orden);
        _catalog = new PuntoVentaCatalogDto
        {
            Articulos = orden.Where(_articulosGrilla.ContainsKey).Select(x => _articulosGrilla[x]).ToList(),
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

    private async Task<IReadOnlyList<PosGrupo>> ProponerGruposDesdeFamiliasAsync()
    {
        var articulos = await PosConfigSvc.GetArticulosVendiblesAsync();
        return PosGrupos.DesdeFamilias(IdsRubrosBase(), articulos.Select(x => (x.IdRubro, x.IdFamilia, x.Familia)));
    }

    private async Task CerrarGruposAsync(bool guardado)
    {
        _mostrarGrupos = false;
        if (!guardado)
            return;
        await SalirEdicionBotoneraAsync();
        await EntrarEdicionBotoneraAsync();
    }
}
