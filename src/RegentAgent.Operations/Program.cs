using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RegentAgent.Contracts.Identity;
using RegentAgent.Contracts.Operations;
using RegentAgent.Observability;
using RegentAgent.Operations;
using RegentAgent.Storage;

var builder = WebApplication.CreateBuilder(args);
ServiceReadinessProbe.ValidateConfiguration(builder.Configuration);
var telemetryIngestToken = builder.Configuration["Telemetry:IngestToken"];
OpsTelemetryIngestKeyMiddleware.ValidateConfiguration(telemetryIngestToken);
if (builder.Environment.IsProduction() && string.IsNullOrEmpty(telemetryIngestToken))
    throw new InvalidOperationException("Production Operations requires Telemetry:IngestToken.");
var telemetryQueueOptions = new TelemetryQueueOptions
{
    PendingBatchLimit = builder.Configuration.GetValue("Telemetry:PendingBatchLimit", 1000),
    PendingSampleLimit = builder.Configuration.GetValue("Telemetry:PendingSampleLimit", 50_000),
    RetainedSampleLimit = builder.Configuration.GetValue("Telemetry:RetainedSampleLimit", 100_000),
    PendingPayloadByteLimit = builder.Configuration.GetValue("Telemetry:PendingPayloadByteLimit", 16L * 1024 * 1024),
    PendingAgeLimit = builder.Configuration.GetValue("Telemetry:PendingAgeLimit", TimeSpan.FromHours(24)),
    TerminalRetention = builder.Configuration.GetValue("Telemetry:TerminalRetention", TimeSpan.FromHours(24)),
    StorageTimeout = builder.Configuration.GetValue("Telemetry:StorageTimeout", TimeSpan.FromSeconds(5))
};
telemetryQueueOptions.Validate();
builder.Services.AddSingleton(telemetryQueueOptions);
var browserTelemetryRateLimit = builder.Configuration.GetValue("Telemetry:BrowserRateLimitPermitLimit", 60);
var browserTelemetryRateLimitWindowSeconds =
    builder.Configuration.GetValue("Telemetry:BrowserRateLimitWindowSeconds", 60);
if (browserTelemetryRateLimit <= 0 || browserTelemetryRateLimitWindowSeconds <= 0)
    throw new InvalidOperationException("Browser telemetry rate limit settings must be positive.");
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // No trusted proxy list is configured, so forwarding headers cannot identify a client safely.
    // Keep the backend limit intentionally global; nginx still applies its direct-peer limit.
    options.AddPolicy("browser-telemetry", _ => RateLimitPartition.GetFixedWindowLimiter(
        "browser-telemetry",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = browserTelemetryRateLimit,
            Window = TimeSpan.FromSeconds(browserTelemetryRateLimitWindowSeconds),
            QueueLimit = 0,
            AutoReplenishment = true
        }));
    options.OnRejected = (context, _) =>
    {
        context.HttpContext.Response.Headers.RetryAfter =
            browserTelemetryRateLimitWindowSeconds.ToString(CultureInfo.InvariantCulture);
        return ValueTask.CompletedTask;
    };
});
var allowDemoLogin = builder.Configuration.GetValue<bool>("Operations:AllowDemoLogin");
var allowedOrigins = builder.Configuration.GetSection("Operations:AllowedOrigins").Get<string[]>() ?? [];
var publicOrigin = builder.Configuration["Operations:PublicOrigin"];
FrontendOriginPolicy.ValidateExactOrigins(allowedOrigins, builder.Environment.IsProduction(),
    "Operations:AllowedOrigins", "http://localhost:5173", "https://localhost:5173");
if (!string.IsNullOrEmpty(publicOrigin))
    FrontendOriginPolicy.ValidateExactOrigins([publicOrigin], builder.Environment.IsProduction(),
        "Operations:PublicOrigin", "http://localhost:5173", "https://localhost:5173");
if (builder.Environment.IsProduction() && allowedOrigins.Length == 0 && string.IsNullOrEmpty(publicOrigin))
    throw new InvalidOperationException(
        "Production Operations with an empty Operations:AllowedOrigins requires an exact Operations:PublicOrigin for same-origin browser requests.");
