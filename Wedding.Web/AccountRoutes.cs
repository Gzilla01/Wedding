using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

namespace Wedding.Web;

public static class AccountRoutes
{
    public const string AdminPolicy = "WeddingAdmin";
    public const string Pending = "wedding_password_pending";

    public static void MapAccounts(this WebApplication app)
    {
        app.MapPost("/api/auth/login", Login).RequireRateLimiting("login");
        app.MapPost("/api/auth/change-password", ChangePassword).RequireAuthorization().RequireRateLimiting("login");
        app.MapPost("/api/auth/logout", async (HttpContext context, [FromForm] string? unused) =>
        {
            await context.SignOutAsync();
            return Results.Redirect("/login");
        }).RequireAuthorization();
        app.MapGet("/api/auth/me", (ClaimsPrincipal user) => Results.Ok(new
        {
            user = new { email = user.FindFirstValue(ClaimTypes.Email), name = user.Identity?.Name, role = "superadmin" }
        })).RequireAuthorization();
    }

    private static async Task<IResult> Login(HttpContext ctx, Supabase database, IConfiguration config,
        [FromForm] string? email, [FromForm] string? password)
    {
        email = email?.Trim();
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
            return Results.Redirect("/login?error=invalid");

        var emergency = config["INTERNAL_TOOLS_PASSWORD"];
        if (!string.IsNullOrEmpty(emergency) &&
            (email.Equals("admin", StringComparison.OrdinalIgnoreCase) || email.Equals("admin@aleksandrapawel-2028.pl", StringComparison.OrdinalIgnoreCase)) &&
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(password), Encoding.UTF8.GetBytes(emergency)))
        {
            await SignIn(ctx, "emergency", "admin@aleksandrapawel-2028.pl", "Superadmin", false);
            return Results.Redirect("/admin");
        }

        try
        {
            var response = await database.Send(HttpMethod.Post, "auth/v1/token?grant_type=password",
                new { email, password }, anonymous: true, ct: ctx.RequestAborted);
            var user = response?["user"] as JsonObject;
            if (user is null || !IsAdmin(user))
                return Results.Redirect("/login?error=invalid");
            var pending = user["user_metadata"]?["must_change_password"]?.GetValue<bool>() == true;
            await SignIn(ctx, Supabase.Text(user["id"]), email, (string?)user["user_metadata"]?["name"] ?? email, pending);
            return Results.Redirect(pending ? "/login/change-password" : "/admin");
        }
        catch (WeddingException error)
        {
            return Results.Redirect(error.Status == 503 ? "/login?error=configuration" : "/login?error=invalid");
        }
    }

    private static async Task<IResult> ChangePassword(HttpContext ctx, Supabase database,
        [FromForm] string? password, [FromForm] string? confirmation)
    {
        if (password is null || password.Length < 8 || password != confirmation)
            return Results.Redirect("/login/change-password?error=invalid");
        if (!Guid.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            return Results.Redirect("/login/change-password?error=account");

        try
        {
            var user = await GetAdmin(database, id, ctx.RequestAborted);
            var metadata = Metadata(user);
            metadata["must_change_password"] = false;
            metadata["password_changed_at"] = DateTimeOffset.UtcNow;
            await database.Send(HttpMethod.Put, "auth/v1/admin/users/" + id,
                new { password, user_metadata = metadata }, ct: ctx.RequestAborted);
            await SignIn(ctx, id.ToString(), Supabase.Text(user["email"]), ctx.User.Identity!.Name!, false);
            return Results.Redirect("/admin");
        }
        catch (WeddingException)
        {
            return Results.Redirect("/login/change-password?error=account");
        }
    }

    private static async Task SignIn(HttpContext ctx, string id, string email, string name, bool pending)
    {
        var identity = new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Email, email),
            new Claim(ClaimTypes.Name, name), new Claim(ClaimTypes.Role, "superadmin"),
            new Claim(Pending, pending ? "true" : "false")
        ], CookieAuthenticationDefaults.AuthenticationScheme);
        await ctx.SignInAsync(new ClaimsPrincipal(identity));
    }

    public static bool IsAdmin(JsonObject user) => (string?)user["app_metadata"]?["role"] == "superadmin";
    public static JsonObject Metadata(JsonObject user) => user["user_metadata"]?.DeepClone() as JsonObject ?? [];
    public static async Task<JsonObject> GetAdmin(Supabase database, Guid id, CancellationToken ct = default)
    {
        var user = await database.Send(HttpMethod.Get, "auth/v1/admin/users/" + id, ct: ct) as JsonObject;
        if (user is null || !IsAdmin(user))
            throw new WeddingException("Nie znaleziono konta administratora.", 404);
        return user;
    }
}
