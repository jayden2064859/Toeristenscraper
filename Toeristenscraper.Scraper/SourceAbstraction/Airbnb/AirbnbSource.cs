using Microsoft.Extensions.Options;
using System.Text.Json;
using Toeristenscraper.Scraper.Parsing.Airbnb;
using Toeristenscraper.Scraper.Reporting;
using Toeristenscraper.Scraper.Models;
using Toeristenscraper.Scraper.Exceptions;
using Toeristenscraper.Scraper.SourceAbstraction.Airbnb.HttpServices;
using Toeristenscraper.Scraper.Configuration;


namespace Toeristenscraper.Scraper.SourceAbstraction.Airbnb
{
    public class AirbnbSource(StaysSearch staysSearch, PdpAvailabilityCalendar pdpAvailabilityCalendar, StaysPdpSections staysPdpSections, 
                                IOptions<ScraperOptions> options) : IAccommodationSource
    {
        public string PlatformName { get; } = "Airbnb";
        public int PlatformId { get; } = 2;
        public int MaxDepth => options.Value.Airbnb.MaxDepth;

        // alle airbnb-gerelateerde fields bijhouden om later te controleren of alle fields nog correct gevuld worden tijdens het scrapen van data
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
            MonitoredField.Superhost,
        };

        public async Task<TileSearchResult> SearchTileAsync(Tile tile, CancellationToken ct)
        {
            using JsonDocument firstDoc = await staysSearch.GetPageAsync(tile, null, ct); // eerste pagina heeft cursor 'null' 

            var firstPage = StaysSearchParser.Parse(firstDoc);

            bool limitReached = firstPage.PageCursors.Count >= StaysSearch.MaxPageCursors;

            // limiet bereikt = tegel opsplitsen (zolang maxdepth niet bereikt is)
            if (limitReached && tile.Depth < MaxDepth)
            {
                return new TileSearchResult(new List<DiscoveredAccommodation>(), LimitReached: true);
            }
            var allAccommodations = new List<DiscoveredAccommodation>();
            allAccommodations.AddRange(firstPage.Accommodations);

            // overige pagina's ophalen via de paginacursors uit de eerste response (cursor 0 is de eerste pagina, die is al opgehaald).
            // Airbnb geeft maximaal 15 cursors terug, dus op maximale diepte worden maximaal 15 pagina's van 18 listings (270) opgehaald
            for (int i = 1; i < firstPage.PageCursors.Count; i++)
            {
                using JsonDocument doc = await staysSearch.GetPageAsync(tile, firstPage.PageCursors[i], ct);
                StaysSearchPage page = StaysSearchParser.Parse(doc);
                allAccommodations.AddRange(page.Accommodations);
            }
            return new TileSearchResult(allAccommodations, LimitReached: limitReached);

        }
        public async Task<IReadOnlyList<Availability>> GetAvailabilityAsync(DiscoveredAccommodation listing, CancellationToken ct)
        {
            // 12 kalendermaanden vanaf de huidige maand, in één request
            DateOnly today = DateOnly.FromDateTime(DateTime.Today);
            using JsonDocument doc = await pdpAvailabilityCalendar.GetPageAsync(listing.SourceId, today.Month, today.Year, ct);

            return PdpAvailabilityCalendarParser.Parse(doc, today).Calendars;
        }

        public async Task<AccommodationDetails> GetDetailsAsync(DiscoveredAccommodation listing, IReadOnlyList<Availability> availability, CancellationToken ct)
        {
            // search parameter opties uit appsettings worden gebruikt
            SearchParameterOptions search = options.Value.SearchParameters;
            DateOnly checkIn = DateOnly.FromDateTime(DateTime.Today).AddDays(search.CheckInOffsetDays);
            
            // aantal nachten: standaard ophet geconfigureerde aantal in appsettings
            int nights = search.Nights;
            foreach (Availability day in availability)
            {
                // als de minimale verblijfsduur op de incheckdatum groter is dan het geconfigureerde aantal nachten, wordt de minimale verblijfsduur gebruikt (anders wordt er geen prijs terugegeven)
                if (day.AvailabilityDate == checkIn && day.MinLengthOfStay != null && day.MinLengthOfStay.Value > nights)
                {
                    nights = day.MinLengthOfStay.Value;
                }
            }
            DateOnly checkOut = checkIn.AddDays(nights);

            AccommodationDetails details;
            try
            {
                using JsonDocument doc = await staysPdpSections.GetPageAsync(listing.SourceId, checkIn, checkOut, ct);
                details = StaysPdpSectionsParser.Parse(doc, checkIn, checkOut, search.Adults, search.Children, search.Pets);
            }
            catch (GraphQLErrorException)
            {
                // airbnb geeft af en toe een tijdelijke fout in het errors-veld ('please try again later'). één keer opnieuw proberen
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
                using JsonDocument retryDoc = await staysPdpSections.GetPageAsync(listing.SourceId, checkIn, checkOut, ct);
                details = StaysPdpSectionsParser.Parse(retryDoc, checkIn, checkOut, search.Adults, search.Children, search.Pets);
            }
            return details;
        }
    }
}
