using AlfaCore.Components.Shared.AlfaDesign;
using AlfaCore.Models;

namespace AlfaCore.Components.Pages;

/// <summary>"Configurar controles": por cliente y por base, qué se controla y qué no (2026-12-11).</summary>
public partial class AdminMonitorClientes
{
    private const int ClientesPorPaginaCfg = 25;

    private bool _mostrarCfg, _cargandoCfg;
    private string? _errorCfg;
    private string _buscarCfg = string.Empty;
    private string _abonoCfg = "con";        // con (por defecto) | todos | sin
    private string _controlCfg = string.Empty; // "" = todas | controladas | apagadas
    private int _paginaCfg = 1;
    private IReadOnlyList<MonitorBaseConfigDto> _basesCfg = [];
    private readonly HashSet<int> _expandidasCfg = [];

    private static readonly IReadOnlyList<AlfaSelectOption> AbonoCfgOptions =
    [
        new("con", "Con abono"),
        new("todos", "Todos"),
        new("sin", "Sin abono")
    ];

    private static readonly IReadOnlyList<AlfaSelectOption> ControlCfgOptions =
    [
        new(string.Empty, "Todas las bases"),
        new("controladas", "Solo controladas"),
        new("apagadas", "Solo sin controlar")
    ];

    private IEnumerable<MonitorBaseConfigDto> BasesCfgFiltradas
    {
        get
        {
            IEnumerable<MonitorBaseConfigDto> q = _basesCfg;
            q = _abonoCfg switch
            {
                "con" => q.Where(b => b.TieneAbono),
                "sin" => q.Where(b => !b.TieneAbono),
                _ => q
            };
            q = _controlCfg switch
            {
                "controladas" => q.Where(b => b.Controlada),
                "apagadas" => q.Where(b => !b.Controlada),
                _ => q
            };
            if (!string.IsNullOrWhiteSpace(_buscarCfg))
            {
                var t = _buscarCfg.Trim();
                q = q.Where(b => Contiene(b.RazonSocial, t) || Contiene(b.ClienteCodigo, t) || Contiene(b.DbNombre, t)
                    || Contiene(b.DbServidor, t) || Contiene(b.HostCliente, t));
            }
            return q;
        }
    }

    /// <summary>Los clientes (con sus bases) que pasan los filtros, en el orden del servicio (razón social).</summary>
    private List<IGrouping<string, MonitorBaseConfigDto>> ClientesCfg
        => BasesCfgFiltradas.GroupBy(b => b.ClienteCodigo, StringComparer.OrdinalIgnoreCase).ToList();

    private IReadOnlyList<MonitorTipoControlDto> TiposCfg => (_tablero?.Tipos ?? []).Where(t => t.Activo).ToList();

    private async Task AbrirCfgAsync()
    {
        if (AppUserSession.CurrentUser?.SuperAdmin != true) return;
        _mostrarCfg = true;
        await CargarCfgAsync();
    }

    private async Task CargarCfgAsync()
    {
        if (_cargandoCfg || AppUserSession.CurrentUser?.SuperAdmin != true) return;
        _cargandoCfg = true;
        _errorCfg = null;
        await InvokeAsync(StateHasChanged);
        try { _basesCfg = await MonitorSvc.GetBasesConfigAsync(); }
        catch (Exception ex) { _errorCfg = Texto(ex); }
        finally { _cargandoCfg = false; await InvokeAsync(StateHasChanged); }
    }

    private void CerrarCfg() => _mostrarCfg = false;

    private void CambiarFiltroCfg(Action cambio)
    {
        cambio();
        _paginaCfg = 1;
    }

    private void AlternarExpandidaCfg(int idOrigen)
    {
        if (!_expandidasCfg.Remove(idOrigen))
            _expandidasCfg.Add(idOrigen);
    }

    /// <summary>Guarda en el momento (cada tilde es un cambio) y refresca el tablero para que se vea el efecto.</summary>
    private async Task GuardarControlCfgAsync(MonitorBaseConfigDto b, string? tipoCodigo, bool controlar)
    {
        if (_guardando) return;
        _guardando = true;
        try
        {
            await MonitorSvc.GuardarControlBaseAsync(b.IdOrigen, tipoCodigo, controlar, UsuarioActual);
            if (string.IsNullOrEmpty(tipoCodigo))
                b.Controlada = controlar;
            else if (controlar)
                b.ControlesApagados.Remove(tipoCodigo);
            else
                b.ControlesApagados.Add(tipoCodigo);
            _errorCfg = null;
        }
        catch (Exception ex)
        {
            _errorCfg = Texto(ex);
        }
        finally
        {
            _guardando = false;
        }

        await CargarAsync();
        await InvokeAsync(StateHasChanged);
    }

    private static string TextoAbono(MonitorBaseConfigDto b) => b.EstadoAbono.Length == 0 ? "Sin abono" : b.EstadoAbono;

    private static AlfaTagTone ToneAbono(MonitorBaseConfigDto b) => b.TieneAbono ? AlfaTagTone.Success : AlfaTagTone.Neutral;
}
