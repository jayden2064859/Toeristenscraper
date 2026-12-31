# Toeristenscraper
Verzamelt dagelijks accommodatiegegevens van Booking.com en Airbnb en berekent daaruit marktinzichten, zoals bezettingsgraad, seizoenspatronen en vooruitboekingen. De inzichten zijn te raadplegen in een web app met een kaart.

## Opbouw
| Project | Inhoud |
|---|---|
| Toeristenscraper.Scraper | Worker service die elke dag de gegevens ophaalt en opslaat |
| Toeristenscraper.Data | Entiteiten, DbContext en migraties |
| Toeristenscraper.Analytics | Berekening van de inzichten uit de opgeslagen data |
| Toeristenscraper.Web | Web app (Razor Pages, Leaflet) die de inzichten toont |
| Toeristenscraper.Tests | Unit- en integratietests (xUnit) |

De database is PostgreSQL 17 met TimescaleDB en PostGIS, in een Docker-container.

### Mappen in Toeristenscraper.Scraper
| Map | Verantwoordelijkheid |
|---|---|
| Hosting | Worker: wanneer een run start |
| Orchestration | ScrapeOrchestrator (verloop van een run), ScrapeErrorClassifier (welke fout wat doet), CooldownTracker |
| Discovery | TileAlgorithm: gebieden doorzoeken met tegelsplitsing |
| SourceAbstraction | IAccommodationSource en de implementatie per platform, met de querytemplates in Queries |
| Transport | Polly-pipeline, vertraging tussen requests, vernieuwen van het aws-waf-token en de persisted query hash |
| Parsing | Uitlezen van de responses per platform |
| Storage | Opslaan per batch (WriteToDb), gebiedsindeling met PostGIS (RegionDbService), vergelijken met de vorige versie (ListingMapper) |
| Reporting | Samenvatting en status van de run, controle op lege velden |
| Configuration, Models, Exceptions | Optionklassen, dataobjecten en eigen exceptions |

## Lokaal starten
Vereist: .NET 10 SDK, de tool dotnet-ef (`dotnet tool install --global dotnet-ef`), Docker Desktop en Windows PowerShell.

Vervang `<wachtwoord>` in alle onderstaande commands door het wachtwoord uit `.env`.

1. Maak in de root een bestand `.env` aan met `POSTGRES_PASSWORD=<wachtwoord>` en start de database (poort 5433):
   ```
   docker compose up -d
   ```
2. Zet de connection string in de user secrets van de scraper én van de web app:
   ```
   dotnet user-secrets set "ConnectionStrings:ToeristenDb" "Host=localhost;Port=5433;Database=toeristenscraper;Username=postgres;Password=<wachtwoord>" --project Toeristenscraper.Scraper
   dotnet user-secrets set "ConnectionStrings:ToeristenDb" "Host=localhost;Port=5433;Database=toeristenscraper;Username=postgres;Password=<wachtwoord>" --project Toeristenscraper.Web
   ```
3. Build de solution en installeer Chromium voor Playwright. Dat is nodig voor het aws-waf-token van Booking.com en de hash van Airbnb. De build moet vóór de migraties, omdat `dotnet ef` de gebouwde projecten gebruikt:
   ```
   dotnet build
   powershell -ExecutionPolicy Bypass -File Toeristenscraper.Scraper/bin/Debug/net10.0/playwright.ps1 install chromium
   ```
4. Pas de migraties toe. Die maken ook de extensies PostGIS en TimescaleDB aan:
   ```
   dotnet ef database update --project Toeristenscraper.Data --startup-project Toeristenscraper.Scraper
   ```
   De melding `HostAbortedException` hoort bij `dotnet ef`. De migraties zijn gelukt als de laatste regel `Done.` is.
5. Importeer de woonplaatsgrenzen (BAG, PDOK) in de tabel `ref_locality_boundary`. Deze tabel komt niet uit de migraties:
   ```
   docker run --rm ghcr.io/osgeo/gdal:ubuntu-small-latest ogr2ogr -f PostgreSQL "PG:host=host.docker.internal port=5433 dbname=toeristenscraper user=postgres password=<wachtwoord>" "OAPIF:https://api.pdok.nl/kadaster/bag/ogc/v2" -dialect OGRSQL -sql "SELECT woonplaats AS city, bronhouder_naam AS municipality, provincie_naam AS province FROM woonplaats WHERE status = 'Woonplaats aangewezen'" -nln ref_locality_boundary -t_srs EPSG:4326 -nlt MULTIPOLYGON -lco GEOMETRY_NAME=geom -overwrite
   ```
   De import duurt een paar minuten en toont niets als hij gelukt is. De tabel bevat daarna ongeveer 2500 woonplaatsen. Voer de import bij voorkeur jaarlijks opnieuw uit, omdat gemeentelijke herindelingen meestal op 1 januari ingaan.
6. Start de scraper. In Development start direct een run, in een klein testgebied (`appsettings.Development.json`). De run duurt minder dan een minuut, daarna stop je de scraper met Ctrl+C:
   ```
   dotnet run --project Toeristenscraper.Scraper
   ```
