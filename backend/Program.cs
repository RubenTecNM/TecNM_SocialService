using PdfSharp.Fonts;
using TecNM.Api.Modules.Expedients.Pdf;
using TecNM.Api.Modules.Expedients.Templates;
using System.Text;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TecNM.Api.Core.Entities;
using TecNM.Api.Core.Http;
using TecNM.Api.Core.OpenApi;
using TecNM.Api.Core.Security;
using TecNM.Api.Core.Storage;
using TecNM.Api.Data;
using TecNM.Api.Modules.Audit;
using TecNM.Api.Modules.Auth;
using TecNM.Api.Modules.Catalogs;
using TecNM.Api.Modules.Companies;
using TecNM.Api.Modules.Expedients;
using TecNM.Api.Modules.Integration;
using TecNM.Api.Modules.Internships;
using TecNM.Api.Modules.Quality;
using TecNM.Api.Modules.Realtime;
using TecNM.Api.Modules.Reports;
using TecNM.Api.Modules.SocialService;
using TecNM.Api.Modules.Students;
using TecNM.Api.Modules.SystemAdmin;
using TecNM.Api.Modules.Users;

const string FrontendCors = "Frontend";

LoadDotEnv();

const string ImportTemplatesArg = "--import-document-templates";
const string ImportBrandingArg = "--import-document-branding";
const string CheckFontsArg = "--check-fonts";
var builder = WebApplication.CreateBuilder(args.Where(arg => arg != ImportTemplatesArg && arg != ImportBrandingArg && arg != CheckFontsArg).ToArray());
var configuration = builder.Configuration;

var fontsRoot = configuration["Documents:FontsRootPath"]
    ?? Path.Combine(builder.Environment.ContentRootPath, "Resources", "Documents", "fonts");
var bundledFontsRoot = Path.Combine(builder.Environment.ContentRootPath, "Resources", "Documents", "fonts", "bundled");
var fontResolver = new OfficialFontResolver(fontsRoot, bundledFontsRoot);
GlobalFontSettings.FontResolver ??= fontResolver;

if (args.Contains(CheckFontsArg))
{
    var diagnostics = fontResolver.ValidateRequiredFonts(["Arial", "Century Gothic"]);
    foreach (var d in diagnostics)
    {
        Console.WriteLine($"[OK] Fuente '{d.Family}' -> {d.FilePath} ({d.Source})");
    }

    var pdfSvc = new OfficialPdfService(builder.Environment, configuration);
    var actBytes = pdfSvc.Generate("ss-individual-act", new Dictionary<string, object?>
    {
        ["actBody"] = "Prueba de verificación de fuentes tipográficas (Arial) en entorno de ejecución.",
        ["actDate"] = "Monclova, Coahuila a 05 de diciembre de 2026.",
        ["outreachAuthority"] = "Jefatura de Vinculación",
        ["directorAuthority"] = "Dirección del Instituto"
    });
    var ppBytes = pdfSvc.Generate("pp-evaluation", new Dictionary<string, object?>
    {
        ["studentFullName"] = "Prueba de Verificación Tipográfica",
        ["evaluationStartDate"] = new DateOnly(2026, 1, 12),
        ["evaluationEndDate"] = new DateOnly(2026, 6, 12)
    });
    var cpSample = TemplateSamples.Create(longSample: false);
    var ssCpBytes = pdfSvc.Generate("ss-presentation-letter", cpSample);
    var ppCpBytes = pdfSvc.Generate("pp-presentation-letter", cpSample);
    var cpOut = Environment.GetEnvironmentVariable("CHECK_CP_OUTPUT");
    if (!string.IsNullOrWhiteSpace(cpOut)) File.WriteAllBytes(cpOut, ppCpBytes);
    Console.WriteLine($"[OK] Prellenado verificado en memoria: ss-individual-act ({actBytes.Length} bytes), pp-evaluation ({ppBytes.Length} bytes), ss-presentation-letter ({ssCpBytes.Length} bytes), pp-presentation-letter ({ppCpBytes.Length} bytes).");
    return;
}

