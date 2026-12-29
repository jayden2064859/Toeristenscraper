using Toeristenscraper.Scraper.Models;
using Microsoft.Extensions.Logging;
using Toeristenscraper.Scraper.Reporting;
using Toeristenscraper.Tests.Fakes;

namespace Toeristenscraper.Tests.Unit.Scraper
{
    public class PlatformRunStatsTests
    {
        // bootst een aantal gecontroleerde listings na, waarvan de eerste filledCount het veld gevuld hebben
        private static void CountListingField(PlatformRunStats stats, MonitoredField field, int listingCount, int filledCount)
        {
            for (int i = 0; i < listingCount; i++)
            {
                stats.CheckedListingsCount += 1;
                stats.CountField(field, i < filledCount);
            }
        }

        // UT-08: "Een veld dat bij 100 of meer listings nooit gevuld is, geeft een waarschuwing."
        // 100 listings via CountRetrievedFields zoals de scraper ze telt. alles gevuld behalve de prijs, dus alleen een waarschuwing voor TotalPrice
        [Fact]
        [Trait("Testcase", "UT-08")]
        public void UT08_ListingsWithoutPrice_WarnsOnlyForTotalPrice()
        {
            // arrange
            PlatformRunStats stats = new PlatformRunStats { PlatformName = "Testsource" };
            ListLogger logger = new ListLogger();
            List<MonitoredField> monitoredFields = new List<MonitoredField> { MonitoredField.Title, MonitoredField.Coordinates, MonitoredField.Availability, MonitoredField.Rooms, MonitoredField.TotalPrice };
            DiscoveredAccommodation listing = new DiscoveredAccommodation { SourceId = "1", Title = "Testlisting", Latitude = 50.85, Longitude = 5.69 };
            AccommodationDetails details = new AccommodationDetails { Rooms = new List<RoomDetails> { new RoomDetails { TotalPrice = null } } };
            List<Availability> availability = new List<Availability> { new Availability { AvailabilityDate = new DateOnly(2026, 12, 28), IsAvailable = true } };

            for (int i = 0; i < 100; i++)
            {
                stats.CountRetrievedFields(listing, details, availability);
            }

            // act
            stats.CheckFieldFillRates(logger, monitoredFields);

            // assert
            Assert.Single(logger.Messages);
            Assert.Contains("TotalPrice", logger.Messages[0]);
        }

        // UT-08: "Bij 99 listings, of als het veld minstens één keer gevuld is, komt er geen waarschuwing."
        // 99 listings is net onder de grens van 100, dus geen waarschuwing, ook al is het veld nooit gevuld
        [Fact]
        [Trait("Testcase", "UT-08")]
        public void UT08_99ListingsNeverFilled_NoWarningYet()
        {
            // arrange
            ListLogger logger = new ListLogger();
            PlatformRunStats stats = new PlatformRunStats { PlatformName = "Testsource" };
            List<MonitoredField> monitoredFields = new List<MonitoredField> { MonitoredField.Title };
            CountListingField(stats, MonitoredField.Title, 99, 0); // 99 listings waarvan 0 een waarde voor Title hebben

            // act
            stats.CheckFieldFillRates(logger, monitoredFields);

            // assert
            Assert.Empty(logger.Messages); // de controle stopt bij minder dan 100 listings

        }

        // UT-08: "Een veld dat bij 100 of meer listings nooit gevuld is, geeft een waarschuwing."
        // 100 listings is precies op de grens, dus een veld dat nooit gevuld is geeft een waarschuwing
        [Fact]
        [Trait("Testcase", "UT-08")]
        public void UT08_100ListingsNeverFilled_LogsWarning()
        {
            // arrange
            PlatformRunStats stats = new PlatformRunStats { PlatformName = "Testsource" };
            ListLogger logger = new ListLogger();
            List<MonitoredField> monitoredFields = new List<MonitoredField> { MonitoredField.Title };
            CountListingField(stats, MonitoredField.Title, 100, 0); // 100 listings gecontroleerd, titel bij geen enkele gevuld

            // act
            stats.CheckFieldFillRates(logger, monitoredFields);

            // assert
            Assert.Single(logger.Messages); // er hoort precies één logregel te zijn 
            Assert.Equal(LogLevel.Warning, logger.Levels[0]); // de logregel hoort een warning te zijn
            Assert.Contains("Title", logger.Messages[0]); // de logregel hoort de veldnaam te tonen waarvoor uit 100 listings geen waarde is gevonden
        }

