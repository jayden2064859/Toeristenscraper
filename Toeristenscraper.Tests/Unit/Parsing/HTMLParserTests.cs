using System.Globalization;
using Toeristenscraper.Scraper.Exceptions;
using Toeristenscraper.Scraper.Models;
using Toeristenscraper.Scraper.Parsing.Booking;

namespace Toeristenscraper.Tests.Unit.Parsing
{
    public class HTMLParserTests
    {
        private const string FileName = "booking-listingdetails.html";
        private const string EmptyContactDetails = "\"contactDetails\":null"; // geen KVK-gegevens in de echte pagina, staat precies één keer in het bestand
        private const string EmptyLicenseNumbers = "\"numbers\":[]";        // geen registratienummer in de echte pagina, staat precies één keer in het bestand
        private static readonly DateOnly CheckIn = new DateOnly(2027, 1, 11);
        private static readonly DateOnly CheckOut = new DateOnly(2027, 1, 12);
        
        // één aanbieding van een kamer: het id begint met het kamer-id, bijv. "1_a" hoort bij kamer 1
        private record TestOffer(string Id, decimal TotalPrice, string AdditionalPriceInformation);

        // één belastingregel zoals Booking.com die toont, bijv. "Toeristenbelasting" met 7,50
        private static string ChargeLine(string text, decimal amount)
        {
            return "{ \"copy\": [ { \"text\": \"" + text + "\" } ], \"amount\": { \"amountUnformatted\": " + amount.ToString(CultureInfo.InvariantCulture) + " } }";
        }

        // belastingen die in de totaalprijs zitten
        private static string ChargesIncluded(params string[] lines)
        {
            return "{ \"chargesIncluded\": { \"breakdown\": [ " + string.Join(", ", lines) + " ] } }";
        }

        // belastingen die apart betaald worden
        private static string ChargesExcluded(params string[] lines)
        {
            return "{ \"chargesExcluded\": { \"breakdown\": [ " + string.Join(", ", lines) + " ] } }";
        }

        // kleine pagina met twee kamers (id 1 en 2) en de opgegeven aanbiedingen
        private static AccommodationDetails ParseWithOffers(params TestOffer[] offers)
        {
            List<string> references = new List<string>();
            string offerObjects = "";
            foreach (TestOffer offer in offers)
            {
                references.Add("{ \"__ref\": \"Offer:" + offer.Id + "\" }");
                offerObjects += ", \"Offer:" + offer.Id + "\": { \"id\": \"" + offer.Id + "\", \"priceDisplayInfoRL\": { \"defaultBreakdown\": { "
                    + "\"totalPrice\": { \"amountPerStay\": { \"amountUnformatted\": " + offer.TotalPrice.ToString(CultureInfo.InvariantCulture) + " } }, "
                    + "\"additionalPriceInformation\": " + offer.AdditionalPriceInformation + " } } }";
            }

            string apollo = """
                {
                  "ROOT_QUERY": { "roomDetail({})": { "vMPricingData": { "priceDisplayInfoPerOffer": [ {verwijzingen} ] } } },
                  "Property:1": { "roomsDetails({})": [ { "__ref": "RoomDetails:1" }, { "__ref": "RoomDetails:2" } ] },
                  "RoomDetails:1": { "id": 1 },
                  "RoomDetails:2": { "id": 2 }{aanbiedingen}
                }
                """.Replace("{verwijzingen}", string.Join(", ", references)).Replace("{aanbiedingen}", offerObjects);

            string html = "<html><body><script type=\"application/json\" data-capla-store-data=\"apollo\">" + apollo + "</script></body></html>";
            return ParseHtml(html);
        }

