using Toeristenscraper.Analytics.Models;
using Toeristenscraper.Analytics.Calculations;
using Toeristenscraper.Analytics.DTOs;

namespace Toeristenscraper.Tests.Unit.Analytics
{
    public class OccupancyCalculatorTests
    {
        // maakt een maandrij voor één accommodatie zodat het gebruikt kan worden in de tests
        private static AccommodationDayCountDTO CreateRow(int platformId, string sourceId, int month, int observedDays, int occupiedDays)
        {
            AccommodationDayCountDTO row = new AccommodationDayCountDTO();
            row.PlatformId = platformId;
            row.SourceId = sourceId;
            row.Year = 2026;
            row.Month = month;
            row.ObservedDays = observedDays;
            row.OccupiedDays = occupiedDays;
            return row;
        }

        // maakt een maandrij voor één accommodatie met een gebiedsindeling, voor de berekening per gebied
        private static AccommodationDayCountDTO CreateRegionRow(string sourceId, string? city, string? municipality, int observedDays, int occupiedDays)
        {
            AccommodationDayCountDTO row = CreateRow(1, sourceId, 12, observedDays, occupiedDays);
            row.City = city;
            row.Municipality = municipality;
            row.Province = "Limburg";
            return row;
        }

        // UT-01: "De bezettingsgraad is het gemiddelde per accommodatie."
        [Fact]
        [Trait("Testcase", "UT-01")]
        public void UT01_CalculateTotal_AveragesPerAccommodation()
        {
            // arrange
            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();
            dayCounts.Add(CreateRow(1, "A", 12, 1, 1)); // 100% bezetting, 1 nacht geobserveerd
            dayCounts.Add(CreateRow(1, "B", 12, 9, 0)); // 0% bezetting, 9 nachten geobserveerd

            // act
            TotalOccupancyDTO result = OccupancyCalculator.CalculateTotal(dayCounts);


            // assert
            decimal? expectedRate = 0.5m; // (100% + 0%) / 2, en niet 1 van 10 nachten (10%)
            Assert.Equal(expectedRate, result.OccupancyRate);
            Assert.Equal(2, result.AccommodationCount);
            Assert.Equal(1, result.OccupiedDays);
        }

        // UT-01: "Een accommodatie telt één keer mee, ook als het over meerdere maanden loopt of de hele periode bezet is."
        [Fact]
        [Trait("Testcase", "UT-01")]
        public void UT01_CalculateTotal_CountsAccommodationOnceOverMultipleMonths()
        {
            // arrange
            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();
            dayCounts.Add(CreateRow(1, "A", 11, 10, 2));
            dayCounts.Add(CreateRow(1, "A", 12, 20, 10));

            // act
            TotalOccupancyDTO result = OccupancyCalculator.CalculateTotal(dayCounts);

            // assert
            decimal? expectedRate = 0.4m; // 12 van 30 nachten, en niet het gemiddelde van de maanden (35%)
            Assert.Equal(expectedRate, result.OccupancyRate);
            Assert.Equal(1, result.AccommodationCount);

        }

        // een accommodatie die de hele periode niet beschikbaar is, telt mee voor de bezettingsgraad (BR-22)
        [Fact]
        [Trait("Testcase", "UT-01")]
        public void UT01_CalculateTotal_IncludesFullyOccupiedAccommodation()
        {
            // arrange
            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();
            dayCounts.Add(CreateRow(1, "A", 12, 10, 10));  // 100% bezetting, de hele periode niet beschikbaar
            dayCounts.Add(CreateRow(1, "B", 12, 10, 0)); // 0% bezetting

            // act
            TotalOccupancyDTO result = OccupancyCalculator.CalculateTotal(dayCounts);

            // assert 
            decimal? expectedRate = 0.5m; // (100% + 0%) / 2, dus A is niet weggelaten
            Assert.Equal(expectedRate, result.OccupancyRate);
            Assert.Equal(2, result.AccommodationCount);
        }

