using System.Text.Json;
using Toeristenscraper.Scraper.Models;
using Toeristenscraper.Scraper.Parsing.Airbnb;

namespace Toeristenscraper.Tests.Unit.Parsing
{
    public class StaysPdpSectionsParserTests
    {
        private const string FileName = "airbnb-listingdetails.json";
        private const string RealBusinessNumber = "Bedrijfsregistratienummer: 570685"; // Iers handelsregister, staat precies één keer in het bestand
        private static readonly DateOnly CheckIn = new DateOnly(2027, 1, 11);
        private static readonly DateOnly CheckOut = new DateOnly(2027, 1, 12);
        private const string RealExactLocation = "\"isExactLocation\": true"; // staat precies één keer in het bestand

        // één prijsregel zoals Airbnb die in de prijsopbouw toont, bijv. "Belastingen" met "€ 18,94"
        private static string PriceLine(string description, string priceString)
        {
            return "{ \"description\": \"" + description + "\", \"priceString\": \"" + priceString + "\" }";
        }

        // kleine response van een woning zonder kamertypen, met de prijsopbouw in de zijbalk
        private static AccommodationDetails ParseWithSidebarPrice(params string[] priceLines)
        {
            string json = """
                { "data": {
                  "node": { "pdpPresentation": {} },
                  "presentation": { "stayProductDetailPage": { "sections": { "sections": [
                    { "sectionId": "BOOK_IT_SIDEBAR", "section": { "structuredDisplayPrice": { "explanationData": { "priceDetails": [
                      { "items": [ {prijsregels} ] }
                    ] } } } }
                  ] } } }
                } }
                """.Replace("{prijsregels}", string.Join(", ", priceLines));
            return ParseJson(json);
        }

        // kleine response van een hotel met één kamertype, met de prijsopbouw bij de kamer
        private static AccommodationDetails ParseWithRoomPrice(params string[] priceLines)
        {
            string json = """
                { "data": {
                  "node": { "pdpPresentation": {} },
                  "presentation": { "stayProductDetailPage": { "sections": { "sbuiData": { "sectionConfiguration": { "root": { "sections": [
                    { "sectionId": "PROPERTY_AVAILABLE_ROOMS", "sectionData": { "rooms": [
                      { "id": "kamer-1", "title": "Tweepersoonskamer", "price": { "explanationData": { "priceDetails": [
                        { "items": [ {prijsregels} ] }
                      ] } } }
                    ] } }
                  ] } } } } } }
                } }
                """.Replace("{prijsregels}", string.Join(", ", priceLines));
            return ParseJson(json);
        }

