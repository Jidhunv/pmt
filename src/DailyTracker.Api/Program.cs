using System.Threading.RateLimiting;
using DailyTracker.Api.Config;
using DailyTracker.Api.Data;
using DailyTracker.Api.Endpoints;
using DailyTracker.Api.Security;
using DailyTracker.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

// Load secrets from the .env file. Real environment variables take precedence over the file.
var envLoad = EnvFile.Load();

// "--check-config" prints the settings the app really loaded, tries the database, and exits.
if (args.Contains("--check-config", StringComparer.OrdinalIgnoreCase))
{
    Environment.ExitCode = await ConfigCheck.RunAsync(envLoad);
    return;
}

// One line in the startup log (stdout log under IIS) saying which settings file and database are in use. No secrets.
Console.WriteLine($"Settings file: {envLoad.LoadedPath ?? "none found"}; database {Environment.GetEnvironmentVariable("DT_DB_USER")}@" +
                  $"{Environment.GetEnvironmentVariable("DT_DB_HOST")}/{Environment.GetEnvironmentVariable("DT_DB_NAME")}");

var builder = WebApplication.CreateBuilder(args);
var settings = AppSettings.FromEnvironment();

builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(new FieldCipher(settings.DataKey, settings.PreviousDataKeys));
var secureIds = new SecureIds(settings.IdKey);
builder.Services.AddSingleton(secureIds);
// Every ID in a response or request body is an encrypted token, never a raw GUID.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new SecureGuidJsonConverter(secureIds)));
builder.Services.AddSingleton(new AttendanceRules(
    AppSettings.FindZone(settings.TimeZoneId),
    TimeOnly.Parse(settings.LateAfter)));
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(settings.ConnectionString));
builder.Services.AddHostedService<TimerSweep>();
builder.Services.AddSingleton<PasswordHasher<AppUser>>();
builder.Services.AddSingleton<PasswordService>();
builder.Services.AddSingleton<TokenService>();
// The AI client calls whichever model the administrator has chosen. A cold local model can take a minute or more
// to load, so the wait is long.
builder.Services.AddHttpClient<LlmClient>(c => c.Timeout = TimeSpan.FromMinutes(3));
builder.Services.AddScoped<ILlmConfigSource, DbLlmConfigSource>();
builder.Services.AddScoped<TextPolisher>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = TokenService.Parameters(settings.JwtKey);
    });
builder.Services.AddAuthorization();

// Login is the brute-force target, so it gets a tight per-IP limit on top of per-account lockout.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = settings.LoginRatePerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Each polish holds the machine's model for several seconds.
    o.AddPolicy("polish", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

builder.Services.AddHsts(o => o.MaxAge = TimeSpan.FromDays(365));
builder.Services.AddProblemDetails();
// Compress the page files only (HTML, CSS, JavaScript, SVG). JSON API replies are never compressed, because they carry
// per-user data mixed with input and compression there can leak secrets (BREACH). Static files hold no secrets.
builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.MimeTypes = new[] { "text/html", "text/css", "text/javascript", "application/javascript", "image/svg+xml" };
});

var app = builder.Build();

// Create or upgrade the schema from migrations, then make sure there is a first admin.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    await DefaultRoles.EnsureAsync(db);

    if (!await db.Users.AnyAsync())
    {
        var hasher = scope.ServiceProvider.GetRequiredService<PasswordService>();
        var error = PasswordPolicy.Validate(settings.AdminPassword, settings.AdminUsername);
        if (error is not null) throw new InvalidOperationException($"DT_ADMIN_PASSWORD: {error}");
        var admin = new AppUser
        {
            Id = Guid.NewGuid(),
            Name = "Administrator",
            Username = settings.AdminUsername.ToLowerInvariant(),
            Role = BuiltInRoles.Admin,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        admin.PasswordHash = hasher.Hash(admin, settings.AdminPassword);
        db.Users.Add(admin);
        db.Audit.Add(new AuditEvent { At = DateTimeOffset.UtcNow, Action = "bootstrap.admin", EntityType = "user", EntityId = admin.Id.ToString(), Detail = "First admin created from .env" });
        await db.SaveChangesAsync();
    }
}