        // de bezettingsgraad per accommodatie voor de bolletjes op de kaart: één rij per accommodatie, met alle maanden samen
        [Fact]
        [Trait("Testcase", "UT-01")]
        public void UT01_CalculateOccupancyPerAccommodation_OneRowPerAccommodation()
        {
            // arrange
            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();
            dayCounts.Add(CreateRow(1, "A", 11, 10, 2));
            dayCounts.Add(CreateRow(1, "A", 12, 20, 10));
            dayCounts.Add(CreateRow(2, "A", 12, 10, 10)); // hetzelfde bron-id op een ander platform, de hele periode bezet

            // act
            List<AccommodationOccupancyDTO> result = OccupancyCalculator.CalculateOccupancyPerAccommodation(dayCounts);

            // assert
            Assert.Equal(2, result.Count);
            AccommodationOccupancyDTO platform1 = result.Single(r => r.PlatformId == 1);
            AccommodationOccupancyDTO platform2 = result.Single(r => r.PlatformId == 2);
            Assert.Equal(0.4m, platform1.OccupancyRate); // 12 van 30 nachten
            Assert.Equal(12, platform1.OccupiedDays);
            Assert.Equal(1m, platform2.OccupancyRate);
        }

        // UT-01: "Hetzelfde bron-id op twee platforms telt als twee accommodaties."
        [Fact]
        [Trait("Testcase", "UT-01")]
        public void UT01_CalculateTotal_SameSourceIdOnTwoPlatformsCountsTwice()
        {
            // arrange
            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();
            dayCounts.Add(CreateRow(1, "123", 12, 10, 5));
            dayCounts.Add(CreateRow(2, "123", 12, 10, 5));

            // act
            TotalOccupancyDTO result = OccupancyCalculator.CalculateTotal(dayCounts);

            // assert 
            Assert.Equal(2, result.AccommodationCount); // niet samengevoegd tot 1 accommodatie
        }

        // UT-01: "Zonder accommodaties is de uitkomst leeg, zonder fout."
        [Fact]
        [Trait("Testcase", "UT-01")]
        public void UT01_CalculateTotal_EmptyInput_ReturnsEmptyRate()
        {
            // arrange
            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();

            // act
            TotalOccupancyDTO result = OccupancyCalculator.CalculateTotal(dayCounts);

            // assert
            Assert.Null(result.OccupancyRate); // leeg in plaats van 0%, en geen deling door nul
            Assert.Equal(0, result.AccommodationCount);
            Assert.Equal(0, result.OccupiedDays);
        }

        // UT-02: "Elk gebied krijgt een eigen rij met het juiste aantal en de juiste bezettingsgraad."
        [Fact]
        [Trait("Testcase", "UT-02")]
        public void UT02_CalculatePerRegion_GroupsPerMunicipality()
        {
            // arrange
            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();
            dayCounts.Add(CreateRegionRow("A", "Maastricht", "Maastricht", 10, 2)); // 20%
            dayCounts.Add(CreateRegionRow("B", "Maastricht", "Maastricht", 10, 4)); // 40%
            dayCounts.Add(CreateRegionRow("C", "Venlo", "Venlo", 10, 6)); // 60%

            // act
            List<RegionOccupancyDTO> result = OccupancyCalculator.CalculatePerRegion(dayCounts, RegionLevel.Municipality);

            // assert
            Assert.Equal(2, result.Count);
            RegionOccupancyDTO maastricht = result.Single(r => r.RegionName == "Maastricht");
            RegionOccupancyDTO venlo = result.Single(r => r.RegionName == "Venlo");
            decimal? expectedMaastricht = 0.3m; // (20% + 40%) / 2
            decimal? expectedVenlo = 0.6m;
            Assert.Equal(2, maastricht.AccommodationCount);
            Assert.Equal(expectedMaastricht, maastricht.OccupancyRate);
            Assert.Equal(1, venlo.AccommodationCount);
            Assert.Equal(expectedVenlo, venlo.OccupancyRate);
        }

        [Fact]
        [Trait("Testcase", "UT-02")]
        public void UT02_CalculatePerRegion_GroupsPerProvince()
        {
            // arrange
            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();
            dayCounts.Add(CreateRegionRow("A", "Maastricht", "Maastricht", 10, 2)); // beide in Limburg
            dayCounts.Add(CreateRegionRow("B", "Venlo", "Venlo", 10, 6));

            // act
            List<RegionOccupancyDTO> result = OccupancyCalculator.CalculatePerRegion(dayCounts, RegionLevel.Province);

            // assert
            Assert.Single(result);
            decimal? expectedRate = 0.4m; // (20% + 60%) / 2
            Assert.Equal("Limburg", result[0].RegionName);
            Assert.Equal(2, result[0].AccommodationCount);
            Assert.Equal(expectedRate, result[0].OccupancyRate);
        }

