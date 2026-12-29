using Toeristenscraper.Scraper.Reporting;

namespace Toeristenscraper.Tests.Unit.Scraper
{
    public class ScrapeRunReportTests
    {
        // maakt de stats van een gezond platform: 100 gevonden en unieke listings, geen buitenlandse en geen mislukte
        private static PlatformRunStats CreatePlatformStats()
        {
            PlatformRunStats stats = new PlatformRunStats
            {
                PlatformName = "NewPlatform",
                FoundListingsCount = 100,
                UniqueListingsCount = 100,
                ForeignListingsCount = 0,
                FailedListingsCount = 0
            };
            return stats;
        }

        // maakt een run met twee platforms, zoals de orchestrator die na een run opbouwt
        private static ScrapeRunReport CreateScrapeRunReport(PlatformRunStats platformA, PlatformRunStats platformB)
        {
            ScrapeRunReport report = new ScrapeRunReport();
            report.Platforms.Add(platformA);
            report.Platforms.Add(platformB);
            return report;
        }

        // UT-09: "Zonder problemen, of met alleen losse mislukte listings, is de status Succeeded"
        // beide platforms zonder enig probleem, dus Succeeded
        [Fact]
        [Trait("Testcase", "UT-09")]
        public void UT09_TwoSuccessfullyScrapedPlatformsWithoutAnyIssues_ReturnsStatusSucceeded()
        {
            // arrange
            // twee platforms aanmaken met 100 gevonden en unieke listings, zonder buitenlandse of gefaalde listings
            PlatformRunStats platformAStats = CreatePlatformStats();
            PlatformRunStats platformBStats = CreatePlatformStats();
            ScrapeRunReport report = CreateScrapeRunReport(platformAStats, platformBStats);

            // act
            string status = report.Status;

            // assert 
            Assert.Equal("Succeeded", status); // status moet Succeeded zijn, beide platform stats hebben geen fouten
        }

        // 99 van de 100 listings mislukt is net onder de grens van alles mislukt, dus nog steeds Succeeded
        [Fact]
        [Trait("Testcase", "UT-09")]
        public void UT09_99OutOf100ListingsFailed_StillReturnsStatusSucceeded()
        {
            // arrange
            PlatformRunStats platformAStats = CreatePlatformStats();
            PlatformRunStats platformBStats = CreatePlatformStats();
            platformAStats.FailedListingsCount = 99; // 99 gefaalde listings (van de 100)
            ScrapeRunReport report = CreateScrapeRunReport(platformAStats, platformBStats);

            // act
            string status = report.Status;

            // assert
            Assert.Equal("Succeeded", status); // de status moet alsnog Succeeded zijn
        }

        // één mislukte tegel bij één platform, dus een deel van het gebied is niet doorzocht
        [Fact]
        [Trait("Testcase", "UT-09")]
        public void UT09_1FailedTile_ReturnsStatusPartiallyFailed()
        {
            // arrange
            PlatformRunStats platformAStats = CreatePlatformStats();
            PlatformRunStats platformBStats = CreatePlatformStats();
            platformAStats.FailedTileNames.Add("SW-1");
            ScrapeRunReport report = CreateScrapeRunReport(platformAStats, platformBStats);

            // act
            string status = report.Status;

            // assert
            Assert.Equal("PartiallyFailed", status); // de status moet PartiallyFailed zijn wanneer er een volledige tegel mislukt is tijdens het scrapen
        }

        // één tegel op de maximale diepte bij één platform, dus een deel van het gebied is niet volledig doorzocht
        [Fact]
        [Trait("Testcase", "UT-09")]
        public void UT09_1TileAtMaxDepth_ReturnsStatusPartiallyFailed()
        {
            // arrange
            PlatformRunStats platformAStats = CreatePlatformStats();
            PlatformRunStats platformBStats = CreatePlatformStats();
            platformAStats.MaxDepthTileNames.Add("SW-1"); // een tegelnaam toevoegen aan de teller die de tegels bijhoudt die maximale splitsingsdiepte bereikt hebben, en daardoor het scrapegebied onvolledig gescraped is
            ScrapeRunReport report = CreateScrapeRunReport(platformAStats, platformBStats);

            // act
            string status = report.Status;

            // assert
            Assert.Equal("PartiallyFailed", status); // de status moet PartiallyFailed zijn waneer een tegel MaxDepth bereikt heeft
        }

