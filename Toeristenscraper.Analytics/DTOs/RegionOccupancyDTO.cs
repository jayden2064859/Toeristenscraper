namespace Toeristenscraper.Analytics.DTOs
{
    // FR-15 regionale vergelijking: de bezettingsgraad per gebied (3 verschillende niveaus mogelijk), op basis van x aantal accommodaties
    public class RegionOccupancyDTO
    {
        public string RegionName { get; set; } = string.Empty; 
        public int PlatformId { get; set; }
        public int AccommodationCount { get; set; }
        public decimal? OccupancyRate { get; set; }
    }
}