        // UT-02: "Gelijknamige woonplaatsen in verschillende gemeenten staan apart."
        [Fact]
        [Trait("Testcase", "UT-02")]
        public void UT02_CalculatePerRegion_KeepsSameCityNamesInDifferentMunicipalitiesApart()
        {
            // arrange
            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();
            dayCounts.Add(CreateRegionRow("A", "Oosterend", "Texel", 10, 2));
            dayCounts.Add(CreateRegionRow("B", "Oosterend", "Terschelling", 10, 8));

            // act
            List<RegionOccupancyDTO> result = OccupancyCalculator.CalculatePerRegion(dayCounts, RegionLevel.City);

            // assert
            Assert.Equal(2, result.Count); // niet samengevoegd tot 1 rij Oosterend
            Assert.Contains(result, r => r.RegionName == "Oosterend" && r.Municipality == "Texel");
            Assert.Contains(result, r => r.RegionName == "Oosterend" && r.Municipality == "Terschelling");
        }

        // UT-02: "Accommodaties zonder gebied staan onder 'Onbekend'"
        [Fact]
        [Trait("Testcase", "UT-02")]
        public void UT02_CalculatePerRegion_AccommodationWithoutRegionIsUnknown()
        {
            // arrange
            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();
            dayCounts.Add(CreateRegionRow("A", null, null, 10, 5)); // coördinaten in geen enkel gebied

            // act
            List<RegionOccupancyDTO> result = OccupancyCalculator.CalculatePerRegion(dayCounts, RegionLevel.Municipality);

            // assert
            Assert.Single(result);
            Assert.Equal("Onbekend", result[0].RegionName);
        }

        // UT-03: "Elke maand krijgt een eigen rij met het juiste aantal en de juiste bezettingsgraad, op volgorde"
        [Fact]
        [Trait("Testcase", "UT-03")]
        public void UT03_CalculatePerMonth_AveragesPerMonth()
        {
            // arrange
            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();
            dayCounts.Add(CreateRow(1, "A", 11, 10, 5)); // november 50%
            dayCounts.Add(CreateRow(1, "A", 12, 10, 2)); // december 20%
            dayCounts.Add(CreateRow(1, "B", 12, 10, 6)); // december 60%

            // act
            List<MonthOccupancyDTO> result = OccupancyCalculator.CalculatePerMonth(dayCounts);

            // assert
            Assert.Equal(2, result.Count);
            decimal? expectedNovember = 0.5m;
            decimal? expectedDecember = 0.4m; // (20% + 60%) / 2
            Assert.Equal(11, result[0].Month);
            Assert.Equal(1, result[0].AccommodationCount);
            Assert.Equal(expectedNovember, result[0].OccupancyRate);
            Assert.Equal(12, result[1].Month);
            Assert.Equal(2, result[1].AccommodationCount);
            Assert.Equal(expectedDecember, result[1].OccupancyRate);
        }

        // maanden staan op volgorde, ook over de jaargrens heen
        [Fact]
        [Trait("Testcase", "UT-03")]
        public void UT03_CalculatePerMonth_OrdersMonthsAcrossYearBoundary()
        {
            // arrange
            AccommodationDayCountDTO january = CreateRow(1, "A", 1, 10, 5);
            january.Year = 2027;
            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();
            dayCounts.Add(january); // januari 2027 bewust als eerste in de lijst
            dayCounts.Add(CreateRow(1, "A", 12, 10, 5)); // december 2026

            // act
            List<MonthOccupancyDTO> result = OccupancyCalculator.CalculatePerMonth(dayCounts);

            // assert
            Assert.Equal(2026, result[0].Year); // december 2026 komt vóór januari 2027
            Assert.Equal(12, result[0].Month);
            Assert.Equal(2027, result[1].Year);
            Assert.Equal(1, result[1].Month);
        }

        // een accommodatie met twee versies in verschillende woonplaatsen in dezelfde maand telt in die maand één keer
        [Fact]
        [Trait("Testcase", "UT-03")]
        public void UT03_CalculatePerMonth_AccommodationInTwoCitiesCountsOnce()
        {
            // arrange
            List<AccommodationDayCountDTO> dayCounts = new List<AccommodationDayCountDTO>();
            dayCounts.Add(CreateRegionRow("A", "Oosterend", "Texel", 5, 0));  // december, eerste versie
            dayCounts.Add(CreateRegionRow("A", "Den Burg", "Texel", 15, 15)); // december, nieuwe versie met andere coördinaten

            // act
            List<MonthOccupancyDTO> result = OccupancyCalculator.CalculatePerMonth(dayCounts);

            // assert
            Assert.Single(result);
            Assert.Equal(1, result[0].AccommodationCount);
            Assert.Equal(0.75m, result[0].OccupancyRate); // 15 van 20 nachten
        }
    }
}