        // leest de opgeslagen pagina uit de map TestData als tekst
        private static string LoadHtml()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "TestData", FileName);
            return File.ReadAllText(path);
        }

        // parset een accommodatiepagina zoals de scraper dat doet
        private static AccommodationDetails ParseHtml(string html)
        {
            return HTMLParser.Parse(html, "test", CheckIn, CheckOut, 1, 0, 0);
        }

        // de echte pagina, waarin bij de gegevens van de handelaar het testnummer als KVK-nummer is ingevuld
        private static AccommodationDetails ParseWithKvkNumber(string kvkNumber)
        {
            string html = LoadHtml().Replace(EmptyContactDetails, "\"contactDetails\":{\"registrationNumber\":\"" + kvkNumber + "\"}");
            return ParseHtml(html);
        }

        // de echte pagina, waarin het testnummer als registratienummer is ingevuld
        private static AccommodationDetails ParseWithRegistrationNumber(string registrationNumber)
        {
            string html = LoadHtml().Replace(EmptyLicenseNumbers, "\"numbers\":[\"" + registrationNumber + "\"]");
            return ParseHtml(html);
        }

        // UT-04: "Een fout die het platform raakt (zoals 404, blokkade of database onbereikbaar) stopt het platform"
        // een pagina waarop Booking.com de request als robot ziet, geeft een blokkade die het platform stopt (zie ScrapeErrorClassifierTests)
        [Fact]
        [Trait("Testcase", "UT-04")]
        public void UT04_Booking_RobotPage_ThrowsBlocked()
        {
            // arrange
            string html = LoadHtml().Replace("\\\"isRobot\\\":false", "\\\"isRobot\\\":true");

            // act en assert
            Assert.Throws<BlockedException>(() => ParseHtml(html));
        }


        // UT-11: "Alleen een KVK-nummer van precies 8 cijfers wordt opgeslagen."
        // de echte pagina heeft geen KVK- en geen registratienummer, dus beide blijven leeg
        [Fact]
        [Trait("Testcase", "UT-11")]
        public void UT11_Booking_RealPage_NoNumbers()
        {
            // act
            AccommodationDetails details = ParseHtml(LoadHtml());

            // assert
            Assert.Null(details.KvkNumber);
            Assert.Null(details.RegistrationNumber);
        }

        // UT-11: "Alleen een KVK-nummer van precies 8 cijfers wordt opgeslagen."
        // een nummer van precies 8 cijfers wordt opgeslagen, ook als er een spatie in staat
        [Theory]
        [Trait("Testcase", "UT-11")]
        [InlineData("12345678")]
        [InlineData("1234 5678")] // Booking.com haalt spaties weg vóór de controle
        public void UT11_Booking_KvkNumberWithEightDigits_Stored(string kvkNumber)
        {
            // act
            AccommodationDetails details = ParseWithKvkNumber(kvkNumber);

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
        public void UT11_Booking_InvalidKvkNumber_NotStored(string kvkNumber)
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
        public void UT11_Booking_RegistrationNumber_Normalized()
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
        public void UT11_Booking_InvalidRegistrationNumber_NotStored(string registrationNumber)
        {
            // act
            AccommodationDetails details = ParseWithRegistrationNumber(registrationNumber);

            // assert
            Assert.Null(details.RegistrationNumber);
        }

        // UT-13: "Een kamer zonder aanbieding heeft geen prijs"
        // de echte pagina heeft 11 kamers maar geen aanbiedingen, dus geen enkele kamer heeft een prijs
        [Fact]
        [Trait("Testcase", "UT-13")]
        public void UT13_Booking_RealPage_RoomsWithoutOffer_NoPrice()
        {
            // act
            AccommodationDetails details = ParseHtml(LoadHtml());

            // assert
            Assert.Equal(11, details.Rooms.Count);
            Assert.All(details.Rooms, room => Assert.Null(room.TotalPrice));
        }

        // UT-13: "Bij Booking.com wordt per kamer de goedkoopste aanbieding gekozen."
        // kamer 2 heeft de goedkoopste aanbieding van de pagina, die mag niet bij kamer 1 terechtkomen
        [Fact]
        [Trait("Testcase", "UT-13")]
        public void UT13_Booking_CheapestOfferPerRoom()
        {
            // act
            AccommodationDetails details = ParseWithOffers(
                new TestOffer("1_a", 150.00m, "null"),
                new TestOffer("1_b", 120.00m, "null"),
                new TestOffer("2_a", 90.00m, "null"));

            // assert
            Assert.Equal(120.00m, details.Rooms.Single(r => r.SourceRoomId == "1").TotalPrice);
            Assert.Equal(90.00m, details.Rooms.Single(r => r.SourceRoomId == "2").TotalPrice);
        }

        // UT-13: "Een kamer zonder aanbieding heeft geen prijs"
        // alleen kamer 1 heeft een aanbieding, kamer 2 blijft zonder prijs
        [Fact]
        [Trait("Testcase", "UT-13")]
        public void UT13_Booking_RoomWithoutOffer_NoPrice()
        {
            // act
            AccommodationDetails details = ParseWithOffers(new TestOffer("1_a", 150.00m, "null"));

            // assert
            RoomDetails room = details.Rooms.Single(r => r.SourceRoomId == "2");
            Assert.Null(room.TotalPrice);
            Assert.Null(room.TaxIncluded);
            Assert.Null(room.TaxAmount);
        }

        // UT-13: "De toeristenbelasting wordt herkend als inbegrepen of apart."
        // toeristenbelasting bij de inbegrepen belastingen, naast BTW
        [Fact]
        [Trait("Testcase", "UT-13")]
        public void UT13_Booking_TouristTaxIncluded()
        {
            // act
            AccommodationDetails details = ParseWithOffers(new TestOffer("1_a", 150.00m,
                ChargesIncluded(ChargeLine("BTW", 12.39m), ChargeLine("Toeristenbelasting", 7.50m))));

            // assert
            RoomDetails room = details.Rooms.Single(r => r.SourceRoomId == "1");
            Assert.True(room.TaxIncluded);
            Assert.Equal(7.50m, room.TaxAmount);
        }

        // UT-13: "De toeristenbelasting wordt herkend als inbegrepen of apart."
        // toeristenbelasting die apart betaald wordt
        [Fact]
        [Trait("Testcase", "UT-13")]
        public void UT13_Booking_TouristTaxExcluded()
        {
            // act
            AccommodationDetails details = ParseWithOffers(new TestOffer("1_a", 150.00m,
                ChargesExcluded(ChargeLine("12,5% Toeristenbelasting", 16.67m))));

            // assert
            RoomDetails room = details.Rooms.Single(r => r.SourceRoomId == "1");
            Assert.False(room.TaxIncluded);
            Assert.Equal(16.67m, room.TaxAmount);
        }

        // UT-13: "De toeristenbelasting wordt herkend als inbegrepen of apart."
        // alleen BTW inbegrepen: er zit wel belasting in de prijs, maar geen bedrag voor toeristenbelasting
        [Fact]
        [Trait("Testcase", "UT-13")]
        public void UT13_Booking_OnlyVatIncluded_NoTouristTaxAmount()
        {
            // act
            AccommodationDetails details = ParseWithOffers(new TestOffer("1_a", 150.00m,
                ChargesIncluded(ChargeLine("BTW", 12.39m))));

            // assert
            RoomDetails room = details.Rooms.Single(r => r.SourceRoomId == "1");
            Assert.True(room.TaxIncluded);
            Assert.Null(room.TaxAmount);
        }

        // UT-13: "De toeristenbelasting wordt herkend als inbegrepen of apart."
        // zonder belastinginformatie is niet bekend of er belasting in de prijs zit
        [Fact]
        [Trait("Testcase", "UT-13")]
        public void UT13_Booking_NoTaxInformation_TaxUnknown()
        {
            // act
            AccommodationDetails details = ParseWithOffers(new TestOffer("1_a", 150.00m, "null"));

            // assert
            RoomDetails room = details.Rooms.Single(r => r.SourceRoomId == "1");
            Assert.Equal(150.00m, room.TotalPrice);
            Assert.Null(room.TaxIncluded);
            Assert.Null(room.TaxAmount);
        }
    }
}