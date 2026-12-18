using System;
using System.Collections.Generic;
using System.Text;
using NetTopologySuite.Geometries;

namespace Toeristenscraper.Analytics.DTOs
{
    // locatie van 1 versie van een listing, voor de bolletjes op de kaart (Toeristenscraper.Web)
    public class AccommodationPointDTO
    {
        public int PlatformId { get; set; }
        public string SourceId { get; set; } = string.Empty;
        public string? URL { get; set; } = string.Empty;
        public string? Title { get; set; } = string.Empty;
        public int? ReviewCount { get; set; }
        public decimal? AverageReviewScore { get; set; }
        public string? City { get; set; }
        public string? Address { get; set; }
        public string? KVKNumber { get; set; }
        public string? RegistrationNumber { get; set; }
        public DateOnly ScrapingDate { get; set; } // om per listing de laatste versie te kiezen
        public Point Coordinates { get; set; } = null!; // het punt zoals het in de database staat

        // breedte- en lengtegraad worden in C# uitgelezen, want PostGIS kan dat niet op een geography kolom
        public double Latitude
        {
            get { return Coordinates.Y; }
        }

        public double Longitude
        {
            get { return Coordinates.X; }
        }
        public bool IsExactLocation { get; set; }
    }
}
