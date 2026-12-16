namespace AlfaCore.Models;

/// <summary>
/// Rubros de la página de venta (/sistema). Cada rubro pertenece a una familia y cada familia
/// tiene una base demo (ALFA_CENTRAL.dbo.VentaDemos). Igual que <see cref="LandingContenidoCatalogo"/>,
/// el texto vive en código para publicar rápido; lo operativo (base, usuario, activo) en la tabla.
/// Ver docs/modulos/venta-online.md.
/// </summary>
public sealed class VentaFamilia
{
    /// <summary>Clave de la familia en dbo.VentaDemos.Familia.</summary>
    public string Clave { get; init; } = string.Empty;
    public string Titulo { get; init; } = string.Empty;
    public string Bajada { get; init; } = string.Empty;
    /// <summary>Icono de Bootstrap Icons (ej. "bi-cup-hot").</summary>
    public string Icono { get; init; } = string.Empty;
    /// <summary>Modificador CSS para el color del grupo (landing-rubros.css).</summary>
    public string Tono { get; init; } = string.Empty;
    public IReadOnlyList<VentaRubro> Rubros { get; init; } = [];
    /// <summary>Negocio de ejemplo que propone Administrar → Demos al crear la demo (se puede cambiar).</summary>
    public string NegocioEjemplo { get; init; } = string.Empty;
    /// <summary>Pantalla donde arranca la demo, sin la barra inicial (ej. "ventas/punto-venta").</summary>
    public string RutaInicial { get; init; } = string.Empty;
    /// <summary>Códigos de dbo.Modulos que se activan para la demo (en la nube el menú solo muestra lo activo).</summary>
    public IReadOnlyList<string> Modulos { get; init; } = [];
}

/// <summary>
/// Rubro de la página de venta. <paramref name="Demo"/> es la clave de su demo propia en dbo.VentaDemos
/// (letras, hasta 5: arma el cliente central DEMO{Demo}); vacía = usa la demo de la familia.
/// </summary>
public sealed record VentaRubro(string Slug, string Nombre, string Demo = "", string NegocioEjemplo = "")
{
    /// <summary>Pantalla en la que abre la demo de este rubro. Null = la de la familia; vacía = menú principal.</summary>
    public string? RutaInicial { get; init; }

    /// <summary>Claves de menú que la demo deja en favoritos, en orden. Vacío = no toca los favoritos.</summary>
    public IReadOnlyList<string> Favoritos { get; init; } = [];

    /// <summary>Claves de menú que los administradores de la demo tienen que ver además de las que ya tengan.</summary>
    public IReadOnlyList<string> PermisosAdministradores { get; init; } = [];

    /// <summary>
    /// Patrones LIKE de tablas cuyas fechas se corren al restaurar la demo, además de los de siempre, para que
    /// las ventas y movimientos sembrados lleguen hasta el día de hoy.
    /// </summary>
    public IReadOnlyList<string> TablasCorrerFechas { get; init; } = [];
}

/// <summary>
/// Una demo posible: la de una familia (su rubro principal) o la propia de un rubro. <see cref="Clave"/> es
/// dbo.VentaDemos.Familia; módulos y pantalla inicial salen siempre de la familia.
/// </summary>
public sealed record VentaDemoDefinicion(string Clave, string Titulo, VentaFamilia Familia, string NegocioEjemplo, string SlugPrueba)
{
    public string? RutaPropia { get; init; }
    public string RutaInicial => RutaPropia ?? Familia.RutaInicial;
    public IReadOnlyList<string> Favoritos { get; init; } = [];
    public IReadOnlyList<string> PermisosAdministradores { get; init; } = [];
    public IReadOnlyList<string> TablasCorrerFechas { get; init; } = [];
}

/// <summary>Estado de una familia en Administrar → Demos (exista o no su demo).</summary>
public sealed class VentaDemoAdminDto
{
    public string Familia { get; init; } = string.Empty;
    public string Titulo { get; init; } = string.Empty;
    public bool Existe { get; init; }
    public int IdBase { get; init; }
    public string DbName { get; init; } = string.Empty;
    public string CentralLogin { get; init; } = string.Empty;
    public string NegocioEjemplo { get; init; } = string.Empty;
    public string RutaInicial { get; init; } = string.Empty;
    public bool Activo { get; init; }
    public string? BackupDorado { get; init; }
    public DateTime? BackupDoradoUtc { get; init; }
    public DateTime? UltimoResetUtc { get; init; }
    /// <summary>Primer rubro de la familia, para el link "Probar" (/demo/{slug}).</summary>
    public string SlugPrueba { get; init; } = string.Empty;
}

public sealed record VentaFuncion(string Icono, string Titulo, string Texto);