7. Start de web app en open http://localhost:5140:
   ```
   dotnet run --project Toeristenscraper.Web
   ```

## Tests
```
dotnet test                                      # alle tests
dotnet test --filter "Category!=Integratie"      # alleen de unittests
dotnet test --filter "Testcase=UT-03"            # één testcase uit het testplan
```
De integratietest (IT-08) gebruikt de lokale database uit stap 1 en de user secrets van de scraper. Elke test heeft de trait `Testcase` met het ID uit het testplan.

## Configuratie
| Sectie in appsettings.json | Inhoud |
|---|---|
| Scraper:Areas | Te doorzoeken gebieden als bounding box. In productie de 30 gemeenten met de hoogste opbrengst aan toeristenbelasting in 2025 (CBS, 2026) |
| Scraper:SearchParameters | Zoekopdracht voor de prijzen: aankomst (scrapedatum + CheckInOffsetDays), aantal nachten en volwassenen |
| Scraper:Booking, Scraper:Airbnb | BaseUrl, MaxDepth, RequestDelayMs, en bij Airbnb de ApiKey en de StaysPdpSectionsHash |
| Scraper:Resilience | Retries, circuit breaker, time-out en cooldowns |
| Schedule | Tijdstip van de dagelijkse run en RunOnStartup |

De connection string staat nooit in appsettings.json: lokaal in de user secrets, in productie in Azure Key Vault. De API-key en de hash van Airbnb zijn geen geheimen, want Airbnb stuurt ze naar elke browser.

## Productie (Azure VM)
| Onderdeel | Waar |
|---|---|
| Broncode | `/mnt2/toeristenscraper/src` |
| Scraper | `/mnt2/toeristenscraper/app`, systemd-service `toeristenscraper` |
| Web app | `/mnt2/toeristenscraper/web`, systemd-service `toeristenscraper-web` |
| Database | Docker-container `toeristenscraper-db`, wachtwoord in `.env` op de VM |
| Secrets | Azure Key Vault, opgehaald met de managed identity van de VM |
| Logs | Azure Blob Storage, container `toeristenscraper`, één bestand per dag (`jjjj/mm/dd/log.json`) |
| Schema | Een Logic App start de VM om 02:30 en zet hem om 15:30 uit. De run start om 03:00 en duurt ongeveer 5 uur |

### Deployen
Deploy vanaf de master-branch, niet tijdens een run (dus niet tussen 03:00 en het einde van de run):
```
cd /mnt2/toeristenscraper/src
git pull
sudo systemctl stop toeristenscraper
dotnet publish Toeristenscraper.Scraper -c Release -o /mnt2/toeristenscraper/app
sudo systemctl start toeristenscraper
dotnet publish Toeristenscraper.Web -c Release -o /mnt2/toeristenscraper/web
sudo systemctl restart toeristenscraper-web
```
Publiceer altijd met `-o` naar deze mappen, anders blijven de services de oude versie draaien.

Controleren:
```
systemctl status toeristenscraper toeristenscraper-web --no-pager
grep -a -o "1\.0\.0+[0-9a-f]*" /mnt2/toeristenscraper/app/Toeristenscraper.Scraper.dll | head -1
grep -a -o "1\.0\.0+[0-9a-f]*" /mnt2/toeristenscraper/web/Toeristenscraper.Web.dll | head -1
ls /mnt2/toeristenscraper/app/SourceAbstraction/*/Queries
```
De versie bevat de commit-hash. De scraper logt dezelfde versie aan het begin van elke run.

### Logs bekijken
De blijvende logs staan in Blob Storage. Download het bestand van een dag via de Azure-portal en toon de start en het resultaat van de run in PowerShell:
```
Get-Content log.json | ForEach-Object { ($_ | ConvertFrom-Json).'@m' } | Select-String "Scrape-run"
```
`journalctl -u toeristenscraper` toont alleen de logs sinds de laatste keer dat de VM is opgestart.

## Aandachtspunten
- **Persisted query van Airbnb.** Verloopt de hash, dan vernieuwt de scraper hem met Playwright. Past de nieuwe versie van de query niet bij de template, dan stopt Airbnb met een Error waarin de nieuwe hash staat. De template moet dan handmatig worden bijgewerkt (zie de technische documentatie).
- **Eén scrape per listing per dag.** Een tweede run op dezelfde dag slaat listings over die al zijn opgeslagen.
- **Gebieden.** De scraper doorzoekt alleen de gebieden die in `Scraper:Areas` staan. In productie zijn dat de 30 gemeenten met de hoogste opbrengst aan toeristenbelasting. Elk ander gebied werkt ook: voeg de bounding box toe aan de configuratie.

## Meer informatie
| Document | Inhoud |
|---|---|
| Ontwerpdocument v5 | Requirements (FO), architectuur, datamodel en ontwerpkeuzes (TO) |
| Technische documentatie | Werking van een run, foutafhandeling, beperkingen en beheer |
| Testplan en testrapport | Teststrategie, testcases en resultaten |
