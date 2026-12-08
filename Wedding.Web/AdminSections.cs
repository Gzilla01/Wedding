namespace Wedding.Web;

public sealed record Field(string Key, string Label, string Type = "text", string[]? Options = null);
public sealed record EditorSection(string Key, string Label, bool Single, Field[] Fields);

public static class AdminSections
{
    private static Field F(string key, string label, string type = "text") => new(key, label, type);
    private static Field Select(string key, string label, string options) => new(key, label, "select", options.Split(','));

    public static readonly EditorSection[] All =
    [
        new("wedding", "Wesele i lokalizacje", true, [
            F("bride", "Imię panny młodej"), F("groom", "Imię pana młodego"), F("date", "Data", "date"),
            F("ceremonyTime", "Godzina ceremonii", "time"), F("ceremonyAddress", "Adres ceremonii"), F("venueAddress", "Adres przyjęcia"),
            F("welcomeText", "Powitanie", "textarea"), F("contactPhone", "Telefon", "tel"), F("transportInfo", "Transport", "textarea")]),
        new("schedule", "Harmonogram", false, [
            F("time", "Godzina", "time"), F("title", "Wydarzenie"), F("place", "Miejsce"), F("owner", "Odpowiada"),
            Select("status", "Status", "planned,confirmed,needs-review")]),
        new("guests", "Goście", false, [
            F("firstName", "Imię"), F("lastName", "Nazwisko"), F("companion", "Osoba towarzysząca"), F("group", "Grupa"),
            Select("status", "Status", "invited,confirmed,declined"), F("tableId", "Stół", "tables"), F("seat", "Miejsce", "integer"),
            F("dietaryNotes", "Dieta"), F("child", "Dziecko", "checkbox"), F("accommodation", "Nocleg"),
            F("transport", "Transport", "checkbox"), F("note", "Uwagi", "textarea"), F("token", "Kod gościa")]),
        new("tables", "Stoły", false, [
            F("number", "Numer", "integer"), F("name", "Nazwa"), Select("shape", "Kształt", "round,rect,oval,head"),
            F("capacity", "Liczba miejsc", "integer"), F("x", "Pozycja X (%)", "number"), F("y", "Pozycja Y (%)", "number"), F("theme", "Motyw")]),
        new("roomElements", "Elementy sali", false, [
            F("label", "Nazwa"), Select("type", "Rodzaj", "dance,stage,entry,bar,toilets,buffet,photobooth,terrace,kids,chillout,custom"),
            F("x", "Pozycja X (%)", "number"), F("y", "Pozycja Y (%)", "number"),
            F("w", "Szerokość (%)", "number"), F("h", "Wysokość (%)", "number")]),
        new("faqItems", "FAQ", false, [F("question", "Pytanie"), F("answer", "Odpowiedź", "textarea"), F("active", "Widoczne", "checkbox")]),
        new("qrInvites", "Zaproszenia QR", false, [
            F("label", "Nazwa"), F("target", "Odnośnik"), F("scans", "Skany", "integer"), F("active", "Aktywny", "checkbox")]),
        new("planning.expenses", "Budżet", false, [
            F("label", "Wydatek"), Select("category", "Kategoria", "venue,photo,music,decor,outfit,food,transport,paper,beauty,other"),
            F("vendorId", "Usługodawca", "planning.vendors"), F("paymentId", "Płatność", "planning.payments"), F("documentId", "Dokument", "planning.documents"),
            F("amount", "Kwota", "number"), F("paidAmount", "Zapłacono", "number"), F("dueDate", "Termin", "date"),
            Select("status", "Status", "planned,deposit-paid,paid,overdue"), F("fileName", "Nazwa pliku"), F("imageName", "Nazwa zdjęcia"), F("note", "Uwagi", "textarea")]),
        new("planning.tasks", "Zadania", false, [
            F("title", "Zadanie"), Select("category", "Kategoria", "formalities,vendors,venue,guests,decor,other"),
            F("owner", "Odpowiada"), F("dueDate", "Termin", "date"), Select("status", "Status", "todo,doing,done,blocked"), F("note", "Uwagi", "textarea")]),
        new("planning.vendors", "Usługodawcy", false, [
            F("category", "Kategoria"), F("name", "Nazwa"), F("contactName", "Osoba kontaktowa"), F("phone", "Telefon", "tel"), F("email", "E-mail", "email"),
            Select("status", "Status", "lead,shortlisted,booked,done"), Select("contractStatus", "Umowa", "missing,draft,signed"),
            F("totalCost", "Kwota", "number"), F("depositPaid", "Zaliczka", "number"), F("paymentDueDate", "Termin płatności", "date"), F("notes", "Uwagi", "textarea")]),
        new("planning.payments", "Płatności", false, [
            F("label", "Nazwa"), F("vendorId", "Usługodawca", "planning.vendors"), F("amount", "Kwota", "number"),
            F("dueDate", "Termin", "date"), F("paid", "Opłacono", "checkbox"), F("method", "Metoda")]),
        new("planning.documents", "Dokumenty", false, [
            F("name", "Dokument"), Select("type", "Typ", "contract,invoice,permit,identity,menu,other"), F("vendorId", "Usługodawca", "planning.vendors"),
            Select("status", "Status", "needed,uploaded,signed,archived"), F("dueDate", "Termin", "date"), F("fileName", "Nazwa pliku"), F("note", "Uwagi", "textarea")]),
        new("planning.attachments", "Załączniki", false, [
            F("title", "Nazwa"), F("fileName", "Nazwa pliku"), Select("relatedType", "Powiązanie", "task,vendor,payment,document,general"),
            F("relatedId", "Identyfikator powiązania"), F("uploadedAt", "Data", "date"), F("note", "Uwagi", "textarea")]),
        new("gallery", "Opisy galerii", false, [
            F("title", "Tytuł"), F("author", "Autor"), Select("status", "Status", "pending,approved,rejected"),
            Select("category", "Kategoria", "ceremony,party,portraits,details")]),
        new("theme", "Motyw i dostęp", true, [
            F("coupleName", "Nazwa pary"), Select("themeId", "Motyw", "gold,rustic,white,boho,green"), F("accentColor", "Kolor akcentu", "color"),
            Select("coverStyle", "Okładka", "classic,editorial,minimal"), Select("accessMode", "Dostęp", "public,code"), F("weddingCode", "Kod wesela"),
            F("publicRsvp", "Włącz RSVP", "checkbox"), F("galleryModeration", "Moderuj galerię", "checkbox"),
            F("showWholeRoomToGuests", "Pokaż gościom mapę całej sali", "checkbox")])
    ];
}