        // leest een opgeslagen response uit de map TestData als tekst
        private static string LoadText()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "TestData", FileName);
            return File.ReadAllText(path);
        }

        // parset een StaysPdpSections-response zoals de scraper dat doet
        private static AccommodationDetails ParseJson(string json)
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            return StaysPdpSectionsParser.Parse(doc, CheckIn, CheckOut, 1, 0, 0);
        }

        // de echte response, waarin alleen het bedrijfsregistratienummer is vervangen door de testwaarde
        private static AccommodationDetails ParseWithKvkNumber(string kvkNumber)
        {
            string json = LoadText().Replace(RealBusinessNumber, "Bedrijfsregistratienummer: " + kvkNumber);
            return ParseJson(json);
        }

        // kleine response met alleen een beschrijving waarin het registratienummer staat, zoals Airbnb dat toont
        private static AccommodationDetails ParseWithRegistrationNumber(string registrationNumber)
        {
            string json = """
                { "data": { "node": { "pdpPresentation": {
                  "descriptions": { "longDescriptionHtml": { "localizedStringWithTranslationPreference":
                    "Mooie woning.<br /><br /><b>Registratienummer</b><br />{registratie}<br />" } }
                } } } }
                """.Replace("{registratie}", registrationNumber);
            return ParseJson(json);
        }

        // UT-11: "Alleen een KVK-nummer van precies 8 cijfers wordt opgeslagen."
        // de echte response bevat een Iers registratienummer van 6 cijfers, dat geen KVK-nummer is
        [Fact]
        [Trait("Testcase", "UT-11")]
        public void UT11_Airbnb_RealResponse_ForeignNumberNotStored()
        {
            // act
            AccommodationDetails details = ParseJson(LoadText());

            // assert
            Assert.Null(details.KvkNumber);
        }

        // UT-11: "Alleen een KVK-nummer van precies 8 cijfers wordt opgeslagen."
        // een nummer van precies 8 cijfers wordt opgeslagen
        [Fact]
        [Trait("Testcase", "UT-11")]
        public void UT11_Airbnb_KvkNumberWithEightDigits_Stored()
        {
            // act
            AccommodationDetails details = ParseWithKvkNumber("12345678");

            // assert
            Assert.Equal("12345678", details.KvkNumber);
        }

        // UT-11: "Alleen een KVK-nummer van precies 8 cijfers wordt opgeslagen."
        // één cijfer te weinig, één cijfer te veel en een buitenlands nummer met letters worden niet opgeslagen
        [Theory]
        [Trait("Testcase", "UT-11")]
        [InlineData("1234567")]   // 7 cijfers, grens
        [InlineData("123456789")] // 9 cijfers, grens
        [InlineData("HRA38202B")] // buitenlands handelsregister
        public void UT11_Airbnb_InvalidKvkNumber_NotStored(string kvkNumber)
        {
            // act
            AccommodationDetails details = ParseWithKvkNumber(kvkNumber);

            // assert
            Assert.Null(details.KvkNumber);
        }

        // UT-11: "Een registratienummer wordt zonder spaties en in hoofdletters opgeslagen, en alleen als het formaat klopt."
        // een geldig nummer met kleine letters en spaties wordt genormaliseerd opgeslagen
        [Fact]
        [Trait("Testcase", "UT-11")]
        public void UT11_Airbnb_RegistrationNumber_Normalized()
        {
            // act
            AccommodationDetails details = ParseWithRegistrationNumber("nld0363 abcd ef01 2345 6789");

            // assert
            Assert.Equal("NLD0363ABCDEF0123456789", details.RegistrationNumber);
        }

        // UT-11: "Een registratienummer wordt zonder spaties en in hoofdletters opgeslagen, en alleen als het formaat klopt."
        // tekst in plaats van een nummer, één teken te kort en een teken dat niet hexadecimaal is worden niet opgeslagen
        [Theory]
        [Trait("Testcase", "UT-11")]
        [InlineData("vrijstelling")]            // geen nummer
        [InlineData("NLD0363ABCDEF012345678")]  // 22 tekens, grens
        [InlineData("NLD0363ABCDEF012345678G")] // G is geen hexadecimaal teken
        public void UT11_Airbnb_InvalidRegistrationNumber_NotStored(string registrationNumber)
        {
            // act
            AccommodationDetails details = ParseWithRegistrationNumber(registrationNumber);

            // assert
            Assert.Null(details.RegistrationNumber);
        }

        // UT-12: "Een adres telt alleen als exact als het een straatnaam en huisnummer, of een postcode en huisnummer bevat."
        // Airbnb geeft zelf aan of de locatie exact is, de echte response heeft een exacte locatie
        [Fact]
        [Trait("Testcase", "UT-12")]
        public void UT12_Airbnb_RealResponse_ExactLocationTakenOver()
        {
            // act
            AccommodationDetails details = ParseJson(LoadText());

            // assert
            Assert.True(details.IsExactLocation);
        }

        // UT-12: "Een adres telt alleen als exact als het een straatnaam en huisnummer, of een postcode en huisnummer bevat."
        // een benaderde locatie van Airbnb wordt als niet exact overgenomen
        [Fact]
        [Trait("Testcase", "UT-12")]
        public void UT12_Airbnb_ApproximateLocation_NotExact()
        {
            // arrange
            string json = LoadText().Replace(RealExactLocation, "\"isExactLocation\": false");

            // act
            AccommodationDetails details = ParseJson(json);

            // assert
            Assert.False(details.IsExactLocation);
        }

        // UT-12: "Een adres telt alleen als exact als het een straatnaam en huisnummer, of een postcode en huisnummer bevat."
        // zonder locatiegegevens is onbekend of de locatie exact is
        [Fact]
        [Trait("Testcase", "UT-12")]
        public void UT12_Airbnb_NoLocation_Unknown()
        {
            // act
            AccommodationDetails details = ParseJson("""{ "data": { "node": { "pdpPresentation": {} } } }""");

            // assert
            Assert.Null(details.IsExactLocation);
        }

        // UT-13: "De totaalprijs komt uit de totaalregel, of anders uit de som van de prijsregels."
        // de totaalregel wijkt hier bewust af van de som, zodat zichtbaar is dat de totaalregel gebruikt wordt
        [Fact]
        [Trait("Testcase", "UT-13")]
        public void UT13_Airbnb_TotalLine_UsedAsTotalPrice()
        {
            // act
            AccommodationDetails details = ParseWithSidebarPrice(
                PriceLine("1 nacht x € 177,38", "€ 177,38"),
                PriceLine("Belastingen", "€ 18,94"),
                PriceLine("Totaal", "€ 200,00"));

            // assert
            RoomDetails room = Assert.Single(details.Rooms);
            Assert.Equal(200.00m, room.TotalPrice);
            Assert.True(room.TaxIncluded);
            Assert.Equal(18.94m, room.TaxAmount);
        }

        // UT-13: "De totaalprijs komt uit de totaalregel, of anders uit de som van de prijsregels."
        // zonder totaalregel worden alle regels opgeteld, ook een korting en een bedrag met een punt voor de duizendtallen
        [Fact]
        [Trait("Testcase", "UT-13")]
        public void UT13_Airbnb_NoTotalLine_SumOfPriceLines()
        {
            // act
            AccommodationDetails details = ParseWithRoomPrice(
                PriceLine("4 nachten x € 300,00", "€ 1.200,00"),
                PriceLine("Korting voor een langer verblijf", "-€ 20,00"),
                PriceLine("Belastingen en toeslagen", "€ 15,00"));

            // assert
            RoomDetails room = Assert.Single(details.Rooms);
            Assert.Equal(1195.00m, room.TotalPrice);
            Assert.True(room.TaxIncluded);
            Assert.Null(room.TaxAmount);
        }

        // UT-13: "De toeristenbelasting wordt herkend als inbegrepen of apart."
        // zonder belastingregel is niet bekend of er belasting in de prijs zit
        [Fact]
        [Trait("Testcase", "UT-13")]
        public void UT13_Airbnb_NoTaxLine_TaxUnknown()
        {
            // act
            AccommodationDetails details = ParseWithRoomPrice(PriceLine("1 nacht x € 80,00", "€ 80,00"));

            // assert
            RoomDetails room = Assert.Single(details.Rooms);
            Assert.Equal(80.00m, room.TotalPrice);
            Assert.Null(room.TaxIncluded);
            Assert.Null(room.TaxAmount);
        }

        // UT-13: "Een kamer zonder aanbieding heeft geen prijs"
        // de echte response heeft geen prijsopbouw, de woning wordt als één kamer zonder prijs opgeslagen
        [Fact]
        [Trait("Testcase", "UT-13")]
        public void UT13_Airbnb_RealResponse_NoPriceBreakdown_NoPrice()
        {
            // act
            AccommodationDetails details = ParseJson(LoadText());

            // assert
            RoomDetails room = Assert.Single(details.Rooms);
            Assert.Null(room.TotalPrice);
            Assert.Null(room.TaxIncluded);
            Assert.Null(room.TaxAmount);
        }
    }
}