app.UseExceptionHandler(errors => errors.Run(async ctx =>
{
    var logger = ctx.RequestServices.GetRequiredService<ILogger<Program>>();
    var error = ctx.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;

    // A malformed request is the client's fault: answer 400 with no internal detail.
    if (error is Microsoft.AspNetCore.Http.BadHttpRequestException bad)
    {
        ctx.Response.StatusCode = bad.StatusCode;
        await ctx.Response.WriteAsJsonAsync(new { error = "The request could not be read. Check the values and try again." });
        return;
    }

    logger.LogError(error, "Unhandled error");
    ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
    await ctx.Response.WriteAsJsonAsync(new { error = "Something went wrong. The details were logged on the server." });
}));

app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h["Permissions-Policy"] = "camera=(), geolocation=(), payment=(), usb=(), microphone=(self)";
    h["Cross-Origin-Opener-Policy"] = "same-origin";
    h["Cross-Origin-Resource-Policy"] = "same-origin";
    h["X-Permitted-Cross-Domain-Policies"] = "none";
    h["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; " +
        "connect-src 'self'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
    h["Cache-Control"] = "no-store";
    await next();
});

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}
app.UseHttpsRedirection();
app.UseDefaultFiles();
app.UseResponseCompression();
// Static files hold no secrets. The browser keeps them but checks with the server each time (ETag), so updates still load.
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = c => c.Context.Response.Headers["Cache-Control"] = "no-cache" });
// Decrypt ID tokens in URLs before routing. Explicit UseRouting keeps the rewritten path in effect.
app.UseMiddleware<SecureIdMiddleware>();
app.UseMiddleware<InputGuardMiddleware>();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapAuthEndpoints();
app.MapDayEndpoints();      // attendance, daily logs, presentations
app.MapWorkEndpoints();     // features, bugs, tasks, sprints
app.MapTextEndpoints();     // text polishing with the local model
app.MapItemImportEndpoints(); // spreadsheet template and bulk import of features, bugs and enhancements
app.MapProjectEndpoints();  // projects, members, stages, timeline
app.MapPortalEndpoints();   // customer portal
app.MapAdminEndpoints();    // users and roles
app.MapCustomerEndpoints(); // customer contacts, responsibilities and escalations
app.MapDashboardEndpoints(); // home page: pending and achieved work, scoped by reporting line
app.MapCostEndpoints();      // project costs and suppliers
app.MapClientRecordEndpoints(); // client organisations, contacts, linked projects, project documents and milestones
app.MapDeliveryEndpoints();    // products, test cases with comments, reminders, workflow check
app.MapFinanceEndpoints();     // payment schedules and the finance summary
app.MapCommitteeEndpoints();   // project committee: project manager, end-user manager, beneficiary, sponsor
app.MapLifecycleEndpoints();   // agile life cycle: move one or many items, with the checklist for each stage
app.MapInsightEndpoints();  // morning meeting report and productivity analytics, scoped by reporting line
app.MapReportEndpoints();   // reports and exports
app.MapOpsEndpoints();      // daily operations and security checks, and the standing controls
app.MapReleaseEndpoints();  // production releases: documentation, rollback plan, customer notice, approval and post-check
app.MapTimerEndpoints();    // time spent per developer on each task: start, stop, and totals
app.MapMyDayEndpoints();    // today's assignment, yesterday's work, what needs attention, and the time and efficiency report
app.MapItemRecordEndpoints(); // an item's history by stage, its attachments, and keeping it aside
app.MapChecklistEndpoints(); // checklist master (document store) and the answers per project and per day
app.MapAiEndpoints();        // AI drafts from the active model: business case and test cases, saved only when accepted
app.MapAiSettingsEndpoints(); // AI models page: choose the model, its address and key, and whether cloud use is allowed

app.Run();

public partial class Program;
