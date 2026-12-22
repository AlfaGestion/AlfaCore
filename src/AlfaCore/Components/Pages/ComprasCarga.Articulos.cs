using System.Globalization;
using AlfaCore.Models;
using AlfaCore.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace AlfaCore.Components.Pages;

public partial class ComprasCarga
{
    private readonly string _editorId="compra-editor-"+Guid.NewGuid().ToString("N");
    private IJSObjectReference? _teclado;
    private DotNetObjectReference<ComprasCarga>? _referenciaJs;
    // Ventana de consulta (F4) de artículos y de proveedores, como la de Alfa Gestión (2026-12-18).
    private bool _tecladoIniciando,_mostrarArticulos,_mostrarProveedores;
    private string _nuevoCodigo="",_nuevaCantidad="1",_nuevoCosto="",_textoArticulos="",_textoProveedores="";
    private CompraArticulo? _nuevoArticulo;private decimal? _cantidadModal;
    private bool NuevaLineaBloqueada=>EdicionBloqueada||_proveedor is null||!PuedeVista||_borrador.CompraOrigenId is not null||_filas.Count>=(_contexto?.MaximoRenglones??CompraCargaContexto.MaximoRenglonesPorDefecto);
    private IEnumerable<FilaCompra> FilasArticulos=>_filas.Where(f=>f.Articulo.Length>0);
    private IEnumerable<FilaCompra> FilasConceptos=>_filas.Where(f=>f.Articulo.Length==0);
    private static decimal? NumeroGrilla(string? texto)
    {
        var valor=(texto??"").Trim().Replace(',','.');
        return decimal.TryParse(valor,NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n)?n:null;
    }
    // Sin ceros de relleno: "3.000" se leía como tres mil en la grilla.
    private static string NumeroCompacto(decimal n)=>n.ToString("0.####",CultureInfo.InvariantCulture);
    private static string CantidadTexto(FilaCompra f)=>f.CantidadTexto??NumeroCompacto(f.Cantidad);
    private static string CostoTexto(FilaCompra f)=>f.CostoTexto??NumeroCompacto(f.CostoUnitario??(f.Cantidad!=0&&NumeroGrilla(f.Neto) is {} neto?decimal.Round(neto/f.Cantidad,4):0));

