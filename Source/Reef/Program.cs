using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Tokens;
using Reef.Core.Services;
using Reef.Core.Security;
using Reef.Core.Data;
using Reef.Core.Database;
using Reef.Core.Database.Records;
using Reef.Core.TemplateEngines;
using Reef.Api;
using Reef.Helpers;
using Reef.Core.Middleware;
using Reef.Core.PublicIds;
using System.Text.Json.Serialization.Metadata;
using Serilog;
using System.Text;
using System.Runtime.InteropServices;
using Dapper;

namespace Reef;

/// <summary>
/// Main entry point
/// </summary>
public partial class Program
{
    public static async Task Main(string[] args)
    {
        // Register Dapper type handlers for TimeSpan (must be done before any database operations)
        SqlMapper.AddTypeHandler(new TimeSpanHandler());
        SqlMapper.AddTypeHandler(new NullableTimeSpanHandler());

        var launchDirectory = Environment.CurrentDirectory;
        var envFile = EnvFile.Load(launchDirectory);

        if (args is [var command, ..] && command.Equals("migrate", StringComparison.OrdinalIgnoreCase))
        {
            Environment.ExitCode = await Legacy.Import.MigrationCli.RunAsync(args[1..]);
            return;
        }

        var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production";
        Environment.CurrentDirectory = AppContext.BaseDirectory;

        // Load temporary configuration for initial logging setup
        var tempConfig = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile($"appsettings.{environment}.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        // account recovery without the web ui, runs instead of the web host
        if (args is ["accounts", ..])
        {
            var cliConfig = new ConfigurationManager();
            cliConfig.AddConfiguration(tempConfig);
            cliConfig.AddEnvironmentVariables();
            EnvAliases.ApplyConfigAliases(cliConfig);
            DevelopmentDemo.Configure(cliConfig, environment.Equals("Development", StringComparison.OrdinalIgnoreCase), launchDirectory);
            Environment.ExitCode = await AccountsCli.RunAsync(args, cliConfig);
            return;
        }

        bool useEventLog = tempConfig.GetValue("Windows:UseEventLog", false);

        var logDirectory = Path.Combine(AppContext.BaseDirectory, "log");
        if (!Directory.Exists(logDirectory))
        {
            Directory.CreateDirectory(logDirectory);
        }

        // Configure initial logger from appsettings.json
        var logPath = Path.Combine(logDirectory, "reef-.log");
        var loggerConfig = new LoggerConfiguration();

        try
        {
            loggerConfig.ReadFrom.Configuration(tempConfig);
            var fileSink = tempConfig.GetSection("Serilog:WriteTo").GetChildren()
                .FirstOrDefault(s => string.Equals(s["Name"], "File", StringComparison.OrdinalIgnoreCase));
            if (fileSink?["Args:path"] is { Length: > 0 } path)
                logPath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path));
        }
        catch (InvalidOperationException)
        {
            loggerConfig = new LoggerConfiguration()
                .MinimumLevel.Information()
                .WriteTo.Console()
                .WriteTo.File(
                    new Serilog.Formatting.Compact.RenderedCompactJsonFormatter(), logPath,
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 14);
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && useEventLog)
        {
            try
            {
                loggerConfig.WriteTo.EventLog(source: "Reef", logName: "Application");
            }
            catch
            {
                Console.WriteLine("Warning: Unable to write to Windows Event Log. Falling back to file logging.");
            }
        }

        var levels = new ConfigurationBuilder().AddInMemoryCollection(tempConfig.AsEnumerable()
            .Where(item => item.Key.StartsWith("Serilog:MinimumLevel", StringComparison.OrdinalIgnoreCase)
                || item.Key.StartsWith("Serilog:Using", StringComparison.OrdinalIgnoreCase))).Build();
        Log.Logger = new LoggerConfiguration()
            .ReadFrom.Configuration(levels)
            .Enrich.FromLogContext()
            .WriteTo.Sink(new SafeLogSink(loggerConfig.CreateLogger()))
            .CreateLogger();

