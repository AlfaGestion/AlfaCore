using AlfaCore.Models;
using Microsoft.AspNetCore.Components;

namespace AlfaCore.Services;

/// <summary>
/// Listas de pestañas del topbar AlfaDesign para módulos migrados donde todas las páginas del
/// módulo comparten el mismo conjunto de pestañas (Compras, Ventas, Contabilidad, Caja y Bancos).
/// Evita repetir la misma lista de PageHeaderTopNavItem en cada página del módulo.
/// </summary>
public static class ModuleTopNavPresets
{
    public static IReadOnlyList<PageHeaderTopNavItem> BuildCompras(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("inicio", "Inicio", "/compras"),
            ("reportes", "Reportes", "/compras/reportes"),
            ("proveedores", "Proveedores", "/compras/proveedores"),
            ("comprobantes", "Comprobantes", "/compras/comprobantes"),
            ("carga-compras", "Carga de comprobantes", "/compras/carga"),
            ("rubros", "Rubros", "/compras/rubros"),
            ("familias", "Familias", "/compras/familias"),
            ("articulos", "Artículos", "/compras/articulos"),
            ("actividad", "Actividad", "/compras/actividad"),
            ("informesia", "InformesIA", "/compras/informesia")
        ]);

    /// <summary>
    /// Barra única de la operación de Compras (carga, ver comprobantes, pagos y retenciones, orden de pago y ver
    /// órdenes de pago). Con ?directo=1 (instalación solo de carga) queda solo la carga y conserva el parámetro.
    /// </summary>
    public static IReadOnlyList<PageHeaderTopNavItem> BuildComprasOperacion(IRouteContextService routeContext, NavigationManager nav, string activeKey)
    {
        var directo = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(nav.Uri).Query)
            .TryGetValue("directo", out var d) && d == "1";
        (string Key, string Label, string Route)[] items = directo
            ?
            [
                ("carga", "Carga de comprobantes", "/compras/carga"),
                ("visor", "Ver comprobantes", "/compras/carga/visor"),
                ("pagos", "Pagos y retenciones", "/compras/carga/pagos")
            ]
            :
            [
                ("inicio", "Inicio de Compras", "/compras"),
                ("carga", "Carga de comprobantes", "/compras/carga"),
                ("visor", "Ver comprobantes", "/compras/carga/visor"),
                ("pagos", "Pagos y retenciones", "/compras/carga/pagos"),
                ("orden", "Orden de pago", "/compras/pagos/orden-de-pago"),
                ("ordenes", "Ver órdenes de pago", "/compras/pagos/ordenes")
            ];
        return items.Select(item =>
        {
            var url = routeContext.BuildRoute(item.Route) + (directo ? "?directo=1" : "");
            return new PageHeaderTopNavItem
            {
                Key = item.Key,
                Label = item.Label,
                Url = url,
                Active = string.Equals(item.Key, activeKey, StringComparison.OrdinalIgnoreCase),
                OnClick = () => { nav.NavigateTo(url); return Task.CompletedTask; }
            };
        }).ToList();
    }

    public static IReadOnlyList<PageHeaderTopNavItem> BuildVentas(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            // /ventas conserva el acceso histórico al POS; el inicio gerencial tiene ruta propia.
            ("inicio", "Inicio", "/ventas-dashboard"),
            ("reportes", "Reporte de Ventas", "/ventas/reportes"),
            ("clientes", "Clientes", "/ventas/clientes"),
            ("comprobantes", "Comprobantes", "/ventas/comprobantes"),
            ("rubros", "Rubros", "/ventas/rubros"),
            ("familias", "Familias", "/ventas/familias"),
            ("articulos", "Artículos", "/ventas/articulos"),
            ("rentabilidad", "Rentabilidad", "/ventas/rentabilidad"),
            ("proveedores", "Proveedores", "/ventas/proveedores"),
            ("marcas", "Marcas", "/ventas/marcas"),
            ("comparativo", "Comparativo", "/ventas/comparativo"),
            ("vendedores", "Vendedores", "/ventas/vendedores"),
            ("unidades-negocio", "U. de negocio", "/ventas/unidades-negocio"),
            ("configuracion", "Configuración", "/ventas/configuracion")
        ]);

    public static IReadOnlyList<PageHeaderTopNavItem> BuildPuntoVenta(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("punto-venta", "Punto de Venta", "/ventas/punto-venta"),
            ("puntos-venta", "Agregar o editar puntos", "/ventas/puntos-venta"),
            ("informe-punto-venta", "Informe punto de venta", "/ventas/punto-venta/informe")
        ]);

    public static IReadOnlyList<PageHeaderTopNavItem> BuildContabilidad(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("resumen", "Resumen", "/contabilidad"),
            ("posicion-iva", "Posición de IVA", "/contabilidad/posicion-iva"),
            ("asientos", "Asientos", "/contabilidad/asientos"),
            ("diario", "Libro diario", "/contabilidad/diario"),
            ("subdiarios", "Subdiarios", "/contabilidad/subdiarios"),
            ("mayor", "Mayor", "/contabilidad/mayor"),
            ("sumas-saldos", "Sumas y saldos", "/contabilidad/sumas-y-saldos"),
            ("balance-general", "Balance general", "/contabilidad/balance-general"),
            ("plan", "Plan de cuentas", "/contabilidad/plan-de-cuentas"),
            ("retenciones", "Retenciones", "/contabilidad/retenciones"),
            ("paquete-estudio", "Paquete estudio", "/contabilidad/paquete-estudio"),
            ("estudio-contable", "Estudio contable", "/contabilidad/estudio-contable"),
            ("fechas-cierre", "Fechas de cierre", "/contabilidad/fechas-de-cierre"),
            ("control-arca", "Control ARCA", "/contabilidad/control-arca"),
            ("configuracion", "Configuración", "/contabilidad/configuracion")
        ]);

    public static IReadOnlyList<PageHeaderTopNavItem> BuildCajaBancos(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("resumen", "Resumen", "/caja-bancos"),
            ("movimientos", "Movimientos", "/caja-bancos/movimientos"),
            ("cierre", "Cierre de caja", "/caja-bancos/cierre")
        ]);

    public static IReadOnlyList<PageHeaderTopNavItem> BuildStock(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("resumen", "Resumen", "/stock"),
            ("movimientos", "Movimientos", "/stock/movimientos"),
            ("reportes", "Reportes", "/stock/reportes")
        ]);

    /// <summary>Barra del módulo Producción: el circuito del día (pedidos → producción → comandas → entrega) y sus pantallas de apoyo.</summary>
    public static IReadOnlyList<PageHeaderTopNavItem> BuildProduccion(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("pedidos", "Pedidos y producción", "/produccion/pedidos"),
            ("plan", "Plan de producción", "/produccion/plan"),
            ("ordenes", "Órdenes de producción", "/produccion/ordenes"),
            ("comandas", "Comandas por sector", "/produccion/comandas"),
            ("preparacion", "Preparación de pedidos", "/produccion/preparacion"),
            ("obrador", "Obrador", "/produccion/obrador")
        ]);

    public static IReadOnlyList<PageHeaderTopNavItem> BuildCotizaciones(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("cotizaciones", "Cotizaciones", "/cotizaciones"),
            ("configuracion", "Configuración", "/cotizaciones/configuracion")
        ]);

    public static IReadOnlyList<PageHeaderTopNavItem> BuildCrm(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("oportunidades", "Oportunidades", "/crm")
        ]);

    public static IReadOnlyList<PageHeaderTopNavItem> BuildTickets(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("mesadeayuda", "Mesa de ayuda", "/tickets"),
            ("seguimiento", "Seguimiento", "/tickets/seguimiento"),
            ("asistenciaremota", "Asistencia remota", "/tickets/asistencia-remota"),
            ("configuracion", "Configuración", "/tickets/configuracion")
        ]);

    // Mismas entradas que tenía el sidebar legacy de Auditoría (incluye Usuarios y Autorización).
    public static IReadOnlyList<PageHeaderTopNavItem> BuildAuditoria(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("resumen", "Resumen", "/auditoria"),
            ("errores", "Errores", "/auditoria/errores"),
            ("usuarios", "Actividad de usuarios", "/auditoria/usuarios"),
            // Usuarios y Autorización son de Seguridad: no se repiten acá para no saltar de módulo.
            ("comprobantes", "Comprobantes", "/auditoria/comprobantes")
        ]);

    // Mismas entradas que el sidebar legacy de Actualización de Costos.
    public static IReadOnlyList<PageHeaderTopNavItem> BuildCostos(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("inicio", "Inicio", "/costos"),
            ("nueva", "Nueva importación", "/costos/nueva"),
            ("perfiles", "Perfiles", "/costos/perfiles"),
            ("historial", "Historial", "/costos/historial")
        ]);

    // Asistente IA (2026-12-03): la pantalla de preguntas y su configuración (permisos por usuario, modelo).
    public static IReadOnlyList<PageHeaderTopNavItem> BuildConsultasIa(IRouteContextService routeContext, NavigationManager nav, string activeKey, bool conConfiguracion = true)
        => Build(routeContext, nav, activeKey, conConfiguracion
            ? [("consultas", "Asistente", "/consultas-ia"), ("configuracion", "Configuración", "/consultas-ia/configuracion")]
            : [("consultas", "Asistente", "/consultas-ia")]);

    // Mismas entradas que el sidebar legacy de Consultas.
    public static IReadOnlyList<PageHeaderTopNavItem> BuildConsultas(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("consultas", "Mis consultas", "/consultas"),
            ("nueva", "Nueva consulta", "/consultas/nueva")
        ]);

    // Mismas entradas que el sidebar legacy de Interfaces.
    public static IReadOnlyList<PageHeaderTopNavItem> BuildInterfaces(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("recepcion", "Recepción documental", "/interfaces"),
            ("configuracion", "Configuración", "/interfaces/configuracion")
        ]);

    // Carritos de compra (se llega desde Interfaces; conserva el acceso de vuelta).
    public static IReadOnlyList<PageHeaderTopNavItem> BuildCarritoCompras(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("carritos", "Carritos de compra", "/interfaces/carrito-compras"),
            ("interfaces", "Interfaces", "/interfaces")
        ]);

    // Mismas entradas que el sidebar legacy de Actualizaciones.
    public static IReadOnlyList<PageHeaderTopNavItem> BuildActualizaciones(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("base", "Base de datos", "/actualizaciones")
        ]);

    // Maestro de artículos y sus listas de precios de ventas.
    public static IReadOnlyList<PageHeaderTopNavItem> BuildArticulos(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("articulos", "Artículos", "/articulos"),
            ("listas", "Listas de precios", "/articulos/listas-precios"),
            ("historial", "Historial de precios", "/articulos/historial-precios"),
            ("etiquetas", "Etiquetas", "/articulos/etiquetas"),
            ("borrador", "Borrador de precios", "/articulos/borrador-precios"),
            ("configuracion", "Configuración", "/articulos/configuracion")
        ]);

    // Tablas de referencia (antes sin menú propio: se llegaba desde Archivos).
    public static IReadOnlyList<PageHeaderTopNavItem> BuildArchivos(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("tablas", "Tablas de referencia", "/archivos/tablas"),
            ("motivos-venta", "Motivos de venta", "/archivos/motivos-venta"),
            ("motivos-compra", "Motivos de compra", "/archivos/motivos-compra"),
            ("vendedores", "Vendedores", "/archivos/vendedores"),
            ("chequeras", "Chequeras", "/archivos/chequeras"),
            ("comprobantes", "Comprobantes", "/archivos/comprobantes"),
            ("bancos", "Bancos", "/archivos/bancos"),
            ("sectores-produccion", "Sectores de producción", "/archivos/sectores-produccion")
        ]);

    // Mismas entradas que el sidebar legacy de Seguridad.
    public static IReadOnlyList<PageHeaderTopNavItem> BuildSeguridad(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("usuarios", "Usuarios", "/usuarios"),
            ("autorizacion", "Autorización de tareas", "/seguridad/autorizacion-tareas"),
            ("perfiles", "Perfiles", "/seguridad/perfiles"),
            ("accesos-conversaciones", "Accesos a Conversaciones", "/seguridad/accesos-conversaciones")
            // El Reporte de auditoría está en Archivos > Seguridad del menú (como en Alfa), pero tiene sus propias
            // pestañas (Resumen, Errores, Actividad, Comprobantes): no se pone acá para no cambiar de barra al tocarla.
        ]);

    // Centro de ayuda.
    public static IReadOnlyList<PageHeaderTopNavItem> BuildAyuda(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("ayuda", "Centro de ayuda", "/ayuda")
        ]);

    // Mismas entradas que el sidebar legacy de Informes.
    public static IReadOnlyList<PageHeaderTopNavItem> BuildInformes(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("articulos", "Artículos", "/informes"),
            ("novedades", "Comunicados", "/informes/novedades")
        ]);

    // Mismas entradas que el sidebar legacy de Calendario.
    public static IReadOnlyList<PageHeaderTopNavItem> BuildCalendario(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("guardias", "Calendario", "/calendario"),
            ("reuniones", "Reuniones", "/calendario/reuniones")
        ]);

    // Tareas.
    public static IReadOnlyList<PageHeaderTopNavItem> BuildTareas(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("tareas", "Tareas", "/tareas")
        ]);

    // Partes de horas (tiene varias rutas: /partes-horas, /horas, /crm/partes-horas...).
    public static IReadOnlyList<PageHeaderTopNavItem> BuildPartesHoras(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("partes", "Partes de horas", "/partes-horas")
        ]);

    public static IReadOnlyList<PageHeaderTopNavItem> BuildLogistica(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("guias", "Guía de carga", "/logistica/guias-carga"),
            ("choferes", "Choferes", "/logistica/choferes"),
            ("vehiculos", "Vehículos", "/logistica/vehiculos")
        ]);

    // Secciones de Carga de viajes por ruta (para sus vistas auxiliares: vista previa del viaje y liquidación).
    public static IReadOnlyList<PageHeaderTopNavItem> BuildCargaViajes(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("viajes", "Viajes", "/carga-viajes"),
            ("tarifas", "Tarifas", "/carga-viajes/tarifas"),
            ("choferes", "Choferes", "/carga-viajes/choferes"),
            ("destinos", "Destinos", "/carga-viajes/destinos"),
            ("tipo-vehiculo", "Tipo vehículo", "/carga-viajes/tipo-vehiculo"),
            ("reportes", "Reportes", "/carga-viajes/reportes"),
            ("liquidaciones", "Liquidaciones", "/carga-viajes/liquidaciones"),
            ("configuracion", "Configuración", "/carga-viajes/configuracion")
        ]);

    public static IReadOnlyList<PageHeaderTopNavItem> BuildConfiguracionGeneral(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("empresa", "Empresa", "/configuracion-general"),
            ("logo", "Logo y Estilo", "/configuracion-general/logo"),
            ("email", "Email", "/configuracion-general/email")
            // La configuración de Ventas, Artículos y Gestión contable está en la pestaña "Configuración" de cada módulo.
        ]);

    public static IReadOnlyList<PageHeaderTopNavItem> BuildConfiguracionWebPortal(IRouteContextService routeContext, NavigationManager nav)
        => Build(routeContext, nav, "identidad",
        [
            // Solo lo suyo: Configuración General (empresa, logo, correo) es otra opción de Utilidades > Configuración.
            ("identidad", "Portal web", "/configuracion-web-portal")
        ]);

    public static IReadOnlyList<PageHeaderTopNavItem> BuildAdministrar(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("clientes", "Clientes", "/admin"),
            ("monitor-clientes", "Monitor de Clientes", "/admin/monitor-clientes"),
            ("modulos", "Módulos", "/admin/modulos"),
            ("cargos", "Cargos", "/admin/cargos"),
            ("pagos", "Pagos", "/admin/pagos"),
            ("consumo-ia", "Consumo IA", "/admin/consumo-ia"),
            ("rubros", "Rubros", "/admin/rubros"),
            ("solicitudes", "Solicitudes", "/admin/solicitudes"),
            ("bajas", "Bajas", "/admin/bajas"),
            ("demos", "Demos", "/admin/demos"),
            ("servidor", "Servidor", "/admin/servidor")
        ]);

    public static IReadOnlyList<PageHeaderTopNavItem> BuildDocumentos(IRouteContextService routeContext, NavigationManager nav, string activeKey)
        => Build(routeContext, nav, activeKey,
        [
            ("disenador", "Diseñador", "/documentos/disenador"),
            ("configuracion", "Configuración", "/documentos/configuracion")
        ]);

    /// <summary>
    /// Si la pantalla se abrió por una ruta que se mudó (link o favorito viejo), navega a la nueva
    /// conservando la base (/{idweb}/{idbase}) y la query. Devuelve true si redirigió.
    /// </summary>
    public static bool RedirigirRutaMudada(NavigationManager nav, string rutaVieja, string rutaNueva)
    {
        var rel = nav.ToBaseRelativePath(nav.Uri);
        var corte = rel.IndexOfAny(['?', '#']);
        var path = (corte < 0 ? rel : rel[..corte]).TrimEnd('/');
        var resto = corte < 0 ? string.Empty : rel[corte..];
        var vieja = rutaVieja.Trim('/');
        if (!path.Equals(vieja, StringComparison.OrdinalIgnoreCase)
            && !path.EndsWith("/" + vieja, StringComparison.OrdinalIgnoreCase))
            return false;
        nav.NavigateTo(path[..^vieja.Length] + rutaNueva.Trim('/') + resto, replace: true);
        return true;
    }

    private static IReadOnlyList<PageHeaderTopNavItem> Build(
        IRouteContextService routeContext,
        NavigationManager nav,
        string activeKey,
        (string Key, string Label, string Route)[] items)
        => items.Select(item =>
        {
            var url = routeContext.BuildRoute(item.Route);
            if ((item.Route.StartsWith("/ventas", StringComparison.OrdinalIgnoreCase)
                 || item.Route.StartsWith("/articulos", StringComparison.OrdinalIgnoreCase))
                && Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(nav.Uri).Query)
                    .TryGetValue("directo", out var directo) && directo == "1")
                url = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(url, "directo", "1");
            return new PageHeaderTopNavItem
            {
                Key = item.Key,
                Label = item.Label,
                Url = url,
                Active = string.Equals(item.Key, activeKey, StringComparison.OrdinalIgnoreCase),
                OnClick = () =>
                {
                    nav.NavigateTo(url);
                    return Task.CompletedTask;
                }
            };
        }).ToList();
}
