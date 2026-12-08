# Nasze Wesele

Aplikacja weselna w ASP.NET Core i Blazor Server na .NET 10. Projekt uruchomieniowy znajduje się w katalogu `Wedding.Web`. Lokalna wersja demonstracyjna zapisuje zmiany w pamięci na czas działania procesu. Wersja z Supabase używa istniejącego schematu, plików Storage i kont Auth.

## Lokalnie

Zainstaluj .NET 10 SDK. Na tym komputerze można też użyć `$env:LOCALAPPDATA\WeddingDotnet\dotnet.exe`.

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Wedding__Demo = 'true'
$env:INTERNAL_TOOLS_PASSWORD = [guid]::NewGuid().ToString('N')
dotnet run --project Wedding.Web --no-launch-profile --urls http://localhost:5080
```

[Strona gości](http://localhost:5080) · [Panel](http://localhost:5080/admin) · [Kontrola działania](http://localhost:5080/api/ping)
W trybie demonstracyjnym użyj loginu `admin` i lokalnego hasła ustawionego przed startem.

## Środowisko testowe i Railway

Wyłącz `Wedding__Demo` i ustaw zmienne środowiskowe lub użyj `dotnet user-secrets --project Wedding.Web` do konfiguracji lokalnej.

| Zmienna | Zastosowanie |
| --- | --- |
| `NEXT_PUBLIC_SUPABASE_URL`, `NEXT_PUBLIC_SUPABASE_ANON_KEY` | Adres projektu i klucz do logowania Supabase Auth |
| `SUPABASE_SERVICE_ROLE_KEY` | Operacje serwerowe na danych, kontach i Storage |
| `NEXT_PUBLIC_WEDDING_SLUG`, `SUPABASE_STORAGE_BUCKET` | Domyślnie `aleksandra-pawel-2028` i `wedding-media` |
| `NEXT_PUBLIC_SITE_URL` | Publiczny adres używany w zaproszeniach i kodach QR |
| `RESEND_API_KEY`, `EMAIL_FROM`, `EMAIL_REPLY_TO` | Wysyłka zaproszeń |
| `INTERNAL_TOOLS_PASSWORD` | Opcjonalne logowanie awaryjne jako `admin` |
| `UPLOAD_MAX_FILES`, `UPLOAD_MAX_FILE_SIZE_MB` | Limity wysyłki, domyślnie 30 plików po 25 MB |
| `PORT` | Port HTTP przekazany przez Railway, domyślny port kontenera to 8080 |

Na Railway uruchom wersję .NET na osobnej usłudze pod adresem testowym za pomocą `Dockerfile` w katalogu głównym. Ustaw kontrolę stanu na `/api/ping`. Blazor Server korzysta z WebSocketów i sesji przypisanej do procesu. Rozpocznij od jednej repliki.

Przetestuj logowanie istniejącym kontem, zapis budżetu i gości, RSVP, księgę gości, muzykę, przesyłanie i zatwierdzanie zdjęć oraz zaproszenie Resend w osobnym projekcie testowym. Przypisz domenę dopiero po weryfikacji. Przy przełączeniu użyj istniejącej produkcyjnej bazy i Storage. Migracje i seed w katalogu `supabase` służą do przygotowania osobnego środowiska. W razie wycofania skieruj domenę z powrotem do poprzedniego wdrożenia. Po przełączeniu może być wymagane ponowne logowanie.

Kod wcześniejszej wersji Next.js jest na gałęzi `main` w commicie `fac691a`. Historyczne instrukcje i materiały w `docs` mogą opisywać to wdrożenie.
