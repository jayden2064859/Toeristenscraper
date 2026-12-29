using Microsoft.Extensions.Logging.Abstractions;
using Polly.CircuitBreaker;
using System.Net;
using Toeristenscraper.Scraper.Configuration;
using Toeristenscraper.Scraper.Discovery;
using Toeristenscraper.Scraper.Models;
using Toeristenscraper.Tests.Fakes;

namespace Toeristenscraper.Tests.Scraper
{
    public class TileAlgorithmTests
    {
        // zoekgebied waarvan het midden precies op (51, 5) ligt, zodat de kwadranten makkelijk te controleren zijn
        private static ScrapeArea CreateArea()
        {
            ScrapeArea area = new ScrapeArea();
            area.Name = "Test";
            area.NeLat = 52;
            area.NeLng = 6;
            area.SwLat = 50;
            area.SwLng = 4;
            return area;
        }

        // maakt een zoekresultaat met de opgegeven bron-id's
        private static TileSearchResult CreateResult(bool limitReached, params string[] sourceIds)
        {
            List<DiscoveredAccommodation> accommodations = new List<DiscoveredAccommodation>();
            foreach (string sourceId in sourceIds)
            {
                accommodations.Add(new DiscoveredAccommodation { SourceId = sourceId });
            }
            return new TileSearchResult(accommodations, limitReached);
        }

        // de vier kwadranten liggen precies tegen elkaar aan en dekken samen de oorspronkelijke tegel
        [Fact]
        [Trait("Testcase", "UT-06")]
        public void UT06_SplitTile_QuadrantsCoverTileExactly()
        {
            // arrange
            Tile tile = new Tile(52, 6, 50, 4, "T", 0);

            // act
            IReadOnlyList<Tile> quadrants = TileAlgorithm.SplitTile(tile);

            // assert
            Assert.Equal(4, quadrants.Count);
            Assert.Equal(new Tile(52, 6, 51, 5, "T-NE", 1), quadrants[0]);
            Assert.Equal(new Tile(52, 5, 51, 4, "T-NW", 1), quadrants[1]);
            Assert.Equal(new Tile(51, 6, 50, 5, "T-SE", 1), quadrants[2]);
            Assert.Equal(new Tile(51, 5, 50, 4, "T-SW", 1), quadrants[3]);
        }

        // een tegel onder de limiet wordt niet gesplitst
        [Fact]
        [Trait("Testcase", "UT-06")]
        public async Task UT06_LimitNotReached_DoesNotSplit()
        {
            // arrange
            FakeAccommodationSource source = new FakeAccommodationSource();
            source.Results["T"] = CreateResult(false, "1", "2");
            TileAlgorithm algorithm = new TileAlgorithm(NullLogger<TileAlgorithm>.Instance);

            // act
            (IReadOnlyList<DiscoveredAccommodation> accommodations, List<Tile> failedTiles, List<Tile> maxDepthTiles) =
                await algorithm.DiscoverAsync(source, CreateArea(), 10, CancellationToken.None);

            // assert
            Assert.Equal(new List<string> { "T" }, source.SearchedTiles); // alleen de hele tegel doorzocht
            Assert.Equal(2, accommodations.Count);
        }

        // een tegel die de limiet bereikt wordt gesplitst, en de resultaten van de kwadranten worden samengevoegd
        [Fact]
        [Trait("Testcase", "UT-06")]
        public async Task UT06_LimitReached_SearchesQuadrantsAndCombinesResults()
        {
            // arrange
            FakeAccommodationSource source = new FakeAccommodationSource();
            source.Results["T"] = CreateResult(true, "0"); // limiet bereikt, dit resultaat is onvolledig
            source.Results["T-NE"] = CreateResult(false, "1");
            source.Results["T-NW"] = CreateResult(false, "2");
            source.Results["T-SE"] = CreateResult(false, "3");
            source.Results["T-SW"] = CreateResult(false, "4");
            TileAlgorithm algorithm = new TileAlgorithm(NullLogger<TileAlgorithm>.Instance);

            // act
            (IReadOnlyList<DiscoveredAccommodation> accommodations, List<Tile> failedTiles, List<Tile> maxDepthTiles) =
                await algorithm.DiscoverAsync(source, CreateArea(), 10, CancellationToken.None);

            // assert
            Assert.Equal(4, accommodations.Count); // alleen de kwadranten, niet het onvolledige resultaat van de hele tegel
            Assert.DoesNotContain(accommodations, a => a.SourceId == "0");
            Assert.Empty(failedTiles);
            Assert.Empty(maxDepthTiles);
        }

