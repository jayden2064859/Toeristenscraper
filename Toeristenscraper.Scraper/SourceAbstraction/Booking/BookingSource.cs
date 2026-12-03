using Microsoft.Extensions.Options;
using System.Text.Json;
using Toeristenscraper.Scraper.Configuration;
using Toeristenscraper.Scraper.Models;
using Toeristenscraper.Scraper.Parsing.Booking;
using Toeristenscraper.Scraper.Reporting;
using Toeristenscraper.Scraper.SourceAbstraction.Booking.HttpServices;

namespace Toeristenscraper.Scraper.SourceAbstraction.Booking
{
    // implementeert IAccommodationSource: eerst pagina 1, bij >1000 resultaten "limiet bereikt" zodat de tegel gesplitst wordt.
    // op maximale diepte, of bij minder dan 1000 resultaten, worden de overige pagina's opgehaald via offset (maximaal 1000 resultaten)
    public class BookingSource(FullSearch fullSearch, AvailabilityCalendar availabilityCalendar,
                                HTML html, IOptions<ScraperOptions> options, ILogger<BookingSource> logger) : IAccommodationSource
    {
        public string PlatformName { get; } = "Booking.com";
        public int PlatformId { get; } = 1;
        public int MaxDepth => options.Value.Booking.MaxDepth;

        // alle booking.com-gerelateerde fields bijhouden om later te controleren of alle fields nog correct gevuld worden tijdens het scrapen van data
        public IReadOnlyList<MonitoredField> MonitoredFields { get; } = new[]
        {
            MonitoredField.Title,
            MonitoredField.AccommodationType,
            MonitoredField.Coordinates,
            MonitoredField.Availability,
            MonitoredField.Rooms,
            MonitoredField.TotalPrice,
            MonitoredField.Amenities,
            MonitoredField.ReviewCount,
            MonitoredField.KvkNumber,
            MonitoredField.RegistrationNumber,
            MonitoredField.StarClassification,
        };


        public async Task<TileSearchResult> SearchTileAsync(Tile tile, CancellationToken ct)
        {
            // methode uit FullSearch.cs wordt gebruikt om een request naar de API-operatie FullSearch te sturen,
            // en daar de payload van op te halen 
            using var firstDoc = await fullSearch.GetPageAsync(tile, 0, ct);

            // Parse methode uit FullSearchparser.cs wordt gebruikt om een FullSearchPage-object terug te geven,
            // dat een lijst van DiscoveredAccommodation-objecten bevat (alle parsed data voor elke listing uit de FullSearch response)
            var firstPage = FullSearchParser.Parse(firstDoc);

            // LimitReached wordt op true gezet wanneer een response de limiet van accommodatie-listings heeft bereikt
            // wanneer true, wordt het zoekgebied opgesplitst en apart doorzocht (zolang de maximale depth nog niet bereikt is)
            bool limitReached = firstPage.NbResultsTotal > FullSearch.MaxResults;

            if (limitReached && tile.Depth < MaxDepth)
            {
                return new TileSearchResult(new List<DiscoveredAccommodation>(), LimitReached: true);
            }

            var allAccommodations = new List<DiscoveredAccommodation>();
            allAccommodations.AddRange(firstPage.Accommodations);

            // volgende pagina's ophalen: offset 100, 200, etc tot alle resultaten binnen zijn
            int offset = FullSearch.PageSize;
            int maxOffset = FullSearch.MaxResults - FullSearch.PageSize; // Booking.com geeft een maximum van 1000 resultaten terug, dus offset mag niet hoger dan 900 zijn (100 per offset)
           
            while (offset < firstPage.NbResultsTotal && offset <= maxOffset)
            {
                using JsonDocument doc = await fullSearch.GetPageAsync(tile, offset, ct);
                FullSearchPage page = FullSearchParser.Parse(doc);
                allAccommodations.AddRange(page.Accommodations);

                // elke subsequente request verhogen met offset +100 totdat het totaal aantal resultaten volledig opgehaald is
                offset = offset + FullSearch.PageSize;
            }

            // tijdens een testrun gaf een tegel nbResults = 0 op met 100 listings retreived. om dit te voorkomen wordt de onderstaande check toegevoegd
            if (firstPage.NbResultsTotal == 0 && firstPage.Accommodations.Count > 0)
            {
                throw new InvalidOperationException(
                    $"FullSearch: Inconsistent response for tile {tile.Name}: nbResultsTotal = 0 while results contain {firstPage.Accommodations.Count} listings");
            }


            logger.LogDebug("Booking.com: tile {TileName}: nbResultsTotal = {Total}, retrieved = {Count}",
            tile.Name, firstPage.NbResultsTotal, allAccommodations.Count);
            return new TileSearchResult(allAccommodations, LimitReached: limitReached);
        }

        public async Task<IReadOnlyList<Availability>> GetAvailabilityAsync(DiscoveredAccommodation listing, CancellationToken ct)
        {
            string pageName = listing.DetailParameters["pageName"];
            string countryCode = listing.DetailParameters["countryCode"];

            // lijst die alle dagen van alle requests samen bijhoudt
            List<Availability> allDays = new List<Availability>();

            // startdatums van alle kalenderrequests verzamelen om ze gelijktijdig uit te voeren. vanaf de scrapedatum tot een jaar vooruit, per 61 dagen (6 requests)
            DateOnly startDate = DateOnly.FromDateTime(DateTime.Today);
            DateOnly endDate = startDate.AddDays(365);
            List<DateOnly> requestStartDates = new List<DateOnly>();

            while (startDate <= endDate)
            {
                requestStartDates.Add(startDate);

                // startdatum voor de volgende request instellen (61 dagen later als startdatum)
                startDate = startDate.AddDays(AvailabilityCalendar.maxAmountOfDays);
            }

            // alle kalenderrequests starten zonder await en toevoegen aan een task list, zodat ze gelijktijdig worden uitgevoerd
            var availabilityTasks = new List<Task<IReadOnlyList<Availability>>>();
            foreach (DateOnly requestStartDate in requestStartDates)
            {
                var result = GetCalendarPageAsync(countryCode, pageName, requestStartDate, ct);
                availabilityTasks.Add(result);
            }

            // wachten tot alle requests klaar zijn. de resultaten komen terug in dezelfde volgorde als de startdatums, dus de dagen blijven op volgorde
            IReadOnlyList<Availability>[] availabilityPages = await Task.WhenAll(availabilityTasks);

            // de dagen van alle pagina's samenvoegen tot 1 lijst
            foreach (IReadOnlyList<Availability> availabilityPage in availabilityPages)
            {
                allDays.AddRange(availabilityPage);
            }
            return allDays;
        }

        // haalt 1 kalenderpagina op (61 dagen vanaf startDate). wordt per startdatum aangeroepen, zodat alle kalenderrequests van een listing gelijktijdig uitgevoerd kunnen worden
        private async Task<IReadOnlyList<Availability>> GetCalendarPageAsync(string countryCode, string pageName, DateOnly startDate, CancellationToken ct)
        {
            using JsonDocument payload = await availabilityCalendar.GetPageAsync(countryCode, pageName, startDate, ct);

            var page = AvailabilityCalendarParser.Parse(payload);
            return page.Calendars;
        }


        public async Task<AccommodationDetails> GetDetailsAsync(DiscoveredAccommodation listing, IReadOnlyList<Availability> availability, CancellationToken ct)
        {
            // search parameter opties uit appsettings worden gebruikt, gelijk aan Airbnb zodat prijzen vergelijkbaar zijn
            SearchParameterOptions search = options.Value.SearchParameters;
            DateOnly checkIn = DateOnly.FromDateTime(DateTime.Today).AddDays(search.CheckInOffsetDays);

            // aantal nachten: standaard het geconfigureerde aantal, of de minimale verblijfsduur op de incheckdatum als die langer is
            int nights = search.Nights;
            foreach (Availability day in availability)
            {
                if (day.AvailabilityDate == checkIn && day.MinLengthOfStay != null && day.MinLengthOfStay.Value > nights)
                {
                    nights = day.MinLengthOfStay.Value;
                }
            }
            DateOnly checkOut = checkIn.AddDays(nights);

            string pageName = listing.DetailParameters["pageName"];

            string htmlPage = await html.GetPageAsync(pageName, checkIn, checkOut, ct);
            return HTMLParser.Parse(htmlPage, pageName, checkIn, checkOut, search.Adults, search.Children, search.Pets);
        }
    }
}