builder.Services.AddRegentObservability(builder.Configuration);
builder.Services.AddOpenApi("v1", options =>
{
    options.AddDocumentTransformer((document, context, cancellationToken) =>
    {
        document.Servers = [];
        OpsOpenApiHeaders.Apply(document, !string.IsNullOrEmpty(telemetryIngestToken));
        return Task.CompletedTask;
    });
});
builder.Services.AddProblemDetails();
var operationsDataPath = OperationsStorageProbe.ResolvePath(builder.Configuration, builder.Environment);
builder.Services.AddSingleton(new OperationsStorageProbe(operationsDataPath));
builder.Services.AddSingleton(new JsonDocumentStore<TenantAccount>(Path.Combine(operationsDataPath, "tenants.json")));
builder.Services.AddSingleton(new JsonDocumentStore<SupportGrantRecord>(Path.Combine(operationsDataPath, "grants.json")));
builder.Services.AddSingleton(new JsonDocumentStore<SupportGrantApprovalRecord>(Path.Combine(operationsDataPath, "support-approvals.json")));
builder.Services.AddSingleton(new JsonDocumentStore<SupportGrantDecisionRecord>(Path.Combine(operationsDataPath, "support-grant-decisions.json")));
builder.Services.AddSingleton(new JsonDocumentStore<BackupProfileRecord>(Path.Combine(operationsDataPath, "backups.json")));
builder.Services.AddSingleton(new JsonDocumentStore<OpsAuditRecord>(Path.Combine(operationsDataPath, "audit.json")));
builder.Services.AddSingleton(new JsonDocumentStore<OpsMutationRecord>(Path.Combine(operationsDataPath, "ops-mutations.json")));
builder.Services.AddSingleton(new JsonDocumentStore<OpsIdempotencyRecord>(Path.Combine(operationsDataPath, "idempotency.json")));
builder.Services.AddSingleton(new BackupSourceOptions(builder.Configuration["Backup:SourceRoot"] ?? "data"));
builder.Services.AddSingleton<OpsCursorSigner>();
builder.Services.AddSingleton<OpsSnapshotStore>();
builder.Services.AddSingleton<OpsCursorPager>();
builder.Services.AddSingleton<OpsAuditReadService>();
builder.Services.AddSingleton<OpsMutationJournal>();
builder.Services.AddSingleton<OperationsService>();
builder.Services.AddSingleton(new JsonDocumentStore<PlatformComponentStatus>(Path.Combine(operationsDataPath, "status-components.json")));
builder.Services.AddSingleton(new JsonDocumentStore<PlatformIncident>(Path.Combine(operationsDataPath, "status-incidents.json")));
builder.Services.AddHttpClient();
builder.Services.AddHttpClient("status-ControlPlane")
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient("status-Gateway")
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(new JsonDocumentStore<OperatorEmergencyGrantRecord>(Path.Combine(operationsDataPath, "operator-emergency-grants.json")));
builder.Services.AddSingleton<OperatorEmergencyGrants>();
builder.Services.AddSingleton<IAuthorizationHandler, OperatorCapabilityHandler>();
builder.Services.AddSingleton<ServiceReadinessProbe>();
builder.Services.AddSingleton<PlatformStatusService>();
builder.Services.AddSingleton(new JsonDocumentStore<SloDefinition>(Path.Combine(operationsDataPath, "slos.json")));
builder.Services.AddSingleton(new JsonDocumentStore<TelemetrySample>(Path.Combine(operationsDataPath, "telemetry-samples.json")));
builder.Services.AddSingleton(new JsonDocumentStore<TelemetryBatchRecord>(Path.Combine(operationsDataPath, "telemetry-batches.json")));
builder.Services.AddSingleton(new JsonDocumentStore<AlertRecord>(Path.Combine(operationsDataPath, "alerts.json")));
builder.Services.AddSingleton(new JsonDocumentStore<AlertSilenceRecord>(Path.Combine(operationsDataPath, "alert-silences.json")));
builder.Services.AddSingleton(new JsonDocumentStore<BackupJobRecord>(Path.Combine(operationsDataPath, "backup-jobs.json")));
builder.Services.AddSingleton(new JsonDocumentStore<RestoreJobRecord>(Path.Combine(operationsDataPath, "restore-jobs.json")));
builder.Services.AddSingleton(new LocalFileObjectStore(Path.Combine(operationsDataPath, "objects")));
builder.Services.AddSingleton<IObjectStore>(provider => provider.GetRequiredService<LocalFileObjectStore>());
builder.Services.AddSingleton<ObservabilityService>();
builder.Services.AddSingleton<ElasticsearchStatusService>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "regent.ops";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsProduction()
            ? CookieSecurePolicy.Always
            : CookieSecurePolicy.SameAsRequest;
        options.Events.OnRedirectToLogin = context =>
        {
            if (context.Request.Path.StartsWithSegments("/ops"))
                return OpsErrorWriter.WriteAsync(context.HttpContext, StatusCodes.Status401Unauthorized,
                    "UNAUTHENTICATED", "Authentication is required.");
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            if (context.Request.Path.StartsWithSegments("/ops"))
                return OpsErrorWriter.WriteAsync(context.HttpContext, StatusCodes.Status403Forbidden,
                    "FORBIDDEN", "Access denied.");
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization(OperatorAuthorization.Configure);
builder.Services.AddCors(options =>
{
    options.AddPolicy("ops", policy => policy
        .WithOrigins(allowedOrigins)
        .WithMethods("GET", "HEAD", "POST", "PUT", "DELETE", "OPTIONS")
        .WithHeaders("Content-Type", "Idempotency-Key", "If-Match", "X-Request-Id", "X-CSRF-Token", "X-Regent-Telemetry-Key")
        .WithExposedHeaders("X-Request-Id")
        .AllowCredentials());
    options.AddPolicy("public-status", policy => policy.WithMethods("GET", "HEAD"));
});
var app = builder.Build();
await OpsAuditWriter.MinimizeStoreAsync(
    app.Services.GetRequiredService<JsonDocumentStore<OpsAuditRecord>>(), CancellationToken.None);
try
{
    await app.Services.GetRequiredService<OpsMutationJournal>().ReconcileAsync(CancellationToken.None);
}
catch (JsonStorageException)
{
    // Keep the host available for health and telemetry retry paths; journaled writes still fail closed at runtime.
    app.Services.GetRequiredService<ILogger<Program>>().LogWarning(
        "Operations mutation recovery deferred because storage is unavailable.");
}
await app.Services.GetRequiredService<ObservabilityService>().RecoverPendingBatchesAsync(CancellationToken.None);
app.UseMiddleware<OpsRequestIdMiddleware>();
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var exception = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
    var (status, code, message, retryable) = MapOpsException(exception);
    await OpsErrorWriter.WriteAsync(context, status, code, message, retryable);
}));
app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (Exception exception) when (exception is OpsRequestException or BadHttpRequestException or JsonException)
    {
        if (context.Response.HasStarted) throw;
        var (status, code, message, retryable) = MapOpsException(exception);
        await OpsErrorWriter.WriteAsync(context, status, code, message, retryable);
    }
});