        // UT-08: "Bij 99 listings, of als het veld minstens één keer gevuld is, komt er geen waarschuwing."
        // de titel is bij 1 van de 100 listings gevuld, dus het veld werkt nog en er komt geen waarschuwing
        [Fact]
        [Trait("Testcase", "UT-08")]
        public void UT08_100ListingsFilledOnce_NoWarning()
        {
            // arrange
            PlatformRunStats stats = new PlatformRunStats { PlatformName = "Testsource" };
            ListLogger logger = new ListLogger();
            List<MonitoredField> monitoredFields = new List<MonitoredField> { MonitoredField.Title };
            CountListingField(stats, MonitoredField.Title, 100, 1); // 100 listings gecontroleerd, titel bij precies één gevuld

            // act
            stats.CheckFieldFillRates(logger, monitoredFields);

            // assert
            Assert.Empty(logger.Messages); 
        }

        // UT-08: "Alleen de velden die een platform controleert, kunnen een waarschuwing geven."
        // Superhost is nooit gevuld, maar dit platform controleert alleen de titel, dus geen waarschuwing voor een lege Superhost field
        [Fact]
        [Trait("Testcase", "UT-08")]
        public void UT08_FieldNotMonitoredByPlatform_NoWarning()
        {
            // arrange
            PlatformRunStats stats = new PlatformRunStats { PlatformName = "Testsource" };
            ListLogger logger = new ListLogger();
            List<MonitoredField> monitoredFields = new List<MonitoredField> { MonitoredField.Title };
            CountListingField(stats, MonitoredField.Title, 100, 100); // titel bij alle 100 listings gevuld, zodat alleen Superhost een waarschuwing zou kunnen geven
            CountListingField(stats, MonitoredField.Superhost, 100, 0); // Superhost is nooit gevuld, maar deze staat niet in de lijst van dit platform om gecontroleerd te worden

            // act
            stats.CheckFieldFillRates(logger, monitoredFields);

            // assert
            Assert.Empty(logger.Messages);
        }

        // UT-08: "Een gecontroleerd veld dat nooit is geteld, geeft ook een waarschuwing."
        // Superhost staat in de lijst maar is nooit geteld (parser levert hem niet meer aan), dus wel een waarschuwing
        [Fact]
        [Trait("Testcase", "UT-08")]
        public void UT08_MonitoredFieldNeverCounted_LogsWarning()
        {
            // arrange
            PlatformRunStats stats = new PlatformRunStats { PlatformName = "Testsource" };
            ListLogger logger = new ListLogger();
            List<MonitoredField> monitoredFields = new List<MonitoredField> { MonitoredField.Title, MonitoredField.Superhost }; // definieren dat Title en Superhost gecontroleerd moeten worden
            CountListingField(stats, MonitoredField.Title, 100, 100); // titel bij alle listings gevuld, Superhost nooit geteld

            // act
            stats.CheckFieldFillRates(logger, monitoredFields);

            // assert
            Assert.Single(logger.Messages); // er is precies één logregel voor de niet-getelde Superhost veld die wel gedefinieerd was om gecontroleerd te worden
            Assert.Equal(LogLevel.Warning, logger.Levels[0]); // logregel moet een warning level zijn
            Assert.Contains("Superhost", logger.Messages[0]); // de logregel moet de naam van het ontbrekende veld benoemen

        }

        // UT-08: "Een veld dat bij 100 of meer listings nooit gevuld is, geeft een waarschuwing."
        // alle velden uit MonitoredField zijn nooit gevuld, dus voor elk veld precies één waarschuwing
        [Fact]
        [Trait("Testcase", "UT-08")]
        public void UT08_AllFieldsNeverFilled_LogsWarningPerField()
        {
            // arrange
            PlatformRunStats stats = new PlatformRunStats { PlatformName = "Testsource" };
            ListLogger logger = new ListLogger();
            List<MonitoredField> monitoredFields = Enum.GetValues<MonitoredField>().ToList(); // alle velden uit MonitoredField.cs velden worden gecontroleerd in deze test

            for (int i = 0; i < 100; i++) // 100 listings, bij elke listing zijn alle velden leeg
            {
                stats.CheckedListingsCount += 1;
                foreach (MonitoredField field in monitoredFields)
                {
                    stats.CountField(field, false);
                }
            }

            // act
            stats.CheckFieldFillRates(logger, monitoredFields);

            // assert
            Assert.Equal(monitoredFields.Count, logger.Messages.Count); // er moet voor elke MonitoredField veld een warning level logregel zijn
            foreach (MonitoredField field in monitoredFields)
            {
                Assert.Contains(logger.Messages, m => m.Contains(field.ToString())); // controleren dat elke logregel ook de veldnaam benoemt
            }
        }


    }
}