        // één van de twee platforms is gestopt
        [Fact]
        [Trait("Testcase", "UT-09")]
        public void UT09_OneOutOfTwoStoppedPlatforms_ReturnsStatusPartiallyFailed()
        {
            // arrange
            PlatformRunStats platformAStats = CreatePlatformStats();
            PlatformRunStats platformBStats = CreatePlatformStats();
            platformAStats.StopReason = "BlockedException"; // handmatig een errorstring aan StopReason meegeven waardoor PlatformStats het platform als Stopped behandelt 
            ScrapeRunReport report = CreateScrapeRunReport(platformAStats, platformBStats);

            // act
            string status = report.Status;
            // assert
            Assert.Equal("PartiallyFailed", status); // de status moet PartiallyFailed zijn wanneer 1 van de 2 platforms volledig gestopt is
        }

        // alle 100 listings van één platform mislukt zonder dat het platform stopt, de andere kant van de grens uit test 2
        [Fact]
        [Trait("Testcase", "UT-09")]
        public void UT09_OneOutOfTwoPlatformsWithAllListingsFailed_ReturnsStatusPartiallyFailed()
        {
            // arrange
            PlatformRunStats platformAStats = CreatePlatformStats();
            PlatformRunStats platformBStats = CreatePlatformStats(); // 100 listings, 0 failed
            platformAStats.FailedListingsCount = 100; // 100 listings, 100 failed
            ScrapeRunReport report = CreateScrapeRunReport(platformAStats, platformBStats);

            // act
            string status = report.Status;

            // assert
            Assert.Equal("PartiallyFailed", status); // status moet PartiallyFailed zijn wanneer alle listings voor 1 van de 2 platforms mislukt zijn
        }

        // beide platforms zijn gestopt
        [Fact]
        [Trait("Testcase", "UT-09")]
        public void UT09_TwoOutOfTwoStoppedPlatforms_ReturnsStatusFailed()
        {
            // arrange
            PlatformRunStats platformAStats = CreatePlatformStats();
            PlatformRunStats platformBStats = CreatePlatformStats();
            platformAStats.StopReason = "BlockedException";
            platformBStats.StopReason = "BlockedException";
            ScrapeRunReport report = CreateScrapeRunReport(platformAStats, platformBStats);


            // act
            string status = report.Status;

            // assert
            Assert.Equal("Failed", status); // de status moet Failed zijn wanneer 2 van de 2 platforms volledig gestopt is
        }

        // A is gestopt en B heeft door een mislukte tegel niets gevonden, dus beide mislukt en Failed
        [Fact]
        [Trait("Testcase", "UT-09")]
        public void UT09_TwoOutOfTwoFailedOrStoppedPlatforms_ReturnsStatusFailed()
        {
            // arrange
            PlatformRunStats platformAStats = CreatePlatformStats();
            PlatformRunStats platformBStats = CreatePlatformStats();
            platformAStats.StopReason = "BlockedException"; // platformA wordt behandeld als Stopped
            platformBStats.FoundListingsCount = 0;
            platformBStats.UniqueListingsCount = 0;
            platformBStats.FailedTileNames.Add("SW-1"); // platformB heeft 0 gevonden en unieke listings, en 1 mislukte tegel
            ScrapeRunReport report = CreateScrapeRunReport(platformAStats, platformBStats);


            // act
            string status = report.Status; 

            // assert
            Assert.Equal("Failed", status); 
        }

        // A is gestopt en bij B zijn alle listings mislukt, dus beide mislukt en Failed
        [Fact]
        [Trait("Testcase", "UT-09")]
        public void UT09_OneStoppedPlatform_OnePlatformWithAllListingsFailed_ReturnsStatusFailed()
        {
            // arrange
            PlatformRunStats platformAStats = CreatePlatformStats();
            PlatformRunStats platformBStats = CreatePlatformStats();
            platformAStats.StopReason = "BlockedException";
            platformBStats.FailedListingsCount = 100;
            ScrapeRunReport report = CreateScrapeRunReport(platformAStats, platformBStats);


            // act
            string status = report.Status;

            // assert
            Assert.Equal("Failed", status);
        }
    }

}
