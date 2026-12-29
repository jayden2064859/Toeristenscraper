using Microsoft.Extensions.Logging.Abstractions;
using Toeristenscraper.Scraper.Configuration;
using Toeristenscraper.Scraper.Exceptions;
using Toeristenscraper.Scraper.Orchestration;
using Toeristenscraper.Scraper.Reporting;

namespace Toeristenscraper.Tests.Unit.Scraper
{
    public class CooldownTrackerTests
    {
        // maakt een tracker met dezelfde grenzen als in appsettings (3 listings, 3 cooldowns), maar zonder wachttijd
        private static CooldownTracker CreateTracker(PlatformRunStats stats)
        {
            ResilienceOptions options = new ResilienceOptions();
            
            options.MaxConsecutiveFailures = 3;
            options.MaxCooldowns = 3;
            options.CooldownMinutes = 0; // normaal 10 min, maar voor de tests wordt het op 0 gezet
            return new CooldownTracker(options, stats, NullLogger.Instance);  
        }

        // registreert een aantal mislukte listings achter elkaar
        private static async Task RegisterFailuresAsync(CooldownTracker tracker, int count)
        {
            for (int i = 0; i < count; i++)
            {
                await tracker.RegisterFailureAsync(CancellationToken.None);
            }
        }

        // UT-05: "Pas na 3 mislukte listings achter elkaar volgt een cooldown."
        // 2 mislukte listings achter elkaar is net onder de grens, dus geen cooldown
        [Fact]
        [Trait("Testcase", "UT-05")]
        public async Task UT05_TwoConsecutiveFailures_DoesNotTriggerCooldown()
        {
            // arrange
            PlatformRunStats stats = new PlatformRunStats();
            CooldownTracker tracker = CreateTracker(stats);

            // act
            await RegisterFailuresAsync(tracker, 2);

            // assert
            Assert.Equal(0, stats.CooldownCount);
        }

        // 3 mislukte listings is de trigger voor een cooldown
        [Fact]
        [Trait("Testcase", "UT-05")]
        public async Task UT05_ThreeConsecutiveFailures_TriggersCooldown()
        {
            // arrange
            PlatformRunStats stats = new PlatformRunStats();
            CooldownTracker tracker = CreateTracker(stats);

            // act
            await RegisterFailuresAsync(tracker, 3); // 3 listings registreren als mislukt

            // assert
            Assert.Equal(1, stats.CooldownCount); // na 3 mislukte listings moet een cooldown getriggered worden
        }

        // UT-05: "Een gelukte listing zet de teller terug."
        [Fact]
        [Trait("Testcase", "UT-05")]
        public async Task UT05_SuccessfulListingResetsFailedListingsCount()
        {
            // arrange
            PlatformRunStats stats = new PlatformRunStats();
            CooldownTracker tracker = CreateTracker(stats);

            // act
            await RegisterFailuresAsync(tracker, 2); // 2 mislukte listing registreren 

            tracker.ResetCounters(); // methode aanroepen die gebruikt wordt om de teller te resetten na een succesvolle listing

            await RegisterFailuresAsync(tracker, 2); // nogmaals 2 mislukte listings registreren
            // als de bovenstaande ResetCounters() niet correct werkt, zou er een cooldown getriggered moeten worden,
            // want zonder de teller te resetten is de telling 4, waarbij 3 de trigger is voor een cooldown
            
            // assert
            Assert.Equal(0, stats.CooldownCount); 
        }

        // platform wordt niet gestopt wanneer er tussendoor een ResetCounters() aangeroepen is
        [Fact]
        [Trait("Testcase", "UT-05")]
        public async Task UT05_ResetCounterPreventsPlatformStopping()
        {
            // arrange
            PlatformRunStats stats = new PlatformRunStats();
            CooldownTracker tracker = CreateTracker(stats);

            // act
            await RegisterFailuresAsync(tracker, 9); // 9 listings al mislukt registreren (gelijk aan 3 cooldowns)
            tracker.ResetCounters(); // tellers resetten
            await RegisterFailuresAsync(tracker, 3); // nogmaals 3 listings als mislukt registreren
            // zonder ResetCounters() zou het platform stoppen, omdat maxConsecutiveCooldowns ingesteld is op 3.

            // assert
            Assert.Equal(4, stats.CooldownCount);

        }

        // UT-05: "Na 3 cooldowns zonder succes stopt het platform"
        [Fact]
        [Trait("Testcase", "UT-05")]
        public async Task UT05_11FailedListings_DoesNotTriggerMaxConsecutiveFailures()
        {
            // arrange
            PlatformRunStats stats = new PlatformRunStats();
            CooldownTracker tracker = CreateTracker(stats);

            // act
            await RegisterFailuresAsync(tracker, 11); // 11 listings als mislukt registreren

            // assert
            Assert.Equal(3, stats.CooldownCount); // net onder de grens om te stoppen (12), dus nog geen exception

        }

        // 12 mislukte listings achter elkaar is de trigger voor de MaxConsecutiveFailures exception
        [Fact]
        [Trait("Testcase", "UT-05")]
        public async Task UT05_12FailedListings_TriggersMaxConsecutiveFailures()
        {
            // arrange
            PlatformRunStats stats = new PlatformRunStats();
            CooldownTracker tracker = CreateTracker(stats);

            // act en assert
            await Assert.ThrowsAsync<MaxConsecutiveFailuresException>(() => RegisterFailuresAsync(tracker, 12));

        }

    }
}
