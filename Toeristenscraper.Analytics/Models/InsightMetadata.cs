using System.Reflection;
using Toeristenscraper.Analytics.DTOs;

namespace Toeristenscraper.Analytics.Models
{
    // herleidbaarheid van een inzicht: het gebruikte filter, de gebruikte scrapedagen, het tijdstip van berekenen en de applicatieversie
    public class InsightMetadata
    {
        public InsightMetadata(InsightFilter filter, List<AccommodationDayCountDTO> dayCounts, int observationOffsetDays)
        {
            Filter = filter;
            ObservationOffsetDays = observationOffsetDays;
            CalculatedAt = DateTime.Now;

            if (dayCounts.Count > 0)
            {
                FirstScrapingDate = dayCounts.Min(d => d.FirstScrapingDate);
                LastScrapingDate = dayCounts.Max(d => d.LastScrapingDate);
            }

            AssemblyInformationalVersionAttribute? applicationVersion =  typeof(InsightMetadata).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            if (applicationVersion != null)
            {
                ApplicationVersion = applicationVersion.InformationalVersion;
            }
        }

        public InsightFilter Filter { get; set; }
        public DateOnly? FirstScrapingDate { get; set; } = null;
        public DateOnly? LastScrapingDate { get; set; } = null;
        public int ObservationOffsetDays { get; set; } // observatiemoment waarmee berekend is: aantal dagen vóór de nacht
        public DateTime CalculatedAt { get; set; }
        public string? ApplicationVersion { get; set; } = "Onbekend";


    }
}
