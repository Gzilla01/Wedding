using System.Net.Mail;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Wedding.Web;

public sealed class AdminAccounts(Supabase database, HttpClient http, IConfiguration config)
{
    public async Task<IReadOnlyList<JsonObject>> List()
    {
        const int pageSize = 100;
        var result = new List<JsonObject>();
        for (var page = 1; ; page++)
        {
            var response = await database.Send(HttpMethod.Get, $"auth/v1/admin/users?page={page}&per_page={pageSize}");
            var users = Supabase.Rows(response?["users"]).ToList();
            result.AddRange(users.Where(AccountRoutes.IsAdmin));
            if (users.Count < pageSize)
                return result;
        }
    }

    public async Task<string> Create(string name, string email, string password)
    {
        if (name.Trim().Length is < 2 or > 80 || !MailAddress.TryCreate(email, out var address) || password.Length < 8)
            throw new WeddingException("Podaj imię, poprawny e-mail i hasło startowe o długości co najmniej 8 znaków.");

        await database.Send(HttpMethod.Post, "auth/v1/admin/users", new
        {
            email = address.Address, password, email_confirm = true,
            app_metadata = new { role = "superadmin" },
            user_metadata = new { name = name.Trim(), must_change_password = true }
        });
        return await Invite(address.Address, name, password);
    }

    public async Task<string> Resend(Guid id, string currentId)
    {
        ValidateOther(id, currentId);
        if (string.IsNullOrWhiteSpace(config["RESEND_API_KEY"]))
            throw new WeddingException("Skonfiguruj Resend przed ponowieniem zaproszenia.");
        var user = await AccountRoutes.GetAdmin(database, id);
        var email = Supabase.Text(user["email"]);
        if (!MailAddress.TryCreate(email, out _))
            throw new WeddingException("Konto nie ma poprawnego adresu e-mail.");

        var password = "Ap2028!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
        var metadata = AccountRoutes.Metadata(user);
        metadata["must_change_password"] = true;
        await database.Send(HttpMethod.Put, "auth/v1/admin/users/" + id,
            new { password, email_confirm = true, user_metadata = metadata });
        return await Invite(email, (string?)metadata["name"] ?? email, password);
    }

    public async Task Delete(Guid id, string currentId)
    {
        ValidateOther(id, currentId);
        await AccountRoutes.GetAdmin(database, id);
        await database.Send(HttpMethod.Delete, "auth/v1/admin/users/" + id);
    }

    private static void ValidateOther(Guid id, string currentId)
    {
        if (id.ToString() == currentId)
            throw new WeddingException("Ta akcja jest niedostępna dla konta, na którym jesteś zalogowany.");
    }

    private async Task<string> Invite(string email, string name, string password)
    {
        var key = config["RESEND_API_KEY"];
        if (string.IsNullOrWhiteSpace(key))
            return "Konto zapisano. Wysyłka zaproszeń wymaga konfiguracji Resend.";

        var login = (config["NEXT_PUBLIC_SITE_URL"] ?? "http://localhost:5080").TrimEnd('/') + "/login";
        var body = new Dictionary<string, object?>
        {
            ["from"] = config["EMAIL_FROM"] ?? "Aleksandra i Paweł <onboarding@resend.dev>",
            ["to"] = new[] { email },
            ["subject"] = "Dostęp do panelu wesela Aleksandry i Pawła",
            ["text"] = $"Cześć {name},\n\nLogowanie: {login}\nLogin: {email}\nHasło startowe: {password}\n\nPo zalogowaniu ustaw własne hasło."
        };
        if (!string.IsNullOrWhiteSpace(config["EMAIL_REPLY_TO"]))
            body["reply_to"] = config["EMAIL_REPLY_TO"];

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.resend.com/emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Content = JsonContent.Create(body);
        try
        {
            using var response = await http.SendAsync(request);
            if (response.IsSuccessStatusCode)
                return "Resend przyjął zaproszenie do wysyłki.";
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            return "Hasło zapisano. Nie udało się potwierdzić wysyłki zaproszenia.";
        }
        return "Hasło zapisano. Resend odrzucił zaproszenie.";
    }
}
