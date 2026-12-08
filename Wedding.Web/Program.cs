using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Wedding.Web;
using Wedding.Web.Components;

var builder = WebApplication.CreateBuilder(args);
var configuredPort = builder.Configuration["PORT"];
if (int.TryParse(configuredPort, out var port))
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

var maxFiles = Math.Clamp(builder.Configuration.GetValue("UPLOAD_MAX_FILES", 30), 1, 30);
var fileLimit = Math.Clamp(builder.Configuration.GetValue("UPLOAD_MAX_FILE_SIZE_MB", 25), 1, 25) * 1024L * 1024;
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = maxFiles * (fileLimit + 4096));
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = fileLimit);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHttpClient<Supabase>();
builder.Services.AddHttpClient<AdminAccounts>();
builder.Services.AddScoped<WeddingStore>();
builder.Services.AddScoped<GuestActions>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.LoginPath = "/login";
    options.AccessDeniedPath = "/login/change-password";
    options.Cookie.Name = "wedding_dotnet_session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromHours(12);
    options.SlidingExpiration = false;
    options.Events.OnRedirectToLogin = context => RedirectForAuthentication(context, StatusCodes.Status401Unauthorized);
    options.Events.OnRedirectToAccessDenied = context => RedirectForAuthentication(context, StatusCodes.Status403Forbidden);
});
builder.Services.AddAuthorizationBuilder().AddPolicy(AccountRoutes.AdminPolicy, policy =>
    policy.RequireRole("superadmin").RequireClaim(AccountRoutes.Pending, "false"));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new()
        { PermitLimit = 12, Window = TimeSpan.FromMinutes(1) }));
    options.AddPolicy("guest", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local", _ => new()
        { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
app.UseForwardedHeaders(new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedProto });
if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    await next();
});
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseAntiforgery();

app.MapGet("/api/ping", () => Results.Ok(new { ok = true, app = "Nasze Wesele" }));
app.MapAccounts();
app.MapGuestForms();
app.MapGuestFiles();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.Run();
static Task RedirectForAuthentication(Microsoft.AspNetCore.Authentication.RedirectContext<CookieAuthenticationOptions> context, int apiStatus)
{
    if (context.Request.Path.StartsWithSegments("/api"))
        context.Response.StatusCode = apiStatus;
    else
        context.Response.Redirect(new Uri(context.RedirectUri).PathAndQuery);

    return Task.CompletedTask;
}
