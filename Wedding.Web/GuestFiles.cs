using System.Text;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using Microsoft.VisualBasic.FileIO;
using QRCoder;

namespace Wedding.Web;

public static class GuestFiles
{
    private static readonly string[] Columns = ["firstName", "lastName", "companion", "group", "status", "tableId",
        "seat", "dietaryNotes", "child", "accommodation", "transport", "note", "token"];

    public static string NameKey(JsonObject row) => string.Join(' ', (
        row["name"]?.ToString() ?? $"{row["firstName"]} {row["lastName"]}")
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static async Task<IReadOnlyList<JsonObject>> Import(Stream input, string fileName)
    {
        using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer);
        buffer.Position = 0;

        if (fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            using var parser = new TextFieldParser(buffer);
            parser.Delimiters = [",", ";", "\t"];
            return Parse(ReadCsv(parser));
        }
        if (!fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new WeddingException("Obsługiwane formaty to CSV i XLSX.");
        using var workbook = new XLWorkbook(buffer);
        return Parse(workbook.Worksheet(1).RangeUsed()?.RowsUsed().Select(r => r.Cells().Select(c => c.GetString()).ToArray()) ?? []);
    }

    private static IEnumerable<string[]> ReadCsv(TextFieldParser parser)
    {
        while (!parser.EndOfData)
            yield return parser.ReadFields() ?? [];
    }

    private static List<JsonObject> Parse(IEnumerable<string[]> records)
    {
        using var iterator = records.GetEnumerator();
        if (!iterator.MoveNext()) return [];
        var headers = iterator.Current.Select(x => x.Trim().ToLowerInvariant()).ToArray();
        var result = new List<JsonObject>();
        while (iterator.MoveNext())
        {
            if (result.Count >= 2000) throw new WeddingException("Import może obejmować do 2000 gości.");
            var fields = iterator.Current;
            string Get(params string[] labels)
            {
                var index = Array.FindIndex(headers, labels.Contains);
                return index >= 0 && index < fields.Length ? fields[index].Trim() : "";
            }

            var first = Get("firstname", "first name", "imię", "imie");
            var last = Get("lastname", "last name", "nazwisko");
            if (first.Length == 0 && last.Length == 0)
            {
                var full = Get("name", "imię i nazwisko", "imie i nazwisko", "gość", "gosc");
                var names = full.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                if (names.Length == 0) continue;
                first = names[0];
                if (names.Length == 2) last = names[1];
            }

            var guest = new JsonObject
            {
                ["id"] = Guid.NewGuid().ToString("N"), ["firstName"] = first, ["lastName"] = last,
                ["status"] = "invited", ["token"] = Guid.NewGuid().ToString("N")
            };
            foreach (var column in Columns.Where(x => !guest.ContainsKey(x)))
                guest[column] = column switch
                {
                    "child" or "transport" => JsonValue.Create(Get(column.ToLowerInvariant()).ToLowerInvariant() is "true" or "1" or "tak"),
                    "seat" => JsonValue.Create(int.TryParse(Get(column), out var seat) ? seat : 0),
                    _ => JsonValue.Create(Get(column.ToLowerInvariant()))
                };
            if (Get("status") is "confirmed" or "declined" or "invited") guest["status"] = Get("status");
            result.Add(guest);
        }
        return result.Count == 0 ? throw new WeddingException("Nie znaleziono gości w pliku.") : result;
    }

    public static void MapGuestFiles(this WebApplication app)
    {
        var group = app.MapGroup("/admin").RequireAuthorization(AccountRoutes.AdminPolicy);
        group.MapGet("/export/guests.{format}", async (string format, string? q, WeddingStore store, Supabase database) =>
        {
            if (format is not ("csv" or "xlsx")) return Results.NotFound();
            var data = await store.Read(database.Slug);
            var records = Supabase.Rows(data.Data["guests"]).Where(r => string.IsNullOrWhiteSpace(q)
                || r.ToJsonString().Contains(q.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
            if (format == "csv")
            {
                var csv = new StringBuilder().AppendLine(string.Join(',', Columns));
                foreach (var row in records)
                    csv.AppendLine(string.Join(',', Columns.Select(name => EscapeCsv(Supabase.Text(row[name])))));
                return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(),
                    "text/csv; charset=utf-8", "goscie.csv");
            }

            using var workbook = new XLWorkbook();
            var sheet = workbook.AddWorksheet("Goście");
            for (var col = 0; col < Columns.Length; col++)
            {
                sheet.Cell(1, col + 1).Value = Columns[col];
                for (var row = 0; row < records.Length; row++)
                    sheet.Cell(row + 2, col + 1).Value = Supabase.Text(records[row][Columns[col]]);
            }
            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            return Results.File(stream.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "goscie.xlsx");
        });
        group.MapGet("/qr/{id}", async (string id, string? format, WeddingStore store, Supabase database, IConfiguration config, HttpContext context) =>
        {
            var data = await store.Read(database.Slug);
            var row = Supabase.Rows(data.Data["qrInvites"]).FirstOrDefault(r => Supabase.Text(r["id"]) == id);
            if (row?["active"]?.GetValue<bool>() != true) return Results.NotFound();
            var target = Supabase.Text(row["target"]);
            var origin = config["NEXT_PUBLIC_SITE_URL"] ?? $"{context.Request.Scheme}://{context.Request.Host}";
            if (!Uri.TryCreate(new Uri(origin), target, out var url) || url.Scheme is not ("http" or "https"))
                return Results.BadRequest("Nieprawidłowy odnośnik.");
            using var code = QRCodeGenerator.GenerateQrCode(url.AbsoluteUri, QRCodeGenerator.ECCLevel.M);
            if (format == "svg")
            {
                using var svg = new SvgQRCode(code);
                return Results.File(Encoding.UTF8.GetBytes(svg.GetGraphic(12)), "image/svg+xml", "zaproszenie-qr.svg");
            }
            using var png = new PngByteQRCode(code);
            return Results.File(png.GetGraphic(12), "image/png", "zaproszenie-qr.png");
        });
    }

    private static string EscapeCsv(string value)
    {
        if (value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@')
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