        // op de maximale diepte wordt niet verder gesplitst, de resultaten tellen mee en de tegel wordt als onvolledig gemeld
        [Fact]
        [Trait("Testcase", "UT-06")]
        public async Task UT06_MaxDepthReached_DoesNotSplitAndReportsIncomplete()
        {
            // arrange
            FakeAccommodationSource source = new FakeAccommodationSource();
            source.Results["T"] = CreateResult(true); // diepte 0, onder de maximale diepte, dus splitsen
            source.Results["T-NE"] = CreateResult(true, "1", "2"); // diepte 1, gelijk aan de maximale diepte
            TileAlgorithm algorithm = new TileAlgorithm(NullLogger<TileAlgorithm>.Instance);

            // act
            (IReadOnlyList<DiscoveredAccommodation> accommodations, List<Tile> failedTiles, List<Tile> maxDepthTiles) =
                await algorithm.DiscoverAsync(source, CreateArea(), 1, CancellationToken.None);

            // assert
            Assert.DoesNotContain("T-NE-NE", source.SearchedTiles); // niet verder gesplitst
            Assert.Equal(2, accommodations.Count); // resultaten wel opgenomen
            Assert.Single(maxDepthTiles);
            Assert.Equal("T-NE", maxDepthTiles[0].Name);
        }

        // een tegel die één keer faalt, wordt opnieuw geprobeerd en telt dan gewoon mee
        [Fact]
        [Trait("Testcase", "UT-06")]
        public async Task UT06_TileFailsOnce_RetriedAndSucceeds()
        {
            // arrange
            FakeAccommodationSource source = new FakeAccommodationSource();
            source.Results["T"] = CreateResult(false, "1");
            source.FailOnce.Add("T");
            TileAlgorithm algorithm = new TileAlgorithm(NullLogger<TileAlgorithm>.Instance);

            // act
            (IReadOnlyList<DiscoveredAccommodation> accommodations, List<Tile> failedTiles, List<Tile> maxDepthTiles) =
                await algorithm.DiscoverAsync(source, CreateArea(), 10, CancellationToken.None);

            // assert
            Assert.Equal(2, source.SearchedTiles.Count); // eerste poging en één herhaling
            Assert.Single(accommodations);
            Assert.Empty(failedTiles);
        }

        // een tegel die twee keer faalt, wordt als mislukt gemeld en de andere tegels gaan gewoon door (NFR-06)
        [Fact]
        [Trait("Testcase", "UT-06")]
        public async Task UT06_TileFailsTwice_ReportedAndOtherTilesContinue()
        {
            // arrange
            FakeAccommodationSource source = new FakeAccommodationSource();
            source.Results["T"] = CreateResult(true);
            source.Results["T-NW"] = CreateResult(false, "2");
            source.Results["T-SE"] = CreateResult(false, "3");
            source.Results["T-SW"] = CreateResult(false, "4");
            source.Errors["T-NE"] = new HttpRequestException("server error", null, HttpStatusCode.InternalServerError);
            TileAlgorithm algorithm = new TileAlgorithm(NullLogger<TileAlgorithm>.Instance);

            // act
            (IReadOnlyList<DiscoveredAccommodation> accommodations, List<Tile> failedTiles, List<Tile> maxDepthTiles) =
                await algorithm.DiscoverAsync(source, CreateArea(), 10, CancellationToken.None);

            // assert
            Assert.Equal(2, source.SearchedTiles.Count(name => name == "T-NE")); // precies één herhaling, niet meer
            Assert.Single(failedTiles);
            Assert.Equal("T-NE", failedTiles[0].Name);
            Assert.Equal(3, accommodations.Count); // de andere drie kwadranten zijn gewoon verwerkt
        }

        // een 404 wordt niet opnieuw geprobeerd maar doorgegeven, zodat het platform stopt
        [Fact]
        [Trait("Testcase", "UT-06")]
        public async Task UT06_NotFound_StopsDiscovery()
        {
            // arrange
            FakeAccommodationSource source = new FakeAccommodationSource();
            source.Errors["T"] = new HttpRequestException("not found", null, HttpStatusCode.NotFound);
            TileAlgorithm algorithm = new TileAlgorithm(NullLogger<TileAlgorithm>.Instance);

            // act
            Func<Task> act = () => algorithm.DiscoverAsync(source, CreateArea(), 10, CancellationToken.None);

            // assert
            await Assert.ThrowsAsync<HttpRequestException>(act);
            Assert.Single(source.SearchedTiles); // geen herhaling
        }

        // een open circuit breaker wordt doorgegeven, zodat het platform stopt
        [Fact]
        [Trait("Testcase", "UT-06")]
        public async Task UT06_OpenCircuitBreaker_StopsDiscovery()
        {
            // arrange
            FakeAccommodationSource source = new FakeAccommodationSource();
            source.Errors["T"] = new BrokenCircuitException();
            TileAlgorithm algorithm = new TileAlgorithm(NullLogger<TileAlgorithm>.Instance);

            // act
            Func<Task> act = () => algorithm.DiscoverAsync(source, CreateArea(), 10, CancellationToken.None);

            // assert
            await Assert.ThrowsAsync<BrokenCircuitException>(act);
        }
    }
}