if (app.Environment.IsDevelopment())
{
    await app.Services.GetRequiredService<OperationsService>().SeedAsync(CancellationToken.None);
    var observability = app.Services.GetRequiredService<ObservabilityService>();
    await observability.EnsureSloAsync(new SloDefinition { Name = "browser_api_availability", Metric = "api.request", Target = 0.995m }, CancellationToken.None);
    await observability.EnsureSloAsync(new SloDefinition { Name = "browser_lcp", Metric = "web.vital.lcp", Target = 0.95m }, CancellationToken.None);
    await observability.EnsureSloAsync(new SloDefinition { Name = "browser_cls", Metric = "web.vital.cls", Target = 0.95m }, CancellationToken.None);
    await observability.EnsureSloAsync(new SloDefinition { Name = "browser_inp", Metric = "web.vital.inp", Target = 0.95m }, CancellationToken.None);
}

app.UseCors("ops");
app.UseMiddleware<OpsOriginValidator>();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseMiddleware<OpsTelemetryIngestKeyMiddleware>();
app.UseMiddleware<OpsJsonContractMiddleware>();
app.UseMiddleware<OpsIdempotencyMiddleware>();
app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
app.MapGet("/health/live", () => Results.Ok(new { status = "live" })).AllowAnonymous();
app.MapGet("/health/ready", () => Results.Ok(new { status = "ready" })).AllowAnonymous();
app.MapGet("/public-status", async (PlatformStatusService service, CancellationToken cancellationToken) =>
    Results.Ok(await service.GetPublicAsync(cancellationToken)))
    .Produces<PublicPlatformStatusDto>()
    .RequireCors("public-status")
    .AllowAnonymous();
app.MapPost("/auth/dev-login", async (HttpContext context) =>
{
    if (!app.Environment.IsDevelopment() || !allowDemoLogin) return Results.NotFound();
    var claims = new[]
    {
        new Claim(ClaimTypes.NameIdentifier, "operator-demo"),
        new Claim(ClaimTypes.Name, "Demo Operator"),
        new Claim(ClaimTypes.Email, "operator@example.test"),
        new Claim(ClaimTypes.Role, "SRE"),
        new Claim("auth_method", "Development"),
        new Claim("session_kind", "Operator")
    };
    await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
        new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
    return Results.Ok(new OperatorDevLoginResponse("operator@example.test", "Demo Operator"));
}).AllowAnonymous()
    .Produces<OperatorDevLoginResponse>(StatusCodes.Status200OK)
    .Produces<OpsErrorResponse>(StatusCodes.Status403Forbidden)
    .Produces(StatusCodes.Status404NotFound);

app.MapPost("/auth/logout", async (HttpContext context) =>
{
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.NoContent();
}).RequireAuthorization()
    .Produces(StatusCodes.Status204NoContent)
    .Produces(StatusCodes.Status401Unauthorized)
    .Produces<OpsErrorResponse>(StatusCodes.Status403Forbidden);

var ops = app.MapGroup("/ops");
ops.MapGet("/auth/me", async (HttpContext context, OperatorEmergencyGrants emergencyGrants,
    CancellationToken cancellationToken) =>
{
    var operatorId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
    if (string.IsNullOrWhiteSpace(operatorId)) return Results.Forbid();

    var roles = OperatorAuthorization.Roles(context.User);
    var snapshot = await OperatorAuthorization.GetSnapshotAsync(context.User, emergencyGrants, cancellationToken);
    return Results.Ok(new OperatorSessionSummaryDto(
        context.User.FindFirstValue(ClaimTypes.Email) ?? string.Empty,
        context.User.FindFirstValue(ClaimTypes.Name) ?? string.Empty,
        roles.FirstOrDefault() ?? string.Empty,
        context.User.FindFirstValue("auth_method") ?? string.Empty,
        context.User.FindFirstValue("session_kind") ?? string.Empty,
        snapshot.Capabilities,
        operatorId,
        roles,
        OperatorAuthorization.CanWriteCapabilities(snapshot.Capabilities),
        snapshot.Capabilities.Contains(OperatorAuthorization.AuditReadCapability, StringComparer.Ordinal),
        snapshot.Emergency));
}).RequireAuthorization(OperatorAuthorization.SessionPolicyName).Produces<OperatorSessionSummaryDto>().WithOpsErrors();
ops.MapGet("/status", async (PlatformStatusService service, CancellationToken cancellationToken) =>
    Results.Ok(await service.GetAsync(cancellationToken)))
    .Produces<PlatformStatusDto>()
    .WithOpsErrors()
    .RequireAuthorization(OperatorAuthorization.PlatformReadPolicyName);
