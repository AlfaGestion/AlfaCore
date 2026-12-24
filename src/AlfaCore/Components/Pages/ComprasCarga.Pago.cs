using AlfaCore.Models;
using AlfaCore.Services;

namespace AlfaCore.Components.Pages;

// Pago de contado: al registrar una factura de un proveedor con condición contado se ofrece pagarla en el momento,
// con una Orden de Pago (efectivo o banco) que la cancela. La factura ya está registrada: si no se paga, queda pendiente en Orden de Pago.
public partial class ComprasCarga
{
    private bool _pagoAbierto,_pagoBusy;
    private string? _pagoError;
    private OrdenPagoSolicitud? _pagoSolicitud;
    private OrdenPagoResultado? _pagoResultado;
    private decimal _pagoTotal,_pagoRetencion,_pagoImporteFactura;
    private string _pagoEtiqueta="",_pagoComprobante="",_avisoPago="";
    private IReadOnlyList<CargaComprobantesOpcionFiltro> _pagoMedios=[];

    private bool OfrecePagoContado=>_registrada is not null&&!EsComercial&&_borrador.Tipo is "FCC" or "NDC"&&_proveedor is {DiasPago:<=0};
    private bool PagoPendiente=>_pagoSolicitud is not null&&_pagoResultado is null;

    private static bool MismoNumero(string? a,string? b)
        =>string.Equals((a??"").Trim(),(b??"").Trim(),StringComparison.OrdinalIgnoreCase)||(long.TryParse(a,out var x)&&long.TryParse(b,out var y)&&x==y);

    /// <summary>Busca la factura recién registrada entre los pendientes del proveedor, calcula la retención y deja listo el diálogo de pago.</summary>
    private async Task PrepararPagoAsync(CancellationToken ct)
    {
        _pagoSolicitud=null;_pagoResultado=null;_pagoError=null;_avisoPago="";
        var prep=await Pagos.PrepararAsync(_borrador.Proveedor,false,ct);
        var doc=prep.Comprobantes.FirstOrDefault(c=>c.Seleccionable&&MismoNumero(c.Sucursal,_borrador.Sucursal)&&MismoNumero(c.Numero,_borrador.Numero)&&MismoNumero(c.Letra,_borrador.Letra));
        var medios=prep.Medios.Where(m=>m.Tipo is "EF" or "DB").Select(m=>new CargaComprobantesOpcionFiltro{Codigo=m.Cuenta,Descripcion=m.Descripcion}).ToList();
        if(doc is null||medios.Count==0)
        {
            _avisoPago=doc is null?"No pude encontrar la factura entre los pendientes de pago; pagala desde Orden de pago."
                :"No hay medios de pago (efectivo o banco) configurados; pagala desde Orden de pago.";
            return;
        }
        var solicitud=new OrdenPagoSolicitud{Operacion=Guid.NewGuid(),Proveedor=_borrador.Proveedor,Fecha=DateTime.Today,
            Detalle=$"Pago de contado {_borrador.Tipo} {doc.Comprobante}",Comprobantes=[new OrdenPagoImporte(doc.Clave,doc.Saldo)]};
        var retencion=await Pagos.CalcularRetencionAsync(solicitud,ct);
        solicitud.Retencion=retencion.Aplica?retencion.Importe:0m;
        _pagoSolicitud=solicitud;_pagoImporteFactura=doc.Saldo;_pagoRetencion=solicitud.Retencion;_pagoTotal=doc.Saldo-solicitud.Retencion;_pagoMedios=medios;
        _pagoComprobante=$"{_borrador.Tipo} {doc.Comprobante}";
        _pagoEtiqueta=$"{_borrador.Tipo} {doc.Comprobante} · {_proveedor?.Nombre}"+(_pagoRetencion>0?$" · retención de Ganancias {Dinero(_pagoRetencion)}":"");
        _pagoAbierto=true;
    }

    private async Task AbrirPagoAsync()
    {
        if(_pagoSolicitud is not null&&_pagoResultado is null){_pagoError=null;_pagoAbierto=true;Header();}
        else await Operar(PrepararPagoAsync);
    }

    private async Task ConfirmarPagoAsync(List<CargaComprobantesPago> pagos)
    {
        if(_pagoSolicitud is not {} solicitud||_pagoBusy)return;
        _pagoBusy=true;_pagoError=null;
        try
        {
            solicitud.Medios=pagos.Select(p=>new OrdenPagoMedioLinea{Cuenta=p.CodigoMedioPago,Importe=p.Importe}).ToList();
            // Pago total, parcial (paga menos que el saldo) o con anticipo (paga más: lo que sobra queda a favor del proveedor).
            var cobrado=pagos.Sum(p=>p.Importe);
            solicitud.ConfirmaAnticipo=cobrado>_pagoTotal;
            var parcial=cobrado<_pagoTotal;
            solicitud.Comprobantes=[new OrdenPagoImporte(solicitud.Comprobantes[0].Clave,_pagoImporteFactura)];solicitud.Retencion=_pagoRetencion;
            if(parcial)await AjustarPagoParcialAsync(solicitud,cobrado,_vida.Token);
            _pagoResultado=await Pagos.GrabarAsync(solicitud,_vida.Token);
            _pagoAbierto=false;
            _feedback=AppUiMessage.Success("Pago registrado",$"{_pagoResultado.Tc} {_pagoResultado.Comprobante} · {Dinero(_pagoResultado.Importe)}. "+(_pagoResultado.Anticipo>0?$"Quedó un anticipo de {Dinero(_pagoResultado.Anticipo)} a favor del proveedor.":parcial?"Pago parcial: la factura queda con saldo pendiente.":"La factura quedó cancelada."));
        }
        catch(Exception ex) when(ex is not OperationCanceledException)
        {
            _pagoError=ex is InvalidOperationException||ex is AppUserFacingException?ex.Message:"No se pudo registrar el pago. La factura ya está registrada: podés reintentar o pagarla desde Orden de pago.";
        }
        finally{_pagoBusy=false;if(!_disposed){Header();await InvokeAsync(StateHasChanged);}}
    }

    /// <summary>Pago parcial: baja el importe a pagar de la factura a lo que cubren los medios más la retención que corresponde a ese importe.</summary>
    private async Task AjustarPagoParcialAsync(OrdenPagoSolicitud solicitud,decimal medios,CancellationToken ct)
    {
        var original=solicitud.Comprobantes[0];
        var retencion=_pagoRetencion;
        for(var i=0;i<4;i++)
        {
            solicitud.Comprobantes=[new OrdenPagoImporte(original.Clave,Math.Min(original.Importe,medios+retencion))];
            var calc=await Pagos.CalcularRetencionAsync(solicitud,ct);
            var nueva=calc.Aplica?calc.Importe:0m;
            if(nueva==retencion)break;
            retencion=nueva;
        }
        solicitud.Retencion=retencion;
    }

    private void PagarDespues(){_pagoAbierto=false;_feedback=AppUiMessage.Info("Pago pendiente","La factura quedó registrada sin pagar. Podés pagarla con «Pagar ahora» o desde Orden de pago.");Header();}
}
