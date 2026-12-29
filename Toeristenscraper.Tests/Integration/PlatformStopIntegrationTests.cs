using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Toeristenscraper.Data;
using Toeristenscraper.Scraper.Configuration;
using Toeristenscraper.Scraper.Discovery;
using Toeristenscraper.Scraper.Orchestration;
using Toeristenscraper.Scraper.SourceAbstraction;
using Toeristenscraper.Scraper.Storage;
using Toeristenscraper.Tests.Fakes;

namespace Toeristenscraper.Tests.Integration
{
    public class PlatformStopIntegrationTests
    {
        // connection string van de lokale database, uit de user secrets van het Scraper-project (net als bij een lokale run) of uit een omgevingsvariabele
        private static string GetConnectionString()
        {
            IConfiguration configuration = new ConfigurationBuilder()
                .AddUserSecrets(typeof(WriteToDb).Assembly)
                .AddEnvironmentVariables()
                .Build();
            string? connectionString = configuration.GetConnectionString("ToeristenDb");
            if (connectionString == null)
            {
                throw new InvalidOperationException("ConnectionStrings:ToeristenDb niet gevonden in de user secrets van het Scraper-project");
            }
            return connectionString;
        }

        // IT-08: "Het platform stopt na de ingestelde cooldowns, verwerkt daarna geen listings meer, en de samenvatting meldt de stop met de reden. De listings die vóór de stop gelukt zijn, zijn opgeslagen. Het andere platform verwerkt al zijn listings"
        // bron A: 30 listings, de eerste 10 lukken en daarna mislukt alles. bron B: 10 listings die allemaal lukken
        [Fact]
        [Trait("Testcase", "IT-08")]
        [Trait("Category", "Integratie")]
        public async Task IT08_PlatformStopsHalfway_OtherPlatformContinues()
        {
            // arrange
            string runId = DateTime.Now.ToString("yyyyMMddHHmmss"); // uniek per testrun, zodat listings van een eerdere testrun vandaag niet als al gescrapet worden overgeslagen
            string prefixA = "IT08-A-" + runId + "-";
            string prefixB = "IT08-B-" + runId + "-";
            FakeListingSource platformA = new FakeListingSource("Testbron A", 1, prefixA, 30) { FailFromListing = 11 };
            FakeListingSource platformB = new FakeListingSource("Testbron B", 2, prefixB, 10);

            ServiceCollection services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<ToeristenscraperDbContext>(o => o.UseNpgsql(GetConnectionString(), x => x.UseNetTopologySuite()));
            services.AddScoped<WriteToDb>();
            services.AddScoped<RegionDbService>();
            ServiceProvider provider = services.BuildServiceProvider();

            ScraperOptions scraperOptions = new ScraperOptions();
            scraperOptions.Areas.Add(new ScrapeArea { Name = "Testgebied", NeLat = 50.86, NeLng = 5.70, SwLat = 50.84, SwLng = 5.68 });
            scraperOptions.Resilience.MaxConsecutiveFailures = 3;
            scraperOptions.Resilience.MaxCooldowns = 3;
            scraperOptions.Resilience.CooldownMinutes = 0; // normaal 10 minuten

            ListLogger<ScrapeOrchestrator> logger = new ListLogger<ScrapeOrchestrator>();
            ScrapeOrchestrator orchestrator = new ScrapeOrchestrator(
                new List<IAccommodationSource> { platformA, platformB },
                new TileAlgorithm(NullLogger<TileAlgorithm>.Instance),
                Options.Create(scraperOptions),
                logger,
                provider.GetRequiredService<IServiceScopeFactory>());

            // act
            await orchestrator.RunAsync(CancellationToken.None);

            // assert
            using IServiceScope scope = provider.CreateScope();
            ToeristenscraperDbContext db = scope.ServiceProvider.GetRequiredService<ToeristenscraperDbContext>();
            int savedA = await db.AccommodationListing.CountAsync(l => l.PlatformId == 1 && l.SourceId.StartsWith(prefixA));
            int savedB = await db.AccommodationListing.CountAsync(l => l.PlatformId == 2 && l.SourceId.StartsWith(prefixB));

            Assert.Equal(22, platformA.RequestedSourceIds.Count); // 10 gelukt en 12 mislukt (3 cooldowns, daarna nog 3), de laatste 8 listings zijn niet meer opgevraagd
            Assert.Equal(3, logger.Messages.Count(m => m.Contains("Testbron A") && m.Contains("pausing"))); // 3 cooldowns
            Assert.Contains(logger.Messages, m => m.Contains("MaxConsecutiveFailuresException")); // de samenvatting meldt de stop met de reden
            Assert.Equal(10, platformB.RequestedSourceIds.Count);
            Assert.Equal(10, savedB); // het andere platform heeft al zijn listings opgeslagen
            Assert.Equal(10, savedA); // de listings van A die vóór de stop gelukt zijn
        }
    }
}