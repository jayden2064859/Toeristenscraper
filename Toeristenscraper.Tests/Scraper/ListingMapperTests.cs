using System;
using System.Collections.Generic;
using System.Text;
using Toeristenscraper.Data.Entities;
using Toeristenscraper.Scraper.Storage;
using NetTopologySuite.Geometries;

namespace Toeristenscraper.Tests.Scraper
{
    public class ListingMapperTests
    {
        // twee datums aanmaken (vandaag en gisteren) voor de onderstaande UT-07 tests
        private static readonly DateOnly Yesterday = new DateOnly(2026, 12, 27);
        private static readonly DateOnly Today = new DateOnly(2026, 12, 28);

        // hulpmethode die een volledig gevulde listing aanmaakt en teruggeeft
        private static AccommodationListing CreateListing(DateOnly scrapingDate) 
        {
            AccommodationListing newListing = new AccommodationListing 
            {
                SourceId = "1",
                PlatformId = 1,
                Title = "TestListing",
                KVKNumber = "12345678",
                AccommodationType = "Hotel",
                Coordinates = new Point(5.69, 50.85) { SRID = 4326 },
                IsExactLocation = true,
                City = "Maastricht",
                Municipality = "Maastricht",
                Province = "Limburg",
                Address = "Kerkstraat 12",
                StarClassification = 4,
                Superhost = false,
                URL = "https://test.nl/1",
                ScrapingDate = scrapingDate
            };
            return newListing;
        }

        // UT-07: "Alleen een andere scrapedatum geeft geen nieuwe versie" 
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_DifferentScrapingDate_DoesNotTreatListingAsChanged()
        {
            // arrange
            // 2 listings aanmaken met beide identieke inhoudelijke waarden. alleen verschillende scrapedatums worden als argument meegegeven
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);

            // act 
            // HasListingChanged van ListingMapper.cs gebruiken om te controleren of een listing als gewijzigd wordt behandeld met alleen een andere scrapedatum
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.False(hasChanged);

        }

        // UT-07: "Inhoudelijke wijziging geeft een nieuwe versie"
        // een andere titel geeft een nieuwe versie
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_DifferentListingTitle_TreatsListingAsChanged()
        {
            // arrange
            // dezelfde twee listings als bovenstaande UT-07 test (waarvan alleen de scrapedatum anders is. wordt behandeld als een niet gewijzigde listing)
            // de laatst gescrapete versie van de listing handmatig een nieuwe titel geven om te controleren of dat wel als gewijzigd wordt behandeld
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            sameListingScrapedToday.Title = "New Title";

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.True(hasChanged);
        }

        // andere coordinaten geeft een nieuwe versie
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_DifferentCoordinates_TreatsListingAsChanged()
        {
            // arrange
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            sameListingScrapedToday.Coordinates = new Point(5.70, 50.86) { SRID = 4326 }; // listingScrapedYesterday heeft waarde 5.69, 50.85

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.True(hasChanged);
        }

        // een voorheen leeg adresveld dat in de nieuwste scrape gevuld is, geeft een nieuwe versie
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_PreviouslyEmptyAddressField_ScrapedTodayWithValue_TreatsListingAsChanged()
        {
            // arrange
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            listingScrapedYesterday.Address = null; // adres van de eerst gescrapete versie handmatig op null. de nieuwste versie heeft wel een waarde bij adres

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.True(hasChanged);
        }

        // een ander type accommodatie geeft een nieuwe versie
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_DifferentAccommodationType_TreatsListingAsChanged()
        {
            // arrange
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            sameListingScrapedToday.AccommodationType = "Appartement";

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.True(hasChanged);
        }

        // een andere waarde voor exacte locatie geeft een nieuwe versie
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_DifferentIsExactLocation_TreatsListingAsChanged()
        {
            // arrange
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            sameListingScrapedToday.IsExactLocation = false;

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.True(hasChanged);
        }

        // een ander aantal sterren geeft een nieuwe versie
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_DifferentStarClassification_TreatsListingAsChanged()
        {
            // arrange
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            sameListingScrapedToday.StarClassification = 5;

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.True(hasChanged);
        }

        // een andere superhost-status geeft een nieuwe versie
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_DifferentSuperhost_TreatsListingAsChanged()
        {
            // arrange
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            sameListingScrapedToday.Superhost = true;

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.True(hasChanged);
        }

        // een andere URL geeft een nieuwe versie
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_DifferentUrl_TreatsListingAsChanged()
        {
            // arrange
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            sameListingScrapedToday.URL = "https://test.nl/2";

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.True(hasChanged);
        }

        // een ander KVK-nummer geeft een nieuwe versie
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_DifferentKvkNumber_TreatsListingAsChanged()
        {
            // arrange
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            sameListingScrapedToday.KVKNumber = "87654321";

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.True(hasChanged);
        }

        // een andere woonplaats geeft een nieuwe versie
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_DifferentCity_TreatsListingAsChanged()
        {
            // arrange
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            sameListingScrapedToday.City = "Valkenburg";

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.True(hasChanged);
        }

        // een andere gemeente geeft een nieuwe versie
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_DifferentMunicipality_TreatsListingAsChanged()
        {
            // arrange
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            sameListingScrapedToday.Municipality = "Valkenburg aan de Geul";

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.True(hasChanged);
        }

        // een andere provincie geeft een nieuwe versie
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_DifferentProvince_TreatsListingAsChanged()
        {
            // arrange
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            sameListingScrapedToday.Province = "Noord-Brabant";

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.True(hasChanged);
        }

        // dezelfde vestiging geeft geen nieuwe versie, ook al zit die bij de ene versie als id en bij de andere als object
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_SameEstablishment_DoesNotTreatListingAsChanged()
        {
            // arrange
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            listingScrapedYesterday.AccommodationEstablishmentId = 5; // zoals uit de database: alleen het id
            sameListingScrapedToday.AccommodationEstablishment = new AccommodationEstablishment { AccommodationEstablishmentId = 5, RegistrationNumber = "NLD0363ABCDEF0123456789" }; // zoals uit MapListing: het object

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.False(hasChanged);
        }

        // een andere vestiging geeft een nieuwe versie
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_DifferentEstablishment_TreatsListingAsChanged()
        {
            // arrange
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday);
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            listingScrapedYesterday.AccommodationEstablishmentId = 5;
            sameListingScrapedToday.AccommodationEstablishment = new AccommodationEstablishment { AccommodationEstablishmentId = 6, RegistrationNumber = "NLD0363ABCDEF0123456780" };

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.True(hasChanged);
        }

        // een listing die voor het eerst een registratienummer toont, krijgt een nieuwe versie (nieuwe vestiging, nog zonder id)
        [Fact]
        [Trait("Testcase", "UT-07")]
        public void UT07_FirstEstablishment_TreatsListingAsChanged()
        {
            // arrange
            AccommodationListing listingScrapedYesterday = CreateListing(Yesterday); // gisteren nog geen vestiging
            AccommodationListing sameListingScrapedToday = CreateListing(Today);
            sameListingScrapedToday.AccommodationEstablishment = new AccommodationEstablishment { RegistrationNumber = "NLD0363ABCDEF0123456789" }; // nieuw, nog niet opgeslagen

            // act
            bool hasChanged = ListingMapper.HasListingChanged(listingScrapedYesterday, sameListingScrapedToday);

            // assert
            Assert.True(hasChanged);
        }
    }
}