ops.MapPost("/status/refresh", async (PlatformStatusService service, CancellationToken cancellationToken) =>
    Results.Ok(await service.RefreshAsync(cancellationToken)))
    .Produces<PlatformStatusDto>()
    .WithOpsErrors(badRequest: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.PlatformWritePolicyName);
ops.MapGet("/incidents", async ([FromQuery] string? search, [FromQuery] string? status,
    [FromQuery] string? sort, [FromQuery] string? direction, [FromQuery] int? limit, [FromQuery] string? cursor,
    PlatformStatusService service, HttpContext context, CancellationToken cancellationToken) =>
    Results.Ok(await service.ListIncidentsAsync(new OpsListQuery(search, status, sort, direction, limit, cursor),
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken)))
    .Produces<IncidentPage>()
    .WithOpsErrors(badRequest: true)
    .RequireAuthorization(OperatorAuthorization.PlatformReadPolicyName);
ops.MapGet("/incidents/{id:guid}", async (Guid id, PlatformStatusService service,
    CancellationToken cancellationToken) => Results.Ok(await service.GetIncidentAsync(id, cancellationToken)))
    .Produces<PlatformIncident>()
    .WithOpsErrors(notFound: true)
    .RequireAuthorization(OperatorAuthorization.PlatformReadPolicyName);
ops.MapPost("/incidents", async (CreatePlatformIncidentRequest request, PlatformStatusService service,
    HttpContext context, CancellationToken cancellationToken) => Results.Ok(await service.CreateIncidentAsync(
        request, context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, context.TraceIdentifier, cancellationToken)))
    .Produces<PlatformIncident>()
    .WithOpsErrors(badRequest: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.PlatformWritePolicyName);
ops.MapPost("/incidents/{id:guid}/acknowledge", async (Guid id, PlatformStatusService service,
    HttpContext context, CancellationToken cancellationToken) => Results.Ok(await service.AcknowledgeIncidentAsync(
        id, context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, context.TraceIdentifier, cancellationToken)))
    .Produces<PlatformIncident>()
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.PlatformWritePolicyName);
ops.MapPost("/incidents/{id:guid}/resolve", async (Guid id, IncidentResolutionRequest request,
    PlatformStatusService service, HttpContext context, CancellationToken cancellationToken) =>
    Results.Ok(await service.ResolveIncidentAsync(id, request,
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, context.TraceIdentifier, cancellationToken)))
    .Produces<PlatformIncident>()
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.PlatformWritePolicyName);
ops.MapPost("/status/incidents", async (CreatePlatformIncidentRequest request, PlatformStatusService service,
    HttpContext context, CancellationToken cancellationToken) => Results.Ok(await service.CreateIncidentAsync(
        request, context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, context.TraceIdentifier, cancellationToken)))
    .Produces<PlatformIncident>()
    .WithOpsErrors(badRequest: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.PlatformWritePolicyName);
ops.MapPost("/status/incidents/{id:guid}/resolve", async (Guid id, IncidentResolutionRequest request,
    PlatformStatusService service, HttpContext context, CancellationToken cancellationToken) =>
    Results.Ok(await service.ResolveIncidentAsync(id, request,
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, context.TraceIdentifier, cancellationToken)))
    .Produces<PlatformIncident>()
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.PlatformWritePolicyName);
ops.MapPut("/tenants/{id}/status", async (string id, TenantStatusRequest request, OperationsService service,
    HttpContext context, CancellationToken cancellationToken) => Results.Ok(await service.SetTenantStatusAsync(
        id, request, context.Request.Headers["If-Match"].ToString(),
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken,
        requestId: context.TraceIdentifier)))
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true, precondition: true)
    .RequireAuthorization(OperatorAuthorization.TenantsWritePolicyName);
ops.MapGet("/tenants", async ([FromQuery] string? search, [FromQuery] string? status, [FromQuery] string? sort,
    [FromQuery] string? direction, [FromQuery] int? limit, [FromQuery] string? cursor, OperationsService service,
    HttpContext context, CancellationToken cancellationToken) => Results.Ok(await service.TenantsAsync(
        new OpsListQuery(search, status, sort, direction, limit, cursor),
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken)))
    .Produces<TenantPage>()
    .WithOpsErrors()
    .RequireAuthorization(OperatorAuthorization.TenantsReadPolicyName);
