namespace Toeristenscraper.Analytics.DTOs
{
    // FR-16 seizoenspatronen: de bezettingsgraad per maand, op basis van x aantal accommodaties. 
    public class MonthOccupancyDTO
    {
        public int Year { get; set; }
        public int Month { get; set; }
        public int OccupiedDays { get; set; } // som van de geobserveerde bezette nachten 
        public int AccommodationCount { get; set; }
        public decimal? OccupancyRate { get; set; }
    }
}
