using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using ClosedXML.Excel;

namespace Wedding.Web;

public sealed record BudgetImportRow(
    string Label, string Category, decimal? Planned, decimal? Actual, decimal? Deposit,
    string DueDate, string SourceStatus, string SourceNotes)
{
    public decimal Amount => Actual ?? Planned ?? 0;
}

public static class BudgetImport
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    public static async Task<IReadOnlyList<BudgetImportRow>> Read(Stream input)
    {
        using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer);
        buffer.Position = 0;
        using var workbook = new XLWorkbook(buffer);
        var sheet = workbook.Worksheets.FirstOrDefault(entry => Key(entry.Name) == "rejestr kosztow")
            ?? throw new WeddingException("Wybierz Excel z kartą „Rejestr kosztów”.");
        var heading = sheet.FirstRowUsed() ?? throw new WeddingException("Karta „Rejestr kosztów” jest pusta.");
        var columns = heading.CellsUsed()
            .GroupBy(cell => Key(cell.GetString()))
            .ToDictionary(group => group.Key, group => group.First().Address.ColumnNumber);
        string labelColumn = Key("Pozycja / usługa");
        string plannedColumn = Key("Koszt planowany");
        string actualColumn = Key("Koszt rzeczywisty");
        string depositColumn = Key("Zaliczka zapłacona");

        if (new[] { labelColumn, plannedColumn, actualColumn, depositColumn }.Any(name => !columns.ContainsKey(name)))
            throw new WeddingException("W rejestrze brakuje nagłówków pozycji, kosztów lub zaliczki.");

        var results = new List<BudgetImportRow>();
        var labels = new HashSet<string>();
        foreach (var row in sheet.RowsUsed().Where(row => row.RowNumber() > heading.RowNumber()))
        {
            IXLCell? Cell(string title) => columns.TryGetValue(Key(title), out var column) ? row.Cell(column) : null;
            string Text(string title) => Cell(title)?.GetString().Trim() ?? "";
            var label = Text(labelColumn);
            var ordinal = Cell("Lp.");
            if (label.Length == 0 || (ordinal is not null && !ordinal.TryGetValue<int>(out _)))
                continue;
            if (!labels.Add(Key(label)))
                throw new WeddingException($"Pozycja „{label}” występuje w arkuszu kilka razy. Rozróżnij jej nazwy przed importem.");
            if (results.Count >= 1000)
                throw new WeddingException("Jednorazowy import może zawierać do 1000 pozycji.");

            decimal? Cost(string title)
            {
                var cell = Cell(title);
                if (cell is null || cell.IsEmpty()) return null;
                if (cell.TryGetValue<decimal>(out var value) && value >= 0)
                    return decimal.Round(value, 2, MidpointRounding.AwayFromZero);
                if (decimal.TryParse(cell.GetString(), NumberStyles.Number, Polish, out value) && value >= 0)
                    return decimal.Round(value, 2, MidpointRounding.AwayFromZero);
                throw new WeddingException($"Wiersz {row.RowNumber()}, „{title}”: wpisz poprawną kwotę.");
            }

            var due = Cell("Termin płatności");
            var date = due?.TryGetValue<DateTime>(out var parsed) == true
                ? parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
            var notes = new List<string>();
            foreach (var title in new[] { "Kategoria", "Podwykonawca / firma", "Opis / uwagi", "Liczba gości", "Ilość", "J.m.", "Cena jedn.", "Priorytet", "Link / kontakt" })
                if (Text(title) is { Length: > 0 } value) notes.Add($"{title}: {value}");
            if (date.Length == 0 && Text("Termin płatności") is { Length: > 0 } dueText)
                notes.Add($"Termin płatności: {dueText}");
            results.Add(new(label, Category(Text("Kategoria")), Cost(plannedColumn), Cost(actualColumn),
                Cost(depositColumn), date, Text("Status"), string.Join("\n", notes)));
        }
        return results.Count == 0 ? throw new WeddingException("W rejestrze nie ma pozycji do importu.") : results;
    }

    public static string Key(string value)
    {
        var normalized = value.Trim().ToLowerInvariant().Replace('ł', 'l').Normalize(NormalizationForm.FormD);
        return string.Join(' ', new string(normalized.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) !=
            UnicodeCategory.NonSpacingMark).ToArray()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public static void Apply(JsonObject expense, BudgetImportRow row, bool existing)
    {
        if (!existing)
        {
            expense["id"] = Guid.NewGuid().ToString("N");
            expense["label"] = row.Label;
            expense["category"] = row.Category;
        }

        if (row.Actual is not null || row.Planned is not null || !existing)
            expense["amount"] = row.Amount;

        var previousPaid = decimal.TryParse(Supabase.Text(expense["paidAmount"]), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var paid) ? paid : 0;
        var recordedPaid = Math.Max(previousPaid, row.Deposit ?? 0);
        expense["paidAmount"] = recordedPaid;
        if (row.DueDate.Length > 0 || !existing) expense["dueDate"] = row.DueDate;

        var amount = decimal.TryParse(Supabase.Text(expense["amount"]), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var total) ? total : 0;
        var previousStatus = Supabase.Text(expense["status"]);
        expense["status"] = recordedPaid > 0 && amount > 0 && recordedPaid >= amount ? "paid"
            : previousStatus == "overdue" ? previousStatus
            : recordedPaid > 0 ? "deposit-paid"
            : previousStatus == "paid" ? previousStatus : "planned";

        expense["costRegister"] = new JsonObject
        {
            ["planned"] = row.Planned,
            ["actual"] = row.Actual,
            ["deposit"] = row.Deposit,
            ["status"] = row.SourceStatus,
            ["notes"] = row.SourceNotes
        };
    }

    private static string Category(string source) => Key(source) switch
    {
        "sala" or "noclegi" => "venue",
        "muzyka" => "music",
        "foto / wideo" => "photo",
        "dekoracje" => "decor",
        "alkohol / napoje" or "slodkie" => "food",
        "transport" or "auto" => "transport",
        "ubrania" => "outfit",
        "papeteria" => "paper",
        _ => "other"
    };
}
