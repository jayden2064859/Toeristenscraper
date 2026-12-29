using Toeristenscraper.Analytics.DTOs;
using Toeristenscraper.Analytics.Models;

namespace Toeristenscraper.Analytics.Calculations
{
    public static class OccupancyCalculator
    {
        // gemiddelde bezettingsgraad over alle accommodaties in de selectie
        public static TotalOccupancyDTO CalculateTotal(List<AccommodationDayCountDTO> dayCounts)
        {
            // 1. maanden per accommodatie samenvoegen, zodat elke accommodatie 1 keer telt
            List<AccommodationDayCountDTO> perAccommodation = SumPerAccommodation(dayCounts);

            TotalOccupancyDTO occupancyResult = new TotalOccupancyDTO
            {
                AccommodationCount = perAccommodation.Count,
                OccupiedDays = perAccommodation.Sum(a => a.OccupiedDays) // som van aantal bezette nachten van elke accommodatie optellen, zodat het aantal overnachtingen getoond kan worden 
            };

            // 2. alleen een gemiddelde berekenen als er accommodaties zijn (anders blijft OccupancyRate null)
            if (perAccommodation.Count > 0)
            {
                decimal total = 0;
                foreach (AccommodationDayCountDTO accommodation in perAccommodation)
                {
                    total += GetOccupancy(accommodation); // bezettingsgraad per accommodatie optellen
                }
                occupancyResult.OccupancyRate = total / perAccommodation.Count; // gemiddelde per accommodatie
                occupancyResult.AverageObservedDays = (decimal)perAccommodation.Sum(a => a.ObservedDays) / perAccommodation.Count;
            }

            return occupancyResult;

        }

        public static List<RegionOccupancyDTO> CalculatePerRegion(List<AccommodationDayCountDTO> dayCounts, RegionLevel groupByRegionLevel)
        {
            // 1. maanden per accommodatie samenvoegen, zodat elke accommodatie 1 keer telt
            List<AccommodationDayCountDTO> perAccommodation = SumPerAccommodation(dayCounts);

            // 2. per gebied groeperen 
            // bij woonplaatsen telt de gemeente mee in de groep, zodat gelijknamige woonplaatsen (bijv Oosterend op Texel en op Terschelling) apart blijven
            List<RegionOccupancyDTO> results = perAccommodation
                .GroupBy(a => new
                {
                    RegionName = GetRegionName(a, groupByRegionLevel),
                    Municipality = groupByRegionLevel == RegionLevel.City ? a.Municipality : null
                   
                })
                .Select(g => new RegionOccupancyDTO
                {
                    RegionName = g.Key.RegionName,
                    Municipality = g.Key.Municipality,
                    AccommodationCount = g.Count(),
                    OccupiedDays = g.Sum(a => a.OccupiedDays),
                    OccupancyRate = g.Average(a => GetOccupancy(a))
                })
                .OrderBy(r => r.RegionName)
                .ThenBy(r => r.Municipality)
                .ToList();

            return results;
        }

        // seizoenspatronen: per maand de gemiddelde bezettingsgraad, elke accommodatie telt per maand één keer
        public static List<MonthOccupancyDTO> CalculatePerMonth(List<AccommodationDayCountDTO> dayCounts)
        {
            // eerst per accommodatie per maand optellen, zodat een accommodatie met versies in verschillende gebieden in één maand maar één keer telt
            List<AccommodationDayCountDTO> perAccommodation = dayCounts
                .GroupBy(r => new { r.PlatformId, r.SourceId, r.Year, r.Month })
                .Select(g => new AccommodationDayCountDTO
                {
                    PlatformId = g.Key.PlatformId,
                    SourceId = g.Key.SourceId,
                    Year = g.Key.Year,
                    Month = g.Key.Month,
                    ObservedDays = g.Sum(r => r.ObservedDays),
                    OccupiedDays = g.Sum(r => r.OccupiedDays)
                })
                .ToList();

            List<MonthOccupancyDTO> results = perAccommodation
                .GroupBy(r => new { r.Year, r.Month })
                .Select(g => new MonthOccupancyDTO
                {
                    Year = g.Key.Year,
                    Month = g.Key.Month,
                    AccommodationCount = g.Count(),
                    OccupiedDays = g.Sum(r => r.OccupiedDays),
                    OccupancyRate = g.Average(r => GetOccupancy(r))
                })
                .OrderBy(m => m.Year)
                .ThenBy(m => m.Month)
                .ToList();
            return results;
        }

        // bezettingsgraad van één rij: één maand, of na SumPerAccommodation de hele periode
        private static decimal GetOccupancy(AccommodationDayCountDTO row)
        {
            decimal occupancyRate = (decimal)row.OccupiedDays / row.ObservedDays;
            return occupancyRate;
        }

        // gebiedsnaam op het gekozen niveau, of "Onbekend" als er geen gebied aan de listing is gekoppeld
        private static string GetRegionName(AccommodationDayCountDTO row, RegionLevel level)
        {
            string? regionName;
            if (level == RegionLevel.City)
            {
                regionName = row.City;
            }
            else if (level == RegionLevel.Municipality)
            {
                regionName = row.Municipality;
            }
            else
            {
                regionName = row.Province;
            }

            if (regionName == null)
            {
                return "Onbekend";
            }
            return regionName;
        }

        // methode om de maanden van 1 accommodatie samenvoegen tot 1 rij. Bij het totaal en per gebied telt elke accommodatie hiermee dan 1 keer.
        private static List<AccommodationDayCountDTO> SumPerAccommodation(List<AccommodationDayCountDTO> dayCounts)
        {
            List<AccommodationDayCountDTO> perAccommodation = dayCounts
                .GroupBy(r => new { r.PlatformId, r.SourceId }) // alle maanden van 1 accommodatie in 1 groep
                .Select(g => new AccommodationDayCountDTO // 'g' is de groep met alle maandrijen van 1 accommodatie
                {
                    PlatformId = g.Key.PlatformId,
                    SourceId = g.Key.SourceId,
                    City = g.First().City, // alle rijen van dezelfde accommodatie hebben hetzelfde gebied
                    Municipality = g.First().Municipality,
                    Province = g.First().Province,
                    ObservedDays = g.Sum(r => r.ObservedDays), // dagen van alle maanden opgeteld
                    OccupiedDays = g.Sum(r => r.OccupiedDays),
                    FirstScrapingDate = g.Min(r => r.FirstScrapingDate),
                    LastScrapingDate = g.Max(r => r.LastScrapingDate)
                })
                .ToList();

            return perAccommodation;
        }

        // bezettingsgraad en bezette nachten per accommodatie over de hele periode, voor de bolletjes op de kaart
        public static List<AccommodationOccupancyDTO> CalculateOccupancyPerAccommodation(List<AccommodationDayCountDTO> dayCounts)
        {
            List<AccommodationOccupancyDTO> results = SumPerAccommodation(dayCounts)
                .Select(a => new AccommodationOccupancyDTO
                {
                    PlatformId = a.PlatformId,
                    SourceId = a.SourceId,
                    OccupancyRate = GetOccupancy(a),
                    OccupiedDays = a.OccupiedDays
                })
                .ToList();
            return results;
        }

    }
}


