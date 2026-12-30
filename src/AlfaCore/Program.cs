using AlfaCore.Components;
using AlfaCore.Components.Shared.AlfaDesign;
using AlfaCore.Configuration;
using AlfaCore.Models;
using AlfaCore.Repositories;
using AlfaCore.Services;
using System.Net;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using AlfaCore.Services.MercadoPagoPoint.Models;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using Microsoft.Data.SqlClient;
using Dapper;

namespace AlfaCore;

public class Program
{
    public static void Main(string[] args)
    {
        // Tiene que cargarse ANTES de CreateBuilder: el proveedor de variables de entorno
        // de ASP.NET Core lee el entorno del proceso durante CreateBuilder. Si .env se carga
        // despues, IConfiguration nunca ve esos valores (Environment.GetEnvironmentVariable
        // directo si los ve, por eso a veces parecia que "andaba").
        DotEnvLoader.LoadIfPresent(AppContext.BaseDirectory);

        // Modo one-shot de migración del vault de WhatsApp Embedded Signup. Se resuelve ANTES de
        // CreateBuilder: no arranca Kestrel, no registra ni inicia hosted services, no toca el
        // webhook. Dry-run por defecto; sólo escribe con --commit. Ver WhatsAppVaultMigrationCommand.
        if (WhatsAppVaultMigrationCommand.IsRequested(args))
        {
            var migrationExitCode = WhatsAppVaultMigrationCommand
                .RunAsync(args, WhatsAppVaultMigrationCommand.BuildConfiguration(), Console.Out, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            Environment.Exit(migrationExitCode);
            return;
        }

        if (WhatsAppKeyRingProbeCommand.IsRequested(args))
        {
            var probeExitCode = WhatsAppKeyRingProbeCommand.Run(args, Console.Out);
            Environment.Exit(probeExitCode);
            return;
        }

        // Modo one-shot: invoca el mismo GetLatestStatusForBaseAsync que usa la UI, para verificar
        // de forma auditable que la reconciliación automática STARTED → EXPIRED corre en el código
        // real de producción. No es una herramienta recurrente; ver WhatsAppEmbeddedSignupStatusReconcileCommand.
        if (WhatsAppEmbeddedSignupStatusReconcileCommand.IsRequested(args))
        {
            var reconcileExitCode = WhatsAppEmbeddedSignupStatusReconcileCommand
                .RunAsync(args, WhatsAppVaultMigrationCommand.BuildConfiguration(), Console.Out, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            Environment.Exit(reconcileExitCode);
            return;
        }

        // Modo one-shot 100% READ-ONLY: ownership → credencial vía WhatsAppRuntimeCredentialResolver
        // (Vault productivo, sin fallback legacy) → un único GET a Graph. Ver WhatsAppPhoneInspectionCommand.
        if (WhatsAppPhoneInspectionCommand.IsRequested(args))
        {
            var inspectExitCode = WhatsAppPhoneInspectionCommand
                .RunAsync(args, WhatsAppVaultMigrationCommand.BuildConfiguration(), Console.Out, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            Environment.Exit(inspectExitCode);
            return;
        }

        // Modo one-shot 100% READ-ONLY: diagnóstico de inbound/outbound real para un número (ownership
        // → credencial → base tenant vía dbo.bases → SELECT-only en CONV_WHATSAPP_NUMEROS/CONV_MENSAJES/
        // CONV_WEBHOOK_LOG → GET a Graph). Nunca escribe SQL, nunca llama a Meta salvo el mismo GET que
        // --inspect-whatsapp-phone. Ver WhatsAppRuntimeInspectionCommand.
        if (WhatsAppRuntimeInspectionCommand.IsRequested(args))
        {
            var runtimeInspectExitCode = WhatsAppRuntimeInspectionCommand
                .RunAsync(args, WhatsAppVaultMigrationCommand.BuildConfiguration(), Console.Out, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            Environment.Exit(runtimeInspectExitCode);
            return;
        }

        // Modo one-shot 100% READ-ONLY: reproduce el self-check publico de callback y el GET
        // /subscribed_apps del paso SUBSCRIBING_WABAS, sin POST ni escrituras SQL/Meta.
        if (WhatsAppSubscriptionInspectionCommand.IsRequested(args))
        {
            var subscriptionInspectExitCode = WhatsAppSubscriptionInspectionCommand
                .RunAsync(args, WhatsAppVaultMigrationCommand.BuildConfiguration(), Console.Out, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            Environment.Exit(subscriptionInspectExitCode);
            return;
        }

        // Modo one-shot administrativo: dry-run por defecto (sólo GET); con --commit llama UNA vez a
        // EnsureWabaSubscriptionAsync para actualizar el override de callback de un WABA existente.
        // No arranca Kestrel ni hosted services, no toca onboarding ni SQL. Ver
        // WhatsAppWabaSubscriptionRepairCommand.
        if (WhatsAppWabaSubscriptionRepairCommand.IsRequested(args))
        {
            var wabaRepairExitCode = WhatsAppWabaSubscriptionRepairCommand
                .RunAsync(args, WhatsAppVaultMigrationCommand.BuildConfiguration(), Console.Out, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            Environment.Exit(wabaRepairExitCode);
            return;
        }

        // Modo one-shot 100% de prueba manual (Fase 1 de facturación electrónica AFIP/ARCA): autentica
        // WSAA, consulta último autorizado y opcionalmente pide un CAE de prueba. Nunca toca
        // V_MV_Cpte/V_MV_CPTE_ELECTRONICOS. Ver ArcaCaeDiagnosticCommand.
        if (ArcaCaeDiagnosticCommand.IsRequested(args))
        {
            var arcaTestExitCode = ArcaCaeDiagnosticCommand
                .RunAsync(args, Console.Out, CancellationToken.None)
                .GetAwaiter()
                .GetResult();
            Environment.Exit(arcaTestExitCode);
            return;
        }

        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

        var webRootCandidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "wwwroot"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../wwwroot")),
            Path.Combine(Directory.GetCurrentDirectory(), "wwwroot")
        };

        var projectRootCandidates = new[]
        {
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..")),
            Directory.GetCurrentDirectory(),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."))
        };

        var selectedWebRoot = webRootCandidates.FirstOrDefault(Directory.Exists);
        var builder = selectedWebRoot is null
            ? WebApplication.CreateBuilder(args)
            : WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = args,
                WebRootPath = selectedWebRoot
            });

        ArcaModoEmision.ServidoresDePrueba = builder.Configuration.GetSection("Arca:ServidoresDePrueba").Get<string[]>() ?? [];
        var startupConnectionString = StartupConnectionResolver.Resolve(args, builder.Configuration);

        string? ResolveStaticAsset(string relativePath)
        {
            foreach (var candidate in webRootCandidates)
            {
                var fullPath = Path.Combine(candidate, relativePath);
                if (File.Exists(fullPath))
                    return fullPath;
            }

            // Debug y Release generan cada uno su propio bundle de CSS scoped. Cual de los dos
            // esta al dia depende de cual config se compilo por ultima vez, asi que en vez de
            // preferir un orden fijo (que puede servir un bundle viejo si el otro config no se
            // reconstruyo), nos quedamos con el que tenga el contenido mas reciente en disco.
            string? newestPath = null;
            var newestWriteTimeUtc = DateTime.MinValue;

            foreach (var candidate in projectRootCandidates)
            {
                var scopedCssCandidates = new[]
                {
                    Path.Combine(candidate, "obj", "Debug", "net8.0", "scopedcss", "bundle", relativePath),
                    Path.Combine(candidate, "obj", "Release", "net8.0", "scopedcss", "bundle", relativePath),
                    Path.Combine(candidate, "bin", "Debug", "net8.0", "scopedcss", "bundle", relativePath),
                    Path.Combine(candidate, "bin", "Release", "net8.0", "scopedcss", "bundle", relativePath)
                };

                foreach (var scopedCssPath in scopedCssCandidates)
                {
                    if (!File.Exists(scopedCssPath))
                        continue;

                    var writeTimeUtc = File.GetLastWriteTimeUtc(scopedCssPath);
                    if (newestPath is null || writeTimeUtc > newestWriteTimeUtc)
                    {
                        newestPath = scopedCssPath;
                        newestWriteTimeUtc = writeTimeUtc;
                    }
                }
            }

            return newestPath;
        }

        if (!string.IsNullOrWhiteSpace(startupConnectionString))
        {
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:AlfaGestion"] = startupConnectionString
            });
        }

        var serverOptions = builder.Configuration.GetSection(ServidorWebOptions.SectionName).Get<ServidorWebOptions>() ?? new();

        builder.Host.UseWindowsService(options =>
        {
            options.ServiceName = "AlfaCore";
        });

        builder.WebHost.ConfigureKestrel(options =>
        {
            if (serverOptions.EscucharEnRed)
            {
                options.ListenAnyIP(serverOptions.Puerto);
            }
            else
            {
                options.ListenLocalhost(serverOptions.Puerto);
            }

            if (builder.Environment.IsDevelopment() && serverOptions.PuertoHttpsDesarrollo is > 0)
            {
                options.ListenLocalhost(serverOptions.PuertoHttpsDesarrollo.Value, listenOptions =>
                {
                    listenOptions.UseHttps();
                });
            }
        });

        if (serverOptions.RedirigirAHttps)
        {
            // El puerto va explícito: detrás de IIS in-process no hay un binding HTTPS que
            // UseHttpsRedirection pueda descubrir solo, y sin puerto el middleware se limita
            // a loguear una advertencia y dejar pasar el request sin redirigir.
            builder.Services.AddHttpsRedirection(options =>
            {
                options.HttpsPort = serverOptions.PuertoHttpsPublico;
                options.RedirectStatusCode = StatusCodes.Status301MovedPermanently;
            });
        }

        // Add services to the container.
        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();
        // El límite por defecto del circuito de Blazor Server (SignalR MaximumReceiveMessageSize)
        // es 32 KB -- cualquier "Pegar" de imagen desde el portapapeles (BaseMaestraImagenesDialog,
        // interfaces-upload.js: readImageFromClipboard) manda la imagen completa como data URL sin
        // recortar, así que una foto normal ya lo supera y tira la conexión ("Conexión
        // interrumpida"). Se sube a 10 MB (cubre imágenes de hasta ~7 MB una vez descontado el
        // overhead de base64) en vez de sacarle el límite del todo.
        builder.Services.AddSignalR(options => options.MaximumReceiveMessageSize = 10 * 1024 * 1024);
        builder.Services.AddScoped<ISessionService, SessionService>();
        builder.Services.AddSingleton<IAppModeService, AppModeService>();
        builder.Services.AddScoped<IAppSessionInitialization, AppSessionInitialization>();
        builder.Services.AddScoped<ITenantIdentityReadiness, TenantIdentityReadiness>();
        builder.Services.AddScoped<IRouteContextService, RouteContextService>();
        builder.Services.AddScoped<IPasswordVerifier, PlainTextPasswordVerifier>();
        builder.Services.AddScoped<ICentralClientesService, CentralClientesService>();
        builder.Services.AddScoped<ICentralBasesService, CentralBasesService>();
        builder.Services.AddScoped<ICentralPublicLinkService, CentralPublicLinkService>();
        builder.Services.AddScoped<ICatalogoClienteLinkService, CatalogoClienteLinkService>();
        builder.Services.AddScoped<ICentralBackupControlService, CentralBackupControlService>();
        builder.Services.AddScoped<IMonitorClientesService, MonitorClientesService>();
        builder.Services.AddScoped<ICentralUsersService, CentralUsersService>();
        builder.Services.AddScoped<ICentralAdminService, CentralAdminService>();
        builder.Services.AddScoped<IVentaDemoService, VentaDemoService>();
        builder.Services.AddScoped<ISolicitudBajaService, SolicitudBajaService>();
        builder.Services.AddScoped<IVentaDemoAdminService, VentaDemoAdminService>();
        builder.Services.AddScoped<IPlanesService, PlanesService>();
        builder.Services.AddScoped<IPaymentProvider, ManualPaymentProvider>();
        builder.Services.AddScoped<IBillingService, BillingService>();
        builder.Services.AddScoped<CobroSuscripcionesService>();
        builder.Services.AddScoped<ICentralAuthService, CentralAuthService>();
        builder.Services.AddScoped<IRecaptchaValidationService, RecaptchaValidationService>();
        builder.Services.AddScoped<ICentralProvisioningService, CentralProvisioningService>();
        builder.Services.AddScoped<ICentralRegistrationService, CentralRegistrationService>();
        builder.Services.AddScoped<IConexionClienteService, ConexionClienteService>();
        builder.Services.AddScoped<ISaaSTenantRouteGuard, SaaSTenantRouteGuard>();
        builder.Services.AddScoped<ILegacyBaseUserSessionService, LegacyBaseUserSessionService>();
        builder.Services.AddScoped<IComprasDashboardService, ComprasDashboardService>();
        builder.Services.AddScoped<ReporteComercialService>();
        builder.Services.AddScoped<CuentaComercialBorradorService>();
        builder.Services.AddScoped<IReporteComprasService, ReporteComprasService>();
        builder.Services.AddScoped<ICierreCajaService, CierreCajaService>();
        builder.Services.AddScoped<CierreCajaExportService>();
        builder.Services.AddScoped<IInformesIaService, InformesIaService>();
        builder.Services.AddScoped<IInformesService, InformesService>();
        builder.Services.AddScoped<INovedadesService, NovedadesService>();
        builder.Services.AddScoped<IConsultasService, ConsultasService>();
        builder.Services.AddScoped<ICostosService, CostosService>();
        builder.Services.AddScoped<IConversacionesService, ConversacionesService>();
        builder.Services.AddScoped<IConversacionesConfigService, ConversacionesConfigService>();
        builder.Services.AddScoped<IWebChatSiteKeyService, WebChatSiteKeyService>();
        // Hoy solo lo usan los endpoints públicos del chat web (/api/webchat/...): son los únicos de
        // escritura totalmente anónimos (cualquier visitante del sitio del cliente les pega directo).
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                ApplyWebChatCors(context.HttpContext.Request, context.HttpContext.Response);
                return ValueTask.CompletedTask;
            };
            options.AddPolicy(WebChatReadRateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                BuildWebChatRateLimitKey(context),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            RepartoChoferEndpoints.AgregarLimite(options);
            options.AddPolicy(WebChatWriteRateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                BuildWebChatRateLimitKey(context),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
        builder.Services.AddScoped<IPlantillasInicialesService, PlantillasInicialesService>();
        builder.Services.AddSingleton<IPlantillasInicialesDisparador, PlantillasInicialesDisparador>();
        builder.Services.AddScoped<WhatsAppEmbeddedOperationalImportService>();
        builder.Services.AddScoped<IWhatsAppEmbeddedOperationalImportService>(provider => provider.GetRequiredService<WhatsAppEmbeddedOperationalImportService>());
        builder.Services.AddScoped<IWhatsAppPortfolioResolutionService, WhatsAppPortfolioResolutionService>();
        builder.Services.AddScoped<IWhatsAppUsoMetaService, WhatsAppUsoMetaService>();
        builder.Services.AddScoped<IWhatsAppPerfilService, WhatsAppPerfilService>();
        builder.Services.AddScoped<IConversacionesAuthorizationService, ConversacionesAuthorizationService>();
        builder.Services.AddScoped<IWhatsAppWebSessionService, WhatsAppWebSessionService>();
        builder.Services.AddScoped<IWhatsAppEmbeddedSignupStore, WhatsAppEmbeddedSignupStore>();
        builder.Services.AddScoped<IWhatsAppAssetOwnershipStore, WhatsAppAssetOwnershipStore>();
        builder.Services.AddScoped<IWhatsAppIntegrationHealthStore, WhatsAppIntegrationHealthStore>();
        builder.Services.AddScoped<IWhatsAppCoexistenceSyncStore, WhatsAppCoexistenceSyncStore>();
        builder.Services.AddScoped<IWhatsAppCoexistenceSyncTrigger, WhatsAppCoexistenceSyncTrigger>();
        builder.Services.AddScoped<IWhatsAppWebhookTenantGuard, WhatsAppWebhookTenantGuard>();
        builder.Services.AddScoped<IWhatsAppRuntimeCredentialResolver, WhatsAppRuntimeCredentialResolver>();
        builder.Services.AddScoped<IWhatsAppWabaRoutingProvider, WhatsAppWabaRoutingProvider>();
        builder.Services.AddScoped<IWhatsAppCoexistenceConnectionStore, WhatsAppCoexistenceConnectionStore>();
        builder.Services.AddScoped<IWhatsAppEmbeddedSignupOrchestrator, WhatsAppEmbeddedSignupOrchestrator>();
        builder.Services.AddScoped<IMetaOAuthClient, MetaOAuthClient>();
        builder.Services.AddScoped<IMetaWhatsAppManagementClient, MetaWhatsAppManagementClient>();
        builder.Services.AddSingleton<IWhatsAppEmbeddedSignupStateProtector, WhatsAppEmbeddedSignupStateProtector>();
        builder.Services.AddScoped<WhatsAppSecureVault>();
        builder.Services.AddScoped<IWhatsAppCredentialVault>(provider => provider.GetRequiredService<WhatsAppSecureVault>());
        builder.Services.AddScoped<IWhatsAppPhonePinVault>(provider => provider.GetRequiredService<WhatsAppSecureVault>());
        builder.Services.AddScoped<IWhatsAppEmbeddedSignupErrorLogger, WhatsAppEmbeddedSignupErrorLogger>();
        builder.Services.AddScoped<IConversacionesInformesService, ConversacionesInformesService>();
        builder.Services.AddScoped<ITablasReferenciaService, TablasReferenciaService>();
        builder.Services.AddScoped<IUnidadesNegocioService, UnidadesNegocioService>();
        builder.Services.AddScoped<ILibroIvaService, LibroIvaService>();
        builder.Services.AddScoped<IContabilidadReportesService, ContabilidadReportesService>();
        builder.Services.AddScoped<IFechasCierreService, FechasCierreService>();
        builder.Services.AddScoped<IControlArcaService, ControlArcaService>();
        builder.Services.AddScoped<IControlArcaImportacionService, ControlArcaImportacionService>();
        builder.Services.AddScoped<IRetencionesService, RetencionesService>();
        builder.Services.AddScoped<IEstudioPaqueteService, EstudioPaqueteService>();
        builder.Services.AddSingleton<EstudioPaqueteDescargas>();
        builder.Services.AddScoped<IEstudioAccesosService, EstudioAccesosService>();
        builder.Services.AddScoped<IEstudioPortalService, EstudioPortalService>();
        builder.Services.AddScoped<IAsientosService, AsientosService>();
        builder.Services.AddScoped<IChequerasService, ChequerasService>();
        builder.Services.AddScoped<IVendedoresMaestroService, VendedoresMaestroService>();
        builder.Services.AddScoped<IMotivosImputacionService, MotivosImputacionService>();
        builder.Services.AddScoped<IComprobantesTablaService, ComprobantesTablaService>();
        builder.Services.AddScoped<ArcaServidorService>();
        builder.Services.AddScoped<IPlanCuentasAbmService, PlanCuentasAbmService>();
        builder.Services.AddScoped<IArcaDescargaService, ArcaDescargaService>();
        builder.Services.AddSingleton<ArcaDescargaRegistro>();
        builder.Services.AddScoped<IAnyDeskLocalSettingsService, AnyDeskLocalSettingsService>();
        builder.Services.AddScoped<INotificacionesPushService, NotificacionesPushService>();
        builder.Services.AddScoped<IAvisosPushNotifier, AvisosPushNotifier>();
        builder.Services.AddScoped<ICalendarioService, CalendarioService>();
        builder.Services.AddScoped<CalendarioIndicadorNotifier>();
        builder.Services.AddScoped<ICentroAvisosService, CentroAvisosService>();
        builder.Services.AddScoped<INovedadesSistemaService, NovedadesSistemaService>();
        builder.Services.AddScoped<IReunionesPublicasService, ReunionesPublicasService>();
        builder.Services.AddScoped<ICrmService, CrmService>();
        builder.Services.AddScoped<IConversacionesEtiquetasService, ConversacionesEtiquetasService>();
        builder.Services.AddScoped<IConversacionesRespuestasRapidasService, ConversacionesRespuestasRapidasService>();
        builder.Services.AddScoped<IArticuloPrecioResolverService, ArticuloPrecioResolverService>();
        builder.Services.AddScoped<ICrmCotizacionService, CrmCotizacionService>();
        builder.Services.AddScoped<IDocumentTemplateService, DocumentTemplateService>();
        builder.Services.AddScoped<IDocumentRenderer, DocumentRenderer>();
        builder.Services.AddSingleton<IDocumentPdfService, DocumentPdfService>();
        builder.Services.AddScoped<ICotizacionDocumentService, CotizacionDocumentService>();
        builder.Services.AddScoped<IFacturaDocumentService, FacturaDocumentService>();
        builder.Services.AddScoped<IOrdenPagoDocumentService, OrdenPagoDocumentService>();
        builder.Services.AddSingleton<IArcaQrService, ArcaQrService>();
        builder.Services.AddScoped<IArcaConfigService, ArcaConfigService>();
        builder.Services.AddScoped<IWsaaClient, WsaaClient>();
        builder.Services.AddScoped<IWsfev1Client, Wsfev1Client>();
        builder.Services.AddScoped<ArcaPadronCentralService>();
        builder.Services.AddScoped<CorreoSalienteService>();
        builder.Services.AddScoped<IArcaPadronService, ArcaPadronService>();
        builder.Services.AddScoped<IArcaFacturacionElectronicaService, ArcaFacturacionElectronicaService>();

        builder.Services.AddScoped<AlfaCore.Services.MercadoPagoPoint.MercadoPagoHttpClient>();
        builder.Services.AddScoped<AlfaCore.Services.MercadoPagoPoint.IOrdersService, AlfaCore.Services.MercadoPagoPoint.OrdersService>();
        builder.Services.AddScoped<AlfaCore.Services.MercadoPagoPoint.ITerminalsService, AlfaCore.Services.MercadoPagoPoint.TerminalsService>();
        builder.Services.AddScoped<AlfaCore.Services.MercadoPagoPoint.IPosService, AlfaCore.Services.MercadoPagoPoint.PosService>();
        builder.Services.AddScoped<IMercadoPagoPointConfigService, MercadoPagoPointConfigService>();
        builder.Services.AddScoped<IMercadoPagoPointPosService, MercadoPagoPointPosService>();
        builder.Services.AddScoped<IConfiguracionGeneralService, ConfiguracionGeneralService>();
        builder.Services.AddScoped<ConfiguracionCargaComprobantesService>();
        builder.Services.AddScoped<ConfiguracionContableService>();
        builder.Services.AddScoped<ICompanyBrandingService, CompanyBrandingService>();
        builder.Services.AddScoped<ICotizacionesService, CotizacionesService>();
        builder.Services.AddScoped<ITicketsService, TicketsService>();
        builder.Services.AddSingleton<IAsistenciaRemotaCifrado, AsistenciaRemotaCifrado>();
        builder.Services.AddScoped<IAsistenciaRemotaService, AsistenciaRemotaService>();
        builder.Services.AddScoped<IAsistenciaRemotaBasesService, AsistenciaRemotaBasesService>();
        builder.Services.AddScoped<AsistenciaRemotaConector>();
        builder.Services.AddScoped<ITicketInformesService, TicketInformesService>();
        builder.Services.AddScoped<IInformeTrabajoDocumentService, InformeTrabajoDocumentService>();
        builder.Services.AddScoped<IPartesHorasService, PartesHorasService>();
        builder.Services.AddSingleton<IBriefService, BriefService>();
        builder.Services.AddScoped<ITareasService, TareasService>();
        builder.Services.AddScoped<IInterfacesService, InterfacesService>();
        builder.Services.AddScoped<TarjetasRecepcionService>();
        builder.Services.AddScoped<IInterfacesConfigService, InterfacesConfigService>();
        builder.Services.AddScoped<IInterfacesCatalogosService, InterfacesCatalogosService>();
        builder.Services.AddScoped<IBaseMaestraImagenService, BaseMaestraImagenService>();
        builder.Services.AddScoped<IPedidosEmailService, PedidosEmailService>();
        builder.Services.AddSingleton<IArticuloImagenFtpService, ArticuloImagenFtpService>();
        builder.Services.AddScoped<ICatalogoPublicoPdfService, CatalogoPublicoPdfService>();
        builder.Services.AddScoped<ICentralCompraIaService, CentralCompraIaService>();
        builder.Services.AddScoped<ICentralMcpService, CentralMcpService>();
        builder.Services.AddScoped<ICentralAlfaGoService, CentralAlfaGoService>();
        builder.Services.AddScoped<IAlfaGoAuthService, AlfaGoAuthService>();
        builder.Services.AddScoped<AlfaGoApiSessionResolver>();
        builder.Services.AddScoped<AlfaGoServerPdfContextService>();
        builder.Services.AddScoped<IConversacionesHabilitacionService, ConversacionesHabilitacionService>();
        builder.Services.AddScoped<IWorkerAssignmentService, WorkerAssignmentService>();
        builder.Services.AddSingleton<InterfacesCompraIaWorkerState>();
        builder.Services.AddSingleton<RouteSessionUpdatesGuard>();
        builder.Services.AddSingleton<DatabaseUpdatesRuntimeState>();
        builder.Services.AddScoped<IActualizacionesService, ActualizacionesService>();
        builder.Services.AddScoped<ISqlServerEngineCheckService, SqlServerEngineCheckService>();
        builder.Services.AddScoped<IPermissionService, PermissionService>();
        builder.Services.AddScoped<IMenuService, MenuService>();
        builder.Services.AddScoped<IAutorizacionTareasService, AutorizacionTareasService>();
        builder.Services.AddScoped<IFavoritesService, FavoritesService>();
        builder.Services.AddScoped<IRecentService, RecentService>();
        builder.Services.AddScoped<IWorkspaceService, WorkspaceService>();
        builder.Services.AddScoped<IUsuariosService, UsuariosService>();
        builder.Services.AddScoped<IUsuariosValidator, UsuariosValidator>();
        builder.Services.AddScoped<ITecnicosService, TecnicosService>();
        builder.Services.AddScoped<ITecnicosValidator, TecnicosValidator>();
        builder.Services.AddScoped<IContactosService, ContactosService>();
        builder.Services.AddScoped<IContactosValidator, ContactosValidator>();
        builder.Services.AddScoped<ICuentasComercialesService, CuentasComercialesService>();
        builder.Services.AddScoped<ICuentasComercialesValidator, CuentasComercialesValidator>();
        builder.Services.AddScoped<IArticulosService, ArticulosService>();
        builder.Services.AddScoped<IListasPreciosService, ListasPreciosService>();
        builder.Services.AddScoped<IHistorialPreciosService, HistorialPreciosService>();
        builder.Services.AddScoped<ArticuloEtiquetasService>();
        builder.Services.AddScoped<IPreciosBorradorService, PreciosBorradorService>();
        builder.Services.AddScoped<IPoliticasPreciosService, PoliticasPreciosService>();
        builder.Services.AddScoped<ICargaViajesService, CargaViajesService>();
        builder.Services.AddScoped<ICargaViajesValidator, CargaViajesValidator>();
        builder.Services.AddScoped<IViajePreviewStateService, ViajePreviewStateService>();
        builder.Services.AddScoped<IComprobanteViewerService, ComprobanteViewerService>();
        ConfigurarLlavesDataProtection(builder);
        builder.Services.AddSingleton<AppUserSessionStore>();
        builder.Services.AddScoped<IAppAuditActorAccessor, AppAuditActorAccessor>();
        builder.Services.AddScoped<IAppUserSessionService, AppUserSessionService>();
        builder.Services.AddSingleton<CatalogosClienteSessionStore>();
        builder.Services.AddScoped<ICatalogosClienteSessionService, CatalogosClienteSessionService>();
        builder.Services.AddScoped<IPortalClienteSeccionesCache, PortalClienteSeccionesCache>();
        builder.Services.AddSingleton<IPortalClienteCatalogoState, PortalClienteCatalogoState>();
        builder.Services.AddSingleton<CatalogoPedidoProcessingGuard>();
        builder.Services.AddSingleton<UsuariosPasswordCodec>();
        builder.Services.AddSingleton<Vb6BridgeTicketStore>();
        builder.Services.AddScoped<IVb6BridgeService, Vb6BridgeService>();
        builder.Services.AddScoped<IAuditoriaService, AuditoriaService>();
        builder.Services.AddScoped<IGestionDashboardService, GestionDashboardService>();
        builder.Services.AddScoped<IResumenDiaService, ResumenDiaService>();
        builder.Services.AddScoped<IPuntoVentaService, PuntoVentaService>();
        builder.Services.AddScoped<ConciliacionExtractoLector>();
        builder.Services.AddScoped<ConciliacionBancariaService>();
        builder.Services.AddScoped<LectoresServidorService>();
        builder.Services.AddScoped<TarjetasPdfLector>();
        builder.Services.AddScoped<ConciliacionTarjetasService>();
        builder.Services.AddScoped<CompraCargaService>();
        builder.Services.AddScoped<IStockMovimientosService, StockMovimientosService>();
        builder.Services.AddScoped<ICajaMovimientosService, CajaMovimientosService>();
        builder.Services.AddScoped<IGuiaCargaService, GuiaCargaService>();
        builder.Services.AddScoped<IGuiaRecorridoService, GuiaRecorridoService>();
        builder.Services.AddScoped<IGuiaSeguimientoService, GuiaSeguimientoService>();
        builder.Services.AddScoped<IRepartoChoferService, RepartoChoferService>();
        builder.Services.AddHttpClient(GeorefUbicador.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        builder.Services.AddHttpClient(NominatimUbicador.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AlfaCore/1.0");
            client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es");
        });
        builder.Services.AddScoped<GeorefUbicador>();
        builder.Services.AddScoped<NominatimUbicador>();
        builder.Services.AddScoped<IUbicadorDirecciones, DireccionesUbicador>();
        builder.Services.AddScoped<ILogisticaMaestrosService, LogisticaMaestrosService>();
        builder.Services.AddScoped<IStockComprobanteService, StockComprobanteService>();
        builder.Services.AddScoped<IStockReportesService, StockReportesService>();
        builder.Services.AddScoped<IPedidosTableroService, PedidosTableroService>();
        builder.Services.AddScoped<IPedidoSectorService, PedidoSectorService>();
        builder.Services.AddScoped<IPedidoListoAvisoService, PedidoListoAvisoService>();
        builder.Services.AddScoped<IProduccionPlanService, ProduccionPlanService>();
        builder.Services.AddScoped<IProduccionOpService, ProduccionOpService>();
        builder.Services.AddScoped<IProduccionSectorService, ProduccionSectorService>();
        builder.Services.AddScoped<CompraDocumentoMailService>();
        builder.Services.AddScoped<ProveedorAltaRapidaService>();
        builder.Services.AddScoped<IConciliacionIaModelo, ConciliacionIaModelo>();
        builder.Services.AddScoped<IAyudaIaService, AyudaIaService>();
        builder.Services.AddScoped<AlfaCore.Services.ConsultasIa.IAyudaSistemaService, AlfaCore.Services.ConsultasIa.AyudaSistemaService>();
        builder.Services.AddScoped<IAyudaHistorialService, AyudaHistorialService>();
        builder.Services.AddScoped<IAsistenteAyudaService, AsistenteAyudaService>();
        builder.Services.AddScoped<CobranzasService>();
        builder.Services.AddScoped<IPuntoVentaAnticiposService, PuntoVentaAnticiposService>();
        builder.Services.AddScoped<INotaPedidoCierreService, NotaPedidoCierreService>();
        builder.Services.AddScoped<IPuntoVentaAnticipoRegistroService, PuntoVentaAnticipoRegistroService>();
        builder.Services.AddScoped<PortalClienteEnlaceService>();
        builder.Services.AddScoped<ReclamoSaldosService>();
        builder.Services.AddScoped<OrdenPagoService>();
        builder.Services.AddScoped<CargaComprobantesRepository>();
        builder.Services.AddScoped<CargaComprobantesElectronicaVerificador>();
        builder.Services.AddScoped<CargaComprobantesElectronicaEmisor>();
        builder.Services.AddScoped<CargaComprobantesPlanificador>();
        builder.Services.AddScoped<CargaComprobantesActualizadorOrigen>();
        builder.Services.AddScoped<CargaComprobantesGrabador>();
        builder.Services.AddScoped<CargaComprobantesEmisionService>();
        builder.Services.AddScoped<ICargaComprobantesService, CargaComprobantesService>();
        builder.Services.AddScoped<IVentanaConsultaService, VentanaConsultaService>();
        builder.Services.AddScoped<IVentasAnulacionService, VentasAnulacionService>();
        builder.Services.AddScoped<IComprasAnulacionService, ComprasAnulacionService>();
        builder.Services.AddScoped<IPortalClienteService, PortalClienteService>();
        builder.Services.AddScoped<IPortalClienteRecuperarClaveService, PortalClienteRecuperarClaveService>();
        builder.Services.AddScoped<IPortalClienteRegistrarEmailService, PortalClienteRegistrarEmailService>();
        builder.Services.AddScoped<IPortalClienteAutoLoginService, PortalClienteAutoLoginService>();
        builder.Services.AddScoped<IPortalClienteInvitacionService, PortalClienteInvitacionService>();
        builder.Services.AddScoped<ICarritoComprasService, CarritoComprasService>();
        builder.Services.AddScoped<IListaPreciosClienteService, ListaPreciosClienteService>();
        builder.Services.AddSingleton<ListaPreciosClienteExcelExporter>();
        builder.Services.AddScoped<IListaPreciosClientePdfService, ListaPreciosClientePdfService>();
        builder.Services.AddSingleton<PortalClienteCuentaCorrienteExcelExporter>();
        builder.Services.AddSingleton<PortalClientePedidosExcelExporter>();
        builder.Services.AddScoped<IPuntoVentaCartStateService, PuntoVentaCartStateService>();
        builder.Services.AddScoped<IPuntoVentaConfigService, PuntoVentaConfigService>();
        builder.Services.AddScoped<PuntoVentaAdicionalesService>();
        builder.Services.AddScoped<PosBotoneraService>();
        builder.Services.AddScoped<ConfiguracionAdicionalesService>();
        builder.Services.AddScoped<IPuntoVentaConfigValidator, PuntoVentaConfigValidator>();
        builder.Services.AddScoped<IPuntoVentaPedidoService, PuntoVentaPedidoService>();
        builder.Services.AddScoped<IPuntoVentaPedidoValidator, PuntoVentaPedidoValidator>();
        builder.Services.AddScoped<IPuntoVentaSalonService, PuntoVentaSalonService>();
        builder.Services.AddScoped<IPuntoVentaCocinaService, PuntoVentaCocinaService>();
        builder.Services.AddScoped<IPuntoVentaCartaService, PuntoVentaCartaService>();
        builder.Services.AddScoped<IPuntoVentaTurnoService, PuntoVentaTurnoService>();
        builder.Services.AddScoped<IPuntoVentaTurnoValidator, PuntoVentaTurnoValidator>();
        builder.Services.AddScoped<IAppUiOperationService, AppUiOperationService>();
        builder.Services.AddScoped<IAppUiDialogService, AppUiDialogService>();
        builder.Services.AddScoped<ComprobanteVerService>();
        builder.Services.AddScoped<ConsultaRapidaService>();
        builder.Services.AddScoped<IFloatingWindowService, FloatingWindowService>();
        builder.Services.AddScoped<IPageHeaderService, PageHeaderService>();
        builder.Services.AddScoped<IPageHeaderNavigationService, PageHeaderNavigationService>();
        builder.Services.AddScoped<AlfaActionMenuCoordinator>();
        builder.Services.AddScoped<IAuxErrRepository, AuxErrRepository>();
        builder.Services.AddScoped<IAppAuditRepository, AppAuditRepository>();
        builder.Services.AddScoped<IAppEventService, AppEventService>();
        builder.Services.AddSingleton<ConsultasExcelExporter>();
        builder.Services.AddSingleton<AuditoriaExcelExporter>();
        builder.Services.AddSingleton<ReporteComprasExcelExporter>();
        builder.Services.AddSingleton<ArticulosComprasExcelExporter>();
        builder.Services.AddSingleton<VentasRubrosExcelExporter>();
        builder.Services.AddSingleton<CargaViajesLiquidacionExcelExporter>();
        builder.Services.AddSingleton<CargaViajesTarifasExcelExporter>();
        builder.Services.AddScoped<ICargaViajesTarifaIaService, CargaViajesTarifaIaService>();
        builder.Services.AddSingleton<CargaViajesViajesExcelExporter>();
        builder.Services.AddSingleton<CargaViajesReporteExcelExporter>();
        builder.Services.AddSingleton<ConversacionesInformeExcelExporter>();
        builder.Services.AddScoped<IConversacionesSatisfaccionService, ConversacionesSatisfaccionService>();
        builder.Services.AddSingleton<InformesIaHistoryStore>();
        builder.Services.AddSingleton<InformesIaResultStore>();
        builder.Services.AddScoped<FilterStateService>();
        builder.Services.AddScoped<GestionFilterStateService>();
        builder.Services.AddHttpClient();
        builder.Services.AddHttpClient(LegacyPythonApiProxy.HttpClientName, (provider, client) =>
        {
            var settings = provider.GetRequiredService<IOptions<LegacyPythonApiOptions>>().Value;
            client.Timeout = settings.TimeoutSeconds > 0
                ? TimeSpan.FromSeconds(settings.TimeoutSeconds)
                : TimeSpan.FromSeconds(120);
        }).RemoveAllLoggers();
        builder.Services.Configure<LegacyPythonApiOptions>(
            builder.Configuration.GetSection(LegacyPythonApiOptions.SectionName));
        builder.Services.AddScoped<LegacyPythonApiProxy>();
        builder.Services.AddSingleton<IIaBackendProxyService, IaBackendProxyService>();
        builder.Services.AddHttpClient("MetaEmbeddedSignupOAuth").RemoveAllLoggers();
        builder.Services.AddHttpClient("MetaEmbeddedSignupManagement").RemoveAllLoggers();
        // Conexión guiada de Instagram/Facebook: sin logs porque varios pedidos llevan tokens en la URL.
        builder.Services.AddHttpClient(MetaCanalesSocialesClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30)).RemoveAllLoggers();
        builder.Services.Configure<MetaCanalesSocialesOptions>(builder.Configuration.GetSection(MetaCanalesSocialesOptions.SectionName));
        builder.Services.AddSingleton<MetaCanalesSocialesClient>();
        builder.Services.AddSingleton<MetaCanalesSocialesStore>();
        builder.Services.AddSingleton<MetaConexionesPendientes>();
        builder.Services.AddScoped<MetaCanalesSocialesService>();
        // Conexión guiada de Mercado Libre (app central de ALFA NET).
        builder.Services.AddHttpClient(MercadoLibreCentralClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30)).RemoveAllLoggers();
        builder.Services.Configure<MercadoLibreCentralOptions>(builder.Configuration.GetSection(MercadoLibreCentralOptions.SectionName));
        builder.Services.AddSingleton<MercadoLibreCentralClient>();
        builder.Services.AddScoped<MercadoLibreConexionService>();
        // WSAA/WSFE puede tardar más de un minuto en homologación o cuando ARCA
        // está con demoras. El CAE no se reintenta automáticamente para evitar
        // duplicar una autorización; el visor de la venta ofrece el reintento.
        builder.Services.AddHttpClient("Arca", client => client.Timeout = TimeSpan.FromSeconds(120)).RemoveAllLoggers();
        builder.Services.AddHttpClient("MercadoPago", client =>
        {
            client.BaseAddress = new Uri("https://api.mercadopago.com");
            client.Timeout = TimeSpan.FromSeconds(30);
        }).RemoveAllLoggers();
        builder.Services.AddHttpContextAccessor();
        builder.Services.Configure<ServidorWebOptions>(builder.Configuration.GetSection(ServidorWebOptions.SectionName));
        builder.Services.Configure<DatosSqlOptions>(builder.Configuration.GetSection(DatosSqlOptions.SectionName));
        builder.Services.Configure<WhatsAppOptions>(builder.Configuration.GetSection(WhatsAppOptions.SectionName));
        var embeddedSignupSection = builder.Configuration.GetSection(WhatsAppEmbeddedSignupOptions.SectionName);
        var embeddedSignupStartupOptions = embeddedSignupSection.Get<WhatsAppEmbeddedSignupOptions>() ?? new();
        builder.Services.AddOptions<WhatsAppEmbeddedSignupOptions>()
            .Bind(embeddedSignupSection)
            .Validate(static options => options.IsValidStartupConfiguration(),
                "La configuración global de WhatsApp Embedded Signup es inválida.")
            .ValidateOnStart();
        builder.Services.Configure<PushNotificationsOptions>(builder.Configuration.GetSection(PushNotificationsOptions.SectionName));
        builder.Services.AddScoped<IAlfaKnowledgeSuggestionService, AlfaKnowledgeSuggestionService>();
        builder.Services.AddScoped<IConversacionAnalisisService, ConversacionAnalisisService>();
        builder.Services.AddScoped<IConversacionAsistenteService, ConversacionAsistenteService>();
        builder.Services.AddScoped<IProveedorSaldoService, ProveedorSaldoService>();
        builder.Services.AddScoped<IConversacionAsistenteHerramientasService, ConversacionAsistenteHerramientasService>();
        builder.Services.AddScoped<IConversacionBotPedidosService, ConversacionBotPedidosService>();
        builder.Services.AddScoped<IConversacionBotClientesService, ConversacionBotClientesService>();
        builder.Services.AddScoped<IConversacionBotComprobantesService, ConversacionBotComprobantesService>();
        builder.Services.AddScoped<IConversacionAsistenteConocimientoService, ConversacionAsistenteConocimientoService>();
        builder.Services.AddScoped<IConversacionAsistenteCorreccionesService, ConversacionAsistenteCorreccionesService>();
        builder.Services.AddHostedService<ServerStartupHostedService>();
        builder.Services.AddSingleton<IaUsoCola>();
        builder.Services.AddScoped<IIaUsoRecorder, IaUsoRecorder>();
        builder.Services.AddScoped<IIaConsumoService, IaConsumoService>();
        // Asistente IA (fase 1, 2026-12-03): herramientas de negocio de AlfaCore.Dir (las mismas del MCP) sobre la base de
        // la sesion, siempre con el login de solo lectura mcp_ro_<idbase> (ConsultasIaConexionResolver), nunca con el SQL de la sesion.
        builder.Services.AddScoped<AlfaCore.Services.ConsultasIa.ConsultasIaConexionResolver>();
        builder.Services.AddScoped<AlfaCore.Dir.Infra.IConexionResolver>(sp => sp.GetRequiredService<AlfaCore.Services.ConsultasIa.ConsultasIaConexionResolver>());
        builder.Services.AddScoped<AlfaCore.Dir.Infra.IMcpUserContext, AlfaCore.Services.ConsultasIa.ConsultasIaUsuarioContext>();
        builder.Services.AddScoped<AlfaCore.Dir.Infra.IMcpConfigProvider, AlfaCore.Dir.Infra.McpConfigProvider>();
        builder.Services.AddScoped<AlfaCore.Dir.Infra.IAuditLog, AlfaCore.Dir.Infra.SqlAuditLog>();
        builder.Services.AddScoped<AlfaCore.Dir.Infra.SqlExecutor>();
        // 2026-12-17: Alfi tiene todas las consultas (también soporte, contabilidad y la consulta libre); lo que usa en cada pregunta
        // depende de las pantallas que ve el usuario (ConsultasIaAccesos).
        builder.Services.AddSingleton(new AlfaCore.Dir.Tools.ToolRunnerOptions { ExigirMcpHabilitado = false, FilasMinimas = 1000, ConsultarSqlSiempre = true });
        builder.Services.AddScoped<AlfaCore.Dir.Tools.ToolRunner>();
        foreach (var tipo in AlfaCore.Dir.Tools.CatalogoHerramientas.TiposAsistente)
            builder.Services.AddScoped(tipo);
        builder.Services.AddScoped<AlfaCore.Services.ConsultasIa.IConsultasIaConfigService, AlfaCore.Services.ConsultasIa.ConsultasIaConfigService>();
        builder.Services.AddScoped<AlfaCore.Services.ConsultasIa.IConsultasIaService, AlfaCore.Services.ConsultasIa.ConsultasIaService>();
        builder.Services.AddScoped<AlfaCore.Services.ConsultasIa.IConsultasIaDocumentosService, AlfaCore.Services.ConsultasIa.ConsultasIaDocumentosService>();
        builder.Services.AddScoped<AlfaCore.Services.ConsultasIa.IConsultasIaPresupuestoService, AlfaCore.Services.ConsultasIa.ConsultasIaPresupuestoService>();
        builder.Services.AddScoped<AlfaCore.Services.ConsultasIa.IConsultasIaTareasService, AlfaCore.Services.ConsultasIa.ConsultasIaTareasService>();
        builder.Services.AddScoped<AlfaCore.Services.ConsultasIa.ConsultasIaClientesTareas>();
        builder.Services.AddScoped<AlfaCore.Services.ConsultasIa.ConsultasIaCrmTareas>();
        // Etapa 2 (2026-12-17): acciones de Alfi, un solo mecanismo; cada módulo es una clase con métodos [AccionAlfi].
        builder.Services.AddScoped<AlfaCore.Services.ConsultasIa.AlfiAcciones>();
        builder.Services.AddScoped<IRecordatoriosService, RecordatoriosService>();
        builder.Services.AddScoped<AlfaCore.Services.ConsultasIa.ConsultasIaCharlaActual>();
builder.Services.AddScoped<AlfaCore.Services.ConsultasIa.AlfiCharlaBurbuja>();
builder.Services.AddScoped<AlfaCore.Services.ConsultasIa.AlfiAvisos>();
        foreach (var tipo in AlfaCore.Services.ConsultasIa.AlfiAcciones.Modulos)
            builder.Services.AddScoped(tipo);
        builder.Services.AddSingleton<AlfaCore.Services.ConsultasIa.ConsultasIaTraspasos>();
        builder.Services.AddScoped<AlfaCore.Services.Rubros.IRubrosService, AlfaCore.Services.Rubros.RubrosService>();
        builder.Services.AddHostedService<IaUsoFlushService>();
        if (!builder.Configuration.GetValue("ProcesosSegundoPlano:Deshabilitados", false))
            builder.Services.AddHostedService<DatabaseUpdatesHostedService>();
        // Para correr una instancia local contra bases que ya atiende el servidor real: sin esto, los
        // procesos de abajo (programados, auto-cierre, bot diferido, WhatsApp Web...) se ejecutarían
        // en las dos instancias a la vez y podrían duplicar envíos. Por defecto quedan activos.
        if (!builder.Configuration.GetValue("ProcesosSegundoPlano:Deshabilitados", false))
        {
            builder.Services.AddHostedService<InterfacesCompraIaWorkerHostedService>();
            builder.Services.AddHostedService<TarjetasRecepcionWorkerHostedService>();
            builder.Services.AddHostedService<ModuloPruebaRecordatorioHostedService>();
            builder.Services.AddHostedService<BillingHostedService>();
            builder.Services.AddHostedService<CalendarioRecordatoriosHostedService>();
            builder.Services.AddHostedService<RecordatoriosHostedService>();
            builder.Services.AddHostedService<McpLlaveComunHostedService>();
            builder.Services.AddHostedService<ConversacionesAutoCierreHostedService>();
            builder.Services.AddHostedService<ConversacionesProgramadosHostedService>();
            builder.Services.AddHostedService<TicketsAvisosHostedService>();
            builder.Services.AddHostedService<ConversacionesAdjuntosCompactacionHostedService>();
            builder.Services.AddHostedService<ConversacionesBotEsperaHostedService>();
            builder.Services.AddHostedService<WhatsAppWebInboxHostedService>();
            builder.Services.AddHostedService<WhatsAppEmbeddedSignupHostedService>();
            builder.Services.AddHostedService<MetaCanalesSocialesHostedService>();
            builder.Services.AddHostedService<MercadoLibreCentralHostedService>();
            builder.Services.AddHostedService<MonitorClientesAvisosHostedService>();
            builder.Services.AddHostedService<ArcaDescargaHostedService>();
            builder.Services.AddHostedService<VentaDemoResetHostedService>();
        }

        var app = builder.Build();

        // Configure the HTTP request pipeline.
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Error");
        }

