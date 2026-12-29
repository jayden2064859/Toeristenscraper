using System.Net;
using Toeristenscraper.Scraper.Models;
using Toeristenscraper.Scraper.Reporting;
using Toeristenscraper.Scraper.SourceAbstraction;

namespace Toeristenscraper.Tests.Fakes
{
    // nepbron voor de integratietest: vindt in één tegel een vast aantal listings in Maastricht,
    // waarvan de eerste listings lukken en elke listing vanaf FailFromListing mislukt met een 500
    public class FakeListingSource : IAccommodationSource
    {
        private readonly List<DiscoveredAccommodation> listings = new List<DiscoveredAccommodation>();

        public string PlatformName { get; }
        public int PlatformId { get; }
        public int MaxDepth { get; } = 1;
        public IReadOnlyList<MonitoredField> MonitoredFields { get; } = new List<MonitoredField>();
        public int FailFromListing { get; set; } = int.MaxValue; // vanaf deze listing (1 is de eerste) mislukt elke listing
        public List<string> RequestedSourceIds { get; } = new List<string>(); // listings waarvan de gegevens zijn opgevraagd, in volgorde

        // maakt het opgegeven aantal listings met een bron-id dat per testrun uniek is
        public FakeListingSource(string platformName, int platformId, string sourceIdPrefix, int listingCount)
        {
            PlatformName = platformName;
            PlatformId = platformId;
            for (int i = 1; i <= listingCount; i++)
            {
                listings.Add(new DiscoveredAccommodation
                {
                    SourceId = sourceIdPrefix + i,
                    Title = "Testlisting " + i,
                    Latitude = 50.851,
                    Longitude = 5.691,
                    CountryCode = "nl",
                    URL = "https://test.local/" + sourceIdPrefix + i
                });
            }
        }

        // geeft alle listings in één keer terug, zonder dat de limiet bereikt wordt
        public Task<TileSearchResult> SearchTileAsync(Tile tile, CancellationToken cancellationToken)
        {
            return Task.FromResult(new TileSearchResult(listings, false));
        }

        // geeft drie beschikbare dagen vanaf vandaag terug, of een 500 vanaf FailFromListing
        public Task<IReadOnlyList<Availability>> GetAvailabilityAsync(DiscoveredAccommodation listing, CancellationToken ct)
        {
            RequestedSourceIds.Add(listing.SourceId);
            if (RequestedSourceIds.Count >= FailFromListing)
            {
                throw new HttpRequestException("server error", null, HttpStatusCode.InternalServerError);
            }

            DateOnly today = DateOnly.FromDateTime(DateTime.Today);
            List<Availability> days = new List<Availability>();
            for (int i = 0; i < 3; i++)
            {
                days.Add(new Availability { AvailabilityDate = today.AddDays(i), IsAvailable = true });
            }
            IReadOnlyList<Availability> result = days;
            return Task.FromResult(result);
        }

        // geeft details met één kamer zonder prijs terug
        public Task<AccommodationDetails> GetDetailsAsync(DiscoveredAccommodation listing, IReadOnlyList<Availability> availability, CancellationToken ct)
        {
            AccommodationDetails details = new AccommodationDetails { Rooms = new List<RoomDetails> { new RoomDetails() } };
            return Task.FromResult(details);
        }
    }
}