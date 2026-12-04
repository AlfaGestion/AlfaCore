using AlfaCore.Models;

namespace AlfaCore.Services.Rubros;

/// <summary>
/// Catálogo inicial de rubros: se carga una sola vez, cuando ALFA_CENTRAL.RUBRO está vacía. Los grupos y rubros son los de la
/// página de venta (<see cref="VentaRubrosCatalogo"/>, mismas claves). Después todo se mantiene desde Administrar → Rubros.
/// Las preguntas usan solo lo que las herramientas de Consultas con IA pueden responder (ventas por día, mes, vendedor,
/// rubro, cliente o artículo; rankings; comparar períodos; compras; deudas; stock crítico).
/// Los códigos de actividad de ARCA son un punto de partida (se comparan por los primeros dígitos): revisarlos y completarlos.
/// </summary>
internal static class RubrosSemilla
{
    internal sealed record Grupo(string Clave, string Contexto, string[] Preguntas);
    internal sealed record Rubro(string Clave, string Contexto, string Actividades, string[] Preguntas);

    /// <summary>Marca de pregunta que necesita el permiso de costos.</summary>
    internal const string Costos = "$ ";

    internal static readonly string[] Generales =
    [
        "Ventas de este mes por vendedor",
        "Comparar las ventas de este mes con el mismo mes del año pasado",
        "¿Qué clientes tienen deuda vencida a más de 90 días?",
        "¿A qué proveedores les debo?",
        Costos + "¿Qué artículos me dejaron más ganancia este mes?"
    ];

    internal static readonly Grupo[] Grupos =
    [
        new(VentaRubrosCatalogo.FamiliaBares,
            "Gastronomía: muchas ventas chicas de mostrador o mesa, con picos por día y horario. Importan los productos más vendidos, la venta de cada día y lo que se compra de mercadería.",
            ["¿Cuánto vendí cada día de la semana pasada?", "¿Cuáles fueron los 10 productos más vendidos del mes?", "¿Cuánto le compré a cada proveedor este mes?",
             Costos + "¿Qué productos me dejan más margen?"]),
        new(VentaRubrosCatalogo.FamiliaComercio,
            "Comercio minorista: muchos artículos, ventas de mostrador y reposición frecuente. Importan los más vendidos, el stock que se termina y la venta diaria.",
            ["¿Cuáles son los 10 artículos más vendidos del mes?", "¿Qué artículos están por quedarse sin stock?", "Ventas de cada día de este mes",
             Costos + "¿Qué rubros de artículos me dejan más ganancia?"]),
        new(VentaRubrosCatalogo.FamiliaDistribuidoras,
            "Distribución y venta mayorista: clientes con cuenta corriente, listas de precios y cobranzas. Importan los mejores clientes, la deuda y lo que compra cada cliente.",
            ["¿Quiénes son mis 10 mejores clientes del año?", "¿Qué clientes me deben más?", "Ventas de este mes por cliente",
             "Comparar las ventas de este mes con las del mes pasado, por rubro", Costos + "¿Con qué clientes gano más?"]),
        new(VentaRubrosCatalogo.FamiliaServicios,
            "Servicios: se factura mano de obra, abonos y repuestos. Importan la facturación mensual, los clientes con deuda y los repuestos que más se usan.",
            ["¿Cuánto facturé cada mes de este año?", "¿Qué clientes me deben?", "¿Cuáles son los repuestos más vendidos del mes?"]),
    ];

