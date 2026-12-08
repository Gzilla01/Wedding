using System.Text.Json.Nodes;

namespace Wedding.Web;

public sealed record Snapshot(JsonObject Data, string? Version, string WeddingId);

public sealed class WeddingStore(Supabase database, IConfiguration config, IWebHostEnvironment environment)
{
    private static readonly object DemoLock = new();
    private static JsonObject? demoData;
    private static string? demoVersion;
    public bool Demo => environment.IsDevelopment() && config.GetValue<bool>("Wedding:Demo");

    public async Task<Snapshot> Read(string slug, CancellationToken ct = default)
    {
        if (Demo)
        {
            lock (DemoLock)
                return new((JsonObject)(demoData ?? Empty()).DeepClone(), demoVersion, "demo");
        }

        var wedding = await database.GetWedding(slug, ct);
        var id = Supabase.Text(wedding["id"]);
        var row = Supabase.Rows(await database.Send(HttpMethod.Get,
            "rest/v1/wedding_admin_snapshots?select=data,updated_at&wedding_id=" + Supabase.Eq(id), ct: ct))
            .SingleOrDefault();
        return new(row?["data"] as JsonObject ?? Empty(wedding), (string?)row?["updated_at"], id);
    }

    public async Task<string> Save(Snapshot snapshot, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        if (Demo)
        {
            lock (DemoLock)
            {
                if (demoVersion != snapshot.Version)
                    throw Conflict();
                demoData = (JsonObject)snapshot.Data.DeepClone();
                return demoVersion = now;
            }
        }

        const string path = "rest/v1/wedding_admin_snapshots";
        var body = new { wedding_id = snapshot.WeddingId, data = snapshot.Data, updated_at = now };
        try
        {
            var rows = snapshot.Version is null
                ? await database.Send(HttpMethod.Post, path, body, "return=representation", ct: ct)
                : await database.Send(HttpMethod.Patch, path + "?wedding_id=" + Supabase.Eq(snapshot.WeddingId)
                    + "&updated_at=" + Supabase.Eq(snapshot.Version), body, "return=representation", ct: ct);
            return (string?)Supabase.Rows(rows).SingleOrDefault()?["updated_at"] ?? throw Conflict();
        }
        catch (WeddingException error) when (error.Status == 409)
        {
            throw Conflict();
        }
    }

    private static WeddingException Conflict() => new("Dane zmieniły się w innej sesji. Odśwież panel przed kolejnym zapisem.", 409);

    private static JsonObject Empty(JsonObject? wedding = null)
    {
        var data = JsonNode.Parse("""
        {
          "wedding":{"bride":"Aleksandra","groom":"Paweł","date":"2028-06-17","welcomeText":"Cieszymy się, że będziesz z nami."},
          "schedule":[],"guests":[],"tables":[],"roomElements":[],"faqItems":[],"qrInvites":[],"gallery":[],
          "planning":{"budgetTarget":0,"tasks":[],"vendors":[],"expenses":[],"payments":[],"documents":[],"attachments":[]},
          "theme":{"coupleName":"Aleksandra i Paweł","themeId":"gold","accessMode":"public","publicRsvp":true,"galleryModeration":true,"showWholeRoomToGuests":true}
        }
        """)!.AsObject();
        if (wedding is not null)
        {
            data["wedding"]!["date"] = wedding["wedding_date"]?.DeepClone();
            data["wedding"]!["contactPhone"] = wedding["contact_phone"]?.DeepClone();
            data["theme"]!["coupleName"] = wedding["couple_names"]?.DeepClone();
        }
        return data;
    }
}
