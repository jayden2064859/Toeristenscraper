using System.Text.Json;
using Toeristenscraper.Scraper.Exceptions;
using Toeristenscraper.Scraper.Models;
using Toeristenscraper.Scraper.Parsing.Airbnb;

namespace Toeristenscraper.Tests.Unit.Parsing
{
    public class PdpAvailabilityCalendarParserTests
    {
        // datum waarop de response in TestData is opgeslagen, en daarmee de scrapedatum in de tests
        private static readonly DateOnly ScrapingDate = new DateOnly(2026, 12, 28);

        // leest een opgeslagen response uit de map TestData
        private static JsonDocument LoadResponse(string fileName)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "TestData", fileName);
            return JsonDocument.Parse(File.ReadAllText(path));
        }

        // zoekt de beschikbaarheid van één dag op, op datum en niet op positie
        private static Availability GetDay(IReadOnlyList<Availability> days, int year, int month, int day)
        {
            DateOnly date = new DateOnly(year, month, day);
            return days.Single(a => a.AvailabilityDate == date);
        }

        // UT-10: "Dagen vóór de scrapedatum worden niet opgeslagen."
        // de response bevat 12 maanden vanaf 1 december (365 dagen), vanaf de scrapedatum 28 december blijven er 338 over
        [Fact]
        [Trait("Testcase", "UT-10")]
        public void UT10_Airbnb_RealResponse_SkipsDaysBeforeScrapingDate()
        {
            // arrange
            using JsonDocument doc = LoadResponse("airbnb-availability.json");

            // act
            PdpAvailabilityCalendarPage page = PdpAvailabilityCalendarParser.Parse(doc, ScrapingDate);

            // assert
            Assert.Equal(338, page.Calendars.Count);
            Assert.DoesNotContain(page.Calendars, a => a.AvailabilityDate < ScrapingDate);
            Assert.DoesNotContain(page.Calendars, a => a.AvailabilityDate == new DateOnly(2026, 12, 27)); // één dag vóór de scrapedatum
            Assert.Contains(page.Calendars, a => a.AvailabilityDate == ScrapingDate); // de scrapedatum zelf telt wel mee
        }

        // UT-10: "De beschikbaarheid per dag is gelijk aan de opgeslagen response."
        // vijf dagen verspreid over het jaar, zowel beschikbaar als niet beschikbaar, vergeleken met de waarden in de response
        [Fact]
        [Trait("Testcase", "UT-10")]
        public void UT10_Airbnb_RealResponse_DaysMatchResponse()
        {
            // arrange
            using JsonDocument doc = LoadResponse("airbnb-availability.json");

            // act
            PdpAvailabilityCalendarPage page = PdpAvailabilityCalendarParser.Parse(doc, ScrapingDate);

            // assert
            Assert.False(GetDay(page.Calendars, 2026, 12, 28).IsAvailable); // eerste dag
            Assert.True(GetDay(page.Calendars, 2027, 2, 1).IsAvailable); // eerste beschikbare dag
            Assert.False(GetDay(page.Calendars, 2027, 2, 5).IsAvailable);
            Assert.False(GetDay(page.Calendars, 2027, 7, 10).IsAvailable); // midden in een latere maand
            Assert.True(GetDay(page.Calendars, 2027, 11, 30).IsAvailable); // laatste dag van de laatste maand

            Availability lastDay = GetDay(page.Calendars, 2027, 11, 30);
            Assert.Equal(1, lastDay.MinLengthOfStay);
            Assert.Equal(92, lastDay.MaxLengthOfStay);
        }

        // UT-10: "Dagen vóór de scrapedatum worden niet opgeslagen."
        // één dag vóór en één dag precies op de scrapedatum, zodat de grens in één oogopslag zichtbaar is
        [Fact]
        [Trait("Testcase", "UT-10")]
        public void UT10_Airbnb_DayBeforeScrapingDateSkipped_DayOnScrapingDateKept()
        {
            // arrange
            string json = """
                { "data": { "merlin": { "pdpAvailabilityCalendar": { "calendarMonths": [
                  { "days": [
                    { "calendarDate": "2026-12-14", "available": false, "minNights": 1, "maxNights": 365 },
                    { "calendarDate": "2026-12-15", "available": true,  "minNights": 2, "maxNights": 30 }
                  ] }
                ] } } } }
                """;
            using JsonDocument doc = JsonDocument.Parse(json);

            // act
            PdpAvailabilityCalendarPage page = PdpAvailabilityCalendarParser.Parse(doc, new DateOnly(2026, 12, 15));

            // assert
            Assert.Single(page.Calendars);
            Availability day = page.Calendars[0];
            Assert.Equal(new DateOnly(2026, 12, 15), day.AvailabilityDate);
            Assert.True(day.IsAvailable);
            Assert.Equal(2, day.MinLengthOfStay);
            Assert.Equal(30, day.MaxLengthOfStay);
        }

        // UT-10: "Een response zonder kalender slaat de listing over."
        // zonder calendarMonths volgt een fout, waardoor de orchestrator alleen deze listing overslaat (zie UT-04)
        [Fact]
        [Trait("Testcase", "UT-10")]
        public void UT10_Airbnb_ResponseWithoutCalendar_Throws()
        {
            // arrange
            using JsonDocument doc = JsonDocument.Parse("""{ "data": { "merlin": { } } }""");

            // act en assert
            Assert.Throws<InvalidOperationException>(() => PdpAvailabilityCalendarParser.Parse(doc, ScrapingDate));
        }

        // UT-10: "Een response zonder kalender slaat de listing over."
        // een GraphQL-fout in de response geeft een verwachte listingfout, waardoor alleen deze listing wordt overgeslagen (zie UT-04)
        [Fact]
        [Trait("Testcase", "UT-10")]
        public void UT10_Airbnb_ResponseWithGraphQLError_Throws()
        {
            // arrange
            using JsonDocument doc = JsonDocument.Parse("""{ "errors": [ { "message": "test" } ] }""");

            // act en assert
            Assert.Throws<GraphQLErrorException>(() => PdpAvailabilityCalendarParser.Parse(doc, ScrapingDate));
        }
    }
}