var securityConfig = SecurityConfigurationValidator.Validate(configuration, builder.Environment);
var connectionString = securityConfig.ConnectionString;
var jwtSettings = securityConfig.JwtSettings;
var allowedOrigins = securityConfig.AllowedOrigins;
var issuer = jwtSettings.Issuer;
var audience = jwtSettings.Audience;
var signingKey = jwtSettings.SigningKey;

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<AuditInterceptor>();
builder.Services.AddScoped<AuditSessionInterceptor>();

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddControllers();
builder.Services.AddMemoryCache();
builder.Services.AddTecNmOpenApi(configuration, builder.Environment);
builder.Services.Configure<IntegrationOptions>(configuration.GetSection(IntegrationOptions.SectionName));
builder.Services.Configure<PostalCodeServiceOptions>(configuration.GetSection(PostalCodeServiceOptions.SectionName));
builder.Services.Configure<BackupOptions>(configuration.GetSection(BackupOptions.SectionName));
builder.Services.AddHttpClient<IPostalCodeLookupClient, PostalCodeLookupService>((serviceProvider, client) =>
{
    var opts = serviceProvider.GetRequiredService<IOptions<PostalCodeServiceOptions>>().Value;
    var baseUrl = string.IsNullOrWhiteSpace(opts.BaseUrl) ? "https://api.zippopotam.us/" : opts.BaseUrl.Trim();
    if (!baseUrl.EndsWith('/')) baseUrl += "/";
    client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
    client.Timeout = TimeSpan.FromSeconds(Math.Clamp(opts.TimeoutSeconds, 1, 30));
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("TecNM-SSPP/1.0");
});
builder.Services.AddSignalR();
builder.Services.AddSingleton<DocumentReviewPresenceRegistry>();
builder.Services.AddScoped<IRealtimeNotifier, SignalRRealtimeNotifier>();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(serviceProvider => new ReadReplicaHealthGuard(
    securityConfig.ConnectionString,
    securityConfig.ReadOnlyConnectionString,
    securityConfig.UsesDedicatedReadReplica,
    securityConfig.ReplicaMaxLagSeconds,
    securityConfig.ReplicaFallbackSeconds,
    serviceProvider.GetRequiredService<TimeProvider>(),
    serviceProvider.GetRequiredService<ILogger<ReadReplicaHealthGuard>>()));

builder.Services.AddDbContext<TecNMDbContext>((serviceProvider, options) =>
{
    var auditInterceptor = serviceProvider.GetRequiredService<AuditInterceptor>();
    var auditSessionInterceptor = serviceProvider.GetRequiredService<AuditSessionInterceptor>();
    options.UseNpgsql(connectionString)
           .AddInterceptors(auditInterceptor, auditSessionInterceptor);
});

builder.Services.AddDbContext<TecNMReadOnlyDbContext>((serviceProvider, options) =>
{
    var replicaGuard = serviceProvider.GetRequiredService<ReadReplicaHealthGuard>();
    options.UseNpgsql(replicaGuard.ResolveConnectionString())
           .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
});

builder.Services.AddSingleton<IFileStorage, LocalFileStorage>();
builder.Services.AddSingleton(securityConfig.LoginControl);
builder.Services.AddHttpClient<ILoginControlClient, LoginControlClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
})
.ConfigurePrimaryHttpMessageHandler(() =>
{
    var handler = new HttpClientHandler
    {
        AllowAutoRedirect = false
    };
    var tlsCallback = LoginControlTlsValidator.CreateValidationCallback(securityConfig.LoginControl);
    if (tlsCallback is not null)
    {
        handler.ServerCertificateCustomValidationCallback = tlsCallback;
    }
    return handler;
});
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<UsersService>();
builder.Services.AddScoped<CareersService>();
builder.Services.AddScoped<AcademicPeriodsService>();
builder.Services.AddScoped<ActivityTypesService>();
builder.Services.AddScoped<SocialServiceProgramsService>();
builder.Services.AddScoped<InstitutionalAuthoritiesService>();
builder.Services.AddScoped<DocumentSeriesService>();
builder.Services.AddScoped<CompaniesService>();
builder.Services.AddScoped<SupervisorsService>();
builder.Services.AddScoped<AgreementsService>();
builder.Services.AddScoped<StudentsService>();
builder.Services.AddScoped<StudentImportsService>();
builder.Services.AddScoped<StudentAccountsService>();
builder.Services.AddScoped<ImssEligibilityService>();
builder.Services.AddSingleton<OfficialPdfService>();
builder.Services.AddSingleton<PresentationLetterPdfGenerator>();
builder.Services.AddScoped<TemplateCatalog>();
builder.Services.AddScoped<TemplateManagement>();
builder.Services.AddScoped<TemplateBranding>();
builder.Services.AddScoped<BrandingImport>();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});
builder.Services.AddScoped<DocumentsService>();
builder.Services.AddScoped<SocialServiceService>();
builder.Services.AddScoped<InternshipsService>();
builder.Services.AddScoped<QualityService>();
builder.Services.AddScoped<AuditLogsService>();
builder.Services.AddScoped<AuditRecordsService>();
builder.Services.AddScoped<ReportsService>();
builder.Services.AddScoped<IntegrationService>();
builder.Services.AddSingleton<ResourceMonitorService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ResourceMonitorService>());
builder.Services.AddSingleton<BackupJobCoordinator>();
builder.Services.AddScoped<BackupCatalogService>();
builder.Services.AddScoped<SystemHealthService>();
builder.Services.AddScoped<SystemMaintenanceService>();

