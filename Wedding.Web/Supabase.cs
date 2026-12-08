using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace Wedding.Web;

public sealed class WeddingException(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed class Supabase(HttpClient http, IConfiguration config, ILogger<Supabase> logger)
{
    public bool Configured => !string.IsNullOrWhiteSpace(config["NEXT_PUBLIC_SUPABASE_URL"])
        && !string.IsNullOrWhiteSpace(config["SUPABASE_SERVICE_ROLE_KEY"]);
    public string Slug => config["NEXT_PUBLIC_WEDDING_SLUG"] ?? "aleksandra-pawel-2028";
    public string Bucket => config["SUPABASE_STORAGE_BUCKET"] ?? "wedding-media";
    public static string Eq(string value) => Uri.EscapeDataString("eq." + value);
    public static string ExactName(string value) => Uri.EscapeDataString("ilike." + value
        .Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("*", "\\*"));
    public static IEnumerable<JsonObject> Rows(JsonNode? response) =>
        response is JsonArray array ? array.OfType<JsonObject>() : [];
    public static string Text(JsonNode? value) => value?.ToString() ?? "";

    public async Task<JsonNode?> Send(HttpMethod method, string path, object? body = null,
        string? prefer = null, bool anonymous = false, CancellationToken ct = default)
    {
        if (!Configured)
            throw new WeddingException("Połączenie z Supabase wymaga konfiguracji.", 503);

        var key = anonymous ? config["NEXT_PUBLIC_SUPABASE_ANON_KEY"] : config["SUPABASE_SERVICE_ROLE_KEY"];
        if (string.IsNullOrWhiteSpace(key))
            throw new WeddingException("Brak klucza logowania Supabase.", 503);

        using var request = new HttpRequestMessage(method, config["NEXT_PUBLIC_SUPABASE_URL"]!.TrimEnd('/') + "/" + path);
        request.Headers.Add("apikey", key);
        if (!key.StartsWith("sb_", StringComparison.Ordinal))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        if (prefer is not null)
            request.Headers.Add("Prefer", prefer);
        request.Content = body switch { null => null, HttpContent content => content, _ => JsonContent.Create(body) };

        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Supabase returned HTTP {Status} for {Method} ({Service})",
                (int)response.StatusCode, method, path.Split('/')[0]);
            throw new WeddingException(response.StatusCode == HttpStatusCode.Unauthorized && anonymous
                ? "Nieprawidłowy login albo hasło."
                : "Supabase odrzucił operację.", anonymous ? 401 : (int)response.StatusCode);
        }
        var json = await response.Content.ReadAsStringAsync(ct);
        return string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json);
    }

    public async Task<JsonObject> GetWedding(string slug, CancellationToken ct = default)
    {
        if (!string.Equals(Slug, slug, StringComparison.OrdinalIgnoreCase))
            throw new WeddingException("Nie znaleziono wesela.", 404);

        return Rows(await Send(HttpMethod.Get, "rest/v1/weddings?slug=" + Eq(Slug), ct: ct))
            .SingleOrDefault() ?? throw new WeddingException("Nie znaleziono wesela.", 404);
    }
}
