namespace Toeristenscraper.Analytics.DTOs
{
    // FR-14 bezettingsgraad
    public class TotalOccupancyDTO
    {
        public decimal? OccupancyRate { get; set; } // null als er geen data is
        public int OccupiedDays { get; set; } // som van de geobserveerde bezette nachten 
        public int AccommodationCount { get; set; } // aantal accommodaties inbegrepen in de bezettingsberekening
        public decimal? AverageObservedDays { get; set; } // gemiddeld aantal geobserveerde dagen per accommodatie, null als er geen data is
    }
}
