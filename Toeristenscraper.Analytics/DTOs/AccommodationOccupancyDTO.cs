using System;
using System.Collections.Generic;
using System.Text;

namespace Toeristenscraper.Analytics.DTOs
{
    // bezettingsgraad en bezette nachten van 1 accommodatie over de hele periode
    public class AccommodationOccupancyDTO
    {
        public int PlatformId { get; set; }
        public string SourceId { get; set; } = string.Empty;
        public decimal OccupancyRate { get; set; } 
        public int OccupiedDays { get; set; }
    }
}