ops.MapGet("/tenants/{id}", async (string id, OperationsService service, HttpContext context,
    OperatorEmergencyGrants emergencyGrants, CancellationToken cancellationToken) =>
{
    var snapshot = await OperatorAuthorization.GetSnapshotAsync(context.User, emergencyGrants, cancellationToken);
    return Results.Ok(await service.GetTenantDetailAsync(id, cancellationToken, requestId: context.TraceIdentifier,
        canReadSupport: snapshot.Capabilities.Contains(OperatorAuthorization.SupportReadCapability, StringComparer.Ordinal),
        canReadAudit: snapshot.Capabilities.Contains(OperatorAuthorization.AuditReadCapability, StringComparer.Ordinal)));
})
    .Produces<TenantDetailDto>()
    .WithOpsErrors(notFound: true)
    .RequireAuthorization(OperatorAuthorization.TenantsReadPolicyName);
ops.MapGet("/support-grants", async ([FromQuery] string? search, [FromQuery] string? status, [FromQuery] string? sort,
    [FromQuery] string? direction, [FromQuery] int? limit, [FromQuery] string? cursor, OperationsService service,
    HttpContext context, CancellationToken cancellationToken) => Results.Ok(await service.GrantsAsync(
        new OpsListQuery(search, status, sort, direction, limit, cursor),
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken,
        requestId: context.TraceIdentifier)))
    .Produces<GrantPage>()
    .WithOpsErrors()
    .RequireAuthorization(OperatorAuthorization.SupportReadPolicyName);
ops.MapPost("/support-grants", async (SupportGrantRequest request, OperationsService service,
    HttpContext context, CancellationToken cancellationToken) => Results.Ok(await service.CreateGrantAsync(
        request.TenantId, context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, request.Scope, request.Minutes,
        request.ApprovalRef, cancellationToken, requestId: context.TraceIdentifier)))
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.SupportWritePolicyName);
ops.MapPost("/support-grants/{id}/approve", async (string id, OperationsService service,
    HttpContext context, CancellationToken cancellationToken) => Results.Ok(await service.ApproveGrantAsync(
        id, context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken,
        requestId: context.TraceIdentifier)))
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.SupportWritePolicyName);
ops.MapPost("/support-grants/{id}/revoke", async (string id, OperationsService service,
    HttpContext context, CancellationToken cancellationToken) =>
{
    await service.RevokeGrantAsync(id, context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken,
        requestId: context.TraceIdentifier);
    return Results.NoContent();
})
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.SupportWritePolicyName);
ops.MapGet("/backups", async (OperationsService service, CancellationToken cancellationToken) =>
    Results.Ok(await service.BackupsAsync(cancellationToken)))
    .Produces<IReadOnlyList<BackupProfileRecord>>()
    .WithOpsErrors()
    .RequireAuthorization(OperatorAuthorization.BackupsReadPolicyName);
ops.MapPut("/backup-profile", async (BackupProfileUpdateRequest request, OperationsService service,
    HttpContext context, CancellationToken cancellationToken) => Results.Ok(await service.ConfigureBackupAsync(request,
        context.Request.Headers["If-Match"].ToString(),
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken,
        requestId: context.TraceIdentifier)))
    .Produces<BackupProfileRecord>()
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true, precondition: true,
        unprocessableEntity: true)
    .RequireAuthorization(OperatorAuthorization.BackupsWritePolicyName);
ops.MapPost("/backup-profile/validate", async (BackupProfileRecord profile, OperationsService service,
    CancellationToken cancellationToken) => Results.Ok(service.ValidateBackupProfile(profile)))
    .Produces<BackupProfileValidationResult>()
    .WithOpsErrors(badRequest: true)
    .RequireAuthorization(OperatorAuthorization.BackupsWritePolicyName);
ops.MapGet("/backup-coverage/{profileId}", async (string profileId, OperationsService service,
    CancellationToken cancellationToken) => Results.Ok(await service.GetCoverageAsync(profileId, cancellationToken)))
    .Produces<BackupCoverageDto>()
    .WithOpsErrors(badRequest: true)
    .RequireAuthorization(OperatorAuthorization.BackupsReadPolicyName);
ops.MapPost("/backups/run", async (BackupRunRequest request, OperationsService service, HttpContext context,
    CancellationToken cancellationToken) => Results.Ok(await service.RunBackupAsync(request.ProfileId,
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken,
        requestId: context.TraceIdentifier)))
    .Produces<IReadOnlyList<BackupJobRecord>>()
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.BackupsWritePolicyName);
ops.MapGet("/backup-jobs", async ([FromQuery] string? profile_id, [FromQuery] int? limit, [FromQuery] string? cursor,
    OperationsService service, HttpContext context, CancellationToken cancellationToken) =>
    Results.Ok(await service.BackupJobsAsync(profile_id, limit, cursor,
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken)))
    .Produces<BackupJobPage>()
    .WithOpsErrors(badRequest: true)
    .RequireAuthorization(OperatorAuthorization.BackupsReadPolicyName);
ops.MapPost("/restores", async (RestoreRequest request, OperationsService service, HttpContext context,
    CancellationToken cancellationToken) => Results.Ok(await service.RequestRestoreAsync(request,
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken,
        requestId: context.TraceIdentifier)))
    .Produces<RestoreJobRecord>()
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true, unprocessableEntity: true)
    .RequireAuthorization(OperatorAuthorization.RestoresRequestPolicyName);
