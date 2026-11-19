namespace Toeristenscraper.Analytics.DTOs
{
    // een DTO voor de basisquery die gebruikt zal worden om alle drie de kerninzichten te berekenen.
    public class AccommodationDayCountDTO // dagtelling van 1 accommodatie in 1 maand (geobserveerde en bezette dagen), de basis waar OccupancyCalculator de inzichten mee berekent
    {
        public int PlatformId { get; set; }
        public string SourceId { get; set; } = string.Empty;
        public string? City { get; set; }
        public string? Municipality { get; set; }
        public string? Province { get; set; } 
        public int Year { get; set; }
        public int Month { get; set; }
        public int ObservedDays { get; set; }
        public int OccupiedDays { get; set; }
        public DateOnly FirstScrapingDate { get; set; } 
        public DateOnly LastScrapingDate { get; set; } 
    }
}