        if (serverOptions.RedirigirAHttps)
        {
            // /.well-known queda fuera de la redirección: es el espacio de nombres público y sin
            // autenticar (RFC 8615) por el que Let's Encrypt valida el dominio sobre HTTP simple.
            // Redirigirlo complica la renovación del certificado, que es justamente lo que
            // mantiene vivo el HTTPS al que estamos redirigiendo.
            app.UseWhen(
                context => !context.Request.Path.StartsWithSegments(
                    "/.well-known",
                    StringComparison.OrdinalIgnoreCase),
                branch => branch.UseHttpsRedirection());
        }

        app.Use(async (context, next) =>
        {
            var host = context.Request.Host.Host;
            var isTemporaryInstagramTunnel = host.EndsWith(".trycloudflare.com", StringComparison.OrdinalIgnoreCase);
            var isInstagramWebhook = context.Request.Path.StartsWithSegments(
                "/api/conversaciones/instagram/webhook",
                StringComparison.OrdinalIgnoreCase);

            if (isTemporaryInstagramTunnel && !isInstagramWebhook)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await next();
        });

        app.UseMiddleware<AppExceptionLoggingMiddleware>();
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(app.Environment.WebRootPath),
            ContentTypeProvider = StaticFileContentTypes.CreateProvider()
        });
        app.UseRateLimiter();
        app.UseAntiforgery();

        app.MapPost("/api/alfago/login", async (AlfaGoLoginRequest request, IAlfaGoAuthService auth, CancellationToken ct) =>
        {
            var result = await auth.LoginAsync(request, ct);
            if (result.Response is not null)
                return Results.Ok(result.Response);

            var failure = result.Failure!;
            return Results.Json(new { error = failure.Code, message = failure.Message, email = failure.Email,
                idBase = failure.IdBase, @base = failure.Base, bases = failure.Bases, superAdmin = failure.SuperAdmin }, statusCode: failure.StatusCode,
                options: new System.Text.Json.JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        }).DisableAntiforgery();

        app.MapPost("/api/alfago/login-sistema", async (AlfaGoLoginSistemaRequest request, IAlfaGoAuthService auth, CancellationToken ct) =>
        {
            var result = await auth.LoginSistemaAsync(request, ct);
            if (result.Response is not null)
                return Results.Ok(result.Response);

            var failure = result.Failure!;
            return Results.Json(new { error = failure.Code, message = failure.Message, email = failure.Email,
                idBase = failure.IdBase, @base = failure.Base, bases = failure.Bases, superAdmin = failure.SuperAdmin }, statusCode: failure.StatusCode,
                options: new System.Text.Json.JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        }).DisableAntiforgery();

        app.MapPost("/api/alfago/login-vendedor", async (AlfaGoLoginVendedorRequest request, IAlfaGoAuthService auth, CancellationToken ct) =>
        {
            var result = await auth.LoginVendedorAsync(request, ct);
            if (result.Response is not null)
                return Results.Ok(result.Response);

            var failure = result.Failure!;
            return Results.Json(new { error = failure.Code, message = failure.Message, email = failure.Email,
                idBase = failure.IdBase, @base = failure.Base, bases = failure.Bases, superAdmin = failure.SuperAdmin }, statusCode: failure.StatusCode,
                options: new System.Text.Json.JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        }).DisableAntiforgery();

        // Fachada temporal de wsAlfa. Las rutas públicas se mantienen iguales mientras la
        // implementación Python se migra por módulos a AlfaCore.
        var legacyApiMethods = new[]
        {
            HttpMethods.Get,
            HttpMethods.Post,
            HttpMethods.Put,
            HttpMethods.Patch,
            HttpMethods.Delete,
            HttpMethods.Options,
            HttpMethods.Head
        };
        var legacyApiRoutes = new[]
        {
            "/api/ping",
            "/api/test",
            "/api/serie/{codigo}",
            "/api/v1",
            "/api/v1/{**path}",
            "/api/v2",
            "/api/v2/{**path}",
            "/api/v3",
            "/api/v3/{**path}",
            "/AGW/V1",
            "/AGW/V1/{**path}",
            "/ia/v1",
            "/ia/v1/{**path}"
        };
        foreach (var route in legacyApiRoutes)
        {
            app.MapMethods(route, legacyApiMethods,
                (HttpContext context, LegacyPythonApiProxy proxy, CancellationToken ct) =>
                    proxy.ForwardAsync(context, ct))
                .DisableAntiforgery();
        }

        app.MapGet("/manifest.webmanifest", () =>
        {
            var manifestPath = Path.Combine(app.Environment.WebRootPath, "manifest.webmanifest");
            return File.Exists(manifestPath)
                ? Results.File(manifestPath, "application/manifest+json")
                : Results.NotFound();
        });

        app.MapGet("/manifest-punto-venta", (HttpContext httpContext) =>
        {
            var requestedScope = httpContext.Request.Query["start"].ToString();
            var scope = requestedScope.Trim();
            if (string.IsNullOrWhiteSpace(scope)
                || !scope.StartsWith("/", StringComparison.Ordinal)
                || !scope.Contains("/ventas/punto-venta", StringComparison.OrdinalIgnoreCase))
            {
                scope = "/ventas/punto-venta";
            }

            var idPuntoVenta = httpContext.Request.Query["idPuntoVenta"].ToString().Trim();
            var startUrl = $"{scope}/mostrador?directo=1";
            var appId = scope;
            if (int.TryParse(idPuntoVenta, out var parsedId) && parsedId > 0)
            {
                startUrl += $"&idPuntoVenta={parsedId}";
                appId += $"#pdv-{parsedId}";
            }

            return Results.Json(new
            {
                name = "AlfaCore - Punto de Venta",
                short_name = "Punto de Venta",
                description = "Punto de Venta de AlfaCore.",
                id = appId,
                start_url = startUrl,
                scope,
                display = "standalone",
                background_color = "#f6f8fb",
                theme_color = "#1f2937",
                orientation = "any",
                icons = new[]
                {
                    new { src = "/icons/icon-192.png", sizes = "192x192", type = "image/png", purpose = "any" },
                    new { src = "/icons/icon-512.png", sizes = "512x512", type = "image/png", purpose = "any" },
                    new { src = "/icons/maskable-192.png", sizes = "192x192", type = "image/png", purpose = "maskable" },
                    new { src = "/icons/maskable-512.png", sizes = "512x512", type = "image/png", purpose = "maskable" }
                }
            }, contentType: "application/manifest+json");
        });

        app.MapGet("/app.css", () =>
            ResolveStaticAsset("app.css") is { } file
                ? Results.File(file, "text/css; charset=utf-8")
                : Results.NotFound());

        app.MapGet("/theme-overrides.css", () =>
            ResolveStaticAsset("theme-overrides.css") is { } file
                ? Results.File(file, "text/css; charset=utf-8")
                : Results.NotFound());

        app.MapGet("/AlfaCore.styles.css", () =>
            ResolveStaticAsset("AlfaCore.styles.css") is { } file
                ? Results.File(file, "text/css; charset=utf-8")
                : Results.NotFound());

        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();

        // Paquete para el estudio: el zip se arma en disco y se baja con un token de un solo dueño que vence (no pasa por el circuito).
        app.MapGet("/api/estudio/paquete/{token}", (string token, EstudioPaqueteDescargas descargas) =>
            descargas.Obtener(token) is { } z
                ? Results.File(z.Ruta, "application/zip", z.Nombre, enableRangeProcessing: true)
                : Results.NotFound("El paquete venció o no existe. Generalo de nuevo."));

        app.MapGet("/api/costos/importaciones/{batchId:int}/descargar-archivo", async (
            int batchId,
            ICostosService costosSvc,
            CancellationToken ct) =>
        {
            var detail = await costosSvc.GetBatchDetailAsync(batchId, ct);
            if (detail is null) return Results.NotFound();

            var path = detail.Batch.SourceFilePath;
            if (!File.Exists(path)) return Results.NotFound("El archivo ya no existe en el servidor.");

            var ext = Path.GetExtension(path).ToLowerInvariant();
            var contentType = ext == ".xlsx"
                ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
                : "text/plain";

            return Results.File(path, contentType, Path.GetFileName(path));
        });

        app.MapGet("/api/interfaces/adjuntos/{idBase:int}/{idAdjunto:long}", async (
            int idBase,
            long idAdjunto,
            HttpRequest httpRequest,
            IInterfacesService interfacesSvc,
            IInterfacesConfigService interfacesConfigSvc,
            IAppUserSessionService appUserSession,
            ISessionService sessionService,
            ICentralBasesService basesService,
            CancellationToken ct) =>
        {
            // Este endpoint corre fuera del circuito Blazor: no arrastra ni el usuario ni la base activa.
            // Restauramos el usuario desde el token y fijamos/validamos la base pedida antes de leer.
            var token = httpRequest.Query["token"].ToString();
            if (!string.IsNullOrWhiteSpace(token))
                appUserSession.TryRestoreFromToken(token);

            if (!await TryActivateInterfacesBaseAsync(idBase, sessionService, basesService, appUserSession, ct))
                return Results.NotFound();

            var file = await interfacesSvc.GetAttachmentForServeAsync(idAdjunto, ct);
            if (file is null) return Results.NotFound();

            var contentType = string.IsNullOrWhiteSpace(file.MimeType)
                ? "application/octet-stream"
                : file.MimeType;
            // ?ver=1: se sirve "inline" para mostrarlo dentro de un iframe/img (vista previa); sin eso, se descarga.
            var verEnLinea = httpRequest.Query["ver"] == "1";
            if (verEnLinea)
            {
                if (contentType == "application/octet-stream"
                    && new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider().TryGetContentType(file.NombreArchivo, out var inferido))
                    contentType = inferido;
                httpRequest.HttpContext.Response.Headers.ContentDisposition =
                    new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline") { FileNameStar = file.NombreArchivo }.ToString();
            }

            if (file.RutaCompleta.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase))
            {
                var settings = await interfacesConfigSvc.GetUploadSettingsAsync(ct);
#pragma warning disable SYSLIB0014
                var request = (FtpWebRequest)WebRequest.Create(file.RutaCompleta);
                request.Method = WebRequestMethods.Ftp.DownloadFile;
                request.Credentials = new NetworkCredential(settings.FtpUsuario, settings.FtpClave);
                request.UseBinary = true;
                request.UsePassive = settings.FtpModoPasivo;
                request.KeepAlive = false;

                using var response = (FtpWebResponse)await request.GetResponseAsync();
                await using var responseStream = response.GetResponseStream();
                if (responseStream is null)
                    return Results.NotFound("No se pudo abrir el archivo remoto.");

                await using var ms = new MemoryStream();
                await responseStream.CopyToAsync(ms, ct);
#pragma warning restore SYSLIB0014
                return verEnLinea ? Results.File(ms.ToArray(), contentType) : Results.File(ms.ToArray(), contentType, file.NombreArchivo);
            }

            if (!File.Exists(file.RutaCompleta)) return Results.NotFound("El archivo ya no existe en el servidor.");
            return verEnLinea ? Results.File(file.RutaCompleta, contentType) : Results.File(file.RutaCompleta, contentType, file.NombreArchivo);
        });

        app.MapGet("/cotizacion/{idbase:int}/{token}", async (
            int idbase,
            string token,
            ICrmCotizacionService cotizSvc,
            CancellationToken ct) =>
        {
            var html = await cotizSvc.RenderPublicHtmlAsync(idbase, token, ct);
            return html is null
                ? Results.NotFound("La cotización no existe o el enlace expiró.")
                : Results.Content(html, "text/html; charset=utf-8");
        }).AllowAnonymous();

        app.MapGet("/cotizacion-publica/{idbase:int}/{token}", async (
            int idbase,
            string token,
            ICentralBasesService centralBasesSvc,
            ISessionService sessionSvc,
            ICotizacionDocumentService documentSvc,
            CancellationToken ct) =>
        {
            // Misma plantilla/tema/portada/firma que "Descargar PDF" (ver el endpoint .../pdf más
            // abajo) -- antes esta vista usaba un HTML aparte (BuildPublicHtml en CotizacionesService)
            // que no coincidía con el PDF y además mostraba las Observaciones internas en vez de la
            // propuesta. RenderAsync ya resuelve bien ambas cosas.
            var tk = (token ?? string.Empty).Trim();
            if (idbase <= 0 || tk.Length == 0)
                return Results.NotFound("La cotización no existe o el enlace expiró.");

            var baseInfo = await centralBasesSvc.GetByIdAsync(idbase, ct);
            if (baseInfo is null)
                return Results.NotFound("La cotización no existe o el enlace expiró.");

            var connectionString = new SqlConnectionStringBuilder
            {
                DataSource = baseInfo.DbServer,
                InitialCatalog = baseInfo.DbName,
                UserID = baseInfo.DbUser,
                Password = baseInfo.DbPassword,
                TrustServerCertificate = true
            }.ConnectionString;

            long? idVersion;
            await using (var cn = new SqlConnection(connectionString))
            {
                await cn.OpenAsync(ct);
                idVersion = await cn.ExecuteScalarAsync<long?>(new CommandDefinition(
                    "SELECT IdVersion FROM dbo.COT_VERSION WHERE PublicToken = @Token;", new { Token = tk }, cancellationToken: ct));
            }
            if (idVersion is null)
                return Results.NotFound("La cotización no existe o el enlace expiró.");

            sessionSvc.SetWebhookOverride(new SessionDto
            {
                BaseId = baseInfo.IdBase,
                Nombre = baseInfo.Nombre,
                Servidor = baseInfo.DbServer,
                BaseDatos = baseInfo.DbName,
                Usuario = baseInfo.DbUser,
                Password = baseInfo.DbPassword,
                TrustServerCertificate = true
            });

            try
            {
                var result = await documentSvc.RenderAsync(idVersion.Value, uNegocio: null, ct);
                return Results.Content(result.Html, "text/html; charset=utf-8");
            }
            catch (AppUserFacingException)
            {
                return Results.NotFound("La cotización no existe o el enlace expiró.");
            }
        }).AllowAnonymous();

        app.MapGet("/cotizacion-publica/{idbase:int}/{token}/pdf", async (
            int idbase,
            string token,
            ICentralBasesService centralBasesSvc,
            ISessionService sessionSvc,
            ICotizacionDocumentService documentSvc,
            CancellationToken ct) =>
        {
            var tk = (token ?? string.Empty).Trim();
            if (idbase <= 0 || tk.Length == 0)
                return Results.NotFound("La cotización no existe o el enlace expiró.");

            var baseInfo = await centralBasesSvc.GetByIdAsync(idbase, ct);
            if (baseInfo is null)
                return Results.NotFound("La cotización no existe o el enlace expiró.");

            var connectionString = new SqlConnectionStringBuilder
            {
                DataSource = baseInfo.DbServer,
                InitialCatalog = baseInfo.DbName,
                UserID = baseInfo.DbUser,
                Password = baseInfo.DbPassword,
                TrustServerCertificate = true
            }.ConnectionString;

            // El token resuelve el IdVersion con una conexión explícita (todavía no hay ninguna
            // sesión activa para este tenant en este request anónimo); recién después de eso se
            // fuerza esa base como "activa" para que el resto del pipeline (plantillas, logo,
            // firma) la resuelva igual que si fuera un usuario logueado de esa base.
            long? idVersion;
            await using (var cn = new SqlConnection(connectionString))
            {
                await cn.OpenAsync(ct);
                idVersion = await cn.ExecuteScalarAsync<long?>(new CommandDefinition(
                    "SELECT IdVersion FROM dbo.COT_VERSION WHERE PublicToken = @Token;", new { Token = tk }, cancellationToken: ct));
            }
            if (idVersion is null)
                return Results.NotFound("La cotización no existe o el enlace expiró.");

            sessionSvc.SetWebhookOverride(new SessionDto
            {
                BaseId = baseInfo.IdBase,
                Nombre = baseInfo.Nombre,
                Servidor = baseInfo.DbServer,
                BaseDatos = baseInfo.DbName,
                Usuario = baseInfo.DbUser,
                Password = baseInfo.DbPassword,
                TrustServerCertificate = true
            });

            try
            {
                var pdfBytes = await documentSvc.GeneratePdfAsync(idVersion.Value, uNegocio: null, ct);
                return Results.File(pdfBytes, "application/pdf", "cotizacion.pdf");
            }
            catch (AppUserFacingException)
            {
                return Results.NotFound("La cotización no existe o el enlace expiró.");
            }
        }).AllowAnonymous();

        // Píxel de 1x1 embebido en el email (CotizacionesService.BuildEmailHtml) para "abierto
        // (aprox.)" en la pestaña Historial -- NUNCA debe fallar de forma visible: si la base no
        // existe más, o el token ya no está, igual devuelve la imagen (un ícono roto en el email
        // del cliente sería peor que perder ese dato de seguimiento puntual).
        var trackingPixelGif = Convert.FromBase64String("R0lGODlhAQABAAAAACH5BAEKAAEALAAAAAABAAEAAAICTAEAOw==");
        app.MapGet("/cotizacion-email-track/{idbase:int}/{token}", async (
            int idbase,
            string token,
            ICentralBasesService centralBasesSvc,
            ISessionService sessionSvc,
            ICotizacionesService cotizacionesSvc,
            CancellationToken ct) =>
        {
            try
            {
                var baseInfo = await centralBasesSvc.GetByIdAsync(idbase, ct);
                if (baseInfo is not null)
                {
                    sessionSvc.SetWebhookOverride(new SessionDto
                    {
                        BaseId = baseInfo.IdBase,
                        Nombre = baseInfo.Nombre,
                        Servidor = baseInfo.DbServer,
                        BaseDatos = baseInfo.DbName,
                        Usuario = baseInfo.DbUser,
                        Password = baseInfo.DbPassword,
                        TrustServerCertificate = true
                    });
                    await cotizacionesSvc.RegistrarAperturaEmailAsync(token, ct);
                }
            }
            catch
            {
                // Silencioso a propósito -- ver comentario arriba.
            }

            return Results.File(trackingPixelGif, "image/gif");
        }).AllowAnonymous();

        app.MapGet("/api/usuarios/{nombre}/foto", async (
            string nombre,
            IUsuariosService usuariosSvc,
            CancellationToken ct) =>
        {
            var photo = await usuariosSvc.GetPhotoForServeAsync(nombre, ct);
            if (photo is null || !File.Exists(photo.RutaCompleta))
                return Results.NotFound();

            return Results.File(photo.RutaCompleta, photo.MimeType, photo.NombreArchivo);
        });

        app.MapGet("/api/configuracion-general/logo", async (
            IConfiguracionGeneralService configSvc,
            CancellationToken ct) =>
        {
            var bytes = await configSvc.GetLogoBytesAsync(ct);
            return bytes is null || bytes.Length == 0
                ? Results.NotFound()
                : Results.File(bytes, DetectImageMimeType(bytes));
        });

        app.MapGet("/api/documentos/plantillas/{idTemplate:int}/portada", async (
            int idTemplate,
            IDocumentTemplateService templateSvc,
            CancellationToken ct) =>
        {
            var bytes = await templateSvc.GetPortadaImageBytesAsync(idTemplate, ct);
            return bytes is null || bytes.Length == 0
                ? Results.NotFound()
                : Results.File(bytes, "image/jpeg");
        });

        app.MapGet("/api/usuarios/{nombre}/firma", async (
            string nombre,
            IUsuariosService usuariosSvc,
            CancellationToken ct) =>
        {
            var bytes = await usuariosSvc.GetSignatureBytesAsync(nombre, ct);
            return bytes is null || bytes.Length == 0
                ? Results.NotFound()
                : Results.File(bytes, "image/png");
        });

        app.MapGet("/api/catalogos/logo-publico/{idweb}", async (
            string idweb,
            int? idbase,
            IInterfacesCatalogosService catalogosSvc,
            ICentralBasesService centralBasesSvc,
            ISessionService sessionSvc,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var resolvedBaseId = idbase ?? ResolveSqlSessionBaseId(httpContext.Request.Cookies["AlfaCore.SqlSessionId"]);
            if (resolvedBaseId is > 0)
            {
                var routeBase = await centralBasesSvc.GetByIdAsync(resolvedBaseId.Value, ct);
                if (routeBase is not null)
                {
                    sessionSvc.SetWebhookOverride(new SessionDto
                    {
                        Id = Guid.Parse($"00000000-0000-0000-0000-{routeBase.IdBase:000000000000}"),
                        BaseId = routeBase.IdBase,
                        Nombre = routeBase.Nombre,
                        Servidor = routeBase.DbServer,
                        BaseDatos = routeBase.DbName,
                        Usuario = routeBase.DbUser,
                        Password = routeBase.DbPassword,
                        TrustServerCertificate = true,
                        Activa = true
                    });
                }
            }

            var logo = await catalogosSvc.GetPublicLogoForServeAsync(idweb, ct);
            if (logo is null || !File.Exists(logo.RutaCompleta))
                return Results.NotFound();

            httpContext.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate, max-age=0";
            httpContext.Response.Headers.Pragma = "no-cache";
            return Results.File(logo.RutaCompleta, logo.MimeType, logo.NombreArchivo);
        }).AllowAnonymous();

        app.MapGet("/api/catalogos/imagen-articulo/{idCliente}/{idArticulo}", async (
            string idCliente,
            string idArticulo,
            int? idbase,
            bool? thumb,
            bool? forzar,
            IArticuloImagenFtpService imagenSvc,
            ICentralBasesService centralBasesSvc,
            ISessionService sessionSvc,
            IInterfacesCatalogosService catalogosSvc,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            // forzar=true viene de CatalogosCatalogoItemDto.ImagenModificada (V_MA_ARTICULOS.ModificoImagen):
            // el artículo tiene una imagen nueva y no hay que confiar en lo que ya esté cacheado
            // localmente, por si thumbs4 todavía no se regeneró con la versión nueva.
            var imagen = await imagenSvc.ObtenerImagenAsync(idCliente, idbase, idArticulo, thumb == true, forzar == true, ct);
            if (imagen is null || !File.Exists(imagen.RutaCompleta))
            {
                // Los artículos sin imagen son habituales: el browser no debe volver a pedirlos en
                // cada visita. Plazo corto porque, al subir una imagen, el artículo queda con
                // ModificoImagen (URL con forzar=true, otra clave de caché) y se corrige solo.
                httpContext.Response.Headers.CacheControl = forzar == true
                    ? "no-store, no-cache, must-revalidate, max-age=0"
                    : "public, max-age=120";
                return Results.NotFound();
            }

            if (forzar == true && idbase is > 0)
            {
                // Se sirvió con éxito la imagen forzada: apagar la marca para que el próximo pedido
                // de este artículo vuelva a usar el caché normal. Este endpoint es un request
                // anónimo aparte del circuito Blazor (no hereda ninguna sesión activa), así que
                // primero hay que activar la conexión de esta base — mismo mecanismo que el
                // endpoint de PDF (ver TryResolveWebhookTenantAsync más abajo).
                var routeBase = await centralBasesSvc.GetByIdAsync(idbase.Value, ct);
                if (routeBase is not null)
                {
                    sessionSvc.SetWebhookOverride(new SessionDto
                    {
                        Id = Guid.Parse($"00000000-0000-0000-0000-{routeBase.IdBase:000000000000}"),
                        BaseId = routeBase.IdBase,
                        Nombre = routeBase.Nombre,
                        Servidor = routeBase.DbServer,
                        BaseDatos = routeBase.DbName,
                        Usuario = routeBase.DbUser,
                        Password = routeBase.DbPassword,
                        TrustServerCertificate = true,
                        Activa = true
                    });

                    await catalogosSvc.ClearImagenModificadaAsync(idArticulo, ct);
                }
            }

            httpContext.Response.Headers.CacheControl = forzar == true
                ? "no-store, no-cache, must-revalidate, max-age=0"
                : "public, max-age=86400";
            return Results.File(imagen.RutaCompleta, imagen.MimeType);
        }).AllowAnonymous();

        // Endpoint legacy: se mantiene por compatibilidad, pero redirige al link público seguro
        // de ALFA_PUBLIC_LINK. Así no se sirve el PDF directamente con IdBase/IdInsert
        // predecibles; si no se puede resolver el link seguro, se responde 404.
        app.MapGet("/api/catalogos/{idInsert:int}/pdf", async (
            int idInsert,
            string? idweb,
            int? idbase,
            string? vista,
            IInterfacesCatalogosService catalogosSvc,
            IPuntoVentaService puntoVentaSvc,
            ICatalogoPublicoPdfService pdfSvc,
            ICentralBasesService centralBasesSvc,
            ICentralPublicLinkService publicLinkSvc,
            ISessionService sessionSvc,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var resolvedBaseId = idbase ?? ResolveSqlSessionBaseId(httpContext.Request.Cookies["AlfaCore.SqlSessionId"]);
            if (resolvedBaseId is not > 0)
                return Results.NotFound();

            var routeBase = await centralBasesSvc.GetByIdAsync(resolvedBaseId.Value, ct);
            if (routeBase is null)
                return Results.NotFound();

            sessionSvc.SetWebhookOverride(new SessionDto
            {
                Id = Guid.Parse($"00000000-0000-0000-0000-{routeBase.IdBase:000000000000}"),
                BaseId = routeBase.IdBase,
                Nombre = routeBase.Nombre,
                Servidor = routeBase.DbServer,
                BaseDatos = routeBase.DbName,
                Usuario = routeBase.DbUser,
                Password = routeBase.DbPassword,
                TrustServerCertificate = true,
                Activa = true
            });

            if (string.IsNullOrWhiteSpace(idweb))
                return await GenerarPdfCatalogoAsync(idInsert, idweb, vista, resolvedBaseId, catalogosSvc, puntoVentaSvc, pdfSvc, ct);

            var link = await publicLinkSvc.GetOrCreateAsync(idweb, routeBase.IdBase, PublicLinkTipos.Catalogo, idInsert, null, ct);
            var target = $"/api/catalogos/public/{Uri.EscapeDataString(idweb)}/{Uri.EscapeDataString(link.RouteSegment)}/pdf";
            if (!string.IsNullOrWhiteSpace(vista))
                target += $"?vista={Uri.EscapeDataString(vista)}";

            return Results.Redirect(target);
        }).AllowAnonymous();

        // Ruta segura: el token (ALFA_PUBLIC_LINK, Tipo=CATALOGO) es la única fuente de verdad para
        // resolver IdBase/IdReferencia — nunca se acepta idbase del browser. Mismo esquema de
        // resolución que /{idweb}/catalogo/{token} (CatalogoPublico.razor). Cualquier token
        // inválido, de otro tipo, de otro idweb, inactivo o vencido responde 404 sin distinguir motivo.
        app.MapGet("/api/catalogos/public/{idweb}/{token}/pdf", async (
            string idweb,
            string token,
            string? vista,
            IInterfacesCatalogosService catalogosSvc,
            IPuntoVentaService puntoVentaSvc,
            ICatalogoPublicoPdfService pdfSvc,
            ICentralBasesService centralBasesSvc,
            ICentralPublicLinkService publicLinkSvc,
            ISessionService sessionSvc,
            ICatalogoClienteLinkService clienteLinkSvc,
            HttpRequest request,
            CancellationToken ct) =>
        {
            var link = await publicLinkSvc.ResolveAsync(idweb, PublicLinkTipos.Catalogo, token, ct);
            if (link is null)
                return Results.NotFound();

            var routeBase = await centralBasesSvc.GetByIdAsync(link.IdBase, ct);
            if (routeBase is null)
                return Results.NotFound();

            sessionSvc.SetWebhookOverride(new SessionDto
            {
                Id = Guid.Parse($"00000000-0000-0000-0000-{routeBase.IdBase:000000000000}"),
                BaseId = routeBase.IdBase,
                Nombre = routeBase.Nombre,
                Servidor = routeBase.DbServer,
                BaseDatos = routeBase.DbName,
                Usuario = routeBase.DbUser,
                Password = routeBase.DbPassword,
                TrustServerCertificate = true,
                Activa = true
            });

            // Misma identidad que la página: credencial personal "?c=" validada con el alcance del
            // link ya resuelto (base, idweb, catálogo). Inválida/ausente → PDF anónimo.
            var credencial = request.Query[CatalogoClienteLinkService.QueryParameter].ToString();
            var clienteIdentificado = string.IsNullOrWhiteSpace(credencial)
                ? null
                : await clienteLinkSvc.ValidarCredencialAsync(credencial, idweb, link.IdBase, link.IdReferencia, ct);

            return await GenerarPdfCatalogoAsync(link.IdReferencia, idweb, vista, link.IdBase, catalogosSvc, puntoVentaSvc, pdfSvc, ct,
                visitanteIdentificado: clienteIdentificado is not null);
        }).AllowAnonymous();

        async Task<(bool Ok, string CodigoCliente, string NombreCliente, string NombreEmpresa, byte[]? LogoBytes, IResult? Error)> ResolvePortalClienteExportContextAsync(
            HttpRequest request,
            CatalogosClienteSessionStore clienteSessionStore,
            ICentralBasesService centralBasesSvc,
            ISessionService sessionSvc,
            IInterfacesCatalogosService catalogosSvc,
            CancellationToken ct)
        {
            var token = request.Query["token"].ToString().Trim();
            if (string.IsNullOrWhiteSpace(token) || !clienteSessionStore.TryGet(token, out var cliente) || cliente is null)
                return (false, "", "", "", null, Results.Unauthorized());

            var idweb = request.Query["idweb"].ToString();
            var idbase = int.TryParse(request.Query["idbase"], out var parsedIdBase) ? parsedIdBase : (int?)null;
            idbase ??= cliente.IdBase > 0 ? cliente.IdBase : null;
            if (string.IsNullOrWhiteSpace(idweb))
                idweb = cliente.IdWeb;

            if (idbase is > 0)
            {
                var routeBase = await centralBasesSvc.GetByIdAsync(idbase.Value, ct);
                if (routeBase is not null)
                {
                    sessionSvc.SetWebhookOverride(new SessionDto
                    {
                        Id = Guid.Parse($"00000000-0000-0000-0000-{routeBase.IdBase:000000000000}"),
                        BaseId = routeBase.IdBase,
                        Nombre = routeBase.Nombre,
                        Servidor = routeBase.DbServer,
                        BaseDatos = routeBase.DbName,
                        Usuario = routeBase.DbUser,
                        Password = routeBase.DbPassword,
                        TrustServerCertificate = true,
                        Activa = true
                    });
                }
            }

            var branding = await catalogosSvc.GetPublicIdentityAsync(idweb, ct);
            var nombreEmpresa = string.IsNullOrWhiteSpace(branding.NombreVisible)
                ? (string.IsNullOrWhiteSpace(branding.NombreFallback) ? "Alfa Gestión" : branding.NombreFallback.Trim())
                : branding.NombreVisible.Trim();

            byte[]? logoBytes = null;
            try
            {
                var logo = await catalogosSvc.GetPublicLogoForServeAsync(idweb, ct);
                if (logo is not null && File.Exists(logo.RutaCompleta))
                    logoBytes = await File.ReadAllBytesAsync(logo.RutaCompleta, ct);
            }
            catch
            {
            }

            return (true, cliente.CodigoCliente, cliente.RazonSocial, nombreEmpresa, logoBytes, null);
        }

        app.MapGet("/api/portal-cliente/lista-precios/excel", async (
            HttpRequest request,
            CatalogosClienteSessionStore clienteSessionStore,
            ICentralBasesService centralBasesSvc,
            ISessionService sessionSvc,
            IInterfacesCatalogosService catalogosSvc,
            IListaPreciosClienteService listaPreciosSvc,
            ListaPreciosClienteExcelExporter exporter,
            CancellationToken ct) =>
        {
            var contexto = await ResolvePortalClienteExportContextAsync(request, clienteSessionStore, centralBasesSvc, sessionSvc, catalogosSvc, ct);
            if (!contexto.Ok)
                return contexto.Error!;

            var texto = request.Query["texto"].ToString();
            var agrupar = request.Query["agrupar"].ToString();

            var resultado = await listaPreciosSvc.ObtenerParaExportarAsync(new ListaPreciosBusquedaFiltroDto
            {
                CodigoCliente = contexto.CodigoCliente,
                Texto = string.IsNullOrWhiteSpace(texto) ? null : texto.Trim(),
                AgruparPor = agrupar
            }, ct);

            var bytes = exporter.Exportar(resultado.Articulos, resultado.Resolucion, contexto.NombreEmpresa, contexto.NombreCliente, texto, agrupar, resultado.Truncado);
            return Results.File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", ListaPreciosClienteExcelExporter.NombreArchivo());
        }).AllowAnonymous();

        app.MapGet("/api/portal-cliente/lista-precios/pdf", async (
            HttpRequest request,
            CatalogosClienteSessionStore clienteSessionStore,
            ICentralBasesService centralBasesSvc,
            ISessionService sessionSvc,
            IInterfacesCatalogosService catalogosSvc,
            IListaPreciosClienteService listaPreciosSvc,
            IListaPreciosClientePdfService pdfSvc,
            CancellationToken ct) =>
        {
            var contexto = await ResolvePortalClienteExportContextAsync(request, clienteSessionStore, centralBasesSvc, sessionSvc, catalogosSvc, ct);
            if (!contexto.Ok)
                return contexto.Error!;

            var texto = request.Query["texto"].ToString();
            var agrupar = request.Query["agrupar"].ToString();

            var resultado = await listaPreciosSvc.ObtenerParaExportarAsync(new ListaPreciosBusquedaFiltroDto
            {
                CodigoCliente = contexto.CodigoCliente,
                Texto = string.IsNullOrWhiteSpace(texto) ? null : texto.Trim(),
                AgruparPor = agrupar
            }, ct);

            var pdfBytes = pdfSvc.GenerarPdf(resultado.Articulos, resultado.Resolucion, contexto.LogoBytes, contexto.NombreEmpresa, contexto.NombreCliente, agrupar, resultado.Truncado);
            return Results.File(pdfBytes, "application/pdf", "lista-precios.pdf");
        }).AllowAnonymous();

        app.MapPost("/v1/process", async (HttpRequest request, IIaBackendProxyService iaBackendSvc, CancellationToken ct) =>
        {
            using var reader = new StreamReader(request.Body);
            var body = await reader.ReadToEndAsync(ct);
            var outcome = await iaBackendSvc.ProcessAsync(
                body,
                request.Headers["X-IA-Client-Id"].ToString(),
                request.Headers["X-IA-Timestamp"].ToString(),
                request.Headers["X-IA-Nonce"].ToString(),
                request.Headers["X-IA-Signature"].ToString(),
                ct);
            return Results.Json(outcome.Body, statusCode: outcome.StatusCode);
        }).AllowAnonymous();

        app.MapPost("/v1/credentials", async (HttpRequest request, IIaBackendProxyService iaBackendSvc, CancellationToken ct) =>
        {
            using var reader = new StreamReader(request.Body);
            var body = await reader.ReadToEndAsync(ct);
            string licencia;
            try
            {
                using var doc = JsonDocument.Parse(body);
                licencia = doc.RootElement.TryGetProperty("licenciaPrincipal", out var el) && el.ValueKind == JsonValueKind.String
                    ? el.GetString() ?? string.Empty
                    : string.Empty;
            }
            catch (JsonException)
            {
                return Results.Json(new { ok = false, error = "invalid_json_body" }, statusCode: 400);
            }

            var outcome = await iaBackendSvc.ResolveCredentialsAsync(licencia, ct);
            return Results.Json(outcome.Body, statusCode: outcome.StatusCode);
        }).AllowAnonymous();

        app.MapGet("/api/portal-cliente/cuenta-corriente/excel", async (
            HttpRequest request,
            CatalogosClienteSessionStore clienteSessionStore,
            ICentralBasesService centralBasesSvc,
            ISessionService sessionSvc,
            IInterfacesCatalogosService catalogosSvc,
            IPortalClienteService portalClienteSvc,
            PortalClienteCuentaCorrienteExcelExporter exporter,
            CancellationToken ct) =>
        {
            var contexto = await ResolvePortalClienteExportContextAsync(request, clienteSessionStore, centralBasesSvc, sessionSvc, catalogosSvc, ct);
            if (!contexto.Ok)
                return contexto.Error!;

            var fechaDesde = DateTime.TryParse(request.Query["desde"], out var desdeParsed) ? desdeParsed.Date : (DateTime?)null;
            var fechaHasta = DateTime.TryParse(request.Query["hasta"], out var hastaParsed) ? hastaParsed.Date : (DateTime?)null;
            var ocultarSaldoCero = string.Equals(request.Query["ocultarSaldoCero"], "true", StringComparison.OrdinalIgnoreCase);
            var sortBy = request.Query["sortBy"].ToString();
            var sortDescending = !string.Equals(request.Query["sortDesc"], "false", StringComparison.OrdinalIgnoreCase);

            var estado = await portalClienteSvc.GetEstadoCuentaAsync(new PortalClienteEstadoCuentaFiltroDto
            {
                CodigoCliente = contexto.CodigoCliente,
                FechaDesde = fechaDesde,
                FechaHasta = fechaHasta,
                OcultarSaldoCero = ocultarSaldoCero
            }, ct);

            var bytes = exporter.Exportar(estado.Movimientos, contexto.NombreEmpresa, contexto.NombreCliente, fechaDesde, fechaHasta, sortBy, sortDescending);
            return Results.File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", PortalClienteCuentaCorrienteExcelExporter.NombreArchivo());
        }).AllowAnonymous();

        app.MapGet("/api/portal-cliente/pedidos/excel", async (
            HttpRequest request,
            CatalogosClienteSessionStore clienteSessionStore,
            ICentralBasesService centralBasesSvc,
            ISessionService sessionSvc,
            IInterfacesCatalogosService catalogosSvc,
            IPortalClienteService portalClienteSvc,
            PortalClientePedidosExcelExporter exporter,
            CancellationToken ct) =>
        {
            var contexto = await ResolvePortalClienteExportContextAsync(request, clienteSessionStore, centralBasesSvc, sessionSvc, catalogosSvc, ct);
            if (!contexto.Ok) return contexto.Error!;
            DateTime? desde = DateTime.TryParse(request.Query["desde"], out var d) ? d.Date : null;
            DateTime? hasta = DateTime.TryParse(request.Query["hasta"], out var h) ? h.Date : null;
            var pedidos = new List<PortalClientePedidoResumenDto>();
            var pagina = 1;
            PagedResult<PortalClientePedidoResumenDto> page;
            do
            {
                page = await portalClienteSvc.GetPedidosClienteAsync(new PortalClientePedidosFiltroDto
                {
                    CodigoCliente = contexto.CodigoCliente, FechaDesde = desde, FechaHasta = hasta,
                    Numero = request.Query["numero"].ToString(), PageNumber = pagina++, PageSize = 50
                }, ct);
                pedidos.AddRange(page.Items);
            }
            while (page.HasNext);
            var bytes = exporter.Exportar(pedidos, contexto.NombreEmpresa, contexto.NombreCliente, desde, hasta);
            return Results.File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", PortalClientePedidosExcelExporter.NombreArchivo());
        }).AllowAnonymous();

        app.MapPost("/api/portal-cliente/invitaciones", async (
            HttpRequest request,
            PortalClienteInvitacionApiRequestDto invitationRequest,
            IConfiguration config,
            ICentralBasesService centralBasesSvc,
            ICentralClientesService centralClientesSvc,
            ISessionService sessionSvc,
            IPortalClienteInvitacionService invitacionSvc,
            IAppEventService appEvents,
            CancellationToken ct) =>
        {
            var idWeb = (invitationRequest.IdWeb ?? string.Empty).Trim();
            var codigoCliente = (invitationRequest.IdCliente ?? string.Empty).Trim();
            var email = (invitationRequest.Email ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(idWeb) || invitationRequest.IdBase <= 0
                || string.IsNullOrWhiteSpace(codigoCliente) || string.IsNullOrWhiteSpace(email))
            {
                return Results.Json(
                    new PortalClienteInvitacionApiResultDto { Mensaje = "idWeb, idBase, idCliente y email son obligatorios." },
                    statusCode: StatusCodes.Status400BadRequest);
            }

            if (!System.Net.Mail.MailAddress.TryCreate(email, out var parsedEmail)
                || !string.Equals(parsedEmail.Address, email, StringComparison.OrdinalIgnoreCase))
            {
                return Results.Json(
                    new PortalClienteInvitacionApiResultDto { Email = email, Mensaje = "El email no es válido." },
                    statusCode: StatusCodes.Status400BadRequest);
            }

            try
            {
                var baseInfo = await centralBasesSvc.GetByIdAsync(invitationRequest.IdBase, ct);
                if (baseInfo is null)
                {
                    return Results.Json(
                        new PortalClienteInvitacionApiResultDto { Email = email, Mensaje = "No existe el idBase indicado." },
                        statusCode: StatusCodes.Status404NotFound);
                }

                var centralCliente = await centralClientesSvc.GetByIdClienteAsync(baseInfo.IdCliente, ct);
                if (centralCliente is null
                    || !string.Equals(centralCliente.IdWeb.Trim(), idWeb, StringComparison.OrdinalIgnoreCase))
                {
                    return Results.Json(
                        new PortalClienteInvitacionApiResultDto { Email = email, Mensaje = "idWeb e idBase no pertenecen a la misma empresa." },
                        statusCode: StatusCodes.Status400BadRequest);
                }

                sessionSvc.SetWebhookOverride(new SessionDto
                {
                    Id = Guid.Parse($"00000000-0000-0000-0000-{baseInfo.IdBase:000000000000}"),
                    BaseId = baseInfo.IdBase,
                    Nombre = baseInfo.Nombre,
                    Servidor = baseInfo.DbServer,
                    BaseDatos = baseInfo.DbName,
                    Usuario = baseInfo.DbUser,
                    Password = baseInfo.DbPassword,
                    TrustServerCertificate = true,
                    Activa = true
                });

                var urlPortal = BuildAbsolutePublicUrl(
                    request,
                    config,
                    $"/{Uri.EscapeDataString(idWeb)}/{invitationRequest.IdBase}/portal-cliente");
                var urlRestablecer = $"{urlPortal.TrimEnd('/')}/restablecer-clave";
                var emailEnviado = await invitacionSvc.EnviarInvitacionAsync(
                    new PortalClienteInvitacionRequestDto
                    {
                        CodigoCliente = codigoCliente,
                        EmailDestino = email,
                        IdWeb = idWeb,
                        IdBase = invitationRequest.IdBase,
                        UrlPortal = urlPortal,
                        UrlBaseRestablecer = urlRestablecer
                    },
                    "API:PortalClienteInvitacion",
                    ct);

                return Results.Ok(new PortalClienteInvitacionApiResultDto
                {
                    Enviado = true,
                    Email = emailEnviado,
                    Mensaje = "Invitación enviada correctamente."
                });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Json(
                    new PortalClienteInvitacionApiResultDto { Email = email, Mensaje = ex.Message },
                    statusCode: StatusCodes.Status400BadRequest);
            }
            catch (Exception ex)
            {
                var incidentId = await appEvents.LogErrorAsync(
                    "PortalClienteInvitacion",
                    "ApiEnviarInvitacion",
                    ex,
                    "No se pudo procesar la invitación externa.",
                    null,
                    AppEventSeverity.Error,
                    ct);
                return Results.Json(
                    new PortalClienteInvitacionApiResultDto
                    {
                        Email = email,
                        Mensaje = $"No se pudo enviar la invitación. Incidente: {incidentId}"
                    },
                    statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        app.MapGet("/api/datos-cliente", async (
            string? idCliente,
            string? licenciaPrincipal,
            string? nombreBase,
            ICentralClientesService centralClientesSvc,
            ICentralBasesService centralBasesSvc,
            CancellationToken ct) =>
        {
            var codigoCliente = (idCliente ?? string.Empty).Trim();
            var licencia = (licenciaPrincipal ?? string.Empty).Trim();
            var baseSolicitada = (nombreBase ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(codigoCliente) || string.IsNullOrWhiteSpace(licencia)
                || string.IsNullOrWhiteSpace(baseSolicitada))
                return Results.BadRequest(new { ok = false, mensaje = "idCliente, licenciaPrincipal y nombreBase son obligatorios." });

            var clientePorId = await centralClientesSvc.GetByIdClienteAsync(codigoCliente, ct);
            var clientePorLicencia = await centralClientesSvc.GetByLicenciaPrincipalAsync(licencia, ct);
            if (clientePorId is null || clientePorLicencia is null
                || !string.Equals(clientePorId.IdCliente.Trim(), clientePorLicencia.IdCliente.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return Results.NotFound(new { ok = false, mensaje = "idCliente y licenciaPrincipal no corresponden al mismo cliente." });
            }

            var todasLasBases = await centralBasesSvc.GetByClienteAsync(clientePorId.IdCliente, ct: ct);
            var bases = todasLasBases
                .Where(baseInfo => string.Equals(baseInfo.Nombre.Trim(), baseSolicitada, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (bases.Length == 0)
            {
                bases = todasLasBases
                    .Where(baseInfo => baseInfo.Nombre.Contains(baseSolicitada, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
            }
            if (bases.Length == 0)
                return Results.NotFound(new { ok = false, mensaje = "El cliente no tiene una base con el nombre indicado." });

            var baseSeleccionada = bases[0];

            return Results.Ok(new PortalClienteDatosApiResultDto
            {
                IdCliente = clientePorId.IdCliente.Trim(),
                IdWeb = clientePorId.IdWeb.Trim(),
                IdBase = baseSeleccionada.IdBase,
                NombreBase = baseSeleccionada.Nombre.Trim(),
                Bases = bases.Select(static baseInfo => new PortalClienteBaseApiDto
                {
                    IdBase = baseInfo.IdBase,
                    Nombre = baseInfo.Nombre.Trim()
                }).ToArray()
            });
        });

        static int? ResolveSqlSessionBaseId(string? sessionIdCookie)
        {
            if (string.IsNullOrWhiteSpace(sessionIdCookie))
                return null;

            if (!Guid.TryParse(sessionIdCookie, out var sessionId))
                return null;

            var bytes = sessionId.ToByteArray();
            var baseId = BitConverter.ToInt32(bytes, 0);
            return baseId > 0 ? baseId : null;
        }

        app.MapGet("/api/punto-venta/articulos/{idArticulo}/imagen", async (
            string idArticulo,
            IPuntoVentaService puntoVentaSvc,
            CancellationToken ct) =>
        {
            var image = await puntoVentaSvc.GetArticleImageForServeAsync(idArticulo, ct);
            if (image is null || !File.Exists(image.RutaCompleta))
                return Results.NotFound();

            return Results.File(image.RutaCompleta, image.MimeType, image.NombreArchivo);
        });

        app.MapGet("/api/base-maestra/imagen-preview", async (
            string src,
            string? idCliente,
            int? idBase,
            IBaseMaestraImagenService baseMaestraImagenSvc,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var preview = await baseMaestraImagenSvc.ObtenerPreviewAsync(src, idCliente, idBase, ct);
            if (preview is null || !File.Exists(preview.RutaCompleta))
                return Results.NotFound();

            httpContext.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate, max-age=0";
            httpContext.Response.Headers.Pragma = "no-cache";
            return Results.File(preview.RutaCompleta, preview.MimeType);
        }).AllowAnonymous();

        app.MapGet("/api/base-maestra/imagen-preview/{codigo}", async (
            string codigo,
            string? idCliente,
            int? idBase,
            IBaseMaestraImagenService baseMaestraImagenSvc,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var preview = await baseMaestraImagenSvc.ObtenerPreviewDesdeCodigoAsync(codigo, idCliente, idBase, ct);
            if (preview is null || !File.Exists(preview.RutaCompleta))
                return Results.NotFound();

            httpContext.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate, max-age=0";
            httpContext.Response.Headers.Pragma = "no-cache";
            return Results.File(preview.RutaCompleta, preview.MimeType);
        }).AllowAnonymous();

        app.MapGet("/api/base-maestra/diagnostico-imagen", async (
            string idArticulo,
            string? ean,
            string? descripcion,
            string? idCliente,
            int? idBase,
            bool forceRefresh,
            IBaseMaestraImagenService baseMaestraImagenSvc,
            IPuntoVentaService puntoVentaSvc,
            CancellationToken ct) =>
        {
            var origen = new BaseMaestraImagenOrigenDto
            {
                IdArticulo = idArticulo ?? string.Empty,
                CodigoBarra = ean ?? string.Empty,
                DescripcionArticulo = descripcion ?? string.Empty
            };

            var resultado = await baseMaestraImagenSvc.ConsultarArticuloAsync(origen, idCliente, idBase, ct, forceRefresh);
            var imagenActual = await puntoVentaSvc.GetArticleImageForServeAsync(origen.IdArticulo, ct);
            return Results.Json(new
            {
                resultado,
                imagenActual = new
                {
                    existe = imagenActual is not null,
                    rutaCompleta = imagenActual?.RutaCompleta ?? string.Empty,
                    nombreArchivo = imagenActual?.NombreArchivo ?? string.Empty,
                    mimeType = imagenActual?.MimeType ?? string.Empty
                }
            });
        }).AllowAnonymous();

        // Buscador de imagen "todo en uno" para clientes externos (ej. VB6, FrmCatalogoImagenes):
        // igual que imagen-preview/{codigo}, pero sin exigir codigo de barras (busca por
        // descripcion si no hay EAN) y con el fallback de busqueda en Google, no solo Base
        // Maestra. Devuelve directamente los bytes de la imagen (404 si no encontro nada).
        app.MapGet("/api/base-maestra/buscar-imagen-catalogo", async (
            string? idArticulo,
            string? ean,
            string? descripcion,
            IBaseMaestraImagenService baseMaestraImagenSvc,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var resultado = await baseMaestraImagenSvc.BuscarImagenCatalogoAsync(idArticulo ?? "", ean ?? "", descripcion ?? "", ct);
            if (resultado is null || !File.Exists(resultado.RutaCompleta))
                return Results.NotFound();

            httpContext.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate, max-age=0";
            httpContext.Response.Headers.Pragma = "no-cache";
            return Results.File(resultado.RutaCompleta, resultado.MimeType);
        }).AllowAnonymous();

        app.MapGet("/api/comprobantes/{tc}/{idComprobante}", async (
            string tc,
            string idComprobante,
            int? idComplemento,
            IComprobanteViewerService comprobanteViewerSvc,
            CancellationToken ct) =>
        {
            var dto = await comprobanteViewerSvc.GetAsync(tc, idComprobante, idComplemento ?? 0, ct);
            return dto is null ? Results.NotFound() : Results.Ok(dto);
        });

        app.MapGet("/api/comprobantes/{tc}/{idComprobante}/documentos", async (
            string tc,
            string idComprobante,
            int? idComplemento,
            string documento,
            IComprobanteViewerService comprobanteViewerSvc,
            CancellationToken ct) =>
        {
            var file = await comprobanteViewerSvc.GetDocumentoArchivoAsync(tc, idComprobante, idComplemento ?? 0, documento, ct);
            if (file is null) return Results.NotFound();
            return Results.File(file.RutaCompleta, file.MimeType, file.NombreArchivo);
        });

        // PDF generado en servidor con los datos actuales del comprobante y la plantilla activa.
        // La app móvil no necesita sincronizar CORE_DocumentTemplate: cada pedido vuelve a resolver
        // la plantilla de la unidad de negocio antes de generar el archivo.
        app.MapGet("/api/comprobantes/{tc}/{idComprobante}/pdf", async (
            HttpRequest request,
            string tc,
            string idComprobante,
            ICargaComprobantesService comprobantes,
            AlfaGoApiSessionResolver alfaGoSession,
            IAppEventService events,
            CancellationToken ct) =>
        {
            var authorization = request.Headers.Authorization.ToString();
            if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                var session = await alfaGoSession.ActivateAsync(authorization[7..], request.Path, tc, idComprobante, ct);
                if (!session.Ok)
                {
                    var status = session.Code is "PERMISO_DENEGADO" or "BASE_NO_HABILITADA" or "BASE_SIN_CONFIGURAR"
                        ? StatusCodes.Status403Forbidden
                        : session.Code is "SERVICIO_NO_DISPONIBLE" or "SERVICIO_NO_CONFIGURADO"
                            ? StatusCodes.Status503ServiceUnavailable
                            : StatusCodes.Status401Unauthorized;
                    return Results.Json(new { ok = false, error = session.Code, message = session.Message, correlationId = session.CorrelationId }, statusCode: status);
                }
            }

            try
            {
                var bytes = await comprobantes.GetPdfComprobanteAsync(tc, idComprobante, ct);
                var nombre = $"{tc.Trim()}-{idComprobante.Trim()}.pdf";
                return Results.File(bytes, "application/pdf", nombre);
            }
            catch (CargaComprobantesReglaException ex)
            {
                var noEncontrado = ex.Message.Contains("No se encontró el comprobante", StringComparison.OrdinalIgnoreCase);
                var incident = await events.LogErrorAsync("Comprobantes", "PdfApi", ex,
                    noEncontrado ? "No se encontró el comprobante solicitado." : "La operación de PDF no está permitida.",
                    new { Tc = tc, IdComprobante = idComprobante }, ct: ct);
                return Results.Json(new
                {
                    ok = false,
                    error = noEncontrado ? "COMPROBANTE_NO_ENCONTRADO" : "OPERACION_NO_PERMITIDA",
                    message = ex.Message,
                    correlationId = incident
                }, statusCode: noEncontrado ? StatusCodes.Status404NotFound : StatusCodes.Status403Forbidden);
            }
            catch (AppUserFacingException ex)
            {
                return Results.Json(new { ok = false, error = "ERROR_GENERANDO_PDF", message = ex.UserMessage, correlationId = ex.ErrorCode },
                    statusCode: StatusCodes.Status500InternalServerError);
            }
            catch (Exception ex)
            {
                var incident = await events.LogErrorAsync("Comprobantes", "PdfApi", ex,
                    "No se pudo generar el PDF del comprobante.", new { Tc = tc, IdComprobante = idComprobante }, ct: ct);
                return Results.Json(new { ok = false, error = "ERROR_GENERANDO_PDF", message = "No se pudo generar el PDF del comprobante.", correlationId = incident },
                    statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        // Puente servidor-servidor para wsAlfa. wsAlfa autentica al usuario y la licencia;
        // AlfaCore valida la X-Api-Key, resuelve la base indicada y reutiliza el mismo
        // FacturaDocumentService que usa el diseñador y la vista previa.
        app.MapGet("/api/comprobantes/pdf", async (
            HttpRequest request,
            string? tc,
            string? idComprobante,
            string? comprobante,
            string? licenciaPrincipal,
            string? nombreBase,
            IConfiguration config,
            AlfaGoServerPdfContextService pdfContext,
            IFacturaDocumentService documents,
            IAppEventService events,
            CancellationToken ct) =>
        {
            var configuredKey = config["BackupStatus:ApiKey"]?.Trim() ?? string.Empty;
            if (configuredKey.Length == 0)
                return Results.Json(new { ok = false, error = "SERVICIO_NO_CONFIGURADO", message = "AlfaCore no tiene configurada la clave de API." }, statusCode: StatusCodes.Status500InternalServerError);
            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(request.Headers["X-Api-Key"].ToString()),
                    Encoding.UTF8.GetBytes(configuredKey)))
                return Results.Json(new { ok = false, error = "API_KEY_INVALIDA", message = "La clave de API no es válida." }, statusCode: StatusCodes.Status401Unauthorized);

            var tipo = (tc ?? string.Empty).Trim();
            var id = (idComprobante ?? string.Empty).Trim();
            if (tipo.Length == 0 && id.Length == 0 && !string.IsNullOrWhiteSpace(comprobante))
            {
                var separador = comprobante.IndexOf('/');
                if (separador > 0 && separador == comprobante.LastIndexOf('/'))
                {
                    tipo = comprobante[..separador].Trim();
                    id = comprobante[(separador + 1)..].Trim();
                }
            }

            if (tipo.Length is 0 or > 4 || id.Length is 0 or > 20
                || !Regex.IsMatch(tipo, "^[A-Za-z0-9]+$", RegexOptions.CultureInvariant)
                || !Regex.IsMatch(id, "^[A-Za-z0-9]+$", RegexOptions.CultureInvariant)
                || string.IsNullOrWhiteSpace(licenciaPrincipal)
                || string.IsNullOrWhiteSpace(nombreBase))
                return Results.Json(new { ok = false, error = "DATOS_INVALIDOS", message = "Informá un comprobante, licenciaPrincipal y nombreBase válidos." }, statusCode: StatusCodes.Status400BadRequest);

            try
            {
                if (!await pdfContext.ActivateAsync(licenciaPrincipal.Trim(), nombreBase.Trim(), ct))
                    return Results.Json(new { ok = false, error = "BASE_NO_ENCONTRADA", message = "La licencia o la base no están autorizadas." }, statusCode: StatusCodes.Status404NotFound);

                var bytes = await documents.GeneratePdfAsync(tipo, id, null, ct);
                if (bytes is not { Length: > 4 } || bytes[0] != 0x25 || bytes[1] != 0x50 || bytes[2] != 0x44 || bytes[3] != 0x46)
                    return Results.Json(new { ok = false, error = "PDF_INVALIDO", message = "AlfaCore no generó un PDF válido." }, statusCode: StatusCodes.Status502BadGateway);

                return Results.File(bytes, "application/pdf", $"{tipo}-{id}.pdf");
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("no existe", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("no es una factura", StringComparison.OrdinalIgnoreCase))
            {
                return Results.Json(new { ok = false, error = "COMPROBANTE_NO_ENCONTRADO", message = "No se encontró el comprobante solicitado." }, statusCode: StatusCodes.Status404NotFound);
            }
            catch (AppUserFacingException ex)
            {
                return Results.Json(new { ok = false, error = "ERROR_GENERANDO_PDF", message = ex.UserMessage, correlationId = ex.ErrorCode }, statusCode: StatusCodes.Status500InternalServerError);
            }
            catch (Exception ex)
            {
                var incident = await events.LogErrorAsync("AlfaGo", "ComprobantePdfServidor", ex,
                    "No se pudo generar el PDF solicitado por wsAlfa.",
                    new { Tc = tipo, IdComprobante = id, LicenciaPrincipal = licenciaPrincipal.Trim(), NombreBase = nombreBase.Trim() }, ct: ct);
                return Results.Json(new { ok = false, error = "ERROR_GENERANDO_PDF", message = "No se pudo generar el PDF.", correlationId = incident }, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        // Cuenta corriente para clientes móviles autenticados por Alfa GO. Reutiliza la misma
        // consulta del Portal Cliente después de activar la base mediante el accessToken.
        app.MapGet("/api/alfago/cuenta-corriente", async (
            HttpRequest request,
            AlfaGoApiSessionResolver alfaGoSession,
            IAppUserSessionService users,
            IPortalClienteService portalCliente,
            IAppEventService events,
            CancellationToken ct) =>
        {
            var authorization = request.Headers.Authorization.ToString();
            if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                return Results.Json(new { ok = false, error = "TOKEN_REQUERIDO", message = "La sesión de Alfa GO es obligatoria." }, statusCode: StatusCodes.Status401Unauthorized);

            var session = await alfaGoSession.ActivateAsync(authorization[7..], request.Path, ct: ct);
            if (!session.Ok)
            {
                var status = session.Code is "PERMISO_DENEGADO" or "BASE_NO_HABILITADA" or "BASE_SIN_CONFIGURAR"
                    ? StatusCodes.Status403Forbidden
                    : session.Code is "SERVICIO_NO_DISPONIBLE" or "SERVICIO_NO_CONFIGURADO"
                        ? StatusCodes.Status503ServiceUnavailable
                        : StatusCodes.Status401Unauthorized;
                return Results.Json(new { ok = false, error = session.Code, message = session.Message, correlationId = session.CorrelationId }, statusCode: status);
            }

            try
            {
                var codigoCliente = users.CurrentUser?.IdCliente?.Trim() ?? string.Empty;
                var desde = DateTime.TryParse(request.Query["desde"], out var d) ? d.Date : (DateTime?)null;
                var hasta = DateTime.TryParse(request.Query["hasta"], out var h) ? h.Date : (DateTime?)null;
                var ocultar = string.Equals(request.Query["ocultarSaldoCero"], "true", StringComparison.OrdinalIgnoreCase);
                var resultado = await portalCliente.GetEstadoCuentaAsync(new PortalClienteEstadoCuentaFiltroDto
                {
                    CodigoCliente = codigoCliente, FechaDesde = desde, FechaHasta = hasta, OcultarSaldoCero = ocultar
                }, ct);
                return Results.Ok(resultado);
            }
            catch (AppUserFacingException ex)
            {
                return Results.Json(new { ok = false, error = "CUENTA_CORRIENTE_ERROR", message = ex.UserMessage, correlationId = ex.ErrorCode },
                    statusCode: StatusCodes.Status500InternalServerError);
            }
            catch (Exception ex)
            {
                var incident = await events.LogErrorAsync("AlfaGo", "CuentaCorrienteApi", ex,
                    "No se pudo consultar la cuenta corriente desde Alfa GO.", ct: ct);
                return Results.Json(new { ok = false, error = "CUENTA_CORRIENTE_ERROR", message = "No se pudo consultar la cuenta corriente.", correlationId = incident },
                    statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        static string BuildAbsolutePublicUrl(HttpRequest request, IConfiguration config, string relativeUrl)
        {
            var configuredBaseUrl = (config["ServidorWeb:UrlBasePublica"] ?? string.Empty).Trim();
            var forcedBaseUrl = "https://alfacentral.ddns.net";
            var baseUrl = !string.IsNullOrWhiteSpace(configuredBaseUrl)
                ? configuredBaseUrl.TrimEnd('/')
                : forcedBaseUrl;

            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri))
                baseUri = new Uri(forcedBaseUrl);

            if (!string.Equals(baseUri.Host, "alfacentral.ddns.net", StringComparison.OrdinalIgnoreCase))
                baseUri = new Uri(forcedBaseUrl);

            return new Uri(baseUri, relativeUrl.TrimStart('/')).ToString();
        }

        static string DetectImageMimeType(byte[] bytes)
        {
            if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
                return "image/png";
            if (bytes.Length >= 6 && bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F')
                return "image/gif";
            if (bytes.Length >= 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F'
                && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P')
                return "image/webp";
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xD8)
                return "image/jpeg";
            return "application/octet-stream";
        }

        async Task<bool> TryActivateVb6InstallationAsync(
            int idBase,
            string idWeb,
            string databaseName,
            ICentralBasesService basesService,
            ICentralClientesService clientesService,
            ISessionService sessionService,
            CancellationToken ct)
        {
            var baseInfo = await basesService.GetByIdAsync(idBase, ct);
            if (baseInfo is null)
            {
                app.Logger.LogWarning("PublicLinks auth: ApiKeyValid=SI IdBaseFound=NO IdWebMatch=NO DbNameMatch=NO IdBase={IdBase} IdWeb={IdWeb} DbName={DbName}", idBase, idWeb, databaseName);
                return false;
            }

            var cliente = await clientesService.GetByIdClienteAsync(baseInfo.IdCliente, ct);
            if (cliente is null || string.IsNullOrWhiteSpace(cliente.IdWeb))
            {
                app.Logger.LogWarning("PublicLinks auth: ApiKeyValid=SI IdBaseFound=SI IdWebMatch=NO DbNameMatch=NO IdBase={IdBase} IdWeb={IdWeb} DbName={DbName} BaseDbName={BaseDbName}", idBase, idWeb, databaseName, baseInfo.DbName);
                return false;
            }

            if (!string.Equals(cliente.IdWeb.Trim(), idWeb.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                app.Logger.LogWarning("PublicLinks auth: ApiKeyValid=SI IdBaseFound=SI IdWebMatch=NO DbNameMatch=NO IdBase={IdBase} IdWeb={IdWeb} ExpectedIdWeb={ExpectedIdWeb} DbName={DbName} BaseDbName={BaseDbName}", idBase, idWeb, cliente.IdWeb, databaseName, baseInfo.DbName);
                return false;
            }

            if (!string.Equals(baseInfo.DbName.Trim(), databaseName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                app.Logger.LogWarning("PublicLinks auth: ApiKeyValid=SI IdBaseFound=SI IdWebMatch=SI DbNameMatch=NO IdBase={IdBase} IdWeb={IdWeb} DbName={DbName} ExpectedDbName={ExpectedDbName}", idBase, idWeb, databaseName, baseInfo.DbName);
                return false;
            }

            app.Logger.LogInformation("PublicLinks auth: ApiKeyValid=SI IdBaseFound=SI IdWebMatch=SI DbNameMatch=SI IdBase={IdBase} IdWeb={IdWeb} DbName={DbName}", idBase, idWeb, databaseName);
            sessionService.SetWebhookOverride(new SessionDto
            {
                BaseId = baseInfo.IdBase,
                Nombre = baseInfo.Nombre,
                Servidor = baseInfo.DbServer,
                BaseDatos = baseInfo.DbName,
                Usuario = baseInfo.DbUser,
                Password = baseInfo.DbPassword,
                TrustServerCertificate = true
            });

            return true;
        }

        async Task<bool> TryActivatePublicInstallationAsync(
            int idBase,
            string idWeb,
            ICentralBasesService basesService,
            ICentralClientesService clientesService,
            ISessionService sessionService,
            CancellationToken ct)
        {
            var baseInfo = await basesService.GetByIdAsync(idBase, ct);
            if (baseInfo is null)
                return false;

            var cliente = await clientesService.GetByIdClienteAsync(baseInfo.IdCliente, ct);
            if (cliente is null || !string.Equals(cliente.IdWeb?.Trim(), idWeb.Trim(), StringComparison.OrdinalIgnoreCase))
                return false;

            sessionService.SetWebhookOverride(new SessionDto
            {
                BaseId = baseInfo.IdBase,
                Nombre = baseInfo.Nombre,
                Servidor = baseInfo.DbServer,
                BaseDatos = baseInfo.DbName,
                Usuario = baseInfo.DbUser,
                Password = baseInfo.DbPassword
            });
            return true;
        }

        app.MapGet("/api/configuracion-web-portal/logo/{idweb}/{idbase:int}", async (
            string idweb,
            int idbase,
            ICentralBasesService basesSvc,
            ICentralClientesService clientesSvc,
            ISessionService sessionSvc,
            IConfiguracionGeneralService configSvc,
            CancellationToken ct) =>
        {
            if (!await TryActivatePublicInstallationAsync(idbase, idweb, basesSvc, clientesSvc, sessionSvc, ct))
                return Results.NotFound();

            var bytes = await configSvc.GetLogoBytesAsync(ct);
            return bytes is null || bytes.Length == 0
                ? Results.NotFound()
                : Results.File(bytes, DetectImageMimeType(bytes));
        }).AllowAnonymous();

        app.MapGet("/api/public-links/catalogo/{idweb}/{idbase:int}/{idcatalogo:int}", async (
            HttpRequest request,
            string idweb,
            int idbase,
            int idcatalogo,
            IConfiguration config,
            ICentralBasesService basesSvc,
            ICentralClientesService clientesSvc,
            ISessionService sessionSvc,
            IInterfacesCatalogosService catalogosSvc,
            ICentralPublicLinkService publicLinkSvc,
            CancellationToken ct) =>
        {
            var apiKeyConfigurada = config["BackupStatus:ApiKey"] ?? string.Empty;
            if (string.IsNullOrWhiteSpace(apiKeyConfigurada))
                return Results.Problem("El servidor no tiene configurada BackupStatus:ApiKey.", statusCode: StatusCodes.Status500InternalServerError);

            var apiKeyRecibida = request.Headers["X-Api-Key"].ToString();
            if (!string.Equals(apiKeyRecibida, apiKeyConfigurada, StringComparison.Ordinal))
                return Results.Unauthorized();

            var databaseName = request.Headers["X-Alfa-Database"].ToString();
            if (string.IsNullOrWhiteSpace(databaseName))
                return Results.Json(new { ok = false, message = "No autorizado" }, statusCode: StatusCodes.Status403Forbidden);

            if (!await TryActivateVb6InstallationAsync(idbase, idweb, databaseName, basesSvc, clientesSvc, sessionSvc, ct))
                return Results.Json(new { ok = false, message = "No autorizado" }, statusCode: StatusCodes.Status403Forbidden);

            var catalogo = idcatalogo > 0
                ? await catalogosSvc.GetCatalogoPublicoAsync(idcatalogo, ct)
                : await catalogosSvc.GetCatalogoAsync(0, ct);
            if (catalogo is null)
                return Results.Json(new { ok = false, message = "Recurso no disponible" }, statusCode: StatusCodes.Status404NotFound);

            var effectiveIdInsert = catalogo.IdInsert;
            var link = await publicLinkSvc.TryGetExistingAsync(idweb, idbase, PublicLinkTipos.Catalogo, effectiveIdInsert, ct)
                ?? await publicLinkSvc.GetOrCreateAsync(idweb, idbase, PublicLinkTipos.Catalogo, effectiveIdInsert, catalogo.Nombre, ct);

            var url = BuildAbsolutePublicUrl(
                request,
                config,
                $"/{Uri.EscapeDataString(idweb.Trim())}/catalogo/{link.RouteSegment}");

            return Results.Json(new { ok = true, url });
        });

        app.MapGet("/api/public-links/carrito/{idweb}/{idbase:int}/{idreferencia:int}", async (
            HttpRequest request,
            string idweb,
            int idbase,
            int idreferencia,
            IConfiguration config,
            ICentralBasesService basesSvc,
            ICentralClientesService clientesSvc,
            ISessionService sessionSvc,
            ICarritoComprasService carritoSvc,
            ICentralPublicLinkService publicLinkSvc,
            CancellationToken ct) =>
        {
            var apiKeyConfigurada = config["BackupStatus:ApiKey"] ?? string.Empty;
            if (string.IsNullOrWhiteSpace(apiKeyConfigurada))
                return Results.Problem("El servidor no tiene configurada BackupStatus:ApiKey.", statusCode: StatusCodes.Status500InternalServerError);

            var apiKeyRecibida = request.Headers["X-Api-Key"].ToString();
            if (!string.Equals(apiKeyRecibida, apiKeyConfigurada, StringComparison.Ordinal))
                return Results.Unauthorized();

            var databaseName = request.Headers["X-Alfa-Database"].ToString();
            if (string.IsNullOrWhiteSpace(databaseName))
                return Results.Json(new { ok = false, message = "No autorizado" }, statusCode: StatusCodes.Status403Forbidden);

            if (!await TryActivateVb6InstallationAsync(idbase, idweb, databaseName, basesSvc, clientesSvc, sessionSvc, ct))
                return Results.Json(new { ok = false, message = "No autorizado" }, statusCode: StatusCodes.Status403Forbidden);

            var carrito = await carritoSvc.GetPublicCartAsync(idreferencia, idweb, null, ct);
            if (carrito is null || !carrito.HabilitarCarrito)
                return Results.Json(new { ok = false, message = "Recurso no disponible" }, statusCode: StatusCodes.Status404NotFound);

            var link = await publicLinkSvc.TryGetExistingAsync(idweb, idbase, PublicLinkTipos.Carrito, idreferencia, ct)
                ?? await publicLinkSvc.GetOrCreateAsync(idweb, idbase, PublicLinkTipos.Carrito, idreferencia, carrito.Nombre, ct);

            var url = BuildAbsolutePublicUrl(
                request,
                config,
                $"/{Uri.EscapeDataString(idweb.Trim())}/carrito/{link.RouteSegment}");

            return Results.Json(new { ok = true, url });
        });

        app.MapPost("/api/vb6/auth-ticket", async (
            HttpRequest request,
            IVb6BridgeService vb6BridgeSvc,
            CancellationToken ct) =>
        {
            if (!request.HasFormContentType)
                return Results.BadRequest("Se esperaba application/x-www-form-urlencoded.");

            var form = await request.ReadFormAsync(ct);
            var vb6Request = new Vb6AuthTicketRequest
            {
                Servidor = form["servidor"].ToString(),
                BaseDatos = form["baseDatos"].ToString(),
                UsuarioSql = form["usuarioSql"].ToString(),
                PasswordSql = form["passwordSql"].ToString(),
                UsuarioSistema = form["usuarioSistema"].ToString(),
                PasswordSistema = form["passwordSistema"].ToString(),
                Modulo = form["modulo"].ToString(),
                NombreSesion = string.IsNullOrWhiteSpace(form["nombreSesion"]) ? null : form["nombreSesion"].ToString(),
                IdBaseCentral = string.IsNullOrWhiteSpace(form["idBaseCentral"]) ? null : form["idBaseCentral"].ToString(),
                LicenciaPrincipal = string.IsNullOrWhiteSpace(form["licenciaPrincipal"]) ? null : form["licenciaPrincipal"].ToString()
            };

            try
            {
                var ticket = await vb6BridgeSvc.CreateTicketAsync(vb6Request, ct);
                return Results.Text(ticket, "text/plain; charset=utf-8");
            }
            catch (Vb6IdBaseCentralRequeridoException ex)
            {
                // 428 (Precondition Required) es un código propio para esta situación puntual, para
                // que ModAlfaCore.bas la distinga de cualquier otro error 400 sin tener que parsear
                // el texto del mensaje, y le ofrezca al usuario cargar el dato con un InputBox.
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: 428);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(ex.Message);
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        app.MapPost("/api/vb6/resolver-idbase", async (
            HttpRequest request,
            IVb6BridgeService vb6BridgeSvc,
            CancellationToken ct) =>
        {
            if (!request.HasFormContentType)
                return Results.BadRequest("Se esperaba application/x-www-form-urlencoded.");

            var form = await request.ReadFormAsync(ct);
            var resolverRequest = new Vb6ResolverIdBaseRequest
            {
                LicenciaPrincipal = form["licenciaPrincipal"].ToString(),
                BaseDatos = form["baseDatos"].ToString(),
                UsuarioSql = form["usuarioSql"].ToString(),
                PasswordSql = form["passwordSql"].ToString()
            };

            try
            {
                var idBase = await vb6BridgeSvc.ResolverIdBaseAsync(resolverRequest, ct);
                return Results.Text(idBase.ToString(), "text/plain; charset=utf-8");
            }
            catch (Vb6MultiplesBasesException ex)
            {
                // 300 (Multiple Choices): el body trae "IdBase|Nombre" por línea, una por cada base
                // candidata, para que ModAlfaCore.bas ofrezca un selector en vez de que alguien
                // tenga que adivinar un número.
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: 300);
            }
            catch (Vb6IdBaseCentralRequeridoException ex)
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: 428);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(ex.Message);
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        app.MapPost("/api/vb6/backup-status", async (
            HttpRequest request,
            ICentralBackupControlService backupControlSvc,
            IConfiguration config,
            CancellationToken ct) =>
        {
            var apiKeyConfigurada = config["BackupStatus:ApiKey"] ?? string.Empty;
            if (string.IsNullOrWhiteSpace(apiKeyConfigurada))
                return Results.Problem("El servidor no tiene configurada BackupStatus:ApiKey.", statusCode: StatusCodes.Status500InternalServerError);

            var apiKeyRecibida = request.Headers["X-Api-Key"].ToString();
            if (!string.Equals(apiKeyRecibida, apiKeyConfigurada, StringComparison.Ordinal))
                return Results.Unauthorized();

            if (!request.HasFormContentType)
                return Results.BadRequest("Se esperaba application/x-www-form-urlencoded.");

            var form = await request.ReadFormAsync(ct);

            if (!DateTime.TryParse(form["fechaHoraBackup"].ToString(), out var fechaHoraBackup))
                fechaHoraBackup = DateTime.Now;

            var backupRequest = new BackupStatusRequest
            {
                IdCliente = form["idCliente"].ToString(),
                DbServidor = form["dbServidor"].ToString(),
                DbNombre = form["dbNombre"].ToString(),
                TipoBackup = form["tipoBackup"].ToString(),
                Resultado = form["resultado"].ToString(),
                Mensaje = NullIfEmpty(form["mensaje"]),
                HostCliente = NullIfEmpty(form["hostCliente"]),
                UsuarioSql = NullIfEmpty(form["usuarioSql"]),
                InstanciaSql = NullIfEmpty(form["instanciaSql"]),
                VersionSql = NullIfEmpty(form["versionSql"]),
                SistemaOperativo = NullIfEmpty(form["sistemaOperativo"]),
                TamanioBaseMB = ParseDecimalOrNull(form["tamanioBaseMB"]),
                EspacioLibreDiscoGB = ParseDecimalOrNull(form["espacioLibreDiscoGB"]),
                EspacioTotalDiscoGB = ParseDecimalOrNull(form["espacioTotalDiscoGB"]),
                EspacioLibreDiscoBckGB = ParseDecimalOrNull(form["espacioLibreDiscoBckGB"]),
                EspacioTotalDiscoBckGB = ParseDecimalOrNull(form["espacioTotalDiscoBckGB"]),
                FechaHoraBackup = fechaHoraBackup
            };

            try
            {
                var idControl = await backupControlSvc.RegistrarAsync(backupRequest, ct);
                return Results.Text(idControl.ToString(), "text/plain; charset=utf-8");
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(ex.Message);
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        // Monitor de Clientes (2026-10-28): el sistema legacy manda cada tanto el estado de sus
        // controles (envío/recepción de PDV, backup, tareas automáticas). Misma clave que backup-status.
        // Form: licenciaPrincipal, dbServidor, dbNombre, hostCliente, versionSistema,
        // fechaHoraCliente (yyyy-MM-dd HH:mm:ss) e items, una línea por control:
        // TIPO|DESTINO|ULTIMO_OK|ULTIMO_INTENTO|RESULTADO|MENSAJE. Responde "OK <grabados> <ignorados>".
        app.MapPost("/api/vb6/monitor-estado", async (
            HttpRequest request,
            IMonitorClientesService monitorSvc,
            IConfiguration config,
            CancellationToken ct) =>
        {
            var apiKeyConfigurada = config["BackupStatus:ApiKey"] ?? string.Empty;
            if (string.IsNullOrWhiteSpace(apiKeyConfigurada))
                return Results.Problem("El servidor no tiene configurada BackupStatus:ApiKey.", statusCode: StatusCodes.Status500InternalServerError);

            var apiKeyRecibida = request.Headers["X-Api-Key"].ToString();
            if (!string.Equals(apiKeyRecibida, apiKeyConfigurada, StringComparison.Ordinal))
                return Results.Unauthorized();

            if (!request.HasFormContentType)
                return Results.BadRequest("Se esperaba application/x-www-form-urlencoded.");

            var form = await request.ReadFormAsync(ct);
            var reporte = new MonitorReporteRequest
            {
                LicenciaPrincipal = form["licenciaPrincipal"].ToString(),
                DbServidor = form["dbServidor"].ToString(),
                DbNombre = form["dbNombre"].ToString(),
                HostCliente = NullIfEmpty(form["hostCliente"]),
                VersionSistema = NullIfEmpty(form["versionSistema"]),
                FechaHoraCliente = MonitorClientesService.ParsearFecha(form["fechaHoraCliente"].ToString()),
                Items = MonitorClientesService.ParsearItems(form["items"].ToString())
            };

            try
            {
                var resultado = await monitorSvc.RegistrarReporteAsync(reporte, ct);
                return Results.Text($"OK {resultado.ItemsGrabados} {resultado.ItemsIgnorados}", "text/plain; charset=utf-8");
            }
            catch (KeyNotFoundException)
            {
                return Results.Text("licencia-inexistente", "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(ex.Message);
            }
            catch (Exception ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        // AlfaActualizacion_Monitor (2026-10-29). El Timer de cada cliente pregunta cada hora si tiene una
        // versión liberada: responde "NADA" o "ACTUALIZAR|version|archivoRemoto|sha256|tamanio" (el archivo
        // se baja de AlfaArchivos). Misma clave que backup-status.
        app.MapGet("/api/vb6/actualizacion-pendiente", async (
            HttpRequest request,
            IMonitorClientesService monitorSvc,
            IConfiguration config,
            CancellationToken ct) =>
        {
            var apiKeyConfigurada = config["BackupStatus:ApiKey"] ?? string.Empty;
            if (string.IsNullOrWhiteSpace(apiKeyConfigurada))
                return Results.Problem("El servidor no tiene configurada BackupStatus:ApiKey.", statusCode: StatusCodes.Status500InternalServerError);
            if (!string.Equals(request.Headers["X-Api-Key"].ToString(), apiKeyConfigurada, StringComparison.Ordinal))
                return Results.Unauthorized();

            try
            {
                var pendiente = await monitorSvc.GetActualizacionPendienteAsync(
                    request.Query["licenciaPrincipal"].ToString(), request.Query["version"].ToString(), ct);
                var texto = pendiente is null
                    ? "NADA"
                    : $"ACTUALIZAR|{pendiente.Version}|{pendiente.ArchivoRemoto}|{pendiente.Sha256}|{pendiente.TamanioBytes.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
                return Results.Text(texto, "text/plain; charset=utf-8");
            }
            catch (KeyNotFoundException)
            {
                return Results.Text("licencia-inexistente", "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(ex.Message);
            }
        });

        // Lo usa Herramientas\ArmarActualizacion.py después de subir el setup a AlfaArchivos. La versión queda
        // registrada sin liberar (NADIE): se libera desde Administrar → Monitor de Clientes.
        app.MapPost("/api/vb6/actualizacion-publicar", async (
            HttpRequest request,
            IMonitorClientesService monitorSvc,
            IConfiguration config,
            CancellationToken ct) =>
        {
            var apiKeyConfigurada = config["BackupStatus:ApiKey"] ?? string.Empty;
            if (string.IsNullOrWhiteSpace(apiKeyConfigurada))
                return Results.Problem("El servidor no tiene configurada BackupStatus:ApiKey.", statusCode: StatusCodes.Status500InternalServerError);
            if (!string.Equals(request.Headers["X-Api-Key"].ToString(), apiKeyConfigurada, StringComparison.Ordinal))
                return Results.Unauthorized();
            if (!request.HasFormContentType)
                return Results.BadRequest("Se esperaba application/x-www-form-urlencoded.");

            var form = await request.ReadFormAsync(ct);
            try
            {
                var id = await monitorSvc.PublicarActualizacionAsync(
                    form["version"].ToString(),
                    form["archivoRemoto"].ToString(),
                    form["sha256"].ToString(),
                    long.TryParse(form["tamanio"].ToString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var tam) ? tam : 0,
                    NullIfEmpty(form["notas"]),
                    form["usuario"].ToString() is { Length: > 0 } u ? u : "ArmarActualizacion",
                    ct);
                return Results.Text($"OK {id}", "text/plain; charset=utf-8");
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(ex.Message);
            }
        });

        app.MapGet("/api/vb6/cliente-por-licencia", async (
            HttpRequest request,
            ICentralClientesService clientesSvc,
            IConfiguration config,
            CancellationToken ct) =>
        {
            var apiKeyConfigurada = config["BackupStatus:ApiKey"] ?? string.Empty;
            if (string.IsNullOrWhiteSpace(apiKeyConfigurada))
                return Results.Problem("El servidor no tiene configurada BackupStatus:ApiKey.", statusCode: StatusCodes.Status500InternalServerError);

            var apiKeyRecibida = request.Headers["X-Api-Key"].ToString();
            if (!string.Equals(apiKeyRecibida, apiKeyConfigurada, StringComparison.Ordinal))
                return Results.Unauthorized();

            var licencia = request.Query["licenciaPrincipal"].ToString();
            if (string.IsNullOrWhiteSpace(licencia))
                return Results.BadRequest("Falta licenciaPrincipal.");

            var cliente = await clientesSvc.GetByLicenciaPrincipalAsync(licencia, ct);
            if (cliente is null)
                return Results.NotFound();

            return Results.Text(cliente.IdCliente, "text/plain; charset=utf-8");
        });

        // Licencia del legacy (VB6): reemplaza la lectura directa de ESTADISTICAS.dbo.clientes /
        // sp_ObtenerDatosLicencia. Respuesta en texto, una línea por dato, para leerla fácil desde VB6:
        // IdCliente, FTP server, FTP usuario, FTP clave. 404 = licencia inexistente.
        app.MapGet("/api/vb6/licencia", async (
            HttpRequest request,
            ICentralClientesService clientesSvc,
            IConfiguration config,
            CancellationToken ct) =>
        {
            var apiKeyConfigurada = config["BackupStatus:ApiKey"] ?? string.Empty;
            if (string.IsNullOrWhiteSpace(apiKeyConfigurada))
                return Results.Problem("El servidor no tiene configurada BackupStatus:ApiKey.", statusCode: StatusCodes.Status500InternalServerError);

            if (!string.Equals(request.Headers["X-Api-Key"].ToString(), apiKeyConfigurada, StringComparison.Ordinal))
                return Results.Unauthorized();

            var licencia = request.Query["licenciaPrincipal"].ToString();
            if (string.IsNullOrWhiteSpace(licencia))
                return Results.BadRequest("Falta licenciaPrincipal.");

            // 404 con texto propio: el VB6 solo da la licencia por inválida con esta respuesta, no con
            // un 404 genérico (ej. un AlfaCore que todavía no tiene publicado este endpoint).
            var datos = await clientesSvc.GetLicenciaLegacyAsync(licencia, ct);
            if (datos is null)
                return Results.Text("licencia-inexistente", "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);

            var texto = string.Join("\r\n", datos.IdCliente, datos.FtpServer, datos.FtpUsuario, datos.FtpClave);
            return Results.Text(texto, "text/plain; charset=utf-8");
        });

        // Padrón ARCA central para el legacy (ModCuitAFIP.bas): ?cuit= o ?dni=, más licenciaPrincipal y base
        // para identificar la instalación. Una línea por persona: CUIT|Denominación|Calle|Localidad|Provincia|CP|CondIVA.
        // 404 "sin-resultados" si el DNI no tiene CUIT; 422 con el motivo si ARCA no pudo responder.
        app.MapGet("/api/vb6/padron", async (
            HttpRequest request,
            ArcaPadronCentralService padron,
            IConfiguration config,
            CancellationToken ct) =>
        {
            var apiKeyConfigurada = config["BackupStatus:ApiKey"] ?? string.Empty;
            if (string.IsNullOrWhiteSpace(apiKeyConfigurada))
                return Results.Problem("El servidor no tiene configurada BackupStatus:ApiKey.", statusCode: StatusCodes.Status500InternalServerError);
            if (!string.Equals(request.Headers["X-Api-Key"].ToString(), apiKeyConfigurada, StringComparison.Ordinal))
                return Results.Unauthorized();

            var cuit = request.Query["cuit"].ToString();
            var dni = request.Query["dni"].ToString();
            if (string.IsNullOrWhiteSpace(cuit) == string.IsNullOrWhiteSpace(dni))
                return Results.BadRequest("Informá cuit o dni.");
            var origen = $"VB6:{request.Query["licenciaPrincipal"]}/{request.Query["base"]}";
            var usuario = request.Query["usuario"].ToString();
            static string Linea(AlfaCore.Models.ArcaPadronPersonaDto p) => string.Join("|",
                new[] { p.Cuit, p.RazonSocial, p.Calle, p.Localidad, p.Provincia, p.CodigoPostal, p.CondicionIvaCodigo }
                    .Select(x => (x ?? string.Empty).Replace("|", " ").Replace("\r", " ").Replace("\n", " ").Trim()));
            try
            {
                var personas = string.IsNullOrWhiteSpace(dni)
                    ? [await padron.ConsultarCuitAsync(cuit, origen, usuario, ct)]
                    : await padron.ConsultarDniAsync(dni, origen, usuario, ct);
                if (personas.Count == 0)
                    return Results.Text("sin-resultados", "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
                return Results.Text(string.Join("\r\n", personas.Select(Linea)), "text/plain; charset=utf-8");
            }
            catch (InvalidOperationException ex)
            {
                return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status422UnprocessableEntity);
            }
        });

        // Antes sp_ActivaLicencia en ESTADISTICAS: graba la fecha de activación si todavía no la tiene.
        app.MapPost("/api/vb6/activar-licencia", async (
            HttpRequest request,
            ICentralClientesService clientesSvc,
            IConfiguration config,
            CancellationToken ct) =>
        {
            var apiKeyConfigurada = config["BackupStatus:ApiKey"] ?? string.Empty;
            if (string.IsNullOrWhiteSpace(apiKeyConfigurada))
                return Results.Problem("El servidor no tiene configurada BackupStatus:ApiKey.", statusCode: StatusCodes.Status500InternalServerError);

            if (!string.Equals(request.Headers["X-Api-Key"].ToString(), apiKeyConfigurada, StringComparison.Ordinal))
                return Results.Unauthorized();

            var form = request.HasFormContentType ? await request.ReadFormAsync(ct) : null;
            var licencia = form?["licenciaPrincipal"].ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(licencia))
                return Results.BadRequest("Falta licenciaPrincipal.");

            return await clientesSvc.ActivarLicenciaAsync(licencia, ct) ? Results.NoContent() : Results.NotFound();
        });

        app.MapGet("/vb6/consume", async (
            HttpRequest request,
            IVb6BridgeService vb6BridgeSvc,
            CancellationToken ct) =>
        {
            var ticket = request.Query["t"].ToString();
            if (string.IsNullOrWhiteSpace(ticket))
                return Results.BadRequest("Falta el ticket.");

            try
            {
                var result = await vb6BridgeSvc.ConsumeTicketAsync(ticket, ct);
                return Results.Content(BuildVb6ConsumeHtml(result), "text/html; charset=utf-8");
            }
            catch (InvalidOperationException ex)
            {
                return Results.Content(BuildVb6ErrorHtml(ex.Message), "text/html; charset=utf-8");
            }
            catch (Exception ex)
            {
                return Results.Content(BuildVb6ErrorHtml(ex.Message), "text/html; charset=utf-8");
            }
        });

        app.MapGet("/consultas/{id:int}/descargar-excel", async (
            int id,
            HttpRequest request,
            IConsultasService svc,
            ConsultasExcelExporter exporter,
            CancellationToken ct) =>
        {
            var consulta = await svc.GetConsultaAsync(id, ct);
            if (consulta is null) return Results.NotFound();

            var valores = new List<string>();
            for (int i = 0; request.Query.ContainsKey($"p{i}"); i++)
                valores.Add(request.Query[$"p{i}"].ToString());

            var resultado = await svc.EjecutarAsync(new EjecutarConsultaRequest
            {
                ConsultaId = id,
                ValoresParametros = valores,
                MaxFilas = 100_000
            }, ct);

            if (!resultado.Exitoso)
                return Results.BadRequest(resultado.MensajeError);

            var agruparPor = request.Query["agruparPor"].ToString();
            var columnasAgrupadas = request.Query["ga"]
                .Select(v => v ?? string.Empty)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .ToArray();
            var filasAgrupadas = request.Query["gf"].ToArray()
                .Select(f => (f ?? string.Empty).Split('\u001F'))
                .ToList();

            var exportarAgrupado =
                !string.IsNullOrWhiteSpace(agruparPor) &&
                columnasAgrupadas.Length > 0 &&
                filasAgrupadas.Count > 0;

            var bytes = exportarAgrupado
                ? exporter.ExportarAgrupado(
                    consulta,
                    resultado.EjecutadoEn,
                    columnasAgrupadas,
                    filasAgrupadas,
                    $"Agrupado por {agruparPor}")
                : exporter.Exportar(consulta, resultado);
            var filename = ConsultasExcelExporter.NombreArchivo(consulta);
            return Results.File(bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                filename);
        });

        var descargarInformeConversacionesExcel = async (
            int idInforme,
            int? idbase,
            IConversacionesInformesService svc,
            ConversacionesInformeExcelExporter exporter,
            CancellationToken ct) =>
        {
            var informe = await svc.GetAsync(idInforme, idbase, ct);
            if (informe is null) return Results.NotFound();
            var bytes = exporter.Exportar(informe);
            return Results.File(bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                ConversacionesInformeExcelExporter.NombreArchivo(informe));
        };
        app.MapGet("/conversaciones/informes/{idInforme:int}/excel", descargarInformeConversacionesExcel);
        app.MapGet("/{idweb}/{idbase:int}/conversaciones/informes/{idInforme:int}/excel", descargarInformeConversacionesExcel);

        app.MapGet("/auditoria/usuarios/descargar-excel", async (
            HttpRequest request,
            IAuditoriaService auditoriaSvc,
            AuditoriaExcelExporter exporter,
            CancellationToken ct) =>
        {
            static DateTime? ParseDate(string? value)
                => DateTime.TryParse(value, out var parsed) ? parsed : null;

            static int? ParseNullableInt(string? value)
                => int.TryParse(value, out var parsed) ? parsed : null;

            var pagina = 1;
            var pageSize = 200;
            var allItems = new List<AuditoriaUsuarioRowDto>();
            AuditoriaUsuarioResultDto? lastResult = null;

            var filterBase = new AuditoriaUsuarioFilterDto
            {
                Desde = ParseDate(request.Query["desde"]),
                Hasta = ParseDate(request.Query["hasta"]),
                Texto = request.Query["texto"].ToString(),
                Usuario = request.Query["usuario"].ToString(),
                Pc = request.Query["pc"].ToString(),
                TipoMovimiento = request.Query["tipoMovimiento"].ToString(),
                TipoComprobante = request.Query["tipoComprobante"].ToString(),
                Riesgo = request.Query["riesgo"].ToString(),
                TipoControl = request.Query["tipoControl"].ToString(),
                CuentaCliente = request.Query["cuentaCliente"].ToString(),
                DiasMinimosSinFactura = ParseNullableInt(request.Query["diasMinimosSinFactura"]),
                UmbralModificaciones = ParseNullableInt(request.Query["umbralModificaciones"]),
                DiasToleranciaDuplicados = ParseNullableInt(request.Query["diasToleranciaDuplicados"]),
                SoloDiferenciasSucursal = string.Equals(request.Query["soloDiferenciasSucursal"], "true", StringComparison.OrdinalIgnoreCase),
                OrdenCampo = string.IsNullOrWhiteSpace(request.Query["ordenCampo"]) ? "fecha" : request.Query["ordenCampo"].ToString(),
                OrdenDireccion = string.IsNullOrWhiteSpace(request.Query["ordenDireccion"]) ? "desc" : request.Query["ordenDireccion"].ToString()
            };

            while (true)
            {
                var filter = new AuditoriaUsuarioFilterDto
                {
                    Desde = filterBase.Desde,
                    Hasta = filterBase.Hasta,
                    Texto = filterBase.Texto,
                    Usuario = filterBase.Usuario,
                    Pc = filterBase.Pc,
                    TipoMovimiento = filterBase.TipoMovimiento,
                    TipoComprobante = filterBase.TipoComprobante,
                    Riesgo = filterBase.Riesgo,
                    TipoControl = filterBase.TipoControl,
                    CuentaCliente = filterBase.CuentaCliente,
                    DiasMinimosSinFactura = filterBase.DiasMinimosSinFactura,
                    UmbralModificaciones = filterBase.UmbralModificaciones,
                    DiasToleranciaDuplicados = filterBase.DiasToleranciaDuplicados,
                    SoloDiferenciasSucursal = filterBase.SoloDiferenciasSucursal,
                    OrdenCampo = filterBase.OrdenCampo,
                    OrdenDireccion = filterBase.OrdenDireccion,
                    Pagina = pagina,
                    TamanioPagina = pageSize
                };

                var result = await auditoriaSvc.SearchUserAuditAsync(filter, ct);

                lastResult = result;
                if (result.Items.Count == 0)
                    break;

                allItems.AddRange(result.Items);
                if (allItems.Count >= result.TotalRegistros || result.Items.Count < pageSize)
                    break;

                pagina++;
            }

            lastResult ??= new AuditoriaUsuarioResultDto();
            var exportResult = new AuditoriaUsuarioResultDto
            {
                Items = allItems,
                Stats = lastResult.Stats,
                TotalRegistros = lastResult.TotalRegistros,
                Pagina = 1,
                TamanioPagina = allItems.Count,
                DiasMinimosSinFacturaDefault = lastResult.DiasMinimosSinFacturaDefault,
                UmbralModificacionesDefault = lastResult.UmbralModificacionesDefault,
                DiasToleranciaDuplicadosDefault = lastResult.DiasToleranciaDuplicadosDefault,
                SoloDiferenciasSucursalDefault = lastResult.SoloDiferenciasSucursalDefault
            };

            var bytes = exporter.ExportarUsuarios(filterBase, exportResult);
            var filename = AuditoriaExcelExporter.NombreArchivoUsuarios(filterBase);
            return Results.File(
                bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                filename);
        });

        app.MapGet("/compras/reportes/descargar-excel", async (
            HttpRequest request,
            IReporteComprasService reporteSvc,
            ReporteComprasExcelExporter exporter,
            CancellationToken ct) =>
        {
            static DateTime? ParseDate(string? v)
                => DateTime.TryParse(v, out var d) ? d : null;

            static string? NullIfEmpty(string? v)
                => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

            var tipo = request.Query["tipo"].ToString(); // "resumen" | "detalle"

            var filtros = new FiltrosReporteCompras
            {
                FechaDesde      = ParseDate(request.Query["fechaDesde"]),
                FechaHasta      = ParseDate(request.Query["fechaHasta"]),
                Proveedor       = NullIfEmpty(request.Query["proveedor"]),
                TipoComprobante = NullIfEmpty(request.Query["tc"]),
                TamanioPagina   = 500
            };

            if (string.Equals(tipo, "detalle", StringComparison.OrdinalIgnoreCase))
            {
                var allItems = new List<DetalleComprasFilaDto>();
                int totalRegistros = 0;
                int pagina = 1;

                while (true)
                {
                    filtros.Pagina = pagina;
                    var result = await reporteSvc.GetDetalleComprasAsync(filtros, ct);
                    totalRegistros = result.TotalRegistros;
                    if (result.Items.Count == 0) break;
                    allItems.AddRange(result.Items);
                    if (allItems.Count >= result.TotalRegistros || result.Items.Count < filtros.TamanioPagina) break;
                    pagina++;
                }

                var bytes = exporter.ExportarDetalle(allItems, filtros, totalRegistros);
                return Results.File(bytes,
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    ReporteComprasExcelExporter.NombreArchivoDetalle());
            }
            else
            {
                var resumen = await reporteSvc.GetResumenAsync(filtros, ct);
                var bytes = exporter.ExportarResumen(resumen, filtros);
                return Results.File(bytes,
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    ReporteComprasExcelExporter.NombreArchivoResumen());
            }
        });

        async Task<IResult> DescargarArticulosComprasExcel(
            HttpRequest request,
            IComprasDashboardService dashboardSvc,
            IAppUserSessionService appUserSession,
            ArticulosComprasExcelExporter exporter,
            CancellationToken ct)
        {
            RestoreUserSessionFromToken(request, appUserSession);

            static DateTime? ParseDate(string? value)
                => DateTime.TryParse(value, out var parsed) ? parsed : null;

            static string? NullIfEmpty(string? value)
                => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

            static bool MatchVariacion(ArticuloResumenDto item, string variacion, DashboardFilters filters)
                => variacion switch
                {
                    "subio" => item.VariacionPrecio > 0.005m,
                    "bajo" => item.VariacionPrecio < -0.005m,
                    "plano" => item.VariacionPrecio.HasValue && item.VariacionPrecio >= -0.005m && item.VariacionPrecio <= 0.005m,
                    "nuevo" => item.EsNuevo,
                    "alta" => EsAltaEnPeriodo(item, filters),
                    _ => true
                };

            static bool EsAltaEnPeriodo(ArticuloResumenDto item, DashboardFilters filters)
            {
                if (!item.FechaAlta.HasValue)
                    return false;

                var fechaAlta = item.FechaAlta.Value.Date;
                if (filters.FechaDesde.HasValue && fechaAlta < filters.FechaDesde.Value.Date)
                    return false;

                if (filters.FechaHasta.HasValue && fechaAlta > filters.FechaHasta.Value.Date)
                    return false;

                return true;
            }

            static bool MatchTexto(ArticuloResumenDto item, string texto)
            {
                if (string.IsNullOrWhiteSpace(texto))
                    return true;

                return Contains(item.IdArticulo, texto)
                    || Contains(item.DescripcionArticulo, texto)
                    || Contains(item.ProveedorPrincipal, texto)
                    || Contains(item.FechaAlta?.ToString("dd/MM/yyyy"), texto)
                    || Contains(item.UltimaCompra?.ToString("dd/MM/yyyy"), texto);
            }

            static bool Contains(string? value, string text)
                => !string.IsNullOrWhiteSpace(value)
                   && value.Contains(text, StringComparison.CurrentCultureIgnoreCase);

            var filters = new DashboardFilters
            {
                FechaDesde = ParseDate(request.Query["fechaDesde"]),
                FechaHasta = ParseDate(request.Query["fechaHasta"]),
                Proveedor = NullIfEmpty(request.Query["proveedor"]),
                Articulo = NullIfEmpty(request.Query["articulo"]),
                ArticuloCodigo = NullIfEmpty(request.Query["articuloCodigo"]),
                ArticuloDescripcion = NullIfEmpty(request.Query["articuloDescripcion"]),
                Rubro = NullIfEmpty(request.Query["rubro"]),
                Familia = NullIfEmpty(request.Query["familia"]),
                Usuario = NullIfEmpty(request.Query["usuario"]),
                Sucursal = NullIfEmpty(request.Query["sucursal"]),
                Deposito = NullIfEmpty(request.Query["deposito"]),
                Estado = NullIfEmpty(request.Query["estado"]),
                TipoComprobante = NullIfEmpty(request.Query["tc"])
            };

            var texto = request.Query["texto"].ToString().Trim();
            var variacion = request.Query["variacion"].ToString().Trim();
            var page = await dashboardSvc.GetArticulosPageDataAsync(filters, ct);
            var rows = page.Articulos
                .Where(x => MatchVariacion(x, variacion, filters))
                .Where(x => MatchTexto(x, texto))
                .ToList();

            var bytes = exporter.Exportar(rows, filters, texto, variacion);
            return Results.File(
                bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                ArticulosComprasExcelExporter.NombreArchivo());
        }

        app.MapGet("/compras/articulos/descargar-excel", DescargarArticulosComprasExcel);
        app.MapGet("/{idweb}/{idbase:int}/compras/articulos/descargar-excel", DescargarArticulosComprasExcel);

        async Task<IResult> DescargarVentasRubrosExcel(
            HttpRequest request,
            IGestionDashboardService gestionSvc,
            IAppUserSessionService appUserSession,
            VentasRubrosExcelExporter exporter,
            CancellationToken ct)
        {
            RestoreUserSessionFromToken(request, appUserSession);

            static DateTime? ParseDate(string? value)
                => DateTime.TryParse(value, out var parsed) ? parsed : null;

            static string? NullIfEmpty(string? value)
                => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

            static List<string> ParseCodes(string? value)
                => string.IsNullOrWhiteSpace(value)
                    ? []
                    : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Where(x => x.Length > 0)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

            var filters = new VentasDashboardFilters
            {
                FechaDesde = ParseDate(request.Query["fechaDesde"]),
                FechaHasta = ParseDate(request.Query["fechaHasta"]),
                Cliente = NullIfEmpty(request.Query["cliente"]),
                Usuario = NullIfEmpty(request.Query["usuario"]),
                UnidadesNegocio = ParseCodes(request.Query["unidades"]),
                Deposito = NullIfEmpty(request.Query["deposito"]),
                TipoComprobante = NullIfEmpty(request.Query["tc"])
            };

            var page = await gestionSvc.GetVentasRubrosAsync(filters, ct);
            var bytes = exporter.Exportar(page, filters);
            return Results.File(
                bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                VentasRubrosExcelExporter.NombreArchivo());
        }

        app.MapGet("/ventas/rubros/descargar-excel", DescargarVentasRubrosExcel);
        app.MapGet("/{idweb}/{idbase:int}/ventas/rubros/descargar-excel", DescargarVentasRubrosExcel);

        static void RestoreUserSessionFromToken(HttpRequest request, IAppUserSessionService appUserSession)
        {
            var token = request.Query["token"].ToString();
            if (!string.IsNullOrWhiteSpace(token))
                appUserSession.TryRestoreFromToken(token);
        }

        async Task<IResult> DescargarLiquidacionExcel(
            HttpRequest request,
            ICargaViajesService cargaViajesSvc,
            IAppUserSessionService appUserSession,
            CargaViajesLiquidacionExcelExporter exporter,
            CancellationToken ct)
        {
            RestoreUserSessionFromToken(request, appUserSession);

            static DateTime? ParseDate(string? value)
                => DateTime.TryParse(value, out var parsed) ? parsed : null;

            static string TrimOrEmpty(string? value)
                => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

            var filters = new CargaViajesReporteLiquidacionFilters
            {
                FechaDesde = ParseDate(request.Query["desde"]),
                FechaHasta = ParseDate(request.Query["hasta"]),
                ChoferCodigo = TrimOrEmpty(request.Query["chofer"]),
                ClienteCodigo = TrimOrEmpty(request.Query["cliente"]),
                DestinoCodigo = TrimOrEmpty(request.Query["destino"]),
                TipoPersona = TrimOrEmpty(request.Query["tipoPersona"]),
                Estado = TrimOrEmpty(request.Query["estado"])
            };

            var rows = await cargaViajesSvc.SearchLiquidacionChoferesAsync(filters, ct);
            var chofer = string.IsNullOrWhiteSpace(filters.ChoferCodigo)
                ? null
                : await cargaViajesSvc.GetChoferByIdAsync(filters.ChoferCodigo, ct);
            var nombreEntidad = string.IsNullOrWhiteSpace(chofer?.Nombre)
                ? (string.IsNullOrWhiteSpace(filters.ChoferCodigo) ? "Chofer / Fletero" : filters.ChoferCodigo)
                : chofer.Nombre;
            var tituloEntidad = chofer is null
                ? nombreEntidad
                : chofer.EsFletero ? $"Fletero {nombreEntidad}" : $"Chofer {nombreEntidad}";

            var bytes = exporter.Exportar(rows, filters, tituloEntidad, nombreEntidad);
            return Results.File(
                bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                CargaViajesLiquidacionExcelExporter.NombreArchivo());
        }

        app.MapGet("/carga-viajes/liquidacion/descargar-excel", DescargarLiquidacionExcel);
        app.MapGet("/{idweb}/{idbase:int}/carga-viajes/liquidacion/descargar-excel", DescargarLiquidacionExcel);

        async Task<IResult> DescargarReporteExcel(
            HttpRequest request,
            ICargaViajesService cargaViajesSvc,
            IAppUserSessionService appUserSession,
            CargaViajesReporteExcelExporter exporter,
            CancellationToken ct)
        {
            RestoreUserSessionFromToken(request, appUserSession);

            static DateTime? ParseDate(string? value)
                => DateTime.TryParse(value, out var parsed) ? parsed : null;

            static string TrimOrEmpty(string? value)
                => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

            static bool ParseBool(string? value)
                => bool.TryParse(value, out var parsed) && parsed;

            var incluirClientes = ParseBool(request.Query["incluirClientes"]);
            var incluirTodoJunto = ParseBool(request.Query["incluirTodoJunto"]);

            var filters = new CargaViajesReporteLiquidacionFilters
            {
                FechaDesde = ParseDate(request.Query["desde"]),
                FechaHasta = ParseDate(request.Query["hasta"]),
                ChoferCodigo = TrimOrEmpty(request.Query["chofer"]),
                ClienteCodigo = TrimOrEmpty(request.Query["cliente"]),
                DestinoCodigo = TrimOrEmpty(request.Query["destino"]),
                TipoPersona = TrimOrEmpty(request.Query["tipoPersona"]),
                Estado = TrimOrEmpty(request.Query["estado"]),
                EstadoPago = TrimOrEmpty(request.Query["estadoPago"]),
                IncluirClientes = incluirClientes,
                IncluirTodoJunto = incluirTodoJunto
            };

            byte[] bytes;
            if (incluirTodoJunto)
            {
                var rows = await cargaViajesSvc.SearchReporteClientesAsync(filters, ct);
                bytes = exporter.ExportarTodoJunto(rows, filters);
            }
            else if (incluirClientes)
            {
                var rows = await cargaViajesSvc.SearchReporteClientesAsync(filters, ct);
                bytes = exporter.ExportarClientes(rows, filters);
            }
            else
            {
                var rows = await cargaViajesSvc.SearchLiquidacionChoferesAsync(filters, ct);
                bytes = exporter.ExportarChoferesFleteros(rows, filters);
            }

            return Results.File(
                bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                CargaViajesReporteExcelExporter.NombreArchivo());
        }

        app.MapGet("/carga-viajes/reportes/descargar-excel", DescargarReporteExcel);
        app.MapGet("/{idweb}/{idbase:int}/carga-viajes/reportes/descargar-excel", DescargarReporteExcel);

        async Task<IResult> DescargarTarifasExcel(
            HttpRequest request,
            ICargaViajesService cargaViajesSvc,
            IAppUserSessionService appUserSession,
            CargaViajesTarifasExcelExporter exporter,
            CancellationToken ct)
        {
            RestoreUserSessionFromToken(request, appUserSession);

            static bool ParseBool(string? value)
                => bool.TryParse(value, out var parsed) && parsed;

            static string TrimOrEmpty(string? value)
                => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

            var filters = new CargaViajesFilters
            {
                AgruparPor = TrimOrEmpty(request.Query["agruparPor"]),
                Texto = TrimOrEmpty(request.Query["texto"]),
                NombreLista = TrimOrEmpty(request.Query["nombreLista"]),
                Cliente = TrimOrEmpty(request.Query["cliente"]),
                Chofer = TrimOrEmpty(request.Query["chofer"]),
                Destino = TrimOrEmpty(request.Query["destino"]),
                TipoVehiculo = TrimOrEmpty(request.Query["tipoVehiculo"]),
                TarifaFletero = TrimOrEmpty(request.Query["tarifaFletero"]),
                Activo = TrimOrEmpty(request.Query["activo"]),
                SortBy = TrimOrEmpty(request.Query["sortBy"]),
                SortDescending = ParseBool(request.Query["sortDescending"]),
                PageNumber = 1,
                PageSize = 500
            };

            var allItems = new List<CargaViajeTarifaGridItemDto>();
            while (true)
            {
                var page = await cargaViajesSvc.SearchTarifasAsync(filters, ct);
                if (page.Items.Count == 0)
                    break;

                allItems.AddRange(page.Items);
                if (allItems.Count >= page.Total || page.Items.Count < filters.PageSize)
                    break;

                filters.PageNumber++;
            }

            var bytes = exporter.Exportar(allItems, filters, filters.AgruparPor);
            return Results.File(
                bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                CargaViajesTarifasExcelExporter.NombreArchivo());
        }

        app.MapGet("/carga-viajes/tarifas/descargar-excel", DescargarTarifasExcel);
        app.MapGet("/{idweb}/{idbase:int}/carga-viajes/tarifas/descargar-excel", DescargarTarifasExcel);

        async Task<IResult> DescargarViajesExcel(
            HttpRequest request,
            ICargaViajesService cargaViajesSvc,
            IAppUserSessionService appUserSession,
            CargaViajesViajesExcelExporter exporter,
            CancellationToken ct)
        {
            RestoreUserSessionFromToken(request, appUserSession);

            static DateTime? ParseDate(string? value)
                => DateTime.TryParse(value, out var parsed) ? parsed : null;

            static string TrimOrEmpty(string? value)
                => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

            static bool ParseBool(string? value)
                => bool.TryParse(value, out var parsed) && parsed;

            var filters = new CargaViajesFilters
            {
                FechaDesde = ParseDate(request.Query["fechaDesde"]),
                FechaHasta = ParseDate(request.Query["fechaHasta"]),
                Texto = TrimOrEmpty(request.Query["texto"]),
                Cliente = TrimOrEmpty(request.Query["cliente"]),
                Chofer = TrimOrEmpty(request.Query["chofer"]),
                Destino = TrimOrEmpty(request.Query["destino"]),
                TipoVehiculo = TrimOrEmpty(request.Query["tipoVehiculo"]),
                Estado = TrimOrEmpty(request.Query["estado"]),
                Usuario = TrimOrEmpty(request.Query["usuario"]),
                IdComprobante = TrimOrEmpty(request.Query["idComprobante"]),
                SortBy = TrimOrEmpty(request.Query["sortBy"]),
                SortDescending = ParseBool(request.Query["sortDescending"]),
                PageNumber = 1,
                PageSize = 500
            };

            var allItems = new List<CargaViajesGridItemDto>();
            while (true)
            {
                var page = await cargaViajesSvc.SearchViajesAsync(filters, ct);
                if (page.Items.Count == 0)
                    break;

                allItems.AddRange(page.Items);
                if (allItems.Count >= page.Total || page.Items.Count < filters.PageSize)
                    break;

                filters.PageNumber++;
            }

            var bytes = exporter.Exportar(allItems, filters);
            return Results.File(
                bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                CargaViajesViajesExcelExporter.NombreArchivo());
        }

        app.MapGet("/carga-viajes/descargar-excel", DescargarViajesExcel);
        app.MapGet("/{idweb}/{idbase:int}/carga-viajes/descargar-excel", DescargarViajesExcel);

        app.MapBriefEndpoints();
        app.MapSoporteTicketsEndpoints();
        app.MapRepartoChoferEndpoints();

        app.MapGet("/api/conversaciones", async (
            string? modo,
            string? search,
            string? idTecnicoActual,
            string? codigoEstado,
            int? limit,
            int? offset,
            IConversacionesService svc,
            CancellationToken ct) =>
        {
            var filters = new ConversacionesInboxFilters
            {
                Modo = modo ?? "todas",
                Search = search ?? string.Empty,
                IdTecnicoActual = idTecnicoActual,
                CodigoEstado = codigoEstado,
                Limit = limit ?? 50,
                Offset = offset ?? 0
            };

            return Results.Ok(await svc.GetInboxAsync(filters, ct));
        });

        app.MapGet("/api/conversaciones/anydesk/registro.reg", (
            string? ruta,
            IAnyDeskLocalSettingsService anyDeskSvc) =>
        {
            string script;
            try
            {
                script = anyDeskSvc.BuildRegistryScript(ruta ?? string.Empty);
            }
            catch (InvalidOperationException exception)
            {
                return Results.BadRequest(exception.Message);
            }

            // UTF-16LE con BOM: es lo que regedit espera de forma confiable para archivos .reg,
            // sobre todo si la ruta tiene caracteres no ASCII.
            var bytes = new UnicodeEncoding(bigEndian: false, byteOrderMark: true).GetBytes(script);
            return Results.File(bytes, "application/octet-stream", "anydesk-conectar.reg");
        });

        app.MapGet("/api/conversaciones/{id:long}", async (
            long id,
            IConversacionesService svc,
            CancellationToken ct) =>
        {
            var item = await svc.GetConversationAsync(id, ct);
            return item is null ? Results.NotFound() : Results.Ok(item);
        });

        app.MapGet("/api/conversaciones/{id:long}/mensajes", async (
            long id,
            IConversacionesService svc,
            CancellationToken ct) =>
        {
            var items = await svc.GetMessagesAsync(id, ct);
            return Results.Ok(items);
        });

        app.MapPost("/api/conversaciones/{id:long}/mensajes", async (
            long id,
            ConversacionSendMessageRequest request,
            IConversacionesService svc,
            CancellationToken ct) =>
        {
            request.IdConversacion = id;
            var result = await svc.SendMessageAsync(request, ct);
            return Results.Ok(result);
        });

        app.MapPost("/api/conversaciones/{id:long}/notas", async (
            long id,
            ConversacionNotaInternaRequest request,
            IConversacionesService svc,
            CancellationToken ct) =>
        {
            request.IdConversacion = id;
            var noteId = await svc.AddInternalNoteAsync(request, ct);
            return Results.Ok(new { IdMensaje = noteId });
        });

        app.MapPost("/api/conversaciones/{id:long}/asignacion", async (
            long id,
            ConversacionAsignacionRequest request,
            IConversacionesService svc,
            CancellationToken ct) =>
        {
            request.IdConversacion = id;
            await svc.AssignConversationAsync(request, ct);
            return Results.Ok();
        });

        app.MapPost("/api/conversaciones/{id:long}/estado", async (
            long id,
            ConversacionEstadoRequest request,
            IConversacionesService svc,
            CancellationToken ct) =>
        {
            request.IdConversacion = id;
            await svc.ChangeStatusAsync(request, ct);
            return Results.Ok();
        });

        // Cada canal tiene dos rutas: la de siempre (sin token, cae al fallback de conexión por
        // defecto — se conserva para no romper lo que ya está configurado en Meta/MercadoLibre
        // para el cliente actual) y una nueva con "/{token}" (resuelve el tenant desde
        // ALFA_CENTRAL.dbo.bases.WebhookToken ANTES de tocar cualquier tabla, sin depender de la
        // sesión del usuario — necesario porque un webhook entrante nunca tiene sesión).
        app.MapGet("/api/conversaciones/whatsapp/webhook", (
            HttpRequest request,
            IConversacionesConfigService configService,
            IConfiguration configuration,
            IOptions<WhatsAppOptions> whatsAppOptions,
            ISessionService sessionService,
            IAppModeService appMode,
            CancellationToken ct) =>
            IsLegacyWhatsAppWebhookTenantAuthoritative(appMode, sessionService)
                ? HandleWhatsAppVerifyAsync(request, configService, configuration, whatsAppOptions, sessionService, ct)
                : Task.FromResult<IResult>(Results.NotFound()));
        app.MapGet("/api/conversaciones/whatsapp/webhook/{token}", async (
            string token,
            HttpRequest request,
            HttpResponse response,
            IConversacionesConfigService configService,
            ICentralBasesService basesService,
            ISessionService sessionService,
            IConfiguration configuration,
            IOptions<WhatsAppOptions> whatsAppOptions,
            CancellationToken ct) =>
        {
            DisableWebhookCaching(response);
            var resolvedBaseId = await TryResolveWebhookTenantAsync(token, basesService, sessionService, ct);
            if (resolvedBaseId is null)
                return Results.NotFound();

            return await HandleWhatsAppVerifyAsync(request, configService, configuration, whatsAppOptions, sessionService, ct, resolvedBaseId);
        });

        app.MapPost("/api/conversaciones/whatsapp/webhook", (
            HttpRequest request,
            IConversacionesConfigService configService,
            IConversacionesService svc,
            IOptions<WhatsAppEmbeddedSignupOptions> embeddedSignupOptions,
            ISessionService sessionService,
            IWhatsAppAssetOwnershipStore ownershipStore,
            IAppModeService appMode,
            CancellationToken ct) =>
            IsLegacyWhatsAppWebhookTenantAuthoritative(appMode, sessionService)
                ? HandleWhatsAppMessageAsync(request, configService, svc, embeddedSignupOptions, sessionService, ownershipStore, ct)
                : Task.FromResult<IResult>(Results.NotFound()));
        app.MapPost("/api/conversaciones/whatsapp/webhook/{token}", async (
            string token,
            HttpRequest request,
            HttpResponse response,
            IConversacionesConfigService configService,
            IConversacionesService svc,
            ICentralBasesService basesService,
            IOptions<WhatsAppEmbeddedSignupOptions> embeddedSignupOptions,
            ISessionService sessionService,
            IWhatsAppAssetOwnershipStore ownershipStore,
            ILogger<Program> logger,
            CancellationToken ct) =>
        {
            DisableWebhookCaching(response);
            var correlationId = Guid.NewGuid().ToString("N");
            var stage = "POST_RECEIVED";

            void TraceStage(string nextStage)
            {
                stage = nextStage;
                logger.LogInformation("WhatsApp tenant webhook trace {CorrelationId} {Stage}", correlationId, stage);
            }

            try
            {
                TraceStage(stage);
                var resolvedBaseId = await TryResolveWebhookTenantAsync(token, basesService, sessionService, ct);
                if (resolvedBaseId is null)
                    return Results.NotFound();

                TraceStage("WEBHOOK_TENANT_RESOLVED");
                var outcome = await HandleWhatsAppMessageAsync(
                    request,
                    configService,
                    svc,
                    embeddedSignupOptions,
                    sessionService,
                    ownershipStore,
                    ct,
                    TraceStage,
                    resolvedBaseId);

                // El 500 real de este webhook casi nunca es una excepción: es un Results.Problem(500)
                // devuelto normalmente (p. ej. App Secret sin resolver para la base ES). Ese camino no
                // lo ve UseExceptionHandler ni el catch de abajo, así que se registra acá, con la etapa
                // alcanzada. No se persiste body, teléfono, tokens ni firma.
                if (outcome is IStatusCodeHttpResult { StatusCode: int returnedStatus } && returnedStatus >= 500)
                {
                    var reasonCode = outcome is ProblemHttpResult problem
                        && string.Equals(problem.ProblemDetails.Detail, "WhatsApp App Secret no está configurado.", StringComparison.Ordinal)
                            ? "APP_SECRET_NOT_CONFIGURED"
                            : "UNCLASSIFIED_5XX";
                    TryWriteWebhookOutcomeDiagnostic(correlationId, stage, returnedStatus, reasonCode);
                    logger.LogError(
                        "WhatsApp tenant webhook returned {StatusCode} {CorrelationId} {Stage} {ReasonCode}",
                        returnedStatus,
                        correlationId,
                        stage,
                        reasonCode);
                }

                return outcome;
            }
            catch (Exception ex)
            {
                TryWriteWebhookFailureDiagnostic(correlationId, stage, ex);
                logger.LogError(
                    "WhatsApp tenant webhook failed {CorrelationId} {Stage} {ExceptionType} {ExceptionMessage} {StackTrace}",
                    correlationId,
                    stage,
                    ex.GetType().FullName ?? ex.GetType().Name,
                    SanitizeWebhookDiagnostic(ex.Message),
                    SanitizeWebhookDiagnostic(ex.StackTrace));
                throw;
            }
        });

        app.MapGet("/api/conversaciones/instagram/webhook", HandleInstagramVerifyAsync);
        app.MapGet("/api/conversaciones/instagram/webhook/{token}", async (
            string token,
            HttpRequest request,
            IConversacionesConfigService configService,
            ICentralBasesService basesService,
            ISessionService sessionService,
            CancellationToken ct) =>
        {
            if (await TryResolveWebhookTenantAsync(token, basesService, sessionService, ct) is null)
                return Results.NotFound();

            return await HandleInstagramVerifyAsync(request, configService, ct);
        });

        app.MapPost("/api/conversaciones/instagram/webhook", HandleInstagramMessageAsync);
        app.MapPost("/api/conversaciones/instagram/webhook/{token}", async (
            string token,
            HttpRequest request,
            IConversacionesConfigService configService,
            IConversacionesService svc,
            ICentralBasesService basesService,
            ISessionService sessionService,
            CancellationToken ct) =>
        {
            if (await TryResolveWebhookTenantAsync(token, basesService, sessionService, ct) is null)
                return Results.NotFound();

            return await HandleInstagramMessageAsync(request, configService, svc, ct);
        });

        app.MapGet("/api/conversaciones/facebook/webhook", HandleFacebookVerifyAsync);
        app.MapGet("/api/conversaciones/facebook/webhook/{token}", async (
            string token,
            HttpRequest request,
            IConversacionesConfigService configService,
            ICentralBasesService basesService,
            ISessionService sessionService,
            CancellationToken ct) =>
        {
            if (await TryResolveWebhookTenantAsync(token, basesService, sessionService, ct) is null)
                return Results.NotFound();

            return await HandleFacebookVerifyAsync(request, configService, ct);
        });

        app.MapPost("/api/conversaciones/facebook/webhook", HandleFacebookMessageAsync);
        app.MapPost("/api/conversaciones/facebook/webhook/{token}", async (
            string token,
            HttpRequest request,
            IConversacionesConfigService configService,
            IConversacionesService svc,
            ICentralBasesService basesService,
            ISessionService sessionService,
            CancellationToken ct) =>
        {
            if (await TryResolveWebhookTenantAsync(token, basesService, sessionService, ct) is null)
                return Results.NotFound();

            return await HandleFacebookMessageAsync(request, configService, svc, ct);
        });

        // Conexión guiada de Instagram/Facebook (app central de ALFA NET): vuelta de Meta y webhooks centrales.
        app.MapGet("/api/conversaciones/meta/oauth/{canal}/callback", async (
            string canal,
            HttpRequest request,
            MetaCanalesSocialesService metaCanales,
            CancellationToken ct) =>
        {
            var destino = await metaCanales.ProcesarCallbackAsync(
                canal,
                request.Query["state"].ToString(),
                request.Query["code"].ToString(),
                request.Query["error"].ToString(),
                request.Query["error_description"].ToString(),
                ct);
            return destino is null
                ? Results.Text("La conexión venció o no es válida. Volvé a AlfaCore y tocá Conectar de nuevo.", "text/plain; charset=utf-8")
                : Results.Redirect(destino);
        });

        app.MapGet(MetaCanalesSocialesWebhook.InstagramPath, (HttpRequest request, IOptions<MetaCanalesSocialesOptions> options)
            => MetaCanalesSocialesWebhook.Verificar(request, options.Value));
        app.MapGet(MetaCanalesSocialesWebhook.FacebookPath, (HttpRequest request, IOptions<MetaCanalesSocialesOptions> options)
            => MetaCanalesSocialesWebhook.Verificar(request, options.Value));
        app.MapPost(MetaCanalesSocialesWebhook.InstagramPath, (
            HttpRequest request,
            IServiceScopeFactory scopeFactory,
            MetaCanalesSocialesStore store,
            IOptions<MetaCanalesSocialesOptions> options,
            IOptions<WhatsAppEmbeddedSignupOptions> whatsAppOptions,
            ILoggerFactory loggerFactory,
            CancellationToken ct)
            => MetaCanalesSocialesWebhook.RecibirAsync(MetaCanalSocial.Instagram, request, scopeFactory, store, options, whatsAppOptions,
                loggerFactory.CreateLogger("MetaCanalesSocialesWebhook"), ct));
        app.MapPost(MetaCanalesSocialesWebhook.FacebookPath, (
            HttpRequest request,
            IServiceScopeFactory scopeFactory,
            MetaCanalesSocialesStore store,
            IOptions<MetaCanalesSocialesOptions> options,
            IOptions<WhatsAppEmbeddedSignupOptions> whatsAppOptions,
            ILoggerFactory loggerFactory,
            CancellationToken ct)
            => MetaCanalesSocialesWebhook.RecibirAsync(MetaCanalSocial.Facebook, request, scopeFactory, store, options, whatsAppOptions,
                loggerFactory.CreateLogger("MetaCanalesSocialesWebhook"), ct));

        // Conexión guiada de Mercado Libre (app central de ALFA NET): vuelta de la autorización y avisos.
        app.MapGet(MercadoLibreConexionService.CallbackPath, async (
            HttpRequest request,
            MercadoLibreConexionService mercadoLibre,
            CancellationToken ct) =>
        {
            var destino = await mercadoLibre.ProcesarCallbackAsync(
                request.Query["state"].ToString(),
                request.Query["code"].ToString(),
                request.Query["error"].ToString(),
                request.Query["error_description"].ToString(),
                ct);
            return destino is null
                ? Results.Text("La conexión venció o no es válida. Volvé a AlfaCore y tocá Conectar de nuevo.", "text/plain; charset=utf-8")
                : Results.Redirect(destino);
        });
        app.MapPost(MercadoLibreCentralWebhook.Path, (
            HttpRequest request,
            IServiceScopeFactory scopeFactory,
            MetaCanalesSocialesStore store,
            IOptions<MercadoLibreCentralOptions> options,
            ILoggerFactory loggerFactory,
            CancellationToken ct)
            => MercadoLibreCentralWebhook.RecibirAsync(request, scopeFactory, store, options,
                loggerFactory.CreateLogger("MercadoLibreCentralWebhook"), ct));

        app.MapPost("/api/conversaciones/mercadolibre/webhook", HandleMercadoLibreMessageAsync);
        app.MapPost("/api/conversaciones/mercadolibre/webhook/{token}", async (
            string token,
            HttpRequest request,
            IConversacionesService svc,
            ICentralBasesService basesService,
            ISessionService sessionService,
            CancellationToken ct) =>
        {
            if (await TryResolveWebhookTenantAsync(token, basesService, sessionService, ct) is null)
                return Results.NotFound();

            return await HandleMercadoLibreMessageAsync(request, svc, ct);
        });

        // Chat web embebible (canal WEBCHAT, widget en wwwroot/webchat/widget.js). Lo llama el
        // navegador de visitantes anónimos desde el dominio del cliente: CORS manual + rate limiting.
        app.MapMethods("/api/webchat/{siteKey}/{recurso}", ["OPTIONS"], (HttpRequest request, HttpResponse response) =>
        {
            ApplyWebChatCors(request, response);
            response.Headers.AccessControlAllowMethods = "GET, POST, OPTIONS";
            response.Headers.AccessControlAllowHeaders = "Content-Type";
            response.Headers.AccessControlMaxAge = "600";
            return Results.NoContent();
        }).RequireRateLimiting(WebChatReadRateLimitPolicy);

        app.MapGet("/api/webchat/{siteKey}/config", HandleWebChatConfigAsync)
            .RequireRateLimiting(WebChatReadRateLimitPolicy);
        app.MapGet("/api/webchat/{siteKey}/mensajes", HandleWebChatGetMessagesAsync)
            .RequireRateLimiting(WebChatReadRateLimitPolicy);
        app.MapPost("/api/webchat/{siteKey}/mensajes", HandleWebChatPostMessageAsync)
            .RequireRateLimiting(WebChatWriteRateLimitPolicy);
        app.MapPost("/api/webchat/{siteKey}/imagenes", HandleWebChatPostImageAsync)
            .RequireRateLimiting(WebChatWriteRateLimitPolicy);
        app.MapPost("/api/webchat/{siteKey}/audios", HandleWebChatPostAudioAsync)
            .RequireRateLimiting(WebChatWriteRateLimitPolicy);
        app.MapGet("/api/webchat/{siteKey}/adjuntos/{idAdjunto:long}", HandleWebChatGetAttachmentAsync)
            .RequireRateLimiting(WebChatReadRateLimitPolicy);

        // Chat con el soporte de ALFA NET, abierto a pantalla completa. Lo abre Alfa Gestion (VB6)
        // desde su menu / pantalla principal: msedge --app=<servidor>/webchat/soporte?contexto=..&nombre=..
        // La clave del sitio la pone el servidor (WebChat:SoporteSiteKey), asi el legacy no la guarda.
        app.MapGet("/webchat/soporte", (HttpRequest request, IConfiguration config) =>
            Results.Content(BuildWebChatSoporteHtml(request, config), "text/html; charset=utf-8"));

        // Cobro de suscripciones de ALFA NET (link del mail de aviso y confirmación de Mercado Pago).
        app.MapGet("/pagar/gracias", () => PaginaPago(
            "Recibimos tu pago. Cuando Mercado Pago lo confirme, el servicio queda al día sin que tengas que hacer nada.",
            "/conector-ia/guia", "Si contrataste el Conector IA: guía para conectarlo a ChatGPT o Claude"));
        app.MapGet("/pagar/{token}", async (string token, CobroSuscripcionesService cobro, IAppEventService appEvents, CancellationToken ct) =>
        {
            try
            {
                var enlace = await cobro.PrepararPagoAsync(token, ct);
                if (enlace?.Url is not null)
                    return Results.Redirect(enlace.Url);
                return PaginaPago(enlace?.Mensaje ?? "El link de pago no es válido. Escribinos y te ayudamos.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var incidente = await appEvents.LogErrorAsync("CobroSuscripciones", "Pagar", ex, "No se pudo iniciar un pago.", ct: ct);
                return PaginaPago($"No pudimos iniciar el pago. Probá de nuevo en unos minutos (incidente {incidente}).");
            }
        });
        app.MapPost("/api/billing/mercadopago/webhook", async (HttpRequest request, CobroSuscripcionesService cobro, IAppEventService appEvents, CancellationToken ct) =>
        {
            var tipo = request.Query["type"].FirstOrDefault() ?? request.Query["topic"].FirstOrDefault();
            var idPago = request.Query["data.id"].FirstOrDefault() ?? request.Query["id"].FirstOrDefault();
            if (tipo != "payment" || string.IsNullOrWhiteSpace(idPago))
                return Results.Ok();
            try
            {
                await cobro.ProcesarPagoAsync(idPago, ct);
                return Results.Ok();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await appEvents.LogErrorAsync("CobroSuscripciones", "Webhook", ex, "No se pudo registrar un pago de Mercado Pago.", new { IdPago = idPago }, ct: ct);
                return Results.StatusCode(StatusCodes.Status500InternalServerError);   // Mercado Pago reintenta.
            }
        });

        // Mercado Pago (pagos con terminal Point) -- no confundir con Mercado Libre arriba.
        app.MapPost("/api/mercadopago/point/webhook/{token}", async (
            string token,
            HttpRequest request,
            HttpResponse response,
            ICentralBasesService basesService,
            ISessionService sessionService,
            IMercadoPagoPointConfigService mpConfig,
            IMercadoPagoPointPosService mpPos,
            IAppEventService appEvents,
            CancellationToken ct) => await HandleMercadoPagoPointWebhookAsync(
                token, request, response, basesService, sessionService, mpConfig, mpPos, appEvents, ct));

        app.MapGet("/api/conversaciones/mercadolibre/oauth/callback", async (
            HttpRequest request,
            IConversacionesConfigService configService,
            IAppEventService appEvents,
            IHttpClientFactory httpClientFactory,
            CancellationToken ct) =>
        {
            var code = request.Query["code"].ToString();
            var error = request.Query["error"].ToString();
            var errorDescription = request.Query["error_description"].ToString();

            await appEvents.LogAuditAsync(
                "Conversaciones",
                "MercadoLibreOAuthCallback",
                "TA_CONFIGURACION",
                "CONVERSACIONES",
                string.IsNullOrWhiteSpace(error)
                    ? "Callback OAuth de Mercado Libre recibido."
                    : "Callback OAuth de Mercado Libre recibido con error.",
                new
                {
                    TieneCode = !string.IsNullOrWhiteSpace(code),
                    Error = error,
                    ErrorDescription = errorDescription
                },
                ct);

            if (!string.IsNullOrWhiteSpace(error))
                return Results.Text("No se pudo vincular Mercado Libre. Volvé a AlfaCore y revisá la configuración del canal.", "text/plain; charset=utf-8");

            if (string.IsNullOrWhiteSpace(code))
                return Results.Text("Mercado Libre no devolvió un código de autorización.", "text/plain; charset=utf-8");

            var config = await configService.GetMercadoLibreConfigAsync(ct);
            if (!config.IsConfiguredForAuth)
                return Results.Text("Mercado Libre autorizó la app, pero faltan Client ID o Client Secret en AlfaCore para obtener los tokens.", "text/plain; charset=utf-8");

            var redirectUri = config.GetOAuthCallbackUrl();
            using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, $"{config.ApiBaseUrl.TrimEnd('/')}/oauth/token");
            tokenRequest.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["client_id"] = config.ClientId,
                ["client_secret"] = config.ClientSecret,
                ["code"] = code,
                ["redirect_uri"] = redirectUri
            });

            var client = httpClientFactory.CreateClient();
            using var tokenResponse = await client.SendAsync(tokenRequest, ct);
            var tokenBody = await tokenResponse.Content.ReadAsStringAsync(ct);
            if (!tokenResponse.IsSuccessStatusCode)
                return Results.Text($"Mercado Libre autorizó la app, pero no se pudieron obtener los tokens. Respuesta: {(int)tokenResponse.StatusCode}", "text/plain; charset=utf-8");

            using var tokenJson = JsonDocument.Parse(tokenBody);
            var root = tokenJson.RootElement;
            config.AccessToken = root.TryGetProperty("access_token", out var accessToken) ? accessToken.GetString() ?? string.Empty : string.Empty;
            config.RefreshToken = root.TryGetProperty("refresh_token", out var refreshToken) ? refreshToken.GetString() ?? string.Empty : string.Empty;
            config.SellerId = root.TryGetProperty("user_id", out var userId) ? userId.GetRawText().Trim('"') : config.SellerId;
            await configService.SaveMercadoLibreTokensAsync(config, ct);

            return Results.Text("Mercado Libre quedó vinculado correctamente. Ya podés volver a AlfaCore.", "text/plain; charset=utf-8");
        });

        app.MapGet("/api/conversaciones/instagram/oauth/callback", async (
            HttpRequest request,
            IAppEventService appEvents,
            CancellationToken ct) =>
        {
            var code = request.Query["code"].ToString();
            var error = request.Query["error"].ToString();
            var errorReason = request.Query["error_reason"].ToString();
            var errorDescription = request.Query["error_description"].ToString();

            await appEvents.LogAuditAsync(
                "Conversaciones",
                "InstagramOAuthCallback",
                "CONV_CUENTAS_CANAL",
                string.Empty,
                string.IsNullOrWhiteSpace(error)
                    ? "Callback OAuth de Instagram recibido."
                    : "Callback OAuth de Instagram recibido con error.",
                new
                {
                    TieneCode = !string.IsNullOrWhiteSpace(code),
                    Error = error,
                    ErrorReason = errorReason,
                    ErrorDescription = errorDescription
                },
                ct);

            if (!string.IsNullOrWhiteSpace(error))
                return Results.Text("No se pudo vincular Instagram. Volvé a AlfaCore y revisá la configuración del canal.", "text/plain; charset=utf-8");

            if (string.IsNullOrWhiteSpace(code))
                return Results.Text("Meta no devolvió un código de autorización para Instagram.", "text/plain; charset=utf-8");

            return Results.Text("Instagram devolvió autorización correctamente. Ya podés volver a AlfaCore para completar la vinculación.", "text/plain; charset=utf-8");
        });

        app.MapPost("/api/conversaciones/{id:long}/adjuntos", async (
            long id,
            HttpRequest request,
            IConversacionesService svc,
            CancellationToken ct) =>
        {
            if (!request.HasFormContentType)
                return Results.BadRequest("Se esperaba multipart/form-data.");

            var form = await request.ReadFormAsync(ct);
            var file = form.Files.GetFile("archivo");
            if (file is null || file.Length == 0)
                return Results.BadRequest("No se recibió ningún archivo.");

            var tipoArchivo = form["tipoArchivo"].ToString();
            var idTecnico = form["idTecnico"].ToString();

            var uploadRequest = new ConversacionUploadAdjuntoRequest
            {
                IdConversacion = id,
                NombreArchivo = file.FileName,
                MimeType = file.ContentType,
                TipoArchivo = string.IsNullOrWhiteSpace(tipoArchivo)
                    ? InferTipoArchivo(file.ContentType, file.FileName)
                    : tipoArchivo,
                Contenido = file.OpenReadStream(),
                TamanoBytes = file.Length,
                IdTecnicoAutor = string.IsNullOrWhiteSpace(idTecnico) ? null : idTecnico
            };

            var result = await svc.UploadAttachmentAsync(uploadRequest, ct);
            return Results.Ok(result);
        });

        app.MapGet("/api/conversaciones/adjuntos/{idAdjunto:long}", async (
            long idAdjunto,
            HttpRequest request,
            ISessionService sessionService,
            IAppUserSessionService appUserSession,
            IConversacionesService svc,
            CancellationToken ct) =>
        {
            RestoreUserSessionFromToken(request, appUserSession);
            request.HttpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";

            var idBaseRaw = request.Query["idBase"].ToString();
            var idBase = int.TryParse(idBaseRaw, out var parsedIdBase) && parsedIdBase > 0
                ? parsedIdBase
                : (int?)null;
            var download = string.Equals(request.Query["download"].ToString(), "1", StringComparison.OrdinalIgnoreCase);
            var preview = string.Equals(request.Query["preview"].ToString(), "1", StringComparison.OrdinalIgnoreCase);
            if (!TryActivateAuthorizedAttachmentBase(idBase, sessionService, appUserSession))
                return Results.NotFound();

            var adjunto = await svc.GetAttachmentForServeAsync(idAdjunto, idBase, includeDownloadName: download, ct);
            if (adjunto is null)
                return Results.NotFound();

            var servePolicy = BuildAttachmentServePolicy(adjunto.MimeType, adjunto.NombreArchivo, adjunto.NombreDescarga, download);
            var hasLocalFile = adjunto.RutaLocalConfiable && !string.IsNullOrWhiteSpace(adjunto.RutaLocal) && File.Exists(adjunto.RutaLocal);
            var hasSqlContent = adjunto.Contenido.Length > 0;
            if (!hasLocalFile && !hasSqlContent)
                return Results.NotFound();

            if (download)
            {
                request.HttpContext.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
                request.HttpContext.Response.Headers.Pragma = "no-cache";
                request.HttpContext.Response.Headers.Expires = "0";
            }
            else
            {
                request.HttpContext.Response.Headers.CacheControl = preview
                    ? "private, max-age=604800, immutable"
                    : "private, max-age=86400";
                request.HttpContext.Response.Headers.Pragma = string.Empty;
                request.HttpContext.Response.Headers.Expires = DateTimeOffset.UtcNow.AddDays(preview ? 7 : 1).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            }

            // Si está en disco se sirve de ahí (más rápido). Ambos caminos aceptan Range: sin 206, Chrome no
            // puede leer el final de un .ogg para saber la duración y los audios tardaban más de un minuto
            // en quedar listos (2026-10-27).
            if (hasSqlContent && !hasLocalFile)
            {
                var fechaArchivo = adjunto.FechaHoraModificacion?.ToUniversalTime() ?? DateTime.UtcNow;
                var lastModifiedSql = new DateTimeOffset(fechaArchivo, TimeSpan.Zero);
                var entityTagSql = new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"sql-{adjunto.Contenido.Length:x}-{lastModifiedSql.UtcTicks:x}\"");
                return Results.File(
                    adjunto.Contenido,
                    contentType: servePolicy.ContentType,
                    fileDownloadName: servePolicy.FileDownloadName,
                    lastModified: lastModifiedSql,
                    entityTag: entityTagSql,
                    enableRangeProcessing: true);
            }

            var fileInfo = new FileInfo(adjunto.RutaLocal);
            var lastModified = new DateTimeOffset(fileInfo.LastWriteTimeUtc, TimeSpan.Zero);
            var entityTag = new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{fileInfo.Length:x}-{fileInfo.LastWriteTimeUtc.Ticks:x}\"");
            return Results.File(
                adjunto.RutaLocal,
                contentType: servePolicy.ContentType,
                fileDownloadName: servePolicy.FileDownloadName,
                lastModified: lastModified,
                entityTag: entityTag,
                enableRangeProcessing: true);
        });

        // Adjuntos de las oportunidades del CRM: misma autorización y política de tipos que los de Conversaciones.
        app.MapGet("/api/crm/adjuntos/{idAdjunto:long}", async (
            long idAdjunto,
            HttpRequest request,
            ISessionService sessionService,
            IAppUserSessionService appUserSession,
            ICrmService svc,
            CancellationToken ct) =>
        {
            RestoreUserSessionFromToken(request, appUserSession);
            request.HttpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";

            var idBase = int.TryParse(request.Query["idBase"].ToString(), out var parsedIdBase) && parsedIdBase > 0
                ? parsedIdBase
                : (int?)null;
            var download = string.Equals(request.Query["download"].ToString(), "1", StringComparison.OrdinalIgnoreCase);
            if (!TryActivateAuthorizedAttachmentBase(idBase, sessionService, appUserSession))
                return Results.NotFound();

            var adjunto = await svc.GetAdjuntoArchivoAsync(idAdjunto, ct);
            if (adjunto is null)
                return Results.NotFound();

            var servePolicy = BuildAttachmentServePolicy(adjunto.MimeType, adjunto.NombreArchivo, null, download);
            request.HttpContext.Response.Headers.CacheControl = "private, no-cache";
            if (adjunto.Contenido.Length > 0)
            {
                return Results.File(
                    adjunto.Contenido,
                    contentType: servePolicy.ContentType,
                    fileDownloadName: servePolicy.FileDownloadName,
                    lastModified: new DateTimeOffset(adjunto.FechaHoraAlta),
                    enableRangeProcessing: true);
            }

            return Results.File(
                adjunto.RutaArchivo,
                contentType: servePolicy.ContentType,
                fileDownloadName: servePolicy.FileDownloadName,
                lastModified: new DateTimeOffset(File.GetLastWriteTimeUtc(adjunto.RutaArchivo), TimeSpan.Zero),
                enableRangeProcessing: true);
        });

        app.MapGet("/api/notificaciones-push/settings", async (
            string? deviceId,
            HttpRequest request,
            AppUserSessionStore sessionStore,
            INotificacionesPushService svc,
            CancellationToken ct) =>
        {
            if (!TryGetApiUser(request, sessionStore, out var user) || user is null)
                return PushApiUnauthorized();

            try
            {
                var settings = await svc.GetClientSettingsAsync(user.UserName, deviceId ?? string.Empty, ct);
                var diag = await svc.GetDiagnosticsAsync(user.UserName, deviceId ?? string.Empty, ct);
                var currentDevice = (deviceId ?? string.Empty).Trim();
                var currentRegistered = diag.Subscriptions.Any(x =>
                    string.Equals(x.DeviceId, currentDevice, StringComparison.OrdinalIgnoreCase) && x.Success);
                return Results.Json(new
                {
                    ok = true,
                    message = "Configuración de notificaciones cargada.",
                    settings.Configurado,
                    settings.PublicKey,
                    settings.PublicKeyConfigurada,
                    settings.PrivateKeyConfigurada,
                    settings.SubjectConfigurado,
                    settings.ConfiguracionMensaje,
                    settings.Preferences,
                    settings.TieneAccesoConversaciones,
                    diagnostics = new
                    {
                        subscriptionsFound = diag.SubscriptionCount,
                        activeSubscriptions = diag.ActiveSubscriptionCount,
                        currentDeviceRegistered = currentRegistered,
                        sentOk = 0,
                        sentFailed = 0,
                        lastProviderStatus = diag.Subscriptions
                            .Where(x => x.StatusCode.HasValue)
                            .Select(x => x.StatusCode)
                            .FirstOrDefault(),
                        lastProviderError = diag.Subscriptions
                            .Where(x => !string.IsNullOrWhiteSpace(x.Error))
                            .Select(x => x.Error)
                            .FirstOrDefault() ?? string.Empty
                    }
                });
            }
            catch (Exception ex)
            {
                return PushApiException(ex);
            }
        });

        app.MapPost("/api/notificaciones-push/subscription", async (
            NotificacionesPushRegistrationRequest body,
            HttpRequest request,
            AppUserSessionStore sessionStore,
            INotificacionesPushService svc,
            CancellationToken ct) =>
        {
            if (!TryGetApiUser(request, sessionStore, out var user) || user is null)
                return PushApiUnauthorized();

            try
            {
                await svc.SaveSubscriptionAsync(user.UserName, body, ct);
                var diag = await svc.GetDiagnosticsAsync(user.UserName, body.DeviceId, ct);
                return Results.Json(new
                {
                    ok = true,
                    message = "Suscripción push guardada.",
                    diagnostics = new
                    {
                        subscriptionsFound = diag.SubscriptionCount,
                        activeSubscriptions = diag.ActiveSubscriptionCount,
                        currentDeviceRegistered = diag.Subscriptions.Any(x => string.Equals(x.DeviceId, body.DeviceId, StringComparison.OrdinalIgnoreCase) && x.Success),
                        sentOk = 0,
                        sentFailed = 0,
                        lastProviderStatus = diag.Subscriptions.Where(x => x.StatusCode.HasValue).Select(x => x.StatusCode).FirstOrDefault(),
                        lastProviderError = diag.Subscriptions.Where(x => !string.IsNullOrWhiteSpace(x.Error)).Select(x => x.Error).FirstOrDefault() ?? string.Empty
                    }
                });
            }
            catch (Exception ex)
            {
                return PushApiException(ex);
            }
        });

        app.MapDelete("/api/notificaciones-push/subscription", async (
            string? deviceId,
            HttpRequest request,
            AppUserSessionStore sessionStore,
            INotificacionesPushService svc,
            CancellationToken ct) =>
        {
            if (!TryGetApiUser(request, sessionStore, out var user) || user is null)
                return PushApiUnauthorized();

            try
            {
                var currentDeviceId = deviceId ?? string.Empty;
                await svc.DeleteSubscriptionAsync(user.UserName, currentDeviceId, ct);
                var diag = await svc.GetDiagnosticsAsync(user.UserName, currentDeviceId, ct);
                return Results.Json(new
                {
                    ok = true,
                    message = "Suscripción push eliminada.",
                    diagnostics = new
                    {
                        subscriptionsFound = diag.SubscriptionCount,
                        activeSubscriptions = diag.ActiveSubscriptionCount,
                        currentDeviceRegistered = diag.Subscriptions.Any(x => string.Equals(x.DeviceId, currentDeviceId, StringComparison.OrdinalIgnoreCase) && x.Success),
                        sentOk = 0,
                        sentFailed = 0,
                        lastProviderStatus = diag.Subscriptions.Where(x => x.StatusCode.HasValue).Select(x => x.StatusCode).FirstOrDefault(),
                        lastProviderError = diag.Subscriptions.Where(x => !string.IsNullOrWhiteSpace(x.Error)).Select(x => x.Error).FirstOrDefault() ?? string.Empty
                    }
                });
            }
            catch (Exception ex)
            {
                return PushApiException(ex);
            }
        });

        app.MapPost("/api/notificaciones-push/preferences", async (
            NotificacionesPushPreferencesRequest body,
            HttpRequest request,
            AppUserSessionStore sessionStore,
            INotificacionesPushService svc,
            CancellationToken ct) =>
        {
            if (!TryGetApiUser(request, sessionStore, out var user) || user is null)
                return PushApiUnauthorized();

            try
            {
                await svc.SavePreferencesAsync(user.UserName, body, ct);
                var diag = await svc.GetDiagnosticsAsync(user.UserName, body.DeviceId, ct);
                return Results.Json(new
                {
                    ok = true,
                    message = "Preferencias de notificaciones guardadas.",
                    diagnostics = new
                    {
                        subscriptionsFound = diag.SubscriptionCount,
                        activeSubscriptions = diag.ActiveSubscriptionCount,
                        currentDeviceRegistered = diag.Subscriptions.Any(x => string.Equals(x.DeviceId, body.DeviceId, StringComparison.OrdinalIgnoreCase) && x.Success),
                        sentOk = 0,
                        sentFailed = 0,
                        lastProviderStatus = diag.Subscriptions.Where(x => x.StatusCode.HasValue).Select(x => x.StatusCode).FirstOrDefault(),
                        lastProviderError = diag.Subscriptions.Where(x => !string.IsNullOrWhiteSpace(x.Error)).Select(x => x.Error).FirstOrDefault() ?? string.Empty
                    }
                });
            }
            catch (Exception ex)
            {
                return PushApiException(ex);
            }
        });

        app.MapPost("/api/notificaciones-push/test", async (
            NotificacionesPushDeviceRequest body,
            HttpRequest request,
            AppUserSessionStore sessionStore,
            INotificacionesPushService svc,
            CancellationToken ct) =>
        {
            if (!TryGetApiUser(request, sessionStore, out var user) || user is null)
                return PushApiUnauthorized();

            try
            {
                var result = await svc.SendTestAsync(user.UserName, body.DeviceId, ct);
                var diag = await svc.GetDiagnosticsAsync(user.UserName, body.DeviceId, ct);
                return Results.Json(new
                {
                    ok = true,
                    message = result.TotalCount == 0
                        ? "No hay suscripciones activas para enviar prueba."
                        : "Prueba de push ejecutada.",
                    result.TotalCount,
                    result.SuccessCount,
                    result.FailCount,
                    result.Results,
                    diagnostics = new
                    {
                        subscriptionsFound = diag.SubscriptionCount,
                        activeSubscriptions = diag.ActiveSubscriptionCount,
                        currentDeviceRegistered = diag.Subscriptions.Any(x => string.Equals(x.DeviceId, body.DeviceId, StringComparison.OrdinalIgnoreCase) && x.Success),
                        sentOk = result.SuccessCount,
                        sentFailed = result.FailCount,
                        lastProviderStatus = result.Results.Where(x => x.StatusCode.HasValue).Select(x => x.StatusCode).FirstOrDefault(),
                        lastProviderError = result.Results.Where(x => !string.IsNullOrWhiteSpace(x.Error)).Select(x => x.Error).FirstOrDefault() ?? string.Empty
                    }
                });
            }
            catch (Exception ex)
            {
                return PushApiException(ex);
            }
        });

        app.MapGet("/api/notificaciones-push/diagnostico", async (
            string? deviceId,
            HttpRequest request,
            AppUserSessionStore sessionStore,
            INotificacionesPushService svc,
            CancellationToken ct) =>
        {
            if (!TryGetApiUser(request, sessionStore, out var user) || user is null)
                return PushApiUnauthorized();

            try
            {
                var result = await svc.GetDiagnosticsAsync(user.UserName, deviceId ?? string.Empty, ct);
                return Results.Json(new
                {
                    ok = true,
                    message = "Diagnóstico push cargado.",
                    result.UserName,
                    result.DeviceId,
                    result.SubscriptionCount,
                    result.ActiveSubscriptionCount,
                    result.Preferences,
                    result.Subscriptions,
                    diagnostics = new
                    {
                        subscriptionsFound = result.SubscriptionCount,
                        activeSubscriptions = result.ActiveSubscriptionCount,
                        currentDeviceRegistered = result.Subscriptions.Any(x => string.Equals(x.DeviceId, result.DeviceId, StringComparison.OrdinalIgnoreCase) && x.Success),
                        sentOk = 0,
                        sentFailed = 0,
                        lastProviderStatus = result.Subscriptions.Where(x => x.StatusCode.HasValue).Select(x => x.StatusCode).FirstOrDefault(),
                        lastProviderError = result.Subscriptions.Where(x => !string.IsNullOrWhiteSpace(x.Error)).Select(x => x.Error).FirstOrDefault() ?? string.Empty
                    }
                });
            }
            catch (Exception ex)
            {
                return PushApiException(ex);
            }
        });

        try
        {
            app.Run();
        }
        catch (IOException ex)
        {
            WriteStartupError(
                $"No se pudo iniciar AlfaCore en el puerto {serverOptions.Puerto}. Verificá si el puerto está ocupado o bloqueado.",
                ex);
            throw;
        }
    }

    private static string InferTipoArchivo(string mimeType, string fileName)
    {
        if (mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return "IMAGE";
        if (mimeType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)) return "AUDIO";
        if (mimeType.StartsWith("video/", StringComparison.OrdinalIgnoreCase)) return "VIDEO";
        return "DOCUMENT";
    }

    public readonly record struct AttachmentServePolicy(string ContentType, string? FileDownloadName);

    public static AttachmentServePolicy BuildAttachmentServePolicy(
        string? mimeType,
        string? fileName,
        string? downloadName,
        bool forceDownload)
    {
        var normalized = NormalizeAttachmentMime(mimeType, fileName);
        var safeName = SanitizeHttpDownloadFileName(
            string.IsNullOrWhiteSpace(downloadName) ? fileName : downloadName,
            Path.GetExtension(fileName ?? string.Empty));

        if (forceDownload)
            return new AttachmentServePolicy(normalized, safeName);

        return IsSafeInlineAttachmentMime(normalized)
            ? new AttachmentServePolicy(normalized, null)
            : new AttachmentServePolicy("application/octet-stream", safeName);
    }

    public static bool IsSafeInlineAttachmentMime(string? mimeType)
    {
        var normalized = NormalizeAttachmentMime(mimeType, string.Empty);
        return normalized is "image/jpeg" or "image/png" or "image/gif" or "image/webp" or "application/pdf"
            || normalized.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("video/", StringComparison.OrdinalIgnoreCase);
    }

    public static string SanitizeHttpDownloadFileName(string? fileName, string? fallbackExtension = null)
    {
        var name = Path.GetFileName(string.IsNullOrWhiteSpace(fileName) ? "adjunto" : fileName.Trim());
        foreach (var invalid in Path.GetInvalidFileNameChars())
            name = name.Replace(invalid, '_');

        name = Regex.Replace(name, @"[\x00-\x1F\x7F]", "_").Trim('.', ' ', '_');
        if (string.IsNullOrWhiteSpace(name))
            name = "adjunto";

        if (!Path.HasExtension(name) && !string.IsNullOrWhiteSpace(fallbackExtension))
            name += fallbackExtension.StartsWith('.') ? fallbackExtension : "." + fallbackExtension;

        return name;
    }

    private static string NormalizeAttachmentMime(string? mimeType, string? fileName)
    {
        if (!string.IsNullOrWhiteSpace(mimeType))
        {
            var normalizedMime = mimeType.Split(';', 2)[0].Trim().ToLowerInvariant();
            return normalizedMime.Length == 0 ? "application/octet-stream" : normalizedMime;
        }

        var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        return ext switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".ogg" or ".oga" => "audio/ogg",
            ".mp3" => "audio/mpeg",
            ".wav" => "audio/wav",
            ".m4a" or ".mp4" => "audio/mp4",
            ".webm" => "audio/webm",
            ".pdf" => "application/pdf",
            ".txt" => "text/plain",
            _ => "application/octet-stream"
        };
    }

    /// <summary>
    /// Llaves de Data Protection de la app (tokens de usuario de AppUserSessionStore, antiforgery). Sin esto,
    /// en IIS el App Pool no tiene perfil cargado y .NET las deja en memoria: cada reciclado (inactividad,
    /// noche, deploy) invalidaba todos los tokens y Conversaciones dejaba de cargar imágenes hasta volver a
    /// entrar (visto en SERVER-ALFACENTRAL y SERVER-ALFAWEB, 2026-10-27). Ruta por defecto App_Data (el deploy
    /// la conserva); se puede cambiar con DataProtection:KeysPath. Si no se puede escribir, sigue como antes.
    /// Distinta del key ring del vault de WhatsApp (WhatsAppEmbeddedSignupDataProtection), que es aparte.
    /// </summary>
    private static void ConfigurarLlavesDataProtection(WebApplicationBuilder builder)
    {
        var ruta = builder.Configuration["DataProtection:KeysPath"];
        if (string.IsNullOrWhiteSpace(ruta))
            ruta = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "DataProtectionKeys");

        var dataProtection = builder.Services.AddDataProtection().SetApplicationName("AlfaCore");
        try
        {
            var carpeta = Directory.CreateDirectory(ruta);
            var prueba = Path.Combine(carpeta.FullName, ".escritura");
            File.WriteAllText(prueba, DateTime.UtcNow.ToString("O"));
            File.Delete(prueba);

            dataProtection.PersistKeysToFileSystem(carpeta);
            if (OperatingSystem.IsWindows())
                dataProtection.ProtectKeysWithDpapi(protectToLocalMachine: true);
            DataProtectionEstado.LlavesPersistentes = true;
            DataProtectionEstado.RutaLlaves = carpeta.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"AlfaCore: no se pudo usar '{ruta}' para las llaves de Data Protection ({ex.Message}); quedan en memoria y los usuarios se desconectan en cada reinicio.");
        }
    }

    internal static bool TryActivateAuthorizedAttachmentBase(
        int? idBase,
        ISessionService sessionService,
        IAppUserSessionService appUserSession)
    {
        if (!appUserSession.IsAuthenticated)
            return false;

        var active = sessionService.GetActiveSession();
        if (idBase is > 0)
        {
            if (active?.BaseId != idBase.Value)
            {
                var session = sessionService.GetAllSessions().FirstOrDefault(s => s.BaseId == idBase.Value);
                if (session is null || !appUserSession.IsAuthorizedForSession(session.Id))
                    return false;

                sessionService.SetWebhookOverride(session);
                active = sessionService.GetActiveSession();
            }

            if (active?.BaseId != idBase.Value)
                return false;
        }

        return TenantDataAccessGuard.IsActiveSessionAuthorized(sessionService, appUserSession);
    }

    private static bool TryGetApiUser(HttpRequest request, AppUserSessionStore sessionStore, out AppUserSessionInfo? user)
    {
        user = null;
        var token = request.Headers["X-AlfaCore-User-Token"].ToString();
        if (string.IsNullOrWhiteSpace(token))
            return false;

        return sessionStore.TryGet(token.Trim(), out user) && user is not null;
    }

    private static IResult PushApiOk()
        => Results.Json(new { ok = true });

    private static IResult PushApiUnauthorized()
        => Results.Json(
            new
            {
                ok = false,
                message = "Tu sesión expiró o no tenés permisos para configurar notificaciones."
            },
            statusCode: StatusCodes.Status401Unauthorized);

    private static IResult PushApiException(Exception exception)
    {
        var message = exception is AppUserFacingException userFacing
            ? userFacing.Message
            : exception.Message;

        return Results.Json(
            new
            {
                ok = false,
                message = string.IsNullOrWhiteSpace(message)
                    ? "No se pudo completar la operación de notificaciones."
                    : message
            },
            statusCode: StatusCodes.Status500InternalServerError);
    }

    private static string? NullIfEmpty(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value;

    private static decimal? ParseDecimalOrNull(string? value)
        => decimal.TryParse(value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;

    private static string BuildVb6ConsumeHtml(Vb6ConsumeTicketResult result)
    {
        var sessionId = HtmlEncode(result.SqlSessionId);
        var token = JsStringEncode(result.UserToken);
        var redirectUrl = JsStringEncode(result.RedirectUrl);

        return string.Concat(
            "<!doctype html>",
            "<html lang=\"es\">",
            "<head>",
            "<meta charset=\"utf-8\" />",
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />",
            "<title>AlfaCore</title>",
            "</head>",
            "<body>",
            "<script>",
            "(function () {",
            "try {",
            "if (window.alfaCoreSqlSession && typeof window.alfaCoreSqlSession.setActive === 'function') {",
            "window.alfaCoreSqlSession.setActive('", sessionId, "');",
            "} else {",
            "localStorage.setItem('alfacore.baseId', '", sessionId, "');",
            "}",
            "localStorage.setItem('alfacore_user_token', '", token, "');",
            "window.location.replace('", redirectUrl, "');",
            "} catch (error) {",
            "document.body.innerHTML = '<pre>No se pudo preparar la sesion: ' + (error && error.message ? error.message : error) + '</pre>';",
            "}",
            "})();",
            "</script>",
            "<noscript>Necesitas JavaScript habilitado para continuar.</noscript>",
            "</body>",
            "</html>");
    }

    private static string BuildVb6ErrorHtml(string message)
    {
        var safeMessage = HtmlEncode(message);
        return string.Concat(
            "<!doctype html>",
            "<html lang=\"es\">",
            "<head>",
            "<meta charset=\"utf-8\" />",
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />",
            "<title>AlfaCore - Error</title>",
            "</head>",
            "<body>",
            "<pre>", safeMessage, "</pre>",
            "</body>",
            "</html>");
    }

    private static string HtmlEncode(string value)
        => System.Net.WebUtility.HtmlEncode(value ?? string.Empty);

    private static string JsStringEncode(string value)
        => (value ?? string.Empty)
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("'", "\\'", StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal);

    /// <summary>
    /// Genera el PDF de un catálogo público ya con la conexión activada (por el legacy endpoint
    /// con idbase en querystring, o por la ruta segura con token de ALFA_PUBLIC_LINK) — cuerpo
    /// compartido entre ambos endpoints de /api/catalogos/.../pdf para no duplicar la lógica de
    /// armado del PDF.
    /// </summary>
    private static async Task<IResult> GenerarPdfCatalogoAsync(
        int idInsert,
        string? idweb,
        string? vista,
        int? resolvedBaseId,
        IInterfacesCatalogosService catalogosSvc,
        IPuntoVentaService puntoVentaSvc,
        ICatalogoPublicoPdfService pdfSvc,
        CancellationToken ct,
        bool visitanteIdentificado = false)
    {
        var catalogo = await catalogosSvc.GetCatalogoPublicoAsync(idInsert, ct);
        if (catalogo is null)
            return Results.NotFound();

        // Misma regla que la página: anónimo respeta CATALOGO_MUESTRA_PRECIO_CONSUMIDOR (si no se
        // puede leer, falla cerrado: sin precios); cliente identificado por credencial personal
        // validada (sólo en la ruta con token) → con precios. La ruta legacy por IdInsert siempre es
        // anónima.
        bool muestraPrecios;
        try
        {
            muestraPrecios = await catalogosSvc.MuestraPreciosConsumidorFinalAsync(resolvedBaseId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            muestraPrecios = false;
        }

        catalogo = CatalogosPublicPriceVisibility.ParaVisitante(catalogo, muestraPrecios, visitanteAutenticado: visitanteIdentificado);

        var branding = await catalogosSvc.GetPublicIdentityAsync(idweb, ct);
        var settings = await puntoVentaSvc.GetSettingsAsync(ct);

        var esCuadricula = string.Equals(vista, "cuadricula", StringComparison.OrdinalIgnoreCase);
        var pdfBytes = await pdfSvc.GenerarPdfAsync(catalogo, branding, idweb, settings.FtpCodigoCta, resolvedBaseId, esCuadricula, ct);

        return Results.File(pdfBytes, "application/pdf", $"catalogo-{idInsert}.pdf");
    }

    /// <summary>
    /// Guard compartido por las dos rutas legacy sin token (GET de verificación y POST de mensajes en
    /// /api/conversaciones/whatsapp/webhook, sin "/{token}") -- se conservan para no romper lo que ya
    /// está configurado en Meta para el cliente actual (instalación monobase/legacy), pero NUNCA deben
    /// resolver tenant por sesión de UI en un host SaaS (multi-base): acá no hay circuito Blazor, así
    /// que ISessionService.GetActiveSession()/GetAllSessions() en modo SaaS terminan intentando leer
    /// NavigationManager.Uri y explotan con "RemoteNavigationManager has not been initialized" (ya
    /// visto en producción tumbando el POST de este mismo webhook con 500, ver el comentario de
    /// ConexionClienteService.GetActiveSession) -- se falla cerrado ANTES de tocar esa ruta de código,
    /// sin excepción ruidosa.
    ///
    /// En legacy/monobase (el único consumidor real confirmado) sólo se autoriza cuando hay
    /// EXACTAMENTE una base local configurada -- ni cero (no hay tenant al que atribuirle nada; no se
    /// depende de que BaseId=0 falle más abajo por falta de secreto, se corta acá mismo) ni más de una
    /// (un mismo AlfaCore atendiendo varias empresas: tampoco hay forma autoritativa de saber a cuál
    /// pertenece un webhook server-to-server sin token -- confiar en "la que esté marcada activa en ese
    /// instante" sería justamente la sesión de UI accidental que se quiere evitar). Con exactamente una,
    /// no hay ambigüedad posible (es "el cliente actual") y sigue funcionando igual que siempre.
    /// </summary>
    internal static bool IsLegacyWhatsAppWebhookTenantAuthoritative(IAppModeService appMode, ISessionService sessionService)
        => !appMode.IsSaaSMode && sessionService.GetAllSessions().Count == 1;

    /// <summary>
    /// Resuelve a qué base pertenece un token de webhook y, si existe, fuerza esa base como
    /// activa para el resto de este request (ver <see cref="ISessionService.SetWebhookOverride"/>).
    /// Devuelve el <c>IdBase</c> resuelto autoritativamente desde el token, o <c>null</c> si el
    /// token no corresponde a ninguna base — el caller debe responder 404 sin exponer si el token
    /// "casi" era válido. El caller debe usar este IdBase para cualquier decisión tenant-sensitive
    /// (p. ej. qué App Secret validar): un POST servidor-servidor de Meta no trae sesión Blazor,
    /// así que <see cref="ISessionService.GetActiveSession"/> no es una fuente confiable acá.
    /// </summary>
    internal static async Task<int?> TryResolveWebhookTenantAsync(
        string token,
        ICentralBasesService basesService,
        ISessionService sessionService,
        CancellationToken ct)
    {
        var baseInfo = await basesService.GetByWebhookTokenAsync(token, ct);
        if (baseInfo is null)
        {
            return null;
        }

        sessionService.SetWebhookOverride(new SessionDto
        {
            BaseId = baseInfo.IdBase,
            Nombre = baseInfo.Nombre,
            Servidor = baseInfo.DbServer,
            BaseDatos = baseInfo.DbName,
            Usuario = baseInfo.DbUser,
            Password = baseInfo.DbPassword,
            TrustServerCertificate = true
        });

        return baseInfo.IdBase;
    }

    /// <summary>
    /// Pagina del chat de soporte (ver /webchat/soporte). Usa el mismo widget que los sitios de
    /// clientes, en modo ventana. contexto y nombre vienen del legacy (cliente, empresa, usuario) y
    /// quedan en la conversacion para que el equipo sepa quien escribe.
    /// </summary>
    private static string BuildWebChatSoporteHtml(HttpRequest request, IConfiguration config)
    {
        static string Html(string value) => System.Net.WebUtility.HtmlEncode(value);
        static string Recortar(string? value, int max)
        {
            var limpio = (value ?? string.Empty).Trim();
            return limpio.Length > max ? limpio[..max] : limpio;
        }

        var siteKey = (config["WebChat:SoporteSiteKey"] ?? string.Empty).Trim();
        var titulo = Recortar(config["WebChat:SoporteTitulo"], 100);
        if (titulo.Length == 0)
            titulo = "Chat con soporte";

        var head = "<!DOCTYPE html><html lang=\"es\"><head><meta charset=\"utf-8\">"
            + "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
            + $"<title>{Html(titulo)}</title>"
            + "<style>html,body{margin:0;height:100%;background:#f8fafc;font-family:system-ui,'Segoe UI',sans-serif}"
            + ".aviso{max-width:420px;margin:15vh auto;padding:24px;text-align:center;color:#334155}</style></head><body>";

        if (!System.Text.RegularExpressions.Regex.IsMatch(siteKey, "^AC-[a-f0-9]{32}$"))
        {
            return head
                + "<div class=\"aviso\"><h2>Chat no disponible</h2>"
                + "<p>El chat con soporte todavia no esta configurado en este servidor.</p></div></body></html>";
        }

        var contexto = Recortar(request.Query["contexto"], 200);
        var nombre = Recortar(request.Query["nombre"], 80);

        return head
            + "<noscript><div class=\"aviso\">Para usar el chat hay que habilitar JavaScript.</div></noscript>"
            + $"<script src=\"/webchat/widget.js\" data-site=\"{Html(siteKey)}\" data-modo=\"ventana\""
            + $" data-contexto=\"{Html(contexto)}\" data-nombre=\"{Html(nombre)}\" defer></script>"
            + "</body></html>";
    }

    private const string WebChatReadRateLimitPolicy = "webchat-lectura";
    private const string WebChatWriteRateLimitPolicy = "webchat-escritura";
    private const long WebChatMaxBodyBytes = 16 * 1024;
    // imagen o audio de hasta 5 MB en base64 (+33 %) y los demás campos del JSON
    private const long WebChatMaxImageBodyBytes = 7 * 1024 * 1024 + 32 * 1024;
    private static readonly JsonSerializerOptions WebChatJsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Partición del rate limiting del chat web: clave de sitio + IP del visitante. No se usa el
    /// visitorId porque lo elige el propio cliente y rotarlo saltearía el límite.
    /// </summary>
    private static string BuildWebChatRateLimitKey(HttpContext context)
        => $"{context.Request.RouteValues["siteKey"]}|{context.Connection.RemoteIpAddress}";

    /// <summary>
    /// El widget corre en el dominio del cliente: se refleja el Origin para que el navegador deje
    /// leer la respuesta. Quién puede usar el chat lo decide <see cref="TryOpenWebChatAsync"/>
    /// (dominios permitidos), no este header.
    /// </summary>
    private static void ApplyWebChatCors(HttpRequest request, HttpResponse response)
    {
        if (!request.Path.StartsWithSegments("/api/webchat", StringComparison.OrdinalIgnoreCase))
            return;

        var origin = request.Headers.Origin.ToString();
        if (string.IsNullOrWhiteSpace(origin))
            return;

        response.Headers.AccessControlAllowOrigin = origin;
        response.Headers.Vary = "Origin";
    }

    /// <summary>
    /// Resuelve la base por la clave del sitio y valida canal activo + dominio permitido. Ante
    /// cualquier rechazo el caller responde 404, sin revelar si la clave existía.
    /// </summary>
    private static async Task<ConversacionWebChatConfigDto?> TryOpenWebChatAsync(
        string siteKey,
        HttpRequest request,
        IWebChatSiteKeyService siteKeys,
        IConversacionesConfigService configService,
        CancellationToken ct)
    {
        var idBase = await siteKeys.TryResolveTenantAsync(siteKey, ct);
        if (idBase is null)
            return null;

        var config = await configService.GetWebChatConfigAsync(idBase > 0 ? idBase : null, ct);
        if (!config.Activo || !(IsWebChatSameOriginRequest(request) || config.IsOriginAllowed(request.Headers.Origin.ToString())))
            return null;

        return config;
    }

    /// <summary>
    /// Pedido hecho desde una pagina del propio AlfaCore (ej. /webchat/soporte, que abre Alfa Gestion).
    /// El navegador no manda Origin en un GET al mismo sitio, asi que la lista de dominios lo
    /// rechazaba; Sec-Fetch-Site lo pone el navegador y una pagina externa no lo puede falsificar.
    /// </summary>
    private static bool IsWebChatSameOriginRequest(HttpRequest request)
        => string.IsNullOrWhiteSpace(request.Headers.Origin.ToString())
           && string.Equals(request.Headers["Sec-Fetch-Site"].ToString(), "same-origin", StringComparison.OrdinalIgnoreCase);

    private static async Task<IResult> HandleWebChatConfigAsync(
        string siteKey,
        HttpRequest request,
        HttpResponse response,
        IWebChatSiteKeyService siteKeys,
        IConversacionesConfigService configService,
        CancellationToken ct)
    {
        ApplyWebChatCors(request, response);
        DisableWebhookCaching(response);

        var config = await TryOpenWebChatAsync(siteKey, request, siteKeys, configService, ct);
        if (config is null)
            return Results.NotFound();

        return Results.Json(new WebChatWidgetConfigDto
        {
            Titulo = config.Titulo,
            Color = config.ColorSeguro,
            MensajeBienvenida = config.MensajeBienvenida,
            PermiteImagenes = config.PermiteImagenes,
            PermiteAudios = config.PermiteAudios
        });
    }

    private static async Task<IResult> HandleWebChatGetMessagesAsync(
        string siteKey,
        HttpRequest request,
        HttpResponse response,
        IWebChatSiteKeyService siteKeys,
        IConversacionesConfigService configService,
        IConversacionesService svc,
        CancellationToken ct)
    {
        ApplyWebChatCors(request, response);
        DisableWebhookCaching(response);

        var visitorId = request.Query["visitorId"].ToString();
        if (!WebChatMensajeEntranteRequest.IsValidVisitorId(visitorId))
            return Results.BadRequest();

        _ = long.TryParse(request.Query["since"].ToString(), out var since);

        if (await TryOpenWebChatAsync(siteKey, request, siteKeys, configService, ct) is null)
            return Results.NotFound();

        return Results.Json(await svc.ObtenerMensajesWebChatAsync(visitorId, since, ct));
    }

    private static async Task<IResult> HandleWebChatPostMessageAsync(
        string siteKey,
        HttpRequest request,
        HttpResponse response,
        IWebChatSiteKeyService siteKeys,
        IConversacionesConfigService configService,
        IConversacionesService svc,
        CancellationToken ct)
    {
        ApplyWebChatCors(request, response);
        DisableWebhookCaching(response);

        var bodySize = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (bodySize is { IsReadOnly: false })
            bodySize.MaxRequestBodySize = WebChatMaxBodyBytes;
        if (request.ContentLength is > WebChatMaxBodyBytes)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

        WebChatMensajeEntranteRequest? body;
        try
        {
            body = await JsonSerializer.DeserializeAsync<WebChatMensajeEntranteRequest>(request.Body, WebChatJsonOptions, ct);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException)
        {
            return Results.BadRequest();
        }

        if (body is null || !body.TryNormalize(out _))
            return Results.BadRequest(new { error = "No se pudo leer el mensaje." });

        if (await TryOpenWebChatAsync(siteKey, request, siteKeys, configService, ct) is null)
            return Results.NotFound();

        try
        {
            return Results.Json(await svc.RegistrarMensajeEntranteWebChatAsync(body, ct));
        }
        catch (InvalidOperationException)
        {
            return Results.BadRequest(new { error = "No se pudo registrar el mensaje." });
        }
    }

    /// <summary>
    /// Imagen del visitante (botón de clip o Ctrl+V en el widget): JSON con la imagen en base64.
    /// </summary>
    private static Task<IResult> HandleWebChatPostImageAsync(
        string siteKey,
        HttpRequest request,
        HttpResponse response,
        IWebChatSiteKeyService siteKeys,
        IConversacionesConfigService configService,
        IConversacionesService svc,
        CancellationToken ct)
        => HandleWebChatPostArchivoAsync<WebChatImagenEntranteRequest>(
            siteKey, request, response, siteKeys, configService, svc,
            body => body.ImagenBase64, WebChatImagenes.TryLeer, config => config.PermiteImagenes,
            "Este chat no recibe imágenes.", ct);

    /// <summary>Nota de voz del visitante (botón de micrófono en el widget): JSON con el audio en base64.</summary>
    private static Task<IResult> HandleWebChatPostAudioAsync(
        string siteKey,
        HttpRequest request,
        HttpResponse response,
        IWebChatSiteKeyService siteKeys,
        IConversacionesConfigService configService,
        IConversacionesService svc,
        CancellationToken ct)
        => HandleWebChatPostArchivoAsync<WebChatAudioEntranteRequest>(
            siteKey, request, response, siteKeys, configService, svc,
            body => body.AudioBase64, WebChatAudios.TryLeer, config => config.PermiteAudios,
            "Este chat no recibe notas de voz.", ct);

    private delegate bool WebChatLectorArchivo(string? base64, string? nombreArchivo, out WebChatArchivoEntrante? archivo, out string error);

    /// <summary>
    /// Imagen o audio del visitante. Límite propio de cuerpo (archivo de hasta 5 MB en base64) y la
    /// misma resolución de base y control de dominios que los mensajes de texto.
    /// </summary>
    private static async Task<IResult> HandleWebChatPostArchivoAsync<TRequest>(
        string siteKey,
        HttpRequest request,
        HttpResponse response,
        IWebChatSiteKeyService siteKeys,
        IConversacionesConfigService configService,
        IConversacionesService svc,
        Func<TRequest, string> base64,
        WebChatLectorArchivo leer,
        Func<ConversacionWebChatConfigDto, bool> permitido,
        string errorNoPermitido,
        CancellationToken ct)
        where TRequest : WebChatArchivoEntranteRequest
    {
        ApplyWebChatCors(request, response);
        DisableWebhookCaching(response);

        var bodySize = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (bodySize is { IsReadOnly: false })
            bodySize.MaxRequestBodySize = WebChatMaxImageBodyBytes;
        if (request.ContentLength is > WebChatMaxImageBodyBytes)
            return Results.Json(new { error = "El archivo es muy grande (máximo 5 MB)." }, statusCode: StatusCodes.Status413PayloadTooLarge);

        TRequest? body;
        try
        {
            body = await JsonSerializer.DeserializeAsync<TRequest>(request.Body, WebChatJsonOptions, ct);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException)
        {
            return Results.BadRequest(new { error = "No se pudo leer el archivo." });
        }

        if (body is null)
            return Results.BadRequest(new { error = "No se pudo leer el archivo." });

        var mensaje = body.ToMensajeRequest();
        if (!mensaje.TryNormalize(out _))
            return Results.BadRequest(new { error = "No se pudo leer el archivo." });

        if (!leer(base64(body), body.NombreArchivo, out var archivo, out var errorArchivo))
            return Results.BadRequest(new { error = errorArchivo });

        var config = await TryOpenWebChatAsync(siteKey, request, siteKeys, configService, ct);
        if (config is null)
            return Results.NotFound();
        if (!permitido(config))
            return Results.BadRequest(new { error = errorNoPermitido });

        try
        {
            return Results.Json(await svc.RegistrarArchivoEntranteWebChatAsync(mensaje, archivo!, ct));
        }
        catch (InvalidOperationException)
        {
            return Results.BadRequest(new { error = "No se pudo registrar el archivo." });
        }
    }

    /// <summary>
    /// Imagen de la conversación para el widget. El visitorId (aleatorio, solo lo conoce el
    /// navegador del visitante) limita a sus propias conversaciones.
    /// </summary>
    private static async Task<IResult> HandleWebChatGetAttachmentAsync(
        string siteKey,
        long idAdjunto,
        HttpRequest request,
        HttpResponse response,
        IWebChatSiteKeyService siteKeys,
        IConversacionesConfigService configService,
        IConversacionesService svc,
        CancellationToken ct)
    {
        ApplyWebChatCors(request, response);

        var visitorId = request.Query["visitorId"].ToString();
        if (!WebChatMensajeEntranteRequest.IsValidVisitorId(visitorId))
            return Results.BadRequest();

        if (await TryOpenWebChatAsync(siteKey, request, siteKeys, configService, ct) is null)
            return Results.NotFound();

        var adjunto = await svc.ObtenerAdjuntoWebChatAsync(visitorId, idAdjunto, ct);
        if (adjunto is null)
            return Results.NotFound();

        response.Headers.CacheControl = "private, max-age=3600";
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.ContentDisposition = "inline";
        return Results.File(adjunto.Bytes, adjunto.MimeType);
    }

    private static void DisableWebhookCaching(HttpResponse response)
    {
        response.Headers.CacheControl = "no-store, no-cache, max-age=0";
        response.Headers.Pragma = "no-cache";
        response.Headers.Expires = "0";
    }

    private static IResult PaginaPago(string mensaje, string? enlace = null, string? textoEnlace = null)
        => Results.Content(
            $"<!DOCTYPE html><html lang=\"es\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>Alfa Net - Pagos</title></head><body style=\"font-family:Segoe UI,Arial,sans-serif;max-width:480px;margin:48px auto;padding:0 16px\"><h1>Alfa Net</h1><p>{System.Net.WebUtility.HtmlEncode(mensaje)}</p>"
            + (enlace is null ? string.Empty : $"<p><a href=\"{System.Net.WebUtility.HtmlEncode(enlace)}\">{System.Net.WebUtility.HtmlEncode(textoEnlace ?? enlace)}</a></p>")
            + "</body></html>",
            "text/html; charset=utf-8");

    /// <summary>
    /// Webhook de Mercado Pago (terminal Point). Nunca se confía en el body de la notificación --
    /// se valida la firma HMAC-SHA256 del header x-signature (mismo esquema que
    /// C:\dev\AlfaMercadoPagoPoint\alfampoint\webhooks.py) y, recién si es válida, se vuelve a pedir
    /// el estado real de la orden a la API de Mercado Pago antes de actualizar dbo.MP_POINT_ORDENES.
    /// </summary>
    private static async Task<IResult> HandleMercadoPagoPointWebhookAsync(
        string token,
        HttpRequest request,
        HttpResponse response,
        ICentralBasesService basesService,
        ISessionService sessionService,
        IMercadoPagoPointConfigService mpConfig,
        IMercadoPagoPointPosService mpPos,
        IAppEventService appEvents,
        CancellationToken ct)
    {
        DisableWebhookCaching(response);

        if (await TryResolveWebhookTenantAsync(token, basesService, sessionService, ct) is null)
            return Results.NotFound();

        var secret = await mpConfig.ResolveWebhookSecretAsync(ct);
        if (string.IsNullOrWhiteSpace(secret))
            return Results.Unauthorized();

        if (!request.Headers.TryGetValue("x-signature", out var signatureHeader)
            || !request.Headers.TryGetValue("x-request-id", out var requestIdHeader))
            return Results.Unauthorized();

        string? ts = null;
        string? v1 = null;
        foreach (var part in signatureHeader.ToString().Split(','))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2)
                continue;

            var key = kv[0].Trim();
            var value = kv[1].Trim();
            if (string.Equals(key, "ts", StringComparison.OrdinalIgnoreCase)) ts = value;
            else if (string.Equals(key, "v1", StringComparison.OrdinalIgnoreCase)) v1 = value;
        }

        using var reader = new StreamReader(request.Body);
        var body = await reader.ReadToEndAsync(ct);

        JsonObject? payload;
        try { payload = JsonNode.Parse(body)?.AsObject(); }
        catch (JsonException) { payload = null; }

        var dataId = payload?.SelectPath("data.id").AsRawString()
            ?? payload?.GetStringOrNull("resource_id")
            ?? payload?.GetStringOrNull("id");

        if (string.IsNullOrWhiteSpace(ts) || string.IsNullOrWhiteSpace(v1) || string.IsNullOrWhiteSpace(dataId))
            return Results.BadRequest();

        var manifest = $"id:{dataId};request-id:{requestIdHeader};ts:{ts};";
        var computedBytes = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(manifest));
        var computed = Convert.ToHexString(computedBytes).ToLowerInvariant();

        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(computed), Encoding.UTF8.GetBytes(v1.ToLowerInvariant())))
        {
            await appEvents.LogErrorAsync("MercadoPagoPoint", "Webhook", new InvalidOperationException("Firma de webhook inválida."),
                "Se rechazó un webhook de Mercado Pago con firma inválida.", new { DataId = dataId }, ct: ct);
            return Results.Unauthorized();
        }

        try
        {
            await mpPos.ActualizarDesdeWebhookAsync(dataId, ct);
        }
        catch (Exception ex)
        {
            await appEvents.LogErrorAsync("MercadoPagoPoint", "Webhook", ex, "No se pudo procesar el webhook de Mercado Pago.", new { DataId = dataId }, ct: ct);
        }

        return Results.Ok();
    }

    /// <summary>
    /// Fija la base indicada como activa para este request (endpoint de descarga de adjuntos de
    /// Interfaces, que corre fuera del circuito Blazor y por eso no arrastra la base seleccionada).
    /// Valida que el usuario autenticado tenga acceso a esa base: superadmin ve todas, el resto solo
    /// las de su cliente. Devuelve <c>false</c> (el caller responde 404) si no hay usuario, la base
    /// no existe o el usuario no tiene acceso. <c>idBase == 0</c> se acepta como passthrough
    /// (modo legacy / base única: la resolución del scope ya devuelve la base correcta).
    /// </summary>
    private static async Task<bool> TryActivateInterfacesBaseAsync(
        int idBase,
        ISessionService sessionService,
        ICentralBasesService basesService,
        IAppUserSessionService appUserSession,
        CancellationToken ct)
    {
        if (idBase <= 0)
            return true;

        var user = appUserSession.CurrentUser;
        if (user is null)
            return false;

        var baseInfo = await basesService.GetByIdAsync(idBase, ct);
        if (baseInfo is null)
            return false;

        // Autorización: superadmin accede a todas; el resto solo a las bases de su cliente.
        if (!user.SuperAdmin &&
            !string.Equals(baseInfo.IdCliente.Trim(), user.IdCliente.Trim(), StringComparison.OrdinalIgnoreCase))
            return false;

        sessionService.SetWebhookOverride(new SessionDto
        {
            BaseId = baseInfo.IdBase,
            Nombre = baseInfo.Nombre,
            Servidor = baseInfo.DbServer,
            BaseDatos = baseInfo.DbName,
            Usuario = baseInfo.DbUser,
            Password = baseInfo.DbPassword,
            TrustServerCertificate = true
        });

        return true;
    }

    internal static async Task<IResult> HandleWhatsAppVerifyAsync(
        HttpRequest request,
        IConversacionesConfigService configService,
        IConfiguration configuration,
        IOptions<WhatsAppOptions> whatsAppOptions,
        ISessionService sessionService,
        CancellationToken ct,
        int? idBase = null)
    {
        var options = await configService.GetWhatsAppConfigAsync(ct);
        var mode = request.Query["hub.mode"].ToString();
        var verifyToken = request.Query["hub.verify_token"].ToString();
        var challenge = request.Query["hub.challenge"].ToString();

        string resultStatus;
        IResult result;
        if (!string.Equals(mode, "subscribe", StringComparison.OrdinalIgnoreCase))
        {
            resultStatus = "400_BAD_MODE";
            result = Results.BadRequest("Modo de verificación inválido.");
        }
        else if (!options.IsConfiguredForVerify)
        {
            resultStatus = "500_NOT_CONFIGURED";
            result = Results.Problem("WhatsApp VerifyToken no está configurado.", statusCode: StatusCodes.Status500InternalServerError);
        }
        else if (string.Equals(verifyToken, options.VerifyToken, StringComparison.Ordinal))
        {
            resultStatus = "200_CHALLENGE";
            result = Results.Text(challenge);
        }
        else
        {
            resultStatus = "401_MISMATCH";
            result = Results.Unauthorized();
        }

        await TryWriteWebhookVerifyDiagnosticAsync(configuration, whatsAppOptions.Value, options, sessionService, idBase, verifyToken, resultStatus, ct);
        return result;
    }

    /// <summary>
    /// Diagnóstico puntual del incidente Base4271/Base4264 (2026-09). Primera versión (commit
    /// 7d2686d4) escribía en Path.GetTempPath() -- en producción, corriendo como Windows Service bajo
    /// una cuenta con nombre (".\Administrador"), ese directorio resultó no determinístico: tras un
    /// 401 real confirmado (el handler SÍ ejecutó -- ver RESULT_STATUS más abajo, siempre se calcula
    /// ANTES de este trazo), no apareció ningún archivo ni en el TEMP de la cuenta ni en el de
    /// LocalSystem. Ahora escribe bajo AppContext.BaseDirectory (el propio directorio de instalación
    /// del servicio, donde el proceso ya tiene que poder leer sus propios binarios) -- misma carpeta
    /// "diagnostics" que ya usa AppExceptionLoggingMiddleware.TryWriteWebhookFailureDiagnostic para
    /// excepciones no manejadas de estas mismas rutas, así no se inventa una tercera convención de
    /// ubicación. Nunca expone el valor/longitud/hash/prefijo del token -- sólo presencia/fuente. Nunca
    /// debe alterar la respuesta HTTP real: el IResult ya se decidió antes de llamar acá.
    /// </summary>
    private static async Task TryWriteWebhookVerifyDiagnosticAsync(
        IConfiguration configuration,
        WhatsAppOptions fallbackOptions,
        ConversacionWhatsAppConfigDto effectiveConfig,
        ISessionService sessionService,
        int? idBase,
        string incomingVerifyToken,
        string resultStatus,
        CancellationToken ct)
    {
        try
        {
            // Valores RAW (sin Trim propio) directamente de cada eslabón pedido -- nunca reconstruidos
            // en paralelo: hostEnv sale de Environment.GetEnvironmentVariable dentro de ESTE proceso web,
            // hostConfig de IConfiguration del host real, hostOptions de IOptions<WhatsAppOptions>.Value
            // que ya tiene DI (fallbackOptions es exactamente ese .Value), effective es exactamente
            // ConversacionWhatsAppConfigDto.VerifyToken que devolvió
            // ConversacionesConfigService.GetWhatsAppConfigAsync para este IdBase, e incoming es
            // exactamente el hub.verify_token que llegó en el request real. Ninguno de los cinco se
            // vuelve a calcular acá aparte de leerlos -- sólo se usan para comparar por igualdad, nunca
            // se serializan.
            var hostEnvToken = Environment.GetEnvironmentVariable("WhatsApp__VerifyToken") ?? string.Empty;
            var hostConfigToken = configuration["WhatsApp:VerifyToken"] ?? string.Empty;
            var hostOptionsToken = fallbackOptions.VerifyToken ?? string.Empty;
            var effectiveToken = effectiveConfig.VerifyToken ?? string.Empty;
            var incomingToken = incomingVerifyToken ?? string.Empty;
            var tenantTokenPresent = await HasTenantVerifyTokenAsync(sessionService, ct);

            var directory = Path.Combine(AppContext.BaseDirectory, "diagnostics");
            Directory.CreateDirectory(directory);
            var record = new
            {
                UTC = DateTimeOffset.UtcNow,
                ID_BASE = idBase?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "N/A",
                HOST_ENV_TOKEN_PRESENT = !string.IsNullOrWhiteSpace(hostEnvToken),
                HOST_CONFIG_TOKEN_PRESENT = !string.IsNullOrWhiteSpace(hostConfigToken),
                HOST_OPTIONS_TOKEN_PRESENT = !string.IsNullOrWhiteSpace(hostOptionsToken),
                TENANT_TOKEN_PRESENT = tenantTokenPresent,
                EFFECTIVE_TOKEN_PRESENT = !string.IsNullOrWhiteSpace(effectiveToken),
                INCOMING_TOKEN_PRESENT = !string.IsNullOrWhiteSpace(incomingToken),
                TOKENS_MATCH = effectiveToken.Length > 0 && string.Equals(incomingToken, effectiveToken, StringComparison.Ordinal),
                RESULT_STATUS = resultStatus,

                // Matriz de igualdad ordinal exacta entre los cinco eslabones -- localiza en qué salto
                // concreto diverge el token, sin exponer valor/longitud/hash/prefijo/sufijo en ningún
                // campo. Cadena esperada Environment -> IConfiguration -> IOptions<WhatsAppOptions> ->
                // ConversacionesConfigService: si TENANT_TOKEN_PRESENT=false, ReadValue debe devolver
                // exactamente hostOptionsToken.Trim() como effective.
                HOST_ENV_EQUALS_HOST_CONFIG = string.Equals(hostEnvToken, hostConfigToken, StringComparison.Ordinal),
                HOST_CONFIG_EQUALS_HOST_OPTIONS = string.Equals(hostConfigToken, hostOptionsToken, StringComparison.Ordinal),
                HOST_ENV_EQUALS_HOST_OPTIONS = string.Equals(hostEnvToken, hostOptionsToken, StringComparison.Ordinal),

                HOST_OPTIONS_EQUALS_EFFECTIVE = string.Equals(hostOptionsToken, effectiveToken, StringComparison.Ordinal),
                HOST_CONFIG_EQUALS_EFFECTIVE = string.Equals(hostConfigToken, effectiveToken, StringComparison.Ordinal),
                HOST_ENV_EQUALS_EFFECTIVE = string.Equals(hostEnvToken, effectiveToken, StringComparison.Ordinal),

                INCOMING_EQUALS_HOST_ENV = string.Equals(incomingToken, hostEnvToken, StringComparison.Ordinal),
                INCOMING_EQUALS_HOST_CONFIG = string.Equals(incomingToken, hostConfigToken, StringComparison.Ordinal),
                INCOMING_EQUALS_HOST_OPTIONS = string.Equals(incomingToken, hostOptionsToken, StringComparison.Ordinal),
                INCOMING_EQUALS_EFFECTIVE = string.Equals(incomingToken, effectiveToken, StringComparison.Ordinal),

                // Sólo para distinguir "difieren de verdad" de "difieren únicamente por espacios/
                // whitespace sobrante" -- sigue sin revelar nada del contenido real.
                INCOMING_EQUALS_EFFECTIVE_AFTER_TRIM = string.Equals(incomingToken.Trim(), effectiveToken.Trim(), StringComparison.Ordinal),
                HOST_OPTIONS_EQUALS_EFFECTIVE_AFTER_TRIM = string.Equals(hostOptionsToken.Trim(), effectiveToken.Trim(), StringComparison.Ordinal)
            };
            var path = Path.Combine(directory, $"webhook-verify-trace-{DateTime.UtcNow:yyyyMMdd}.jsonl");
            File.AppendAllText(path, JsonSerializer.Serialize(record) + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch
        {
            // Diagnóstico best-effort: nunca debe enmascarar ni alterar la verificación real.
        }
    }

    /// <summary>
    /// Presencia (nunca el valor) de CONV_WHATSAPP_VERIFY_TOKEN en la base tenant activa -- aislado en
    /// su propio try/catch a propósito (mismo patrón que WEBHOOK_ROUTE_MATCHED en el inspector): si
    /// esta lectura extra falla (sin sesión activa, ruta legacy sin token, problema de conexión), el
    /// resto del trazo (env/config/options/effective/incoming/match/status) se sigue escribiendo igual.
    /// </summary>
    private static async Task<bool> HasTenantVerifyTokenAsync(ISessionService sessionService, CancellationToken ct)
    {
        try
        {
            var connectionString = sessionService.GetConnectionString();
            if (string.IsNullOrWhiteSpace(connectionString))
                return false;

            await using var cn = new SqlConnection(connectionString);
            const string sql = "SELECT VALOR FROM dbo.TA_CONFIGURACION WHERE UPPER(LTRIM(RTRIM(CLAVE))) = 'CONV_WHATSAPP_VERIFY_TOKEN';";
            var valor = await cn.QuerySingleOrDefaultAsync<string?>(new CommandDefinition(sql, cancellationToken: ct));
            return !string.IsNullOrWhiteSpace(valor);
        }
        catch
        {
            return false;
        }
    }

    internal static async Task<IResult> HandleWhatsAppMessageAsync(
        HttpRequest request,
        IConversacionesConfigService configService,
        IConversacionesService svc,
        IOptions<WhatsAppEmbeddedSignupOptions> embeddedSignupOptions,
        ISessionService sessionService,
        IWhatsAppAssetOwnershipStore ownershipStore,
        CancellationToken ct,
        Action<string>? traceStage = null,
        int? resolvedBaseId = null)
    {
        // Se pasa resolvedBaseId explícitamente (no el overload sin base) para que
        // ResolveTenantConnection valide que la sesión resuelta coincide con la base del token
        // ANTES de tocar cualquier tabla -- defensa en profundidad además del webhook override
        // que ya setea TryResolveWebhookTenantAsync: si alguna vez ese override no coincidiera
        // con resolvedBaseId, esto falla cerrado en vez de leer la configuración de otra base.
        var options = await configService.GetWhatsAppConfigAsync(resolvedBaseId, ct);

        // El tenant lo resuelve autoritativamente TryResolveWebhookTenantAsync desde el token de la
        // ruta (resolvedBaseId). Sólo la ruta legacy sin token (sin resolvedBaseId) usa la sesión.
        var webhookBaseId = resolvedBaseId ?? sessionService.GetActiveSession()?.BaseId ?? 0;

        using var reader = new StreamReader(request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var rawPayload = await reader.ReadToEndAsync(ct);
        traceStage?.Invoke("BODY_READ");

        // Selector read-only del secreto: el ownership central del phone_number_id decide ES vs
        // legacy (NO AllowedBaseIds, NO el payload como autoridad). Sin escrituras, antes del HMAC.
        var phoneNumberIds = ExtractWhatsAppPhoneNumberIds(rawPayload);
        var accountWabaIds = WhatsAppCoexistenceAccountEvents.ExtractWabaIds(rawPayload);
        var wabaOwnerships = new List<WhatsAppWabaOwnership>();
        var accountWabaSinDuenio = false;
        foreach (var wabaId in accountWabaIds)
        {
            var owner = await ownershipStore.GetWabaOwnershipAsync(wabaId, ct);
            if (owner is null || owner.IdBase != webhookBaseId)
            {
                accountWabaSinDuenio = true;
                continue;
            }
            wabaOwnerships.Add(owner);
        }

        // account_update de una WABA que esta base no tiene (p. ej. PARTNER_APP_INSTALLED de un alta que
        // todavía no registró ownership): se verifica la firma con el secreto de la app central y se
        // contesta 200 SIN procesarlo. Un 404/500 haría que Meta reintente y, si se acumulan fallas,
        // que frene la entrega de avisos de toda la app. Nunca se procesa en otra base.
        if (accountWabaSinDuenio)
        {
            // Sin parsear el payload en el handler antes del HMAC: el selector trabaja sobre el texto crudo
            // (igual que ExtractWhatsAppPhoneNumberIds) y solo decide qué secreto verificar.
            if (phoneNumberIds.Count == 0
                && WhatsAppCoexistenceAccountEvents.IsAccountOnly(rawPayload)
                && embeddedSignupOptions.Value.Enabled
                && !string.IsNullOrWhiteSpace(embeddedSignupOptions.Value.AppSecret))
            {
                if (!IsValidMetaSignature(rawPayload, embeddedSignupOptions.Value.AppSecret.Trim(), request.Headers["X-Hub-Signature-256"].ToString()))
                    return Results.Unauthorized();
                traceStage?.Invoke("ACCOUNT_UPDATE_IGNORED_NOT_OWNED");
                return Results.Ok(new { ignorado = "account_update de una cuenta que no pertenece a esta base" });
            }
            return Results.NotFound();
        }
        var phoneOwnerships = new List<WhatsAppPhoneOwnership>();
        foreach (var phoneNumberId in phoneNumberIds)
        {
            var ownership = await ownershipStore.GetPhoneOwnershipAsync(phoneNumberId, ct);
            if (ownership is not null)
                phoneOwnerships.Add(ownership);
        }
        var baseHasEsFootprint = webhookBaseId > 0
            && phoneOwnerships.Count == 0
            && await ownershipStore.HasEmbeddedSignupFootprintAsync(webhookBaseId, ct);

        var secretResolution = ResolveWhatsAppWebhookAppSecret(
            embeddedSignupOptions.Value,
            webhookBaseId,
            phoneOwnerships,
            phoneNumberIds.Count > 0,
            baseHasEsFootprint,
            options.AppSecret,
            wabaOwnerships);
        traceStage?.Invoke("OPTIONS_RESOLVED");

        switch (secretResolution.Outcome)
        {
            case WhatsAppWebhookSecretOutcome.RejectCrossTenant:
                traceStage?.Invoke("REJECTED_CROSS_TENANT");
                return Results.NotFound();
            case WhatsAppWebhookSecretOutcome.RejectUnknownPhoneForEsBase:
                traceStage?.Invoke("REJECTED_UNKNOWN_PHONE");
                return Results.NotFound();
            case WhatsAppWebhookSecretOutcome.RejectEmbeddedSignupDisabled:
                traceStage?.Invoke("REJECTED_ES_DISABLED");
                return Results.Problem("WhatsApp Embedded Signup está deshabilitado para este número.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var appSecret = secretResolution.Secret;
        if (string.IsNullOrWhiteSpace(appSecret))
            return Results.Problem("WhatsApp App Secret no está configurado.", statusCode: StatusCodes.Status500InternalServerError);

        var signature = request.Headers["X-Hub-Signature-256"].ToString();
        traceStage?.Invoke(string.IsNullOrWhiteSpace(signature)
            ? "SIGNATURE_HEADER_MISSING"
            : "SIGNATURE_HEADER_PRESENT");
        if (!IsValidMetaSignature(rawPayload, appSecret, signature))
            return Results.Unauthorized();
        traceStage?.Invoke("SIGNATURE_VALID");

        using var payload = JsonDocument.Parse(string.IsNullOrWhiteSpace(rawPayload) ? "{}" : rawPayload);
        traceStage?.Invoke("JSON_PARSED");
        var headers = request.Headers.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.ToString(),
            StringComparer.OrdinalIgnoreCase);

        var result = await svc.RegisterIncomingWebhookAsync(new ConversacionWebhookRequest
        {
            Payload = payload,
            RawPayload = rawPayload,
            Headers = headers,
            TraceStage = traceStage
        }, ct);

        traceStage?.Invoke("COMPLETED");
        return Results.Ok(result);
    }

    private static string SanitizeWebhookDiagnostic(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var sanitized = value;
        sanitized = Regex.Replace(sanitized, @"(?i)(bearer\s+)[^\s]+", "$1[REDACTED]");
        sanitized = Regex.Replace(sanitized, @"(?i)(sha256=)[0-9a-f]+", "$1[REDACTED]");
        sanitized = Regex.Replace(sanitized, @"(?i)([?&](?:access_token|appsecret|verify_token|webhooktoken)=)[^&\s]+", "$1[REDACTED]");
        sanitized = Regex.Replace(sanitized, @"(?i)(/(?:webhook)/)[^?\s/]+", "$1[REDACTED]");
        sanitized = Regex.Replace(sanitized, @"(?<![A-Za-z0-9_-])[A-Fa-f0-9]{32,}(?![A-Za-z0-9_-])", "[REDACTED_IDENTIFIER]");
        sanitized = Regex.Replace(sanitized, @"(?<![A-Za-z0-9_-])[A-Za-z0-9_-]{48,}(?![A-Za-z0-9_-])", "[REDACTED_IDENTIFIER]");
        sanitized = Regex.Replace(sanitized, @"(?<!\d)\d{8,}(?!\d)", "[REDACTED_NUMBER]");
        return sanitized.Length <= 6000 ? sanitized : sanitized[..6000];
    }

    // This fallback is intentionally independent from ILogger: ANCM/IIS deployments may not retain request logs.
    // It is best-effort only and must never change the HTTP result sent back to Meta.
    private static void TryWriteWebhookFailureDiagnostic(string correlationId, string stage, Exception exception)
    {
        try
        {
            var directory = Path.Combine(Path.GetTempPath(), "AlfaCore", "webhook-diagnostics");
            Directory.CreateDirectory(directory);
            var record = new
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                CorrelationId = correlationId,
                Stage = stage,
                ExceptionType = exception.GetType().FullName ?? exception.GetType().Name,
                ExceptionMessage = SanitizeWebhookDiagnostic(exception.Message),
                InnerExceptionType = exception.InnerException?.GetType().FullName ?? string.Empty,
                InnerExceptionMessage = SanitizeWebhookDiagnostic(exception.InnerException?.Message),
                StackTrace = SanitizeWebhookDiagnostic(exception.StackTrace)
            };
            var path = Path.Combine(directory, $"tenant-webhook-failures-{DateTime.UtcNow:yyyyMMdd}.jsonl");
            File.AppendAllText(path, JsonSerializer.Serialize(record) + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch
        {
            // Diagnostics must not mask or alter the original webhook failure.
        }
    }

    // Registro best-effort para el caso en que el webhook responde 5xx SIN lanzar excepción
    // (Results.Problem devuelto normalmente). No registra body, teléfono, tokens ni firma:
    // solo correlación, etapa y clasificación. Nunca altera la respuesta enviada a Meta.
    private static void TryWriteWebhookOutcomeDiagnostic(string correlationId, string stage, int statusCode, string reasonCode)
    {
        try
        {
            var directory = Path.Combine(Path.GetTempPath(), "AlfaCore", "webhook-diagnostics");
            Directory.CreateDirectory(directory);
            var record = new
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                CorrelationId = correlationId,
                Stage = stage,
                Outcome = "RETURNED_5XX",
                StatusCode = statusCode,
                ReasonCode = reasonCode
            };
            var path = Path.Combine(directory, $"tenant-webhook-outcome-failures-{DateTime.UtcNow:yyyyMMdd}.jsonl");
            File.AppendAllText(path, JsonSerializer.Serialize(record) + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch
        {
            // El diagnóstico nunca debe enmascarar ni alterar el resultado original del webhook.
        }
    }


    internal enum WhatsAppWebhookSecretOutcome
    {
        Legacy,
        EmbeddedSignup,
        RejectEmbeddedSignupDisabled,
        RejectCrossTenant,
        RejectUnknownPhoneForEsBase
    }

    internal readonly record struct WhatsAppWebhookSecretResolution(WhatsAppWebhookSecretOutcome Outcome, string Secret);

    /// <summary>
    /// Elige el App Secret para validar la firma del webhook basándose en el OWNERSHIP central del
    /// phone_number_id (nunca en AllowedBaseIds ni en el payload como autoridad). El
    /// <paramref name="phoneOwnerships"/> son las filas de ownership que EXISTEN para los
    /// phone_number_ids del payload; se cotejan siempre contra la base resuelta del token.
    /// </summary>
    internal static WhatsAppWebhookSecretResolution ResolveWhatsAppWebhookAppSecret(
        WhatsAppEmbeddedSignupOptions embeddedSignupOptions,
        int resolvedBaseId,
        IReadOnlyCollection<WhatsAppPhoneOwnership> phoneOwnerships,
        bool anyPhoneNumberIdInPayload,
        bool baseHasEmbeddedSignupFootprint,
        string? legacyAppSecret,
        IReadOnlyCollection<WhatsAppWabaOwnership>? wabaOwnerships = null)
    {
        ArgumentNullException.ThrowIfNull(embeddedSignupOptions);
        ArgumentNullException.ThrowIfNull(phoneOwnerships);

        // owned por otra base => cross-tenant, rechazar (no elegir secreto).
        if (phoneOwnerships.Any(o => o.IdBase != resolvedBaseId) || (wabaOwnerships?.Any(o => o.IdBase != resolvedBaseId) ?? false))
            return new(WhatsAppWebhookSecretOutcome.RejectCrossTenant, string.Empty);

        // owned por la base resuelta => asset ES.
        if (phoneOwnerships.Any(o => o.IdBase == resolvedBaseId) || (wabaOwnerships?.Any(o => o.IdBase == resolvedBaseId) ?? false))
            return embeddedSignupOptions.Enabled
                ? new(WhatsAppWebhookSecretOutcome.EmbeddedSignup, embeddedSignupOptions.AppSecret.Trim())
                : new(WhatsAppWebhookSecretOutcome.RejectEmbeddedSignupDisabled, string.Empty);

        // sin ownership: base con footprint ES => phone desconocido, fail closed; si no => legacy.
        if (anyPhoneNumberIdInPayload && embeddedSignupOptions.Enabled && baseHasEmbeddedSignupFootprint)
            return new(WhatsAppWebhookSecretOutcome.RejectUnknownPhoneForEsBase, string.Empty);

        return new(WhatsAppWebhookSecretOutcome.Legacy, legacyAppSecret?.Trim() ?? string.Empty);
    }

    // Selector read-only: extrae metadata.phone_number_id del body crudo ANTES de validar la firma.
    // El payload nunca es autoridad; sólo indica qué ownership central consultar. Sólo devuelve ids
    // puramente numéricos (los de Meta lo son) para no romper la normalización del ownership store.
    // Soporta DOS sobres: el clásico entry[].changes[].value.metadata (messages/statuses/
    // smb_message_echoes -- éste último ya venía cubierto acá porque no se filtraba por field) y el de
    // Coexistence history/smb_app_state_sync (sin "entry": {event, data:{metadata:{phone_number_id}}}).
    internal static IReadOnlyList<string> ExtractWhatsAppPhoneNumberIds(string rawPayload)
    {
        if (string.IsNullOrWhiteSpace(rawPayload))
            return [];

        try
        {
            using var doc = JsonDocument.Parse(rawPayload);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return [];

            var ids = new HashSet<string>(StringComparer.Ordinal);

            if (doc.RootElement.TryGetProperty("entry", out var entries) && entries.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in entries.EnumerateArray())
                {
                    if (!entry.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array)
                        continue;
                    foreach (var change in changes.EnumerateArray())
                    {
                        if (!change.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Object)
                            continue;
                        AddPhoneNumberIdFromMetadata(value, ids);
                    }
                }
            }

            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                AddPhoneNumberIdFromMetadata(data, ids);

            return ids.ToArray();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static void AddPhoneNumberIdFromMetadata(JsonElement container, HashSet<string> ids)
    {
        if (!container.TryGetProperty("metadata", out var metadata) || metadata.ValueKind != JsonValueKind.Object)
            return;
        if (!metadata.TryGetProperty("phone_number_id", out var pid) || pid.ValueKind != JsonValueKind.String)
            return;
        var id = (pid.GetString() ?? string.Empty).Trim();
        if (id.Length > 0 && id.All(static c => c is >= '0' and <= '9'))
            ids.Add(id);
    }

    private static async Task<IResult> HandleInstagramVerifyAsync(
        HttpRequest request,
        IConversacionesConfigService configService,
        CancellationToken ct)
    {
        var options = await configService.GetInstagramConfigAsync(ct);
        var mode = request.Query["hub.mode"].ToString();
        var verifyToken = request.Query["hub.verify_token"].ToString();
        var challenge = request.Query["hub.challenge"].ToString();

        if (string.IsNullOrWhiteSpace(options.VerifyToken))
            return Results.Problem("Instagram VerifyToken no está configurado.", statusCode: StatusCodes.Status500InternalServerError);

        if (mode == "subscribe" && verifyToken == options.VerifyToken)
            return Results.Text(challenge, "text/plain");

        return Results.Unauthorized();
    }

    private static async Task<IResult> HandleInstagramMessageAsync(
        HttpRequest request,
        IConversacionesConfigService configService,
        IConversacionesService svc,
        CancellationToken ct)
    {
        var options = await configService.GetInstagramConfigAsync(ct);
        if (string.IsNullOrWhiteSpace(options.AppSecret))
            return Results.Problem("Instagram App Secret no está configurado.", statusCode: StatusCodes.Status500InternalServerError);

        using var reader = new StreamReader(request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var rawPayload = await reader.ReadToEndAsync(ct);
        var signature = request.Headers["X-Hub-Signature-256"].ToString();
        if (!IsValidMetaSignature(rawPayload, options.AppSecret, signature))
            return Results.Unauthorized();

        using var payload = JsonDocument.Parse(rawPayload);
        var result = await svc.RegisterIncomingInstagramWebhookAsync(new ConversacionWebhookRequest
        {
            Payload = payload,
            RawPayload = rawPayload,
            Headers = request.Headers.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.ToString(),
                StringComparer.OrdinalIgnoreCase)
        }, ct);

        return Results.Ok(result);
    }

    private static async Task<IResult> HandleFacebookVerifyAsync(
        HttpRequest request,
        IConversacionesConfigService configService,
        CancellationToken ct)
    {
        var options = await configService.GetFacebookConfigAsync(ct);
        var mode = request.Query["hub.mode"].ToString();
        var verifyToken = request.Query["hub.verify_token"].ToString();
        var challenge = request.Query["hub.challenge"].ToString();

        if (string.IsNullOrWhiteSpace(options.VerifyToken))
            return Results.Problem("Facebook VerifyToken no está configurado.", statusCode: StatusCodes.Status500InternalServerError);

        if (mode == "subscribe" && verifyToken == options.VerifyToken)
            return Results.Text(challenge, "text/plain");

        return Results.Unauthorized();
    }

    private static async Task<IResult> HandleFacebookMessageAsync(
        HttpRequest request,
        IConversacionesConfigService configService,
        IConversacionesService svc,
        CancellationToken ct)
    {
        var options = await configService.GetFacebookConfigAsync(ct);
        if (string.IsNullOrWhiteSpace(options.AppSecret))
            return Results.Problem("Facebook App Secret no está configurado.", statusCode: StatusCodes.Status500InternalServerError);

        using var reader = new StreamReader(request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var rawPayload = await reader.ReadToEndAsync(ct);
        var signature = request.Headers["X-Hub-Signature-256"].ToString();
        if (!IsValidMetaSignature(rawPayload, options.AppSecret, signature))
            return Results.Unauthorized();

        using var payload = JsonDocument.Parse(rawPayload);
        var result = await svc.RegisterIncomingFacebookWebhookAsync(new ConversacionWebhookRequest
        {
            Payload = payload,
            RawPayload = rawPayload,
            Headers = request.Headers.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.ToString(),
                StringComparer.OrdinalIgnoreCase)
        }, ct);

        return Results.Ok(result);
    }

    private static async Task<IResult> HandleMercadoLibreMessageAsync(
        HttpRequest request,
        IConversacionesService svc,
        CancellationToken ct)
    {
        using var reader = new StreamReader(request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var rawPayload = await reader.ReadToEndAsync(ct);
        using var payload = JsonDocument.Parse(string.IsNullOrWhiteSpace(rawPayload) ? "{}" : rawPayload);

        var result = await svc.RegisterIncomingMercadoLibreWebhookAsync(new ConversacionWebhookRequest
        {
            Payload = payload,
            RawPayload = rawPayload,
            Headers = request.Headers.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.ToString(),
                StringComparer.OrdinalIgnoreCase)
        }, ct);

        return Results.Ok(result);
    }

    internal static bool IsValidMetaSignature(string rawPayload, string appSecret, string signature)
    {
        const string prefix = "sha256=";
        if (string.IsNullOrWhiteSpace(rawPayload)
            || string.IsNullOrWhiteSpace(appSecret)
            || string.IsNullOrWhiteSpace(signature)
            || !signature.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            var expected = Convert.FromHexString(signature[prefix.Length..]);
            var actual = HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(appSecret.Trim()),
                Encoding.UTF8.GetBytes(rawPayload));
            return expected.Length == actual.Length
                && CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static void WriteStartupError(string message, Exception exception)
    {
        var fullMessage = $"{message}{Environment.NewLine}{exception}";

        try
        {
            Console.Error.WriteLine(fullMessage);
        }
        catch
        {
            // Avoid masking the original startup failure if stderr is unavailable.
        }

        try
        {
            Trace.TraceError(fullMessage);
        }
        catch
        {
            // Best-effort diagnostic fallback only.
        }
    }
}



