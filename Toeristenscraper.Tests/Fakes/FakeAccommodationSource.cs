using System.Net;
using Toeristenscraper.Scraper.Models;
using Toeristenscraper.Scraper.Reporting;
using Toeristenscraper.Scraper.SourceAbstraction;

namespace Toeristenscraper.Tests.Fakes
{
    // de echte implementaties van IAccommodationSource sturen daadwerkelijk requests naar Airbnb en Booking.com. voor deze tests wordt een
    // nepbron gemaakt die per tegelnaam een ingesteld resultaat of een fout teruggeeft, zonder echte requests
    public class FakeAccommodationSource : IAccommodationSource
    {
        public string PlatformName { get; } = "Testsource";
        public int PlatformId { get; } = 3;
        public int MaxDepth { get; } = 10;
        public IReadOnlyList<MonitoredField> MonitoredFields { get; } = new List<MonitoredField>();

        public Dictionary<string, TileSearchResult> Results { get; } = new Dictionary<string, TileSearchResult>(); // resultaat per tegelnaam
        public Dictionary<string, Exception> Errors { get; } = new Dictionary<string, Exception>(); // tegels die bij elke poging falen
        public HashSet<string> FailOnce { get; } = new HashSet<string>(); // tegels die alleen bij de eerste poging falen
        public List<string> SearchedTiles { get; } = new List<string>(); // welke tegels zijn doorzocht, in volgorde

        // geeft het ingestelde resultaat of de ingestelde fout terug, of een leeg resultaat als er niets is ingesteld
        public Task<TileSearchResult> SearchTileAsync(Tile tile, CancellationToken cancellationToken)
        {
            SearchedTiles.Add(tile.Name);

            if (Errors.ContainsKey(tile.Name))
            {
                throw Errors[tile.Name];
            }
            if (FailOnce.Contains(tile.Name))
            {
                FailOnce.Remove(tile.Name); // bij de volgende poging lukt het wel
                throw new HttpRequestException("temporary error", null, HttpStatusCode.InternalServerError);
            }
            if (Results.ContainsKey(tile.Name))
            {
                return Task.FromResult(Results[tile.Name]);
            }
            TileSearchResult empty = new TileSearchResult(new List<DiscoveredAccommodation>(), false);
            return Task.FromResult(empty);
        }

        // niet nodig voor het zoeken naar accommodaties 
        public Task<IReadOnlyList<Availability>> GetAvailabilityAsync(DiscoveredAccommodation listing, CancellationToken ct)
        {
            throw new NotImplementedException();
        }

        // niet nodig voor het zoeken naar accommodaties
        public Task<AccommodationDetails> GetDetailsAsync(DiscoveredAccommodation listing, IReadOnlyList<Availability> availability, CancellationToken ct)
        {
            throw new NotImplementedException();
        }
    }
}