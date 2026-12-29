using System.Text.Json;
using Toeristenscraper.Scraper.Models;
using Toeristenscraper.Scraper.Parsing.Booking;

namespace Toeristenscraper.Tests.Unit.Parsing
{
    public class AvailabilityCalendarParserTests
    {
        // leest een opgeslagen response uit de map TestData
        private static JsonDocument LoadResponse(string fileName)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "TestData", fileName);
            return JsonDocument.Parse(File.ReadAllText(path));
        }

        // zoekt de beschikbaarheid van één dag op, op datum en niet op positie (Booking.com geeft de dagen niet op volgorde terug)
        private static Availability GetDay(IReadOnlyList<Availability> days, int year, int month, int day)
        {
            DateOnly date = new DateOnly(year, month, day);
            return days.Single(a => a.AvailabilityDate == date);
        }

        // UT-10: "De beschikbaarheid per dag is gelijk aan de opgeslagen response."
        // de response bevat 61 dagen (28 december t/m 26 februari), en die komen allemaal in de uitkomst
        [Fact]
        [Trait("Testcase", "UT-10")]
        public void UT10_Booking_RealResponse_ReturnsAllDays()
        {
            // arrange
            using JsonDocument doc = LoadResponse("booking-availability.json");

            // act
            AvailabilityCalendarParser.AvailabilityCalendarPage page = AvailabilityCalendarParser.Parse(doc);

            // assert
            Assert.Equal(61, page.Calendars.Count);
        }

        // UT-10: "De beschikbaarheid per dag is gelijk aan de opgeslagen response."
        // vijf dagen, waaronder de twee niet beschikbare, vergeleken met de waarden in de response
        [Fact]
        [Trait("Testcase", "UT-10")]
        public void UT10_Booking_RealResponse_DaysMatchResponse()
        {
            // arrange
            using JsonDocument doc = LoadResponse("booking-availability.json");

            // act
            AvailabilityCalendarParser.AvailabilityCalendarPage page = AvailabilityCalendarParser.Parse(doc);

            // assert
            Assert.False(GetDay(page.Calendars, 2026, 12, 28).IsAvailable); // eerste dag
            Assert.True(GetDay(page.Calendars, 2026, 12, 29).IsAvailable);
            Assert.False(GetDay(page.Calendars, 2027, 1, 1).IsAvailable); // de andere niet beschikbare dag
            Assert.True(GetDay(page.Calendars, 2027, 1, 31).IsAvailable); // andere maand
            Assert.True(GetDay(page.Calendars, 2027, 2, 26).IsAvailable); // laatste dag
            Assert.Equal(1, GetDay(page.Calendars, 2027, 2, 26).MinLengthOfStay);
        }

        // UT-10: "Een response zonder kalender slaat de listing over."
        // zonder days volgt een fout, waardoor de orchestrator alleen deze listing overslaat (zie UT-04)
        [Fact]
        [Trait("Testcase", "UT-10")]
        public void UT10_Booking_ResponseWithoutCalendar_Throws()
        {
            // arrange
            using JsonDocument doc = JsonDocument.Parse("""{ "data": { "availabilityCalendar": { } } }""");

            // act en assert
            Assert.Throws<InvalidOperationException>(() => AvailabilityCalendarParser.Parse(doc));
        }

        // UT-10: "Een response zonder kalender slaat de listing over."
        // een foutmelding van Booking.com in plaats van een kalender geeft een fout, waardoor alleen deze listing wordt overgeslagen
        [Fact]
        [Trait("Testcase", "UT-10")]
        public void UT10_Booking_ErrorResponse_Throws()
        {
            // arrange
            string json = """
                { "data": { "availabilityCalendar": { "__typename": "AvailabilityCalendarQueryError", "message": "test" } } }
                """;
            using JsonDocument doc = JsonDocument.Parse(json);

            // act en assert
            Assert.Throws<InvalidOperationException>(() => AvailabilityCalendarParser.Parse(doc));
        }
    }
}