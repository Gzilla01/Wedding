using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;

namespace Wedding.Web;

public sealed class GuestActions(Supabase database, WeddingStore store, IDataProtectionProvider protection, IConfiguration config)
{
    private static readonly SemaphoreSlim Writes = new(1);
    private readonly ITimeLimitedDataProtector guestAccess = protection.CreateProtector("Wedding.GuestAccess").ToTimeLimitedDataProtector();
    private const string Cookie = "wedding_guest_access";
    private static readonly HashSet<string> MediaTypes = ["image/jpeg", "image/png", "image/webp", "image/heic", "image/heif", "image/gif", "video/mp4", "video/quicktime"];

    public async Task<Snapshot> ReadPublished(string slug, CancellationToken ct = default)
    {
        if (!store.Demo)
        {
            var wedding = await database.GetWedding(slug, ct);
            if (wedding["is_published"]?.GetValue<bool>() != true)
                throw new WeddingException("Wesele nie zostało opublikowane.", 403);
        }
        return await store.Read(slug, ct);
    }

    public bool CanView(HttpContext context, Snapshot snapshot)
    {
        var code = RequiredCode(snapshot);
        if (code.Length == 0 || context.User.IsInRole("superadmin") && context.User.HasClaim(AccountRoutes.Pending, "false"))
            return true;
        try
        {
            return context.Request.Cookies.TryGetValue(Cookie, out var token)
                && guestAccess.Unprotect(token) == Grant(snapshot, code);
        }
        catch (CryptographicException) { return false; }
    }