    internal static readonly Rubro[] Rubros =
    [
        // Bares y cafeterías
        new("cafeterias", "Cafetería: tickets chicos y muchos por día; café, bebidas y pastelería.", "",
            ["¿Cuál fue el día de más venta este mes?"]),
        new("bares", "Bar: bebidas y minutas, más venta de noche y fines de semana.", "5630",
            ["¿Qué bebidas se vendieron más este mes?"]),
        new("restaurantes", "Restaurante: platos, bebidas y postres; importa qué platos salen más.", "5610",
            ["¿Qué platos se vendieron más este mes?"]),
        new("pizzerias", "Pizzería: mostrador, salón y delivery.", "",
            ["¿Cuánto vendí cada día de la semana pasada?"]),
        new("heladerias", "Heladería: venta muy estacional (verano); helado por kilo y por cucurucho.", "561030",
            ["Comparar las ventas de este verano con el del año pasado"]),
        new("panaderias", "Panadería y confitería: elaboración propia (harina, grasa, levadura) y venta diaria por kilo y por unidad.", "1071",
            ["¿Cuánta harina compré este mes?", "¿Cuáles son los productos más vendidos de la semana?"]),
        // Comercios
        new("tiendas-de-ropa", "Indumentaria: artículos con talles y colores, temporadas y liquidaciones.", "4771",
            ["¿Cuáles son las prendas más vendidas de la temporada?"]),
        new("ferreterias", "Ferretería: miles de artículos de bajo precio, venta por unidad y por metro; importa la reposición.", "4752",
            ["¿Qué artículos están por quedarse sin stock?", "¿Cuáles son los 20 artículos más vendidos del mes?"]),
        new("almacenes", "Almacén o despensa: alimentos, bebidas y limpieza, ventas chicas diarias.", "471130,4721",
            ["¿Cuáles son los 10 artículos más vendidos de la semana?"]),
        new("kioscos", "Kiosco: golosinas, cigarrillos, bebidas y recargas; muchos tickets chicos y reposición diaria.", "471190",
            ["¿Cuáles son los 10 artículos más vendidos de la semana?", "¿Qué artículos están por quedarse sin stock?"]),
        new("librerias", "Librería: útiles escolares y de oficina; fuerte en el inicio de clases (febrero y marzo).", "4761",
            ["Comparar las ventas de este febrero con el del año pasado"]),
        new("casas-de-electricidad", "Casa de electricidad: materiales eléctricos e iluminación, venta a particulares y a electricistas con cuenta corriente.", "",
            ["¿Qué electricistas me compraron más este año?"]),
        new("pet-shops", "Pet shop: alimento balanceado por bolsa y suelto, accesorios.", "",
            ["¿Cuánto alimento balanceado vendí este mes?"]),
        new("dieteticas", "Dietética: productos sueltos por peso y envasados.", "",
            ["¿Cuáles son los 10 artículos más vendidos del mes?"]),
        // Distribuidoras y mayoristas
        new("distribuidoras-de-bebidas", "Distribuidora de bebidas: venta por bulto a comercios, con reparto y cuenta corriente.", "4632",
            ["¿Qué bebidas se vendieron más este mes, en bultos?"]),
        new("mayoristas-de-alimentos", "Mayorista de alimentos: venta por bulto a comercios, listas de precios y cuenta corriente.", "4631",
            ["¿Qué comercios me compraron más este mes?"]),
        new("distribuidoras-de-limpieza", "Distribuidora de artículos de limpieza: venta por bulto y suelto a comercios e instituciones.", "",
            ["¿Qué clientes me compraron más este año?"]),
        new("corralones", "Corralón de materiales: se vende por bolsa, m³, metro y unidad (cemento, arena, hierro, ladrillos), a particulares y a constructores con cuenta corriente.", "4663",
            ["¿Cuánto cemento vendí este año, mes por mes?", "¿Qué constructores me deben más?", "¿Cuánto le compré a cada proveedor este mes?"]),
        // Servicios técnicos
        new("servicio-tecnico-pc", "Servicio técnico de computadoras: reparaciones y repuestos.", "9511",
            ["¿Cuánto facturé de reparaciones este mes?"]),
        new("soporte-informatico", "Soporte informático: abonos mensuales y horas de servicio.", "6202,6209",
            ["¿Qué clientes con abono me deben?"]),
        new("talleres", "Taller mecánico: mano de obra y repuestos por vehículo.", "4520",
            ["¿Cuáles son los repuestos más vendidos del mes?"]),
        new("servicios-con-abono", "Empresa de servicios con abono (ej. alarmas): facturación mensual recurrente y cobranza.", "8020",
            ["¿Qué clientes tienen abonos impagos?"]),
    ];

    /// <summary>Los grupos llevan prefijo: "bares" es también un rubro.</summary>
    internal static string ClaveGrupo(string familia) => "grupo-" + familia.ToLowerInvariant();

    /// <summary>Arma el catálogo inicial (grupos con sus rubros, en el orden de la página de venta).</summary>
    internal static (List<RubroDto> Grupos, Dictionary<string, List<RubroDto>> RubrosPorGrupo, List<RubroPreguntaDto> Generales) Armar()
    {
        static List<RubroPreguntaDto> Preguntas(IEnumerable<string> textos) => textos.Select((t, i) => new RubroPreguntaDto
        {
            Texto = t.StartsWith(Costos, StringComparison.Ordinal) ? t[Costos.Length..] : t,
            RequiereCostos = t.StartsWith(Costos, StringComparison.Ordinal),
            Orden = (i + 1) * 10
        }).ToList();

        var grupos = new List<RubroDto>();
        var hijos = new Dictionary<string, List<RubroDto>>(StringComparer.OrdinalIgnoreCase);
        var orden = 0;
        foreach (var familia in VentaRubrosCatalogo.Familias)
        {
            var g = Grupos.FirstOrDefault(x => x.Clave == familia.Clave);
            grupos.Add(new RubroDto
            {
                Clave = ClaveGrupo(familia.Clave), Nombre = familia.Titulo, ContextoIa = g?.Contexto ?? string.Empty,
                Orden = (++orden) * 10, Preguntas = Preguntas(g?.Preguntas ?? [])
            });
            var lista = new List<RubroDto>();
            var o = 0;
            foreach (var r in familia.Rubros)
            {
                var s = Rubros.FirstOrDefault(x => x.Clave == r.Slug);
                lista.Add(new RubroDto
                {
                    Clave = r.Slug, Nombre = r.Nombre, ContextoIa = s?.Contexto ?? string.Empty, ActividadesArca = s?.Actividades ?? string.Empty,
                    Orden = (++o) * 10, Preguntas = Preguntas(s?.Preguntas ?? [])
                });
            }
            hijos[ClaveGrupo(familia.Clave)] = lista;
        }
        return (grupos, hijos, Preguntas(Generales));
    }
}