/// <summary>Fila de ALFA_CENTRAL.dbo.VentaDemos.</summary>
public sealed class VentaDemoDto
{
    public string Familia { get; init; } = string.Empty;
    public int IdBase { get; init; }
    public string CentralLogin { get; init; } = string.Empty;
    public string RutaInicial { get; init; } = string.Empty;
    public string NegocioEjemplo { get; init; } = string.Empty;
    public bool Activo { get; init; }
    /// <summary>Clave del usuario central de la demo guardada en VentaDemos (la genera Administrar → Demos).</summary>
    public string? ClaveGuardada { get; init; }
    /// <summary>.bak con el estado limpio de la demo en el servidor SQL (se restaura cada noche).</summary>
    public string? BackupDorado { get; init; }
    public DateTime? BackupDoradoUtc { get; init; }
    public DateTime? UltimoResetUtc { get; init; }
}

public static class VentaRubrosCatalogo
{
    public const string FamiliaBares = "BARES";
    public const string FamiliaComercio = "COMERCIO";
    public const string FamiliaDistribuidoras = "DISTRIBUIDORAS";
    public const string FamiliaServicios = "SERVICIOS";

    public static readonly IReadOnlyList<VentaFamilia> Familias =
    [
        new VentaFamilia
        {
            Clave = FamiliaBares,
            Titulo = "Bares y cafeterías",
            Bajada = "Mesas, comandas a cocina y barra, carta con QR",
            Icono = "bi-cup-hot",
            Tono = "bares",
            NegocioEjemplo = "Café La Esquina",
            RutaInicial = "ventas/punto-venta",
            Modulos = ["POS - PUNTO DE VENTA", "CLIENTES", "CATALOGO"],
            Rubros =
            [
                new("cafeterias", "Cafeterías"),
                new("bares", "Bares", "BAR", "Bar El Farol"),
                new("restaurantes", "Restaurantes", "RESTO", "Restaurante La Huerta"),
                new("pizzerias", "Pizzerías", "PIZZA", "Pizzería Don Nicola"),
                new("heladerias", "Heladerías", "HELAD", "Heladería Polo Sur"),
                new("panaderias", "Panaderías y confiterías", "PANAD", "Panadería La Espiga"),
            ],
        },
        new VentaFamilia
        {
            Clave = FamiliaComercio,
            Titulo = "Comercios",
            Bajada = "Venta rápida con lector, stock y caja",
            Icono = "bi-shop",
            Tono = "comercio",
            NegocioEjemplo = "Almacén Don Pedro",
            RutaInicial = "ventas/punto-venta",
            Modulos = ["POS - PUNTO DE VENTA", "CLIENTES", "CATALOGO"],
            Rubros =
            [
                new("tiendas-de-ropa", "Tiendas de ropa", "ROPA", "Tienda Urbana"),
                new("ferreterias", "Ferreterías", "FERRE", "Ferretería San José"),
                new("almacenes", "Almacenes y despensas"),
                new("kioscos", "Kioscos y maxikioscos", "KIOSC", "Maxikiosco La Parada"),
                new("librerias", "Librerías", "LIBRE", "Librería Papelito"),
                new("casas-de-electricidad", "Casas de electricidad", "ELECT", "Electricidad Volta"),
                new("pet-shops", "Pet shops", "PETSH", "Pet Shop Huellitas"),
                new("dieteticas", "Dietéticas", "DIETE", "Dietética Vida Natural"),
                new("bazares", "Bazares", "BAZAR", "Bazar El Andén")
                {
                    RutaInicial = "",
                    // Punto de venta, Cierre de caja, Cobranzas, Artículos y Carga de compras.
                    Favoritos = ["D6054", "D75-CIERRE", "D6003", "D010115", "D50-CARGA-COMPRAS-WEB"],
                    // Pagos, precios, reclamo de saldos y notas de crédito: la plantilla no se las da al Administrador.
                    PermisosAdministradores = ["D509012", "D50-OPG-VER-WEB", "D0105", "D010504", "D010508", "D6008",
                        "D6054-COMPROBANTE-NC", "D6054-COMPROBANTE-NCFP"],
                    TablasCorrerFechas = ["C[_]MV[_]CPTE%", "V[_]MV[_]CPTE%", "V[_]MV[_]STOCK", "MV[_]ASIENTOS",
                        "MV[_]APLICACION", "POS[_]TURNO%", "ALFACORE[_]%[_]OPERACION"]
                },
            ],
        },
        new VentaFamilia
        {
            Clave = FamiliaDistribuidoras,
            Titulo = "Distribuidoras y mayoristas",
            Bajada = "Listas de precios, cuentas corrientes y cobranzas",
            Icono = "bi-truck",
            Tono = "distribuidoras",
            NegocioEjemplo = "Distribuidora del Sur",
            // FULL: ventas, cobranzas, cuentas corrientes, listas de precios y stock (no hay un módulo suelto de ventas).
            Modulos = ["FULL", "CLIENTES", "CATALOGO", "CRM"],
            Rubros =
            [
                new("distribuidoras-de-bebidas", "Distribuidoras de bebidas"),
                new("mayoristas-de-alimentos", "Mayoristas de alimentos", "MAYOR", "Mayorista Central"),
                new("distribuidoras-de-limpieza", "Distribuidoras de limpieza", "LIMPI", "Distribuidora Brillo"),
                new("corralones", "Corralones", "CORRA", "Corralón Los Pinos"),
            ],
        },
        new VentaFamilia
        {
            Clave = FamiliaServicios,
            Titulo = "Servicios técnicos",
            Bajada = "Tickets, horas, abonos y WhatsApp",
            Icono = "bi-tools",
            Tono = "servicios",
            NegocioEjemplo = "Servicio Técnico Ejemplo",
            Modulos = ["CLIENTES", "TECNICOS", "TICKETS", "PARTES_HORAS"],
            Rubros =
            [
                new("servicio-tecnico-pc", "Servicio técnico de PC"),
                new("soporte-informatico", "Soporte informático", "SOPOR", "Soporte IT Ejemplo"),
                new("talleres", "Talleres", "TALLE", "Taller Mecánico Ruta 3"),
                new("servicios-con-abono", "Empresas de servicios con abono", "ABONO", "Alarmas Vigía"),
            ],
        },
    ];