        StartupLogHelper.LogApplicationBanner();
        if (envFile is not null)
            Log.Information("Loaded settings from {Path}", envFile);

        try
        {
            var builder = WebApplication.CreateBuilder(args);
            EnvAliases.ApplyConfigAliases(builder.Configuration);
            var demo = DevelopmentDemo.Configure(builder.Configuration, builder.Environment.IsDevelopment(), launchDirectory);
            if (demo is not null)
                Log.Information("Using local demo database {DatabasePath}", builder.Configuration["Reef:DatabasePath"]);
            var dbPath = builder.Configuration["Reef:DatabasePath"] ?? "Reef.db";
            var connectionString = builder.Configuration.GetConnectionString("Reef")
                ?? $"Data Source={dbPath}";
            await DatabaseStartup.EnsureSupportedAsync(connectionString);

            EncryptionKeyLoader.EnsureConfigured(builder.Environment.IsDevelopment(), EncryptionKeyLoader.Key);
            var encryptionService = new EncryptionService(demo ?? AppContext.BaseDirectory, exactRoot: demo is not null);
            builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
            builder.Configuration["Reef:Jwt:SecretKey"] = JwtSecretResolver.Resolve(
                builder.Configuration["Reef:Jwt:SecretKey"], encryptionService.KeyDirectory);
            EnvAliases.WarnOnLegacyUsage();
            ExportRoot.Configure(builder.Configuration);

            // Initialize Serilog globally
            builder.Host.UseSerilog();

            // Configure Windows Service (if running as service)
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                builder.Host.UseWindowsService(options =>
                {
                    options.ServiceName = "Reef";
                });
            }

            // Get configured port for logging
            var port = builder.Configuration.GetValue("Reef:ListenPort", 8085);
            var localhostOnly = builder.Configuration.GetValue("Reef:LocalhostOnly", false);

            if (demo is not null || !builder.Environment.IsDevelopment())
            {
                if (IsPortInUse(port))
                {
                    Log.Fatal("Port {Port} is already in use. Stop the existing process, or set LISTEN_PORT to use another port.", port);
                    await Log.CloseAndFlushAsync();
                    Environment.Exit(1);
                }

                var host = demo is not null ? "localhost" : localhostOnly ? "127.0.0.1" : "*";
                builder.WebHost.UseUrls($"http://{host}:{port}");
            }

            // Register services
            RegisterServices(builder.Services, builder.Configuration, encryptionService, connectionString);
            McpEndpoints.Register(builder.Services);

            builder.Services.AddSingleton(new ApplicationLogReader(logPath));
            builder.Services.AddTrustedProxies();

            var publicIds = new PublicIdMap(connectionString);
            var publicIdJson = new PublicIdJsonModifier(publicIds);
            builder.Services.AddSingleton(publicIds);
            builder.Services.AddRouting(options => options.ConstraintMap["ulid"] = typeof(UlidRouteConstraint));

