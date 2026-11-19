using System.ComponentModel.DataAnnotations;

namespace Toeristenscraper.Analytics.Models
{
    // class voor de meegegeven filter instellingen door de eindgebruiker, waarmee inzichten berekent worden
    public class InsightFilter
    {
        public int? PlatformId { get; set; } // optionele filter om inzichten per platform op te vragen (null = alle platforms)
        public RegionLevel RegionLevel { get; set; } = RegionLevel.Municipality; // op welk niveau RegionName staat, alleen gebruikt als RegionName is ingevuld
        public string? RegionName { get; set; } // optionele filter om alleen een specifiek gebied op te vragen binnen het gekozen gebiedsniveau (bijv Heerlen bij RegionLevel City), null = alle gebieden binnen het RegionLevel
        public RegionLevel GroupByRegionLevel { get; set; } = RegionLevel.Municipality; // filter om data over de verschillende secties binnen het gekozen gebiedsniveau te tonen (bijv alle gescrapete gemeenten binnen Limburg, of alle gescrapete woonplaatsen binnen gemeente Heerlen)
        public DateOnly FromDate { get; set; } // vanaf welke datum het inzicht berekent moet worden
        public DateOnly ToDate { get; set; } // tot welke datum het inzicht berekent moet worden
    }

    public enum RegionLevel {
        [Display(Name = "Woonplaats")] City = 1,
        [Display(Name = "Gemeente")] Municipality = 2,
        [Display(Name = "Provincie")] Province = 3
    }
}





