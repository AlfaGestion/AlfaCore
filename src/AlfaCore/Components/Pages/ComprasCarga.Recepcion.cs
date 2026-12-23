using AlfaCore.Models;
using AlfaCore.Services;
using Microsoft.AspNetCore.Components.Forms;

namespace AlfaCore.Components.Pages;

// «Desde Recepción»: elegir un documento ya leído por la IA o subir archivos nuevos y completar la carga solos (como Personalizar del legacy).
public partial class ComprasCarga
{
    private const int MaximoArchivosLectura=20;
    private bool _mostrarRecepcion,_leyendoArchivos;
    private string _progresoLectura="";
    private int _versionSelectorArchivos;
    private IReadOnlyList<CompraPendienteRecepcion> _pendientes=[];
    private IReadOnlyList<CompraLecturaArchivo> _resultadosLectura=[];
    /// <summary>La zona de archivos sigue en pantalla mientras se leen: quitarla borraría los archivos del navegador.</summary>
    private bool MuestraZonaArchivos=>PuedeRecepcion||_leyendoArchivos;
    /// <summary>Documento leído cuyo tipo no se reconoció: queda esperando que el operador elija factura, nota, proforma, etc.</summary>
    private long? _documentoSinTipo;
    /// <summary>Un tipo por código (el talonario se elige después en la cabecera), solo los de esta unidad.</summary>
    private IEnumerable<CompraCargaTipo> TiposParaElegir=>TiposVisibles.DistinctBy(t=>t.Codigo).OrderBy(t=>t.Codigo=="FCC"?0:1).ThenBy(t=>t.Descripcion);
    private Task ElegirTipoDocumento(string codigo)=>Operar(async ct=>
    {
        if(_documentoSinTipo is not {} id)return;
        await AplicarDocumentoAsync(id,ct,codigo);_mostrarRecepcion=false;
    });
    private void CancelarTipoDocumento(){if(!_busy)_documentoSinTipo=null;}
    private bool PuedeRecepcion=>!EdicionBloqueada&&_contexto is not null&&_borrador.CompraOrigenId is null;

    private Task AbrirRecepcion()=>Operar(async ct=>
    {
        _resultadosLectura=[];_progresoLectura="";
        _pendientes=await Servicio.PendientesRecepcionAsync(_baseCargada,ct);
        _verOmitidas=false;_omisionPendiente=null;await RefrescarImportadasAsync(ct);_mostrarRecepcion=true;
    });
    private void CerrarRecepcion(){if(!_leyendoArchivos)_mostrarRecepcion=false;}

    private Task UsarPendiente(CompraPendienteRecepcion p)=>Operar(async ct=>
    {
        if(!p.TieneLectura){_feedback=AppUiMessage.Warning("Documento sin lectura","Ese documento todavía no fue leído por la IA. Esperá a que termine o procesalo desde Recepción documental.");return;}
        await AplicarDocumentoAsync(p.Id,ct);_mostrarRecepcion=false;
    });

    /// <summary>Desde el diálogo: cada archivo (o grupo por nombre) es un comprobante distinto.</summary>
    private Task ArchivosElegidos(InputFileChangeEventArgs e)=>LeerArchivosAsync(e,false);
    /// <summary>Zona de la pantalla: los archivos son páginas de un solo comprobante y se cargan directo, sin abrir Recepción documental.</summary>
    private Task ComprobanteSoltado(InputFileChangeEventArgs e)=>LeerArchivosAsync(e,true);