            builder.Services.AddControllers().AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
                options.JsonSerializerOptions.TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { publicIdJson.Apply } };
            });

            builder.Services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(options =>
            {
                options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
                options.SerializerOptions.TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { publicIdJson.Apply } };
            });

            // Configure JWT Authentication
            ConfigureAuthentication(builder.Services, builder.Configuration);

            // Configure CORS with configured origins
            builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
                AllowedOrigins.Configure(policy, builder.Configuration.GetList(AllowedOrigins.Key))));

            // Initialize database (run before building the app)
            var dbInitializer = new DatabaseInitializer(connectionString, encryptionService);
            await dbInitializer.InitializeAsync();
            await dbInitializer.SeedSampleDataAsync();

            // Run Jobs migration to fix any corrupted NextRunTime values
            Log.Debug("Running Jobs database migration...");
            var jobsMigration = new JobsMigration(connectionString);
            await jobsMigration.ApplyAsync();

            // Log migration stats
            var stats = await jobsMigration.GetStatsAsync();
            Log.Debug("Jobs Migration Stats: {@Stats}", stats);

            // Run MFA migration to add MFA columns to Users table
            var mfaMigration = new MfaMigration(connectionString);
            await mfaMigration.ApplyAsync();

            // Run OIDC migration to add the OidcSubject column to Users table
            var oidcMigration = new OidcMigration(connectionString);
            await oidcMigration.ApplyAsync();

            await new WorkflowsMigration(connectionString).ApplyAsync();
            await new UlidMigration(connectionString).ApplyAsync();
            await new ApiKeyPrefixMigration(connectionString).ApplyAsync();

            // Resolve any corrupted/stuck jobs on startup
            Log.Debug("Checking for corrupted jobs...");
            var jobService = new JobService(new DatabaseConfig { ConnectionString = connectionString }, builder.Configuration);
            await jobService.ResetInterruptedRunsAsync();
            await jobService.FixCorruptedNextRunTimesAsync();
            Log.Debug("Done! Job cleanup completed");

            var app = builder.Build();
            using (var scope = app.Services.CreateScope())
                await scope.ServiceProvider.GetRequiredService<Reef.Core.Workflows.Engine.WorkflowEngine>().ReleaseInterruptedAsync();

            // Record application startup time for uptime tracking and get startup token
            var startupToken = await RecordApplicationStartupAsync(connectionString);
            if (!string.IsNullOrEmpty(startupToken))
            {
                JwtTokenService.SetCurrentStartupToken(startupToken);
                Log.Debug("Startup token set for JWT validation");
            }

            // Configure HTTP pipeline
            await ConfigureMiddleware(app);

            // Map API endpoints
            MapEndpoints(app);

            StartupLogHelper.LogHostingSummary(app, port, localhostOnly);

            app.Lifetime.ApplicationStopping.Register(() =>
            {
                Log.Information("Application shutting down...");
            });

            await using var shop = demo is null ? null : await MockHost.StartAsync();
            await app.RunAsync();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Application failed to start.");
            Log.CloseAndFlush();
            Environment.Exit(1);
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    private static bool IsPortInUse(int port)
    {
        try
        {
            using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return false;
        }
        catch (System.Net.Sockets.SocketException ex) when (ex.SocketErrorCode == System.Net.Sockets.SocketError.AddressAlreadyInUse)
        {
            return true;
        }
    }

    public static void RegisterServices(
        IServiceCollection services,
        IConfiguration configuration,
        EncryptionService encryptionService,
        string connectionString)
    {
        // Keys live next to the encryption keys so tokens survive restarts and container rebuilds
        services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(AppContext.BaseDirectory, ".core", "keys")));

        // Singleton services (one instance for the app lifetime)
        services.AddSingleton(encryptionService);
        services.AddSingleton(sp =>
            new DatabaseInitializer(connectionString, encryptionService));
        services.AddSingleton<HashValidator>();
        services.AddSingleton(new UserPasswordHasher(EncryptionKeyLoader.Key));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<LoginThrottle>();
        services.AddSingleton<AltchaService>();
        services.AddHttpContextAccessor();
        services.AddSingleton<PrivilegedSettingsGuard>();
        services.AddMemoryCache();
        services.AddSingleton<BrowserSessions>();
        services.AddSingleton<TokenUserValidator>();
        services.AddSingleton<SpaPageGuard>();
        services.AddSingleton<JwtTokenService>();
        services.AddSingleton<ApiKeyValidator>();
        services.AddHttpClient(nameof(RecordDatabase)).ConfigurePrimaryHttpMessageHandler(() =>
        {
            var handler = LinkLocalGuard.Handler();
            handler.AllowAutoRedirect = false;
            handler.UseCookies = false;
            return handler;
        });
        services.AddSingleton<RecordDatabase>();
        services.AddSingleton<DatabaseConnections>();
        services.AddSingleton(new DatabaseConfig { ConnectionString = connectionString });

        // Template engines
        services.AddSingleton<ScribanTemplateEngine>();

        // Document generation services
        services.AddScoped<Core.DocumentGeneration.PdfGenerator>();
        services.AddScoped<Core.DocumentGeneration.DocxGenerator>();
        services.AddScoped<Core.DocumentGeneration.IDocumentGeneratorFactory, Core.DocumentGeneration.DocumentGeneratorFactory>();
        services.AddScoped(sp =>
            new Core.DocumentGeneration.DocumentTemplateEngine(
                sp.GetRequiredService<ScribanTemplateEngine>(),
                sp.GetRequiredService<Core.DocumentGeneration.IDocumentGeneratorFactory>(),
                configuration));

        // Scoped services (each request gets its own instance)
        // Core services
        services.AddScoped<ValidationService>();
        services.AddScoped<QueryExecutor>();
        services.AddScoped<ConnectionService>();
        services.AddScoped<Core.Secrets.SecretService>();
        services.AddScoped<Core.Workflows.StoredCredentials>();
        services.AddScoped<Core.Workflows.WorkflowChecker>();
        services.AddScoped<AttentionService>();
        services.AddSingleton<Core.Scripting.IScriptRunner, Core.Scripting.ProcessScriptRunner>();
        services.AddScoped<WebhookService>();
        services.AddScoped<AuditService>();
        services.AddScoped<AdminService>();
        services.AddScoped<InterpreterService>();
        services.AddScoped<DeltaSyncIdentityService>();
        services.AddScoped<DeltaSyncService>();
        services.AddScoped<EmailExportService>();
        services.AddScoped<EmailApprovalService>();
        services.AddScoped<InboxService>();

        services.AddSingleton<Core.Nodes.NodeFieldIds>();
        services.AddSingleton<Core.Workflows.WorkflowStore>();
        services.AddSingleton(new Core.Workflows.WorkflowTool("parse", "Format", "MARKITDOWN",
            "MarkItDown unavailable on this host.", Reef.Core.Parsers.MarkItDownImportParser.ProbeAsync));
        services.AddSingleton<Core.Workflows.WorkflowTools>();
        services.AddSingleton<Core.Workflows.WorkflowService>();
        services.AddSingleton<Core.Workflows.WorkflowIds>();
        services.AddSingleton<Core.Workflows.WorkflowSecrets>();
        services.AddSingleton<Core.Workflows.Engine.WorkflowRunStore>();
        services.AddSingleton<Core.Workflows.Engine.SyncStateStore>();
        services.AddSingleton<Core.Workflows.Engine.WorkflowHoldStore>();
        services.AddSingleton<Core.Workflows.Engine.WorkflowCheckpointCodec>();
        services.AddScoped<ExecutionLogContext>();
        services.AddScoped<Core.Workflows.Engine.WorkflowEngine>();
        services.AddScoped<Core.Workflows.Engine.NodeInvoker>();
        services.AddScoped<Core.Workflows.Engine.NodeTester>();
        services.AddScoped<Core.Workflows.Engine.SyncPreviewer>();
        services.AddSingleton<Core.Workflows.Triggers.WebhookUploads>();
        services.AddSingleton<Core.Messaging.Contracts.IMessageBroker, Core.Messaging.RabbitMqBroker>();
        services.AddSingleton<Core.Messaging.Contracts.IMessageBroker, Core.Messaging.KafkaBroker>();
        services.AddSingleton<Core.Messaging.MessageBrokers>();
        services.AddSingleton<Core.Workflows.Triggers.QueueListenerService>();
        services.AddSingleton<Core.Workflows.Triggers.TriggerRequestReader>();
        services.AddSingleton<Core.Workflows.Triggers.TriggerDeliveryStore>();
        services.AddSingleton<Core.Workflows.Triggers.TriggerRejections>();
        services.AddScoped<Core.Workflows.Triggers.TriggerDeliveryRunner>();
        services.AddScoped<Core.Workflows.Triggers.WebhookReceiver>();
        services.AddSingleton<Core.Workflows.Triggers.WorkflowScheduler>();
        foreach (var executor in typeof(Core.Workflows.Engine.INodeExecutor).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(Core.Workflows.Engine.INodeExecutor).IsAssignableFrom(t)))
            services.AddScoped(typeof(Core.Workflows.Engine.INodeExecutor), executor);
        services.AddScoped<Core.Targets.DatabaseImportTarget>();
        services.AddScoped<Core.Targets.LocalFileImportTarget>();
        services.AddScoped<Core.Sources.DestinationSourceAdapter>();

        // Notification system
        services.AddSingleton<NotificationThrottler>();
        services.AddScoped(sp =>
            new NotificationTemplateService(connectionString));

        // Notification service (depends on template service)
        services.AddScoped(sp =>
            new NotificationService(
                connectionString,
                sp.GetRequiredService<EncryptionService>(),
                sp.GetRequiredService<NotificationThrottler>(),
                sp.GetRequiredService<NotificationTemplateService>(),
                sp.GetRequiredService<ScribanTemplateEngine>(),
                sp.GetRequiredService<PublicIdMap>()));

        // Destination services
        services.AddScoped(sp =>
            new DestinationService(connectionString, sp.GetRequiredService<EncryptionService>(), sp.GetRequiredService<PrivilegedSettingsGuard>()));

        // Query template service
        services.AddScoped(sp =>
            new QueryTemplateService(
                connectionString,
                sp.GetRequiredService<HashValidator>(),
                sp.GetRequiredService<ScribanTemplateEngine>()));

        // Jobs services - NEW SYSTEM
        services.AddScoped(sp =>
            new JobService(sp.GetRequiredService<DatabaseConfig>(), sp.GetRequiredService<IConfiguration>()));

        services.AddSingleton<DatabaseMaintenance>();
        services.AddScoped<JobExecutorService>();

        services.AddHostedService<Core.Workflows.Triggers.TriggerDeliveryWorker>();
        services.AddHostedService<HealthCheckService>();
        services.AddHostedService<DatabaseSizeMonitorService>();
        services.AddSingleton<JobScheduler>();
        if (configuration.GetValue("Reef:Scheduler:Enabled", true))
        {
            services.AddHostedService<Core.Workflows.Triggers.WorkflowSchedulerService>();
            services.AddHostedService(sp => sp.GetRequiredService<Core.Workflows.Triggers.QueueListenerService>());
            services.AddHostedService(sp => sp.GetRequiredService<JobScheduler>());
        }

        // Email approval background service - polls for approved emails and sends them
        services.AddHostedService<ApprovedEmailSenderService>();

        Log.Debug("Services registered");
    }

    private static void ConfigureAuthentication(IServiceCollection services, IConfiguration configuration)
    {
        var jwtKey = configuration["Reef:Jwt:SecretKey"] ?? throw new InvalidOperationException("JWT SecretKey not configured");
        var key = Encoding.UTF8.GetBytes(jwtKey);

        services.AddAuthentication(options =>
        {
            options.DefaultScheme = "Reef";
        })
        .AddPolicyScheme("Reef", "JWT or API key", options => options.ForwardDefaultSelector = context =>
            context.Request.Path.StartsWithSegments("/mcp") || context.Request.Headers.ContainsKey(ApiKeyAuthenticationHandler.Header) ? ApiKeyAuthenticationHandler.SchemeName : JwtBearerDefaults.AuthenticationScheme)
        .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, null)
        .AddJwtBearer(options =>
        {
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(key),
                ValidateIssuer = true,
                ValidIssuer = configuration["Reef:Jwt:Issuer"],
                ValidateAudience = true,
                ValidAudience = configuration["Reef:Jwt:Audience"],
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            };
            // OIDC sign-in sets only the HttpOnly cookie, refresh exchanges it for a bearer token
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = async context =>
                {
                    var validator = context.HttpContext.RequestServices.GetRequiredService<TokenUserValidator>();
                    if (!await validator.IsCurrentAsync(context.Principal!))
                        context.Fail("The account changed after this token was issued.");
                },
                OnMessageReceived = async context =>
                {
                    if (context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                        || !context.Request.Path.Equals("/api/auth/refresh", StringComparison.OrdinalIgnoreCase)) return;

                    var services = context.HttpContext.RequestServices;
                    var principal = services.GetRequiredService<BrowserSessions>().Read(context.Request);
                    if (principal is null || !await services.GetRequiredService<TokenUserValidator>().IsCurrentAsync(principal)) return;
                    context.Principal = principal;
                    context.Success();
                }
            };
        });

        services.AddAuthorization(options => options.DefaultPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireAssertion(ApiKeyAuthenticationHandler.MayCall)
            .Build());

        Log.Debug("Authentication configured");
    }

    private static async Task ConfigureMiddleware(WebApplication app)
    {
        // forwarded headers run first so every later middleware sees the client address
        app.UseTrustedForwardedHeaders();

        // Global exception handler - always return JSON
        app.Use(async (context, next) =>
        {
            using var trace = Serilog.Context.LogContext.PushProperty("TraceId", System.Diagnostics.Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier);
            try
            {
                await next();
            }
            catch (Core.Exceptions.PrivilegedSettingsException ex)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { success = false, message = ex.Message });
            }
            catch (Exception ex) when (ex is Reef.Core.Workflows.Exceptions.WorkflowConflictException or Reef.Core.Workflows.Exceptions.WorkflowSchemaException)
            {
                context.Response.StatusCode = StatusCodes.Status409Conflict;
                await context.Response.WriteAsJsonAsync(new { message = ex.Message });
            }
            catch (Core.Nodes.Exceptions.NodeValidationException ex)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new { error = ex.Message, errors = ex.Errors });
            }
            catch (BadHttpRequestException ex)
            {
                context.Response.StatusCode = ex.StatusCode;
                await context.Response.WriteAsJsonAsync(new { success = false, message = "The request is not valid." });
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                // the client left, so nobody reads the response
                if (!context.Response.HasStarted) context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Unhandled exception");
                context.Response.StatusCode = 500;
                context.Response.ContentType = "application/json";
                var error = new { success = false, message = "An unexpected error occurred." };
                var json = System.Text.Json.JsonSerializer.Serialize(error);
                await context.Response.WriteAsync(json);
            }
        });

        await app.UseSecurityHeadersAsync();

        // Localhost-only Host header validation (if enabled)
        var localhostOnly = app.Configuration.GetValue("Reef:LocalhostOnly", false);
        if (localhostOnly)
        {
            var allowedHosts = app.Configuration.GetList("Reef:AllowedHosts") is { Length: > 0 } hosts
                ? hosts
                : ["localhost", "127.0.0.1", "::1"];

            var allowedHostsLower = allowedHosts.Select(h => h.ToLowerInvariant()).ToHashSet();

            app.Use(async (context, next) =>
            {
                var host = context.Request.Host.Host.ToLowerInvariant();

                if (!allowedHostsLower.Contains(host))
                {
                    Log.Warning("Rejected request with Host header: {Host} (LocalhostOnly is enabled)", host);
                    context.Response.StatusCode = 403;
                    context.Response.ContentType = "application/json";
                    await context.Response.WriteAsJsonAsync(new { error = "Access denied: localhost only" });
                    return;
                }

                await next();
            });
        }

        // Cache prevention for sensitive API endpoints
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api/destinations"))
            {
                context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate, max-age=0";
                context.Response.Headers.Pragma = "no-cache";
                context.Response.Headers.Expires = "-1";
            }
            await next();
        });

        app.Use(McpEndpoints.Gate);
        app.UseCors();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = ctx.Context.Request.Path.StartsWithSegments("/app/assets")
                ? "public, max-age=31536000, immutable"
                : "no-cache"
        });

        // Authentication middleware; validates JWT from cookie
        app.UseAuthentication();
        app.UseMiddleware<LastSeenMiddleware>();
        app.UseAuthorization();
        app.UseMiddleware<PublicIdMiddleware>();

        Log.Debug("Middleware configured");
    }

    private static void MapEndpoints(WebApplication app)
    {
        // Health check
        app.MapGet("/health", () => Results.Ok(new
        {
            status = "healthy",
            timestamp = DateTime.UtcNow,
            version = Reef.Helpers.AppVersion.Current
        }));

        // API endpoints
        AuthEndpoints.Map(app);
        OidcEndpoints.Map(app);
        AccountEndpoints.Map(app);
        ConnectionsEndpoints.Map(app);
        SecretsEndpoints.Map(app);
        EmailApprovalsEndpoints.Map(app);
        InboxEndpoints.Map(app);
        WorkflowHoldsEndpoints.Map(app);
        WebhooksEndpoints.Map(app);
        SystemInfoEndpoints.Map(app);
        AdminEndpoints.Map(app);
        McpEndpoints.Map(app);
        app.MapJobsEndpoints();
        app.MapDestinationsEndpoints();
        app.MapQueryTemplatesEndpoints();
        WorkflowsEndpoints.Map(app);
        WorkflowWebhooksEndpoints.Map(app);
        WorkflowRequestsEndpoints.Map(app);
        WorkflowSyncStateEndpoints.Map(app);
        DashboardEndpoints.Map(app);

        var spaIndex = app.Environment.WebRootFileProvider.GetFileInfo("app/index.html");
        app.MapFallback(async context =>
        {
            if (!HttpMethods.IsGet(context.Request.Method) || context.Request.Path.StartsWithSegments("/api") || !spaIndex.Exists)
            {
                context.Response.StatusCode = 404;
                await context.Response.WriteAsJsonAsync(new { error = "Not found" });
                return;
            }

            if (!SpaPageGuard.IsPublic(context.Request.Path)
                && !await context.RequestServices.GetRequiredService<SpaPageGuard>().IsSignedInAsync(context))
            {
                var page = context.Request.Path + context.Request.QueryString;
                context.Response.Redirect($"/login?next={Uri.EscapeDataString(page)}");
                return;
            }

            context.Response.ContentType = "text/html";
            context.Response.Headers.CacheControl = "no-cache";
            await context.Response.SendFileAsync(spaIndex);
        });

        Log.Debug("Endpoints mapped");
    }

    private static async Task<string?> RecordApplicationStartupAsync(string connectionString)
    {
        try
        {
            using var conn = new Microsoft.Data.Sqlite.SqliteConnection(connectionString);
            await conn.OpenAsync();

            // Generate a unique startup token for JWT validation
            var startupToken = Guid.NewGuid().ToString();

            var sql = @"
                INSERT INTO ApplicationStartup (StartupToken, StartedAt, MachineName, Version)
                VALUES (@StartupToken, @StartedAt, @MachineName, @Version)";

            var version = Reef.Helpers.AppVersion.Current;

            await conn.ExecuteAsync(sql, new
            {
                StartupToken = startupToken,
                StartedAt = DateTime.UtcNow,
                Environment.MachineName,
                Version = version
            });

            Log.Debug("Recorded application startup time for uptime tracking");
            return startupToken;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to record application startup time");
            return null;
        }
    }
}