builder.Services.AddSingleton(jwtSettings);
builder.Services.AddCors(options => options.AddPolicy(FrontendCors, policy =>
    policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = issuer,
            ValidateAudience = true,
            ValidAudience = audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            NameClaimType = "name",
            RoleClaimType = "role",
            ClockSkew = TimeSpan.Zero
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var idText = context.Principal?.FindFirst("sub")?.Value;
                if (!long.TryParse(idText, out var id)) { context.Fail("Sesión inválida."); return; }
                var db = context.HttpContext.RequestServices.GetRequiredService<TecNMDbContext>();
                var account = await db.Users.Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
                    .SingleOrDefaultAsync(u => u.Id == id, context.HttpContext.RequestAborted);
                if (account is null || !account.IsActive
                    || !int.TryParse(context.Principal?.FindFirst("sv")?.Value, out var sessionVersion)
                    || sessionVersion != account.SessionVersion) { context.Fail("Sesión inválida."); return; }

                var lcOptions = context.HttpContext.RequestServices.GetRequiredService<LoginControlOptions>();
                if (lcOptions.IsConfigured)
                {
                    if (!Guid.TryParse(context.Principal?.FindFirst("lc_uid")?.Value, out var lcUid)
                        || !Guid.TryParse(context.Principal?.FindFirst("lc_sid")?.Value, out var lcSid)
                        || !DateTimeOffset.TryParseExact(
                            context.Principal?.FindFirst("lc_exp")?.Value,
                            "O",
                            System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.RoundtripKind,
                            out var lcExp))
                    {
                        context.Fail("Sesión central inválida.");
                        return;
                    }

                    var lcClient = context.HttpContext.RequestServices.GetRequiredService<ILoginControlClient>();
                    var isCentralValid = await lcClient.ValidateSessionAsync(lcUid, lcSid, lcExp, context.HttpContext.RequestAborted);
                    if (!isCentralValid)
                    {
                        context.Fail("La sesión central fue revocada o expiró.");
                        return;
                    }
                }

                var identity = (ClaimsIdentity)context.Principal!.Identity!;
                foreach (var claim in identity.Claims.Where(c => c.Type is "role" or "roles" || c.Type == ClaimTypes.Role).ToArray())
                    identity.RemoveClaim(claim);
                foreach (var role in account.UserRoles.Where(ur => ur.Role != null && ur.Role.DeletedAt == null).Select(ur => ur.Role!.Name).Distinct())
                {
                    identity.AddClaim(new Claim("role", role));
                    identity.AddClaim(new Claim("roles", role));
                }
            },
            OnMessageReceived = context =>
            {
                var token = context.Request.Cookies["auth_token"];
                if (string.IsNullOrEmpty(token))
                {
                    context.NoResult();
                }
                else
                {
                    context.Token = token;
                }

                return Task.CompletedTask;
            }
        };
    })
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(
        ApiKeyAuthenticationDefaults.AuthenticationScheme,
        _ => { });
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
    options.AddPolicy(ApiKeyAuthenticationDefaults.PolicyName, p =>
    {
        p.AddAuthenticationSchemes(ApiKeyAuthenticationDefaults.AuthenticationScheme);
        p.RequireAuthenticatedUser();
        p.RequireClaim("scope", ApiKeyAuthenticationDefaults.ReadScope);
    });
    options.AddPolicy(ApiKeyAuthenticationDefaults.ReconcilePolicyName, p =>
    {
        p.AddAuthenticationSchemes(ApiKeyAuthenticationDefaults.AuthenticationScheme);
        p.RequireAuthenticatedUser();
        p.RequireClaim("scope", ApiKeyAuthenticationDefaults.ReconcileScope);
    });
    options.AddPolicy("SocialServiceList", p => p.RequireRole("admin", "department_head", "social_service_officer"));
    options.AddPolicy("InternshipList", p => p.RequireRole("admin", "department_head", "internship_coordinator"));
    options.AddPolicy("SocialServiceRead", p => p.RequireRole("admin", "department_head", "social_service_officer", "student"));
    options.AddPolicy("SocialServiceManage", p => p.RequireRole("admin", "department_head", "social_service_officer"));
    options.AddPolicy("InternshipRead", p => p.RequireRole("admin", "department_head", "internship_coordinator", "student"));
    options.AddPolicy("InternshipManage", p => p.RequireRole("admin", "department_head", "internship_coordinator"));
    options.AddPolicy("CompaniesRead", p => p.RequireRole("admin", "department_head", "social_service_officer", "internship_coordinator"));
    options.AddPolicy("CompaniesWrite", p => p.RequireRole("admin", "department_head", "social_service_officer", "internship_coordinator"));
    options.AddPolicy("StatisticsRead", p => p.RequireRole("admin", "department_head", "social_service_officer", "internship_coordinator"));
});