    private async Task LeerArchivosAsync(InputFileChangeEventArgs e,bool unSoloComprobante)
    {
        if(_busy||_leyendoArchivos||_disposed||!PuedeRecepcion)return;
        var archivos=e.GetMultipleFiles(MaximoArchivosLectura);
        if(archivos.Count==0)return;
        var subidos=new List<InterfacesCrearAdjuntoRequest>();
        // Se marca antes de Operar: Operar pone _busy y re-renderiza, y si la zona de archivos desapareciera
        // (PuedeRecepcion depende de _busy) el navegador perdería el archivo elegido antes de leerlo.
        _leyendoArchivos=true;
        await Operar(async ct=>
        {
            _resultadosLectura=[];_progresoLectura="Preparando archivos…";
            try
            {
                var maximo=(await Configuracion.GetUploadSettingsAsync(_baseCargada,ct)).TamanoMaximoBytes;
                foreach(var original in archivos)
                {
                    var f=await ReducirFotoAsync(original);
                    if(f.Size>maximo)throw new InvalidOperationException($"El archivo {original.Name} pesa {f.Size/1048576.0:0.#} MB y el máximo permitido es {maximo/1048576} MB.");
                    await using var origen=f.OpenReadStream(maximo,ct);var ms=new MemoryStream();await origen.CopyToAsync(ms,ct);var bytes=ms.ToArray();ms.Position=0;
                    subidos.Add(new(){NombreArchivo=f.Name,MimeType=f.ContentType,TamanoBytes=f.Size,Contenido=ms,
                        ContentHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant()});
                }
                _resultadosLectura=await Servicio.LeerArchivosAsync(subidos,async m=>{_progresoLectura=m;await InvokeAsync(StateHasChanged);},_baseCargada,ct,unSoloComprobante);
                var leidos=_resultadosLectura.Where(r=>r.Leido).ToList();
                if(unSoloComprobante)
                {
                    // Varios PDFs = varias facturas: cada una quedó como su propio documento y se cargan de a una.
                    if(_resultadosLectura.Count>1)
                    {
                        _pendientes=await Servicio.PendientesRecepcionAsync(_baseCargada,ct);await RefrescarImportadasAsync(ct);
                        _mostrarRecepcion=true;
                        _feedback=AppUiMessage.Info("Son varias facturas",$"Se subieron {_resultadosLectura.Count} documentos distintos (un PDF es una factura). Elegí cuál cargar primero.");
                        return;
                    }
                    if(leidos.Count==1)await AplicarDocumentoAsync(leidos[0].Documento,ct);
                    else _feedback=AppUiMessage.Warning("No se pudo leer el comprobante",
                        string.Join(" ",_resultadosLectura.Select(r=>r.Mensaje).Where(m=>m.Length>0).DefaultIfEmpty("La IA no pudo leer el documento."))+" Quedó en Recepción documental para reintentarlo.");
                    return;
                }
                _pendientes=await Servicio.PendientesRecepcionAsync(_baseCargada,ct);
                // Un solo documento leído: se completa la carga sin pasos intermedios. Con varios, queda elegir cuál cargar primero.
                if(leidos.Count==1&&_resultadosLectura.Count==1){await AplicarDocumentoAsync(leidos[0].Documento,ct);_mostrarRecepcion=false;}
            }
            // El selector se recrea recién acá: si se reiniciara antes, el navegador ya no tendría los archivos para leerlos.
            finally{foreach(var s in subidos)await s.Contenido.DisposeAsync();_leyendoArchivos=false;_progresoLectura="";_versionSelectorArchivos++;}
        });
        _leyendoArchivos=false; // por si Operar no llegó a ejecutar la lectura
    }

    /// <summary>
    /// Las fotos del celular pesan varios MB (12 Mpx o más): se reducen en el navegador a JPEG de hasta 2400 px,
    /// legible para la IA y liviano para subir. PDFs e imágenes chicas pasan sin tocar.
    /// </summary>
    private static async Task<IBrowserFile> ReducirFotoAsync(IBrowserFile f)
    {
        if(!f.ContentType.StartsWith("image/",StringComparison.OrdinalIgnoreCase)||f.Size<=1_500_000)return f;
        try
        {
            var reducida=await f.RequestImageFileAsync("image/jpeg",2400,2400);
            return reducida.Size>0&&reducida.Size<f.Size?new ArchivoRenombrado(reducida,Path.ChangeExtension(f.Name,".jpg")):f;
        }
        catch(Exception ex) when(ex is not OperationCanceledException){return f;} // formato que el navegador no decodifica (p. ej. HEIC): se sube el original
    }
    /// <summary>La imagen reducida es JPEG: el nombre lleva esa extensión para que el adjunto y la lectura la traten bien.</summary>
    private sealed class ArchivoRenombrado(IBrowserFile f,string nombre):IBrowserFile
    {
        public string Name=>nombre;
        public DateTimeOffset LastModified=>f.LastModified;
        public long Size=>f.Size;
        public string ContentType=>"image/jpeg";
        public Stream OpenReadStream(long maxAllowedSize=512000,CancellationToken cancellationToken=default)=>f.OpenReadStream(maxAllowedSize,cancellationToken);
    }

    /// <summary>Reemplaza lo que hay en pantalla por el documento leído: proveedor, cabecera, importes y lectura original para cotejar.</summary>
    private async Task AplicarDocumentoAsync(long id,CancellationToken ct,string? tipoElegido=null)
    {
        var ctx=_contexto??throw new InvalidOperationException("La pantalla todavía no está lista.");
        var origen=await Servicio.OrigenAsync(id,_baseCargada,ct,tipoElegido);
        // La lectura no dice qué comprobante es: se pregunta antes de reemplazar lo que hay en pantalla.
        if(origen.Borrador.Tipo.Length==0){_documentoSinTipo=id;return;}
        _origen=null;_vista=null;_proveedor=null;_filas.Clear();_registrada=null;_confirmarRegistro=false;_operacion=Guid.NewGuid();_borradorId=Guid.NewGuid();_borradorVersion=0;
        _impuestoInterno="0";_descuento="0";_descuentoPct="";_notaAplicar="0";_facturaNota=null;_buscarFacturaNota="";_identidades.Clear();_percIva=_percIibb=_percGan="0";_totalDocumento="";_totalManual=false;_buscarProveedor="";
        _borrador=new(){Unidad=ctx.Unidad,Motivo=ctx.Motivo};
        await AplicarOrigenAsync(origen,ct);
        if(_filas.Count==0)Agregar();
        PrepararTipoYDeposito(true);
        _feedback=AppUiMessage.Info("Datos completados desde el documento","Revisá proveedor, comprobante, importes y artículos contra el original antes de registrar.");
    }
}
