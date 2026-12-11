namespace Toeristenscraper.Analytics.DTOs
{
    // FR-15 regionale vergelijking: de bezettingsgraad per gebied (3 verschillende niveaus mogelijk), op basis van x aantal accommodaties
    public class RegionOccupancyDTO
    {
        public string RegionName { get; set; } = string.Empty;
        public string? Municipality { get; set; } // alleen gevuld bij opdelen per woonplaats, omdat woonplaatsnamen niet uniek zijn
        public int PlatformId { get; set; }
        public int AccommodationCount { get; set; }
        public int OccupiedDays { get; set; } // som van de geobserveerde bezette nachten 
        public decimal? OccupancyRate { get; set; }
    }
}
