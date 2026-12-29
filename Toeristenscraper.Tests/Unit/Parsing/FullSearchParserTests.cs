using System.Text.Json;
using Toeristenscraper.Scraper.Models;
using Toeristenscraper.Scraper.Parsing.Booking;

namespace Toeristenscraper.Tests.Unit.Parsing
{
    public class FullSearchParserTests
    {
        // kleine FullSearch-response met één accommodatie en de opgegeven locatiegegevens
        private static DiscoveredAccommodation ParseLocation(string location)
        {
            string json = """
                { "data": { "searchQueries": { "search": {
                  "pagination": { "nbResultsTotal": 1 },
                  "results": [ { "basicPropertyData": { "id": 1, "pageName": "testhotel", "location": {locatie} } } ]
                } } } }
                """.Replace("{locatie}", location);

            using JsonDocument doc = JsonDocument.Parse(json);
            FullSearchPage page = FullSearchParser.Parse(doc);
            return Assert.Single(page.Accommodations);
        }

        // accommodatie met het opgegeven adres
        private static DiscoveredAccommodation ParseWithAddress(string address)
        {
            return ParseLocation("{ \"address\": " + JsonSerializer.Serialize(address) + " }");
        }

        // UT-12: "Een adres telt alleen als exact als het een straatnaam en huisnummer, of een postcode en huisnummer bevat."
        // adressen met een huisnummer naast de straatnaam, of na de postcode, zijn exact
        [Theory]
        [Trait("Testcase", "UT-12")]
        [InlineData("Kerkstraat 12")]                  // huisnummer na de straat
        [InlineData("12 Kerkstraat")]                  // huisnummer voor de straat, Engelse notatie van Booking.com
        [InlineData("Kerkstraat 12A")]                 // huisnummer met toevoeging
        [InlineData("Kerkstraat 12, 6411 AB Heerlen")] // volledig adres
        [InlineData("6411 AB 12")]                     // postcode met huisnummer
        public void UT12_Booking_AddressWithHouseNumber_Exact(string address)
        {
            // act
            DiscoveredAccommodation accommodation = ParseWithAddress(address);

            // assert
            Assert.True(accommodation.IsExactLocation);
        }

        // UT-12: "Een adres telt alleen als exact als het een straatnaam en huisnummer, of een postcode en huisnummer bevat."
        // adressen zonder huisnummer zijn niet exact, ook niet als de cijfers van een postcode erin staan
        [Theory]
        [Trait("Testcase", "UT-12")]
        [InlineData("Kerkstraat")]                             // alleen straat
        [InlineData("Kerkstraat, Heerlen")]                    // straat en plaats
        [InlineData("6411 AB Heerlen")]                        // postcode zonder huisnummer
        [InlineData("Kerkstraat, 6411 AB Heerlen")]            // cijfers van de postcode zijn geen huisnummer
        [InlineData("Different locations in the Osdorp area")] // omschrijving, komt zo voor bij Booking.com
        [InlineData("")]                                       // leeg
        [InlineData("   ")]                                    // alleen spaties
        public void UT12_Booking_AddressWithoutHouseNumber_NotExact(string address)
        {
            // act
            DiscoveredAccommodation accommodation = ParseWithAddress(address);

            // assert
            Assert.False(accommodation.IsExactLocation);
        }

        // UT-12: "Een adres telt alleen als exact als het een straatnaam en huisnummer, of een postcode en huisnummer bevat."
        // zonder adresveld is de locatie niet exact
        [Fact]
        [Trait("Testcase", "UT-12")]
        public void UT12_Booking_NoAddress_NotExact()
        {
            // act
            DiscoveredAccommodation accommodation = ParseLocation("{}");

            // assert
            Assert.False(accommodation.IsExactLocation);
        }
    }
}