var app = builder.Build();

if (args.Contains(ImportTemplatesArg) || args.Contains(ImportBrandingArg))
{
    await using var scope = app.Services.CreateAsyncScope();
    if (args.Contains(ImportTemplatesArg)) await scope.ServiceProvider.GetRequiredService<TemplateCatalog>().ImportAsync();
    if (args.Contains(ImportBrandingArg)) await scope.ServiceProvider.GetRequiredService<BrandingImport>().RunAsync();
    Console.WriteLine("Catálogo documental importado y asignado.");
    return;
}

app.UseExceptionHandler();
app.UseForwardedHeaders();
app.UseHttpsRedirection();
app.UseCors(FrontendCors);
app.UseTecNmSwaggerUi();
app.UseAuthentication();
app.UseAuthorization();
app.MapTecNmOpenApi();
app.MapGet("/api/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapHub<SsppHub>("/api/hubs/sspp").RequireAuthorization();
app.MapControllers();

app.Run();

static void LoadDotEnv()
{
    var searchDir = new DirectoryInfo(Directory.GetCurrentDirectory());
    DirectoryInfo? backendDir = null;

    if (File.Exists(Path.Combine(searchDir.FullName, "TecNM.Api.csproj")))
    {
        backendDir = searchDir;
    }
    else if (Directory.Exists(Path.Combine(searchDir.FullName, "backend")))
    {
        backendDir = new DirectoryInfo(Path.Combine(searchDir.FullName, "backend"));
    }
    else
    {
        var baseDir = new DirectoryInfo(AppContext.BaseDirectory);
        while (baseDir != null)
        {
            if (File.Exists(Path.Combine(baseDir.FullName, "TecNM.Api.csproj")))
            {
                backendDir = baseDir;
                break;
            }

            baseDir = baseDir.Parent;
        }
    }

    if (backendDir == null)
    {
        return;
    }

    var candidatePaths = new List<string> { Path.Combine(backendDir.FullName, ".env") };
    if (backendDir.Parent is not null)
    {
        candidatePaths.Add(Path.Combine(backendDir.Parent.FullName, ".env"));
    }

    var envPath = candidatePaths.FirstOrDefault(File.Exists);
    if (envPath is null)
    {
        return;
    }

    foreach (var rawLine in File.ReadAllLines(envPath))
    {
        var line = rawLine.Trim();
        if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
        {
            continue;
        }

        var separatorIndex = line.IndexOf('=');
        if (separatorIndex <= 0)
        {
            continue;
        }

        var key = line[..separatorIndex].Trim();
        var value = line[(separatorIndex + 1)..].Trim().Trim('"', '\'');

        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
        {
            Environment.SetEnvironmentVariable(key, value);
        }
    }
}