    /// <summary>
    /// Cambia las unidades por bulto de un renglón conservando su neto: la cantidad (en unidades del artículo) se escala con el bulto
    /// y el costo unitario en sentido inverso. Lo confirmado se recuerda para el proveedor al registrar.
    /// </summary>
    private void CambiarBulto(FilaCompra f,string? texto)
    {
        var nuevo=NumeroGrilla(texto);
        if(nuevo is not (>0 and <=10000)){_feedback=AppUiMessage.Warning("Unidades por bulto","Ingresá un número mayor que cero (1 si el artículo no viene en bultos).");StateHasChanged();return;}
        var anterior=f.UnidadesPorBulto>0?f.UnidadesPorBulto:1;
        if(nuevo.Value==anterior)return;
        Cambiar(()=>
        {
            if(NumeroGrilla(CantidadTexto(f)) is {} cantidad)f.CantidadTexto=NumeroCompacto(decimal.Round(cantidad/anterior*nuevo.Value,4));
            if(NumeroGrilla(CostoTexto(f)) is {} costo)f.CostoTexto=NumeroCompacto(decimal.Round(costo*anterior/nuevo.Value,4));
            f.UnidadesPorBulto=nuevo.Value;
        });
        _=RecordarBultoAsync(f.Articulo,nuevo.Value);
    }
    /// <summary>Mejor esfuerzo: si no se puede recordar, la carga sigue igual (al registrar se vuelve a intentar).</summary>
    private async Task RecordarBultoAsync(string articulo,decimal uds)
    {
        if(articulo.Length==0||_proveedor is null)return;
        try{await Servicio.RecordarBultoAsync(_proveedor.Codigo,articulo,uds,_baseCargada,_vida.Token);}
        catch(Exception ex) when(ex is not OutOfMemoryException){}
    }
    private decimal NetoFila(FilaCompra f)
    {
        if(f.Articulo.Length==0){var neto=NumeroGrilla(f.Neto)??0;return neto is >=0 and <=100000000000m?neto:0;}
        var cantidad=NumeroGrilla(CantidadTexto(f))??0;var costo=NumeroGrilla(CostoTexto(f))??0;
        return cantidad is >=-9999999 and <=9999999&&costo is >=0 and <=999999999?cantidad*costo:0;
    }
    private decimal IvaFila(FilaCompra f)=>NumeroGrilla(f.Iva)??((_borrador.Letra=="A"||EsComercial&&_proveedor?.CondicionIva!="5")&&f.Tratamiento=="Gravado"?CompraCargaPlanificador.Moneda(CompraCargaPlanificador.Moneda(NetoFila(f))*(NumeroGrilla(f.Tasa)??0)/100):0);
    // Mismo prorrateo que el planificador: el descuento general reduce neto e IVA por alícuota.
    private IReadOnlyList<CompraCargaBaseIva> DescuentoEstimado=>EsComercial||NumeroGrilla(_descuento) is not (>0 and var d)?[]
        :CompraCargaPlanificador.ProrratearDescuento(_filas.Select(f=>new CompraCargaBaseIva(f.Tratamiento,NumeroGrilla(f.Tasa)??0,CompraCargaPlanificador.Moneda(NetoFila(f)),IvaFila(f))),d,_borrador.Letra=="A");
    // Resumen del pie: se calcula al instante con lo que hay en pantalla; el servidor revalida al revisar el asiento.
    private decimal NetoRenglones=>_filas.Sum(f=>CompraCargaPlanificador.Moneda(NetoFila(f)));
    private decimal IvaEstimado=>_filas.Sum(IvaFila)+DescuentoEstimado.Sum(b=>b.Iva);
    private decimal PercepcionesEstimadas=>(NumeroGrilla(_percIva)??0)+(NumeroGrilla(_percIibb)??0)+(NumeroGrilla(_percGan)??0);
    private decimal? DiferenciaDocumento=>_totalManual&&NumeroGrilla(_totalDocumento) is {} doc&&CompraCargaPlanificador.Moneda(TotalEstimado)-doc is var dif&&dif!=0?dif:null;
    private static List<string> Observaciones(CompraCargaVista v)=>v.Avisos.Where(a=>!a.StartsWith("Vista previa",StringComparison.Ordinal)).ToList();
    private decimal TotalEstimado=>_filas.Sum(f=>CompraCargaPlanificador.Moneda(NetoFila(f))+IvaFila(f))+DescuentoEstimado.Sum(b=>b.Neto+b.Iva)+(NumeroGrilla(_percIva)??0)+(NumeroGrilla(_percIibb)??0)+(NumeroGrilla(_percGan)??0)+(NumeroGrilla(_impuestoInterno)??0);
    private async Task IniciarTeclado()
    {
        if(_tecladoIniciando||_disposed)return;_tecladoIniciando=true;
        try{_teclado=await Js.InvokeAsync<IJSObjectReference>("import","./js/carga-compras.js?v=20261218b");_referenciaJs=DotNetObjectReference.Create(this);await _teclado.InvokeVoidAsync("init",_editorId,_referenciaJs);}
        catch(JSDisconnectedException){}catch(InvalidOperationException){}
    }
    private async Task FocoArticulo(string campo){try{await Js.InvokeVoidAsync("cargaDirecta.focus",_editorId+campo);}catch(JSDisconnectedException){}catch(InvalidOperationException){}}
    // F4 en Proveedor abre la consulta de proveedores; en el resto, la de artículos (en Alfa era F5 según el campo).
    // F2 graba como en Alfa: lo mismo que el botón "Registrar compra" (abre su confirmación), si está habilitado.
    [JSInvokable] public Task GrabarDesdeTeclado()=>InvokeAsync(async()=>
    {
        if(_mostrarArticulos||_mostrarProveedores||!PuedeRegistrar)return;
        await IniciarRegistro();
        StateHasChanged();
    });
    [JSInvokable] public Task BuscarArticuloDesdeTeclado()=>InvokeAsync(AbrirArticulos);
    [JSInvokable] public Task BuscarProveedorDesdeTeclado()=>InvokeAsync(AbrirProveedores);
    // Tab hace lo mismo que Enter si hay un código escrito sin resolver; vacío o ya resuelto, Tab navega normal.
    private Task CodigoArticuloKeyDown(KeyboardEventArgs e)=>
        e.Key=="Enter"||e.Key=="Tab"&&!e.ShiftKey&&_nuevoArticulo is null&&_nuevoCodigo.Trim().Length>0?ResolverCodigoArticulo():Task.CompletedTask;
    private Task CantidadArticuloKeyDown(KeyboardEventArgs e)=>e.Key=="Enter"?FocoArticulo("-costo"):Task.CompletedTask;
    // Tab (hacia adelante) agrega la línea como Enter: moverse como en Windows, pedido de Alberto (2026-12-18).
    private Task CostoArticuloKeyDown(KeyboardEventArgs e)=>e.Key=="Enter"||e.Key=="Tab"&&!e.ShiftKey?AgregarArticulo():Task.CompletedTask;
    private Task ResolverCodigoArticulo()=>Operar(async ct=>
    {
        if(_proveedor is null||_borrador.CompraOrigenId is not null)return;
        // Como en ventas: "cantidad*código" (también con lector de código de barras) lo agrega directo.
        var (cantidad,codigo)=SepararCantidad(_nuevoCodigo);
        if(codigo.Length==0)return;
        var exacto=await Servicio.ResolverCodigoArticuloAsync(codigo,_borrador.Unidad,_borrador.Deposito,_proveedor.Codigo,_baseCargada,ct);
        if(exacto is not null)
        {
            await ElegirArticulo(exacto);
            if(cantidad is {} c&&_nuevoArticulo is not null){_nuevaCantidad=NumeroTexto(c);await FocoArticulo("-costo");}
            return;
        }
        // Como Alfa: lo escrito que no es un código pasa a la ventana de consulta como primer filtro.
        _cantidadModal=cantidad;_textoArticulos=codigo;_mostrarArticulos=true;
    });
    // "3*7791234567890" o "1,5*826": lo anterior al asterisco es la cantidad.
    private static (decimal? Cantidad,string Codigo) SepararCantidad(string? entrada)
    {
        var raw=(entrada??"").Trim();var i=raw.IndexOf('*');
        return i>0&&i<raw.Length-1&&NumeroGrilla(raw[..i]) is {} c&&c!=0?(c,raw[(i+1)..].Trim()):(null,raw);
    }
    private Task AbrirArticulos()=>Operar(async ct=>
    {
        if(_proveedor is null){_feedback=AppUiMessage.Info("Elegí el proveedor","Buscá y seleccioná el proveedor antes de cargar artículos.");return;}
        if(_borrador.CompraOrigenId is not null||_mostrarArticulos||_mostrarProveedores)return;
        _textoArticulos=_nuevoArticulo is null?SepararCantidad(_nuevoCodigo).Codigo:"";_cantidadModal=null;_mostrarArticulos=true;
        await Task.CompletedTask;
    });
    // Se resuelve igual que un código exacto (costo del proveedor, IVA, cuenta, artículos especiales). Sin Operar: dentro de
    // Operar la pantalla queda ocupada (EdicionBloqueada) y el renglón de la IA no se podría asignar.
    private async Task ElegirArticuloDeConsulta(VentanaConsultaFila fila)
    {
        _mostrarArticulos=false;
        if(_proveedor is null)return;
        try
        {
            var a=await Servicio.ResolverCodigoArticuloAsync(fila.Clave,_borrador.Unidad,_borrador.Deposito,_proveedor.Codigo,_baseCargada,_vida.Token);
            if(a is null){_renglonBuscando=null;_feedback=AppUiMessage.Warning("Artículo no disponible",$"El artículo {fila.Clave} no se puede usar en compras (suspendido o inexistente).");await FocoArticulo("-codigo");return;}
            await ElegirArticulo(a);
        }
        catch(OperationCanceledException) when(_vida.IsCancellationRequested){}
        catch(Exception ex){_renglonBuscando=null;_feedback=UiOps.BuildMessage(ex,"Carga de comprobantes de compras");}
        finally{if(!_disposed)StateHasChanged();}
    }
    private async Task ElegirArticulo(CompraArticulo a)
    {
        if(_renglonBuscando is {} renglon)
        {
            // Búsqueda abierta desde un renglón leído por la IA sin artículo: el elegido se asigna a ese renglón, no a una línea nueva.
            _renglonBuscando=null;_mostrarArticulos=false;
            await Operar(ct=>AsignarYIncorporarAsync(renglon,a.Codigo,ct));return;
        }
        if(a.Especial||a.Unidad.Length==0){_feedback=AppUiMessage.Warning("Artículo con tratamiento especial","Requiere series, lotes, equivalencias u otros impuestos. Revisalo en su circuito específico.");return;}
        _nuevoArticulo=a;_nuevoCodigo=a.Codigo;_nuevaCantidad=_cantidadModal is {} cm?NumeroTexto(cm):"1";_cantidadModal=null;_nuevoCosto=NumeroTexto(a.Costo);_mostrarArticulos=false;_feedback=null;
        await FocoArticulo("-cantidad");
    }
    private Task AgregarArticulo()
    {
        if(NuevaLineaBloqueada||_nuevoArticulo is not {} a)return Task.CompletedTask;
        var cantidad=NumeroGrilla(_nuevaCantidad);var costo=NumeroGrilla(_nuevoCosto);
        // Cantidad negativa: devolución o descuento dentro de una factura o nota de crédito. OC y remitos solo admiten positivas.
        if(cantidad is null||cantidad==0||cantidad<0&&EsComercial||costo is not >0||Math.Abs(cantidad.Value)>9999999||costo>999999999||decimal.Round(cantidad.Value,4)!=cantidad||decimal.Round(costo.Value,4)!=costo)
        {_feedback=AppUiMessage.Warning("Revisar cantidad y costo",EsComercial?"Ingresá valores positivos con hasta cuatro decimales."
            :"Ingresá una cantidad distinta de cero (negativa para devoluciones o descuentos) y un costo positivo, con hasta cuatro decimales.");return Task.CompletedTask;}
        Cambiar(()=>{
            _filas.RemoveAll(f=>f.Articulo.Length==0&&f.Descripcion.Length==0&&f.Neto.Length==0&&f.Cuenta.Length==0);
            _filas.Add(new(){Articulo=a.Codigo,ArticuloHuella=a.Huella,UnidadArticulo=a.Unidad,Cantidad=cantidad.Value,CostoUnitario=costo.Value,
                CantidadTexto=NumeroTexto(cantidad.Value),CostoTexto=NumeroTexto(costo.Value),Descripcion=a.Descripcion,Cuenta=a.Cuenta,
                Neto=NumeroTexto(CompraCargaPlanificador.Moneda(cantidad.Value*costo.Value)),Tratamiento=a.Exento?"Exento":"Gravado",
                Tasa=NumeroTexto(a.Exento||_borrador.Letra=="C"?0:a.Tasa),CodigoProveedor=a.CodigoProveedor});
            _nuevoArticulo=null;_nuevoCodigo="";_nuevaCantidad="1";_nuevoCosto="";
        });return FocoArticulo("-codigo");
    }
    private Task AbrirProveedores()
    {
        if(EdicionBloqueada||_mostrarArticulos||_mostrarProveedores)return Task.CompletedTask;
        // Lo escrito en Proveedor (sin elegir todavía) es el primer filtro, como la clave en Alfa.
        _textoProveedores=_proveedor is null?(_buscarProveedor??"").Trim():"";_mostrarProveedores=true;
        // Llega también desde el atajo de teclado (JS), fuera de un evento de Blazor: hay que pedir el redibujo.
        StateHasChanged();
        return Task.CompletedTask;
    }
    private void CerrarArticulos(){_renglonBuscando=null;_mostrarArticulos=false;}
    // Sin Operar: dentro de Operar la pantalla queda ocupada (EdicionBloqueada) y Cambiar descartaba el proveedor elegido.
    private async Task ElegirProveedorDeConsulta(VentanaConsultaFila fila)
    {
        _mostrarProveedores=false;
        try
        {
            var p=await Servicio.ProveedorAsync(fila.Clave,_baseCargada,_vida.Token);
            await ProveedorChanged(p);
        }
        catch(OperationCanceledException) when(_vida.IsCancellationRequested){}
        catch(Exception ex){_feedback=UiOps.BuildMessage(ex,"Carga de comprobantes de compras");}
        finally{if(!_disposed)StateHasChanged();}
    }
    private async Task CerrarTeclado()
    {
        try{if(_teclado is not null){await _teclado.InvokeVoidAsync("dispose",_editorId);await _teclado.DisposeAsync();}}
        catch(JSDisconnectedException){}catch(InvalidOperationException){}
        finally{_referenciaJs?.Dispose();}
    }
}