ops.MapPost("/restores/{id:guid}/approve", async (Guid id, RestoreApprovalRequest request,
    OperationsService service, HttpContext context, CancellationToken cancellationToken) =>
    Results.Ok(await service.ApproveRestoreAsync(id, request,
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken,
        requestId: context.TraceIdentifier)))
    .Produces<RestoreJobRecord>()
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true, unprocessableEntity: true)
    .RequireAuthorization(OperatorAuthorization.RestoresApprovePolicyName);
ops.MapGet("/restores", async ([FromQuery] string? profile_id, [FromQuery] int? limit, [FromQuery] string? cursor,
    OperationsService service, HttpContext context, CancellationToken cancellationToken) =>
    Results.Ok(await service.RestoreJobsAsync(profile_id, limit, cursor,
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken)))
    .Produces<RestoreJobPage>()
    .WithOpsErrors(badRequest: true)
    .RequireAuthorization(OperatorAuthorization.BackupsReadPolicyName);
ops.MapGet("/audit", async ([FromQuery(Name = "operator")] string? operatorFilter,
    [FromQuery] string? action, [FromQuery] string? target, [FromQuery] string? requestId,
    [FromQuery] string? tenantId, [FromQuery] string? from, [FromQuery] string? to,
    [FromQuery] string? sort, [FromQuery] string? direction, [FromQuery] string? limit, [FromQuery] string? cursor,
    OpsAuditReadService service, HttpContext context, CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAsync(new OpsAuditHttpQuery(operatorFilter, action, target, requestId, tenantId,
        from, to, sort, direction, limit, cursor), context.User.FindFirstValue(ClaimTypes.NameIdentifier)!,
        cancellationToken)))
    .Produces<OpsAuditPageDto>()
    .WithOpsErrors(badRequest: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.AuditReadPolicyName);
ops.MapGet("/audit/{id}", async (string id, OpsAuditReadService service, CancellationToken cancellationToken) =>
    Results.Ok(await service.GetAsync(id, cancellationToken)))
    .Produces<OpsAuditDetailDto>()
    .WithOpsErrors(notFound: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.AuditReadPolicyName);
ops.MapGet("/observability/profile", (ObservabilityService service) =>
    Results.Ok(service.GetProfile()))
    .Produces<ObservabilityProfile>()
    .WithOpsErrors()
    .RequireAuthorization(OperatorAuthorization.ObservabilityReadPolicyName);
ops.MapGet("/observability/elasticsearch", async (ElasticsearchStatusService service, CancellationToken cancellationToken) =>
    Results.Ok(await service.GetAsync(cancellationToken)))
    .WithOpsErrors()
    .RequireAuthorization(OperatorAuthorization.ObservabilityReadPolicyName);
ops.MapPost("/observability/slos", async (SloUpsertRequest request, ObservabilityService service,
    HttpContext context, CancellationToken cancellationToken) => Results.Ok(await service.SaveSloAsync(request,
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, context.TraceIdentifier,
        context.Request.Headers["If-Match"].ToString(), cancellationToken)))
    .Produces<SloDefinition>()
    .WithOpsErrors(badRequest: true, conflict: true, precondition: true)
    .RequireAuthorization(OperatorAuthorization.ObservabilityWritePolicyName);
ops.MapGet("/observability/slos", async ([FromQuery] string? search, [FromQuery] string? sort,
    [FromQuery] string? direction, [FromQuery] int? limit, [FromQuery] string? cursor, ObservabilityService service,
    HttpContext context, CancellationToken cancellationToken) => Results.Ok(await service.ListSlosAsync(
        new OpsListQuery(search, null, sort, direction, limit, cursor),
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken)))
    .Produces<SloDefinitionSnapshot>()
    .WithOpsErrors(badRequest: true)
    .RequireAuthorization(OperatorAuthorization.ObservabilityReadPolicyName);
ops.MapGet("/observability/slos/{name}", async (string name, ObservabilityService service,
    CancellationToken cancellationToken) => Results.Ok(await service.GetSloAsync(name, cancellationToken)))
    .Produces<SloDefinition>()
    .WithOpsErrors(badRequest: true, notFound: true)
    .RequireAuthorization(OperatorAuthorization.ObservabilityReadPolicyName);
ops.MapDelete("/observability/slos/{name}", async (string name, ObservabilityService service,
    HttpContext context, CancellationToken cancellationToken) =>
{
    await service.DeleteSloAsync(name, context.User.FindFirstValue(ClaimTypes.NameIdentifier)!,
        context.TraceIdentifier, context.Request.Headers["If-Match"].ToString(), cancellationToken);
    return Results.NoContent();
})
    .Produces(StatusCodes.Status204NoContent)
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true, precondition: true)
    .RequireAuthorization(OperatorAuthorization.ObservabilityWritePolicyName);