    public bool Unlock(HttpContext context, Snapshot snapshot, string input)
    {
        var code = RequiredCode(snapshot);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes(NormalizeCode(input))))
            return false;
        context.Response.Cookies.Append(Cookie, guestAccess.Protect(Grant(snapshot, code), TimeSpan.FromHours(12)),
            new CookieOptions { HttpOnly = true, Secure = !context.RequestServices.GetRequiredService<IWebHostEnvironment>().IsDevelopment() || context.Request.IsHttps,
                SameSite = SameSiteMode.Lax, Path = "/", MaxAge = TimeSpan.FromHours(12) });
        return true;
    }

    private static string RequiredCode(Snapshot snapshot) =>
        (string?)snapshot.Data["theme"]?["accessMode"] == "code"
            ? NormalizeCode(Supabase.Text(snapshot.Data["theme"]?["weddingCode"])) : "";
    private static string NormalizeCode(string input) => Regex.Replace(input, @"\s+", "").ToUpperInvariant();
    private static string Grant(Snapshot snapshot, string code) => snapshot.WeddingId + ":" + code;

    public async Task Submit(string action, Snapshot snapshot, IFormCollection form, CancellationToken ct)
    {
        if (store.Demo)
            throw new WeddingException("Formularz wymaga połączenia z testowym Supabase.");

        var id = snapshot.WeddingId;
        switch (action)
        {
            case "guestbook":
                await database.Send(HttpMethod.Post, "rest/v1/guestbook_entries",
                    new { wedding_id = id, author_name = Field(form, "name", 2, 100),
                        message = Field(form, "message", 2, 2000), is_approved = false }, ct: ct);
                break;
            case "music":
                await SerializeWrite(() => Vote(id, Field(form, "song", 2, 180), ct), ct);
                break;
            case "rsvp":
                if (snapshot.Data["theme"]?["publicRsvp"]?.GetValue<bool>() == false)
                    throw new WeddingException("Formularz RSVP jest zamknięty.");
                await SerializeWrite(() => Rsvp(snapshot, form, ct), ct);
                break;
            case "upload":
                await Upload(snapshot, form, ct);
                break;
            default:
                throw new WeddingException("Nieznany formularz.", 404);
        }
    }

    public async Task<IEnumerable<JsonObject>> List(Snapshot snapshot, string kind)
    {
        if (store.Demo) return [];
        var query = kind switch
        {
            "music" => "song_requests?select=id,title,votes&order=votes.desc,created_at.desc",
            "guestbook" => "guestbook_entries?select=author_name,message&is_approved=eq.true&order=created_at.desc",
            "gallery" => "wedding_media_uploads?select=id,author_name,caption,file_type&status=eq.approved&order=created_at.desc",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return Supabase.Rows(await database.Send(HttpMethod.Get,
            $"rest/v1/{query}&wedding_id={Supabase.Eq(snapshot.WeddingId)}&limit=100"));
    }

    public async Task<string> MediaUrl(HttpContext context, Guid id, CancellationToken ct)
    {
        var snapshot = await ReadPublished(database.Slug, ct);
        if (!CanView(context, snapshot))
            throw new WeddingException("Wymagany kod wesela.", 403);
        var row = Supabase.Rows(await database.Send(HttpMethod.Get,
            $"rest/v1/wedding_media_uploads?select=file_path&status=eq.approved&id={Supabase.Eq(id.ToString())}&wedding_id={Supabase.Eq(snapshot.WeddingId)}", ct: ct))
            .SingleOrDefault() ?? throw new WeddingException("Nie znaleziono pliku.", 404);
        var result = await database.Send(HttpMethod.Post,
            $"storage/v1/object/sign/{database.Bucket}/{ObjectPath(Supabase.Text(row["file_path"]))}", new { expiresIn = 120 }, ct: ct);
        var signed = Supabase.Text(result?["signedURL"]);
        if (!signed.StartsWith("/object/sign/", StringComparison.Ordinal))
            throw new WeddingException("Nie udało się przygotować odnośnika.", 502);
        return config["NEXT_PUBLIC_SUPABASE_URL"]!.TrimEnd('/') + "/storage/v1" + signed;
    }

    private async Task Vote(string id, string title, CancellationToken ct)
    {
        var path = "rest/v1/song_requests";
        var matches = Supabase.Rows(await database.Send(HttpMethod.Get,
            $"{path}?select=id,votes&wedding_id={Supabase.Eq(id)}&title={Supabase.ExactName(title)}&order=created_at.asc&limit=1", ct: ct));
        var song = matches.SingleOrDefault();
        if (song is null)
            await database.Send(HttpMethod.Post, path, new { wedding_id = id, title, votes = 1 }, ct: ct);
        else
            await database.Send(HttpMethod.Patch, $"{path}?id={Supabase.Eq(Supabase.Text(song["id"]))}",
                new { votes = (song["votes"]?.GetValue<int>() ?? 0) + 1 }, ct: ct);
    }

    private async Task Rsvp(Snapshot snapshot, IFormCollection form, CancellationToken ct)
    {
        var name = Field(form, "name", 2, 120);
        var attending = Field(form, "attending", 2, 3) switch
        {
            "yes" => true,
            "no" => false,
            _ => throw new WeddingException("Wybierz odpowiedź RSVP.")
        };
        var companion = Field(form, "companion", 0, 120);
        var diet = Field(form, "diet", 0, 240);
        var notes = string.Join(" | ", new[] { diet, Field(form, "allergies", 0, 240) }.Where(s => s.Length > 0));
        var message = Field(form, "message", 0, 800);
        var preferences = string.Join(" | ", new[] { message, form.ContainsKey("accommodation") ? "Potrzebuje noclegu" : "",
            form.ContainsKey("transport") ? "Potrzebuje transportu" : "" }.Where(s => s.Length > 0));

        await SaveGuest(snapshot.WeddingId, name, attending, false, diet, notes, preferences, ct);
        if (attending && companion.Length > 0)
            await SaveGuest(snapshot.WeddingId, companion, true, true, "", "", "", ct);
    }

    private async Task SaveGuest(string id, string name, bool attending, bool plusOne, string diet, string notes, string message, CancellationToken ct)
    {
        var names = Regex.Split(name, @"\s+", RegexOptions.None, TimeSpan.FromSeconds(1));
        var first = names[0];
        var last = names.Length > 1 ? string.Join(' ', names.Skip(1)) : "-";
        const string path = "rest/v1/guests";
        async Task<List<JsonObject>> Find(string displayName) => Supabase.Rows(await database.Send(HttpMethod.Get,
            $"{path}?select=id&wedding_id={Supabase.Eq(id)}&display_name={Supabase.ExactName(displayName)}&is_plus_one=eq.{plusOne.ToString().ToLowerInvariant()}&limit=2", ct: ct)).ToList();

        var rows = await Find(string.Join(' ', names));
        if (names.Length == 1 && rows.Count == 0)
            rows = await Find(first + " -");
        if (rows.Count > 1)
            throw new WeddingException("Znaleziono kilka pasujących osób. Skontaktuj się z parą młodą.", 409);

        var fields = new { wedding_id = id, first_name = first, last_name = last, is_plus_one = plusOne,
            rsvp_status = attending ? "accepted" : "declined", meal_preference = diet, dietary_notes = notes, message_to_couple = message, updated_at = DateTimeOffset.UtcNow };
        if (rows.Count == 0)
            await database.Send(HttpMethod.Post, path, fields, ct: ct);
        else
            await database.Send(HttpMethod.Patch, $"{path}?id={Supabase.Eq(Supabase.Text(rows[0]["id"]))}", fields, ct: ct);
    }

    private async Task Upload(Snapshot snapshot, IFormCollection form, CancellationToken ct)
    {
        var id = snapshot.WeddingId;
        var status = snapshot.Data["theme"]?["galleryModeration"]?.GetValue<bool>() == false ? "approved" : "pending";
        var author = Field(form, "author", 0, 80);
        var caption = Field(form, "caption", 0, 240);
        var limit = Math.Clamp(config.GetValue("UPLOAD_MAX_FILES", 30), 1, 30);
        var bytes = Math.Clamp(config.GetValue("UPLOAD_MAX_FILE_SIZE_MB", 25), 1, 25) * 1024L * 1024;
        if (form.Files.Count == 0 || form.Files.Count > limit)
            throw new WeddingException($"Wybierz od 1 do {limit} plików.");
        foreach (var file in form.Files)
        {
            if (!MediaTypes.Contains(file.ContentType) || file.Length <= 0 || file.Length > bytes)
                throw new WeddingException($"Nieprawidłowy typ lub rozmiar pliku {Path.GetFileName(file.FileName)}.");
        }

        foreach (var file in form.Files)
        {
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!Regex.IsMatch(extension, @"^\.[a-z0-9]{1,10}$")) extension = "";
            var objectName = $"{database.Slug}/{DateOnly.FromDateTime(DateTime.UtcNow):yyyy-MM-dd}/{Guid.NewGuid():N}{extension}";
            var path = $"storage/v1/object/{database.Bucket}/{ObjectPath(objectName)}";
            using var content = new StreamContent(file.OpenReadStream());
            content.Headers.ContentType = new MediaTypeHeaderValue(file.ContentType);
            await database.Send(HttpMethod.Post, path, content, ct: ct);
            try
            {
                await database.Send(HttpMethod.Post, "rest/v1/wedding_media_uploads",
                    new { wedding_id = id, author_name = author, caption, file_path = objectName,
                        file_name = Path.GetFileName(file.FileName), file_type = file.ContentType,
                        file_size_bytes = file.Length, status }, ct: ct);
            }
            catch (WeddingException)
            {
                await database.Send(HttpMethod.Delete, path, ct: CancellationToken.None);
                throw;
            }
        }
    }

    private static string ObjectPath(string value) => string.Join("/", value.Split('/').Select(Uri.EscapeDataString));

    private static async Task SerializeWrite(Func<Task> action, CancellationToken ct)
    {
        await Writes.WaitAsync(ct);
        try { await action(); }
        finally { Writes.Release(); }
    }

    private static string Field(IFormCollection form, string name, int min, int max)
    {
        var value = form[name].ToString().Trim();
        if (value.Length < min || value.Length > max)
            throw new WeddingException($"Pole „{name}” ma nieprawidłową długość.");
        return value;
    }
}