    public static readonly IReadOnlyList<VentaFuncion> Funciones =
    [
        new("bi-upc-scan", "Punto de venta rápido", "Lector de códigos, atajos de teclado y cobro en segundos. El stock baja solo."),
        new("bi-receipt", "Factura electrónica", "Facturás A, B y C con ARCA desde el mismo punto de venta. Consultás el CUIT al toque."),
        new("bi-journal-text", "Cuentas corrientes", "Cada cliente con su saldo, sus facturas y sus pagos. Reclamás saldos por WhatsApp."),
        new("bi-grid-3x3", "Salón y cocina", "Mesas, comandas a cocina y barra, y carta con QR para bares y cafeterías."),
        new("bi-bank", "Bancos y Mercado Pago", "Importás los extractos y el sistema te propone qué cobro corresponde a cada factura."),
        new("bi-whatsapp", "WhatsApp y CRM", "Todas las conversaciones de tus clientes en un lugar, con oportunidades y seguimiento."),
    ];

    /// <summary>
    /// Todas las demos: primero la de cada familia (la usan los rubros sin demo propia) y después las propias
    /// de cada rubro.
    /// </summary>
    public static IReadOnlyList<VentaDemoDefinicion> Demos { get; } = Familias
        .Select(f => new VentaDemoDefinicion(f.Clave,
            f.Titulo + " — " + string.Join(", ", f.Rubros.Where(r => r.Demo.Length == 0).Select(r => r.Nombre)),
            f, f.NegocioEjemplo, f.Rubros.FirstOrDefault(r => r.Demo.Length == 0)?.Slug ?? f.Clave.ToLowerInvariant()))
        .Concat(Familias.SelectMany(f => f.Rubros.Where(r => r.Demo.Length > 0)
            .Select(r => new VentaDemoDefinicion(r.Demo, r.Nombre, f, r.NegocioEjemplo, r.Slug)
            {
                RutaPropia = r.RutaInicial,
                Favoritos = r.Favoritos,
                PermisosAdministradores = r.PermisosAdministradores,
                TablasCorrerFechas = r.TablasCorrerFechas
            })))
        .ToList();

    /// <summary>Demo por su clave de dbo.VentaDemos.Familia. Null si no existe.</summary>
    public static VentaDemoDefinicion? BuscarDemo(string? clave)
    {
        var valor = (clave ?? string.Empty).Trim();
        return valor.Length == 0 ? null : Demos.FirstOrDefault(d => string.Equals(d.Clave, valor, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Claves de demo a probar para un rubro, en orden: la propia del rubro (si tiene) y la de su familia.
    /// </summary>
    public static IReadOnlyList<string> DemosParaRubro(string? rubro)
    {
        var familia = BuscarFamilia(rubro);
        if (familia is null)
            return [];
        var propio = familia.Rubros.FirstOrDefault(r => string.Equals(r.Slug, (rubro ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase));
        return propio is { Demo.Length: > 0 } ? [propio.Demo, familia.Clave] : [familia.Clave];
    }

    /// <summary>Familia del rubro (por slug de rubro, clave de demo o clave/tono de familia). Null si no existe.</summary>
    public static VentaFamilia? BuscarFamilia(string? rubroOFamilia)
    {
        var valor = (rubroOFamilia ?? string.Empty).Trim();
        if (valor.Length == 0)
            return null;

        return Familias.FirstOrDefault(f =>
                   string.Equals(f.Clave, valor, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(f.Tono, valor, StringComparison.OrdinalIgnoreCase)
                   || f.Rubros.Any(r => string.Equals(r.Slug, valor, StringComparison.OrdinalIgnoreCase)
                                        || (r.Demo.Length > 0 && string.Equals(r.Demo, valor, StringComparison.OrdinalIgnoreCase))));
    }
}