ops.MapPost("/observability/samples", async (TelemetrySample sample, ObservabilityService service,
    HttpContext context, CancellationToken cancellationToken) =>
{
    await service.RecordSampleAsync(sample, context.TraceIdentifier, cancellationToken);
    return Results.NoContent();
})
    .Produces(StatusCodes.Status204NoContent)
    .WithOpsErrors(badRequest: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.ObservabilityWritePolicyName);
ops.MapGet("/observability/evaluation", async ([FromQuery] string? search, [FromQuery] string? status,
    [FromQuery] string? sort, [FromQuery] string? direction, [FromQuery] int? limit, [FromQuery] string? cursor,
    ObservabilityService service, HttpContext context, CancellationToken cancellationToken) =>
    Results.Ok(await service.GetEvaluationSnapshotAsync(
        new OpsListQuery(search, status, sort, direction, limit, cursor),
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken)))
    .Produces<SloEvaluationSnapshot>()
    .WithOpsErrors(badRequest: true)
    .RequireAuthorization(OperatorAuthorization.ObservabilityReadPolicyName);
ops.MapPost("/observability/evaluate", async ([FromQuery] string? search, [FromQuery] string? status,
    [FromQuery] string? sort, [FromQuery] string? direction, [FromQuery] int? limit, [FromQuery] string? cursor,
    ObservabilityService service, HttpContext context, CancellationToken cancellationToken) =>
    Results.Ok(await service.EvaluateAndSnapshotAsync(
        new OpsListQuery(search, status, sort, direction, limit, cursor),
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, context.TraceIdentifier, cancellationToken)))
    .Produces<SloEvaluationSnapshot>()
    .WithOpsErrors(badRequest: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.ObservabilityWritePolicyName);
ops.MapGet("/observability/alerts", async ([FromQuery] string? search, [FromQuery] string? status,
    [FromQuery] string? sort, [FromQuery] string? direction, [FromQuery] int? limit, [FromQuery] string? cursor,
    ObservabilityService service, HttpContext context, CancellationToken cancellationToken) =>
    Results.Ok(await service.ListAlertPageAsync(new OpsListQuery(search, status, sort, direction, limit, cursor),
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken)))
    .Produces<AlertPage>()
    .WithOpsErrors(badRequest: true)
    .RequireAuthorization(OperatorAuthorization.ObservabilityReadPolicyName);
ops.MapGet("/observability/alerts/{id:guid}", async (Guid id, ObservabilityService service,
    CancellationToken cancellationToken) => Results.Ok(await service.GetAlertAsync(id, cancellationToken)))
    .Produces<AlertRecord>()
    .WithOpsErrors(notFound: true)
    .RequireAuthorization(OperatorAuthorization.ObservabilityReadPolicyName);
ops.MapPost("/observability/alerts/{id:guid}/acknowledge", async (Guid id,
    ObservabilityService service, HttpContext context, CancellationToken cancellationToken) =>
{
    await service.AcknowledgeAlertAsync(id, context.User.FindFirstValue(ClaimTypes.NameIdentifier)!,
        context.TraceIdentifier, cancellationToken);
    return Results.NoContent();
})
    .Produces(StatusCodes.Status204NoContent)
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.ObservabilityWritePolicyName);
ops.MapPost("/observability/alerts/{id:guid}/resolve", async (Guid id, AlertResolutionRequest request,
    ObservabilityService service, HttpContext context, CancellationToken cancellationToken) =>
{
    await service.ResolveAlertAsync(id, request, context.User.FindFirstValue(ClaimTypes.NameIdentifier)!,
        context.TraceIdentifier, cancellationToken);
    return Results.NoContent();
})
    .Produces(StatusCodes.Status204NoContent)
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.ObservabilityWritePolicyName);
ops.MapPost("/observability/alerts/silence", async (AlertSilenceRequest request,
    ObservabilityService service, HttpContext context, CancellationToken cancellationToken) =>
    Results.Ok(await service.SilenceAlertAsync(request,
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, context.TraceIdentifier, cancellationToken)))
    .Produces<AlertSilenceRecord>()
    .WithOpsErrors(badRequest: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.ObservabilityWritePolicyName);
ops.MapGet("/observability/silences", async ([FromQuery] string? search, [FromQuery] string? status,
    [FromQuery] string? sort, [FromQuery] string? direction, [FromQuery] int? limit, [FromQuery] string? cursor,
    ObservabilityService service, HttpContext context, CancellationToken cancellationToken) =>
    Results.Ok(await service.ListActiveSilencesAsync(new OpsListQuery(search, status, sort, direction, limit, cursor),
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, cancellationToken)))
    .Produces<AlertSilencePage>()
    .WithOpsErrors(badRequest: true)
    .RequireAuthorization(OperatorAuthorization.ObservabilityReadPolicyName);
ops.MapPost("/observability/silences/{id:guid}/revoke", async (Guid id, ObservabilityService service,
    HttpContext context, CancellationToken cancellationToken) => Results.Ok(await service.RevokeSilenceAsync(
        id, context.User.FindFirstValue(ClaimTypes.NameIdentifier)!, context.TraceIdentifier, cancellationToken)))
    .Produces<AlertSilenceRecord>()
    .WithOpsErrors(badRequest: true, notFound: true, conflict: true)
    .RequireAuthorization(OperatorAuthorization.ObservabilityWritePolicyName);