public static class GuestRoutes
{
    private static readonly HashSet<string> Forms = ["rsvp", "guestbook", "music", "upload"];

    public static void MapGuestForms(this WebApplication app)
    {
        app.MapPost("/guest/access", async (HttpContext context, GuestActions guest, Supabase database,
            [FromForm] string? code, [FromForm] string? next) =>
        {
            var target = next is not null && (Forms.Contains(next) || next is "gallery" or "slideshow") ? "/" + next : "/";
            try
            {
                var snapshot = await guest.ReadPublished(database.Slug, context.RequestAborted);
                return Results.Redirect(guest.Unlock(context, snapshot, code ?? "") ? target : target + "?access=invalid");
            }
            catch (WeddingException) { return Results.Redirect(target + "?access=unavailable"); }
        }).RequireRateLimiting("login");

        app.MapPost("/guest/{action}", async (string action, HttpContext context, GuestActions guest, Supabase database,
            [FromForm] IFormCollection form) =>
        {
            if (!Forms.Contains(action)) return Results.NotFound();
            try
            {
                var snapshot = await guest.ReadPublished(database.Slug, context.RequestAborted);
                if (!guest.CanView(context, snapshot)) return Results.StatusCode(403);
                await guest.Submit(action, snapshot, form, context.RequestAborted);
                return Results.Redirect("/" + action + "?saved=true");
            }
            catch (WeddingException error)
            {
                return Results.Redirect("/" + action + "?error=" + Uri.EscapeDataString(error.Message));
            }
        }).RequireRateLimiting("guest");

        app.MapGet("/guest/media/{id:guid}", async (Guid id, HttpContext context, GuestActions guest) =>
        {
            try { return Results.Redirect(await guest.MediaUrl(context, id, context.RequestAborted)); }
            catch (WeddingException error) { return Results.StatusCode(error.Status); }
        });
    }
}
