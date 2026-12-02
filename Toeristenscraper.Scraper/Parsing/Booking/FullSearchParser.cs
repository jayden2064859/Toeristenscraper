using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Toeristenscraper.Scraper.Exceptions;
using Toeristenscraper.Scraper.Models;
using Toeristenscraper.Scraper.Parsing.Shared;
using Toeristenscraper.Scraper.SourceAbstraction.Booking;

namespace Toeristenscraper.Scraper.Parsing.Booking
{
    // haalt alle benodigde velden van het datamodel uit de FullSearch response 
    // leest nbResultsTotal en de resultaten uit, zet ze om naar DiscoveredAccommodation en vertaalt het accommodatietype met de gemappte enum waarde
    public record FullSearchPage(int NbResultsTotal, IReadOnlyList<DiscoveredAccommodation> Accommodations);
    public static class FullSearchParser
    {
        public static FullSearchPage Parse(JsonDocument doc)
        {


            if (doc.RootElement.TryGetProperty("errors", out JsonElement errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
            {
                string? message = GetJsonElementHelper.Get(errors[0], "message")?.GetString();
                throw new GraphQLErrorException("FullSearch: response contains GraphQL error: " + message);
            }

            // de search node ophalen, dit is de root van de resultaten
            JsonElement search = GetJsonElementHelper.Get(doc.RootElement, "data", "searchQueries", "search")
                 ?? throw new InvalidOperationException("FullSearch: missing required field inside JSON-response: data.searchQueries.search (contains the entire search results data)");

            // totaal aantal accommodaties ophalen
            int totalAccommodations = GetJsonElementHelper.Get(search, "pagination", "nbResultsTotal")?.GetInt32()
                ?? throw new InvalidOperationException("FullSearch: missing required field inside JSON-response: pagination.nbResultsTotal (needed to determine tile-splitting for subsequent scrapes)");

            // inhoud van de resultaten ophalen (hier staan alle accommodaties in) 
            JsonElement results = GetJsonElementHelper.Get(search, "results")
                ?? throw new InvalidOperationException("FullSearch: missing required field inside JSON-response: results (containing accommodation listings)");

            // lijst aanmaken waar alle accommodaties in komen te staan
            List<DiscoveredAccommodation> accommodations = new List<DiscoveredAccommodation>();

            // alle benodigde fields ophalen, wordt gebruikt om DiscoveredAccommodation instanties te maken
            foreach (JsonElement result in results.EnumerateArray())
            {
                // verplichte velden die nodig zijn voor subsequente API-operaties. Als een van deze twee ontbreekt, wordt de specifieke listing overgeslagen
                JsonElement? id = GetJsonElementHelper.Get(result, "basicPropertyData", "id"); // source-id
                JsonElement? pageName = GetJsonElementHelper.Get(result, "basicPropertyData", "pageName"); // pageName
                if (id == null || pageName == null)
                {
                    continue;
                }

                // title
                string? title = null;
                JsonElement? titleElement = GetJsonElementHelper.Get(result, "displayName", "text");
                if (titleElement != null)
                {
                    title = titleElement.Value.GetString();
                }

                // latitude
                double? latitude = null;
                JsonElement? latitudeElement = GetJsonElementHelper.Get(result, "basicPropertyData", "location", "latitude");
                if (latitudeElement != null)
                {
                    latitude = latitudeElement.Value.GetDouble();
                }

                // longitude
                double? longitude = null;
                JsonElement? longitudeElement = GetJsonElementHelper.Get(result, "basicPropertyData", "location", "longitude");
                if (longitudeElement != null)
                {
                    longitude = longitudeElement.Value.GetDouble();
                }

                // address
                string? address = null;
                JsonElement? addressElement = GetJsonElementHelper.Get(result, "basicPropertyData", "location", "address");
                
                // eerst checken of de address field uberhaupt aanwezig is voor de listing
                if (addressElement != null)
                {
                    address = addressElement.Value.GetString();
                }
                // als tweede checken of de bestaande field lege tekst bevat
                if (string.IsNullOrWhiteSpace(address))
                {
                    address = null;
                }

                // accommodationType (numeriek)
                int? accommodationTypeId = null;
                JsonElement? accommodationTypeElement = GetJsonElementHelper.Get(result, "basicPropertyData", "accommodationTypeId");
                if (accommodationTypeElement != null)
                {
                    accommodationTypeId = accommodationTypeElement.Value.GetInt32();
                }

                // starClassification
                decimal? starClassification = null;
                JsonElement? starClassificationElement = GetJsonElementHelper.Get(result, "basicPropertyData", "starRating", "value");
                if (starClassificationElement != null)
                {
                    starClassification = starClassificationElement.Value.GetDecimal();
                }

                // reviewCount
                int? reviewCount = null;
                JsonElement? reviewCountElement = GetJsonElementHelper.Get(result, "basicPropertyData", "reviewScore", "reviewCount");
                if (reviewCountElement != null)
                {
                    reviewCount = reviewCountElement.Value.GetInt32();
                }
               
                // averageReviewScore
                decimal? averageReviewScore = null;
                JsonElement? averageReviewScoreElement = GetJsonElementHelper.Get(result, "basicPropertyData", "reviewScore", "score");
                if (averageReviewScoreElement != null)
                {
                    averageReviewScore = averageReviewScoreElement.Value.GetDecimal();
                }
                if (reviewCount == 0)
                {
                    averageReviewScore = null;
                }

                // countryCode 
                string? countryCode = null;
                JsonElement? countryCodeElement = GetJsonElementHelper.Get(result, "basicPropertyData", "location", "countryCode");
                if (countryCodeElement != null)
                {
                    countryCode = countryCodeElement.Value.GetString();
                }

                // IsExactLocation: alleen true als het adres een huisnummer naast een straatnaam bevat, of een postcode met huisnummer
                // een adres met alleen een straatnaam, plaatsnaam, omschrijving of postcode wordt behandeld als niet exact
                var isExactLocation = false;

                string trimmedAddress = address?.Trim() ?? string.Empty;

                if (PostcodeWithHouseNumberRegex.IsMatch(trimmedAddress))
                {
                    isExactLocation = true;
                }
                else
                {
                    string addressWithoutPostcode = PostcodeRegex.Replace(trimmedAddress, " ");
                    if (HouseNumberNextToStreetRegex.IsMatch(addressWithoutPostcode))
                    {
                        isExactLocation = true;
                    }
                }

                // URL
                string? url = null;
                if (!string.IsNullOrEmpty(countryCode) && !string.IsNullOrEmpty(pageName.ToString()))
                {
                    url = $"https://www.booking.com/hotel/{countryCode}/{pageName}.html";
                }


                // DiscoveredAccommodation-object aanmaken voor elk gevonden listing
                accommodations.Add(new DiscoveredAccommodation
                {
                    SourceId = id.Value.ToString(),
                    Title = title,
                    Latitude = latitude,
                    Longitude = longitude,
                    Address = address,
                    AccommodationType = MapAccommodationType(accommodationTypeId),
                    StarClassification = starClassification,
                    ReviewCount = reviewCount,
                    AverageReviewScore = averageReviewScore,
                    IsExactLocation = isExactLocation,
                    URL = url,
                    CountryCode = countryCode,

                    // fields die niet in het datamodel opgeslagen worden, maar wel functioneel nodig zijn voor andere API-operaties
                    DetailParameters = new Dictionary<string, string>
                    {
                        { "countryCode", countryCode ?? string.Empty },
                        { "pageName", pageName.Value.GetString() ?? string.Empty }
                    }
                });
            }
            return new FullSearchPage(totalAccommodations, accommodations);
        }

        // helper method om de numerieke accommodationTypeId te vertalen naar textuele waarde, zoals gemapped AccommodationTypes.cs
        private static string? MapAccommodationType(int? id)
        {
            if (id == null)
            {
                return null;
            }

            else if (Enum.IsDefined(typeof(AccommodationTypes), id.Value))
            {
                return ((AccommodationTypes)id.Value).ToString();
            }
            else
            {
                return $"Onbekend ({id})";
            }
        }


        // regexes om te controleren of een adresveld een specifiek adres bevat (straatnaam + huisnummer, + eventueel postcode)
        // alleen wanneer een adresveld een specifiek adres bevat, wordt IsExactLocation true
        // een waarde zonder straatnaam en huisnummer, of  alleen een postcode (zonder huisnummer) wordt behandeld als niet exact

        // Nederlandse postcode: 4 cijfers, eventueel een spatie, 2 hoofdletters 
        private static readonly Regex PostcodeRegex = new Regex(@"\d{4}\s?[A-Z]{2}\b");

        // postcode met huisnummer is in Nederland een uniek adres
        private static readonly Regex PostcodeWithHouseNumberRegex = new Regex(@"\d{4}\s?[A-Z]{2}[\s,]+\d");

        // huisnummer naast een straatnaam: erachter of ervoor
        private static readonly Regex HouseNumberNextToStreetRegex = new Regex(@"\p{L}[\s,.)]*\d|\d\S*\s+['’]?\p{L}");

    }
}