app.MapPost("/telemetry/browser", async (BrowserTelemetryBatch batch, HttpContext context,
    ObservabilityService service, CancellationToken cancellationToken) =>
{
    await service.RecordBrowserBatchAsync(batch, context.TraceIdentifier,
        context.Request.Headers["Idempotency-Key"].ToString(), cancellationToken);
    return Results.Accepted();
})
.AllowAnonymous()
.RequireRateLimiting("browser-telemetry")
.WithDescription("Anonymous public browser diagnostics. The X-Regent-Telemetry-Key header is validated " +
    "against Telemetry:IngestToken and is independent of the Operator-cookie session; it proves the " +
    "request came through the trusted proxy, not caller authentication.")
.Produces(StatusCodes.Status202Accepted)
.Produces(StatusCodes.Status429TooManyRequests)
.Produces<OpsErrorResponse>(StatusCodes.Status400BadRequest)
.Produces<OpsErrorResponse>(StatusCodes.Status409Conflict)
.Produces<OpsErrorResponse>(StatusCodes.Status413PayloadTooLarge)
.Produces(StatusCodes.Status415UnsupportedMediaType)
.Produces<OpsErrorResponse>(StatusCodes.Status503ServiceUnavailable);
app.Run();

static (int StatusCode, string Code, string Message, bool Retryable) MapOpsException(Exception? exception) =>
    exception switch
    {
        KeyNotFoundException => (StatusCodes.Status404NotFound, "NOT_FOUND", "Resource not found.", false),
        JsonStorageException => (StatusCodes.Status503ServiceUnavailable, "STORAGE_UNAVAILABLE",
            "Operations storage is temporarily unavailable.", true),
        BadHttpRequestException badRequest => (badRequest.StatusCode is >= 400 and < 500
            ? badRequest.StatusCode
            : StatusCodes.Status400BadRequest, OpsErrorCodes.InvalidArgument,
            "The request could not be bound.", false),
        IOException => (StatusCodes.Status503ServiceUnavailable, "STORAGE_UNAVAILABLE",
            "Operations storage is temporarily unavailable.", true),
        UnauthorizedAccessException => (StatusCodes.Status403Forbidden, "FORBIDDEN", "Access denied.", false),
        JsonException => (StatusCodes.Status400BadRequest, OpsErrorCodes.InvalidArgument,
            "The request body must contain valid JSON.", false),
        OpsRequestException opsException => (opsException.StatusCode, opsException.Code, opsException.Message, opsException.Retryable),
        InvalidOperationException => (StatusCodes.Status409Conflict, "INVALID_STATE", exception.Message, false),
        _ => (StatusCodes.Status500InternalServerError, "INTERNAL_ERROR", "Operations request failed.", false)
    };

public sealed record SupportGrantRequest(string TenantId, string Scope = "read-only", int Minutes = 30, string? ApprovalRef = null);

public partial class Program { }

public sealed class OpsOriginValidator(RequestDelegate next, IConfiguration configuration)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!IsProtectedPath(context.Request.Path) || HttpMethods.IsOptions(context.Request.Method))
        {
            await next(context);
            return;
        }

        var fetchSite = context.Request.Headers["Sec-Fetch-Site"].ToString();
        if (fetchSite.Equals("cross-site", StringComparison.OrdinalIgnoreCase))
        {
            await RejectAsync(context);
            return;
        }

        if (context.Request.Headers.TryGetValue("Origin", out var origins))
        {
            var allowed = configuration.GetSection("Operations:AllowedOrigins").Get<string[]>() ?? [];
            var publicOrigin = configuration["Operations:PublicOrigin"];
            var originAllowed = origins.Count == 1
                && (allowed.Contains(origins[0], StringComparer.Ordinal)
                    || (allowed.Length == 0
                        && !string.IsNullOrEmpty(publicOrigin)
                        && string.Equals(publicOrigin, origins[0], StringComparison.Ordinal)));
            if (!originAllowed)
            {
                await RejectAsync(context);
                return;
            }
        }

        await next(context);
    }

    private static bool IsProtectedPath(PathString path)
    {
        var value = path.Value;
        if (string.IsNullOrEmpty(value)) return false;

        var normalized = value;
        while (true)
        {
            var decoded = Uri.UnescapeDataString(normalized);
            if (string.Equals(decoded, normalized, StringComparison.Ordinal)) break;
            normalized = decoded;
        }

        var segments = normalized.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return false;
        if (segments[0].Equals("ops", StringComparison.OrdinalIgnoreCase)) return true;
        return segments.Length == 2
            && segments[0].Equals("auth", StringComparison.OrdinalIgnoreCase)
            && (segments[1].Equals("logout", StringComparison.OrdinalIgnoreCase)
                || segments[1].Equals("dev-login", StringComparison.OrdinalIgnoreCase));
    }

    private static Task RejectAsync(HttpContext context) =>
        OpsErrorWriter.WriteAsync(context, StatusCodes.Status403Forbidden, "ORIGIN_NOT_ALLOWED",
            "The request origin is not allowed.");
}
