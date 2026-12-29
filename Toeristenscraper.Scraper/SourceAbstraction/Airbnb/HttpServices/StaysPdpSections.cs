using Microsoft.Extensions.Options;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Toeristenscraper.Scraper.Configuration;
using Toeristenscraper.Scraper.Exceptions;
using Toeristenscraper.Scraper.Transport;

namespace Toeristenscraper.Scraper.SourceAbstraction.Airbnb.HttpServices
{
    public class StaysPdpSections(HttpClient httpClient, IOptions<ScraperOptions> options, AirbnbHashProvider hashProvider) : GraphQLHttpService(httpClient, "api/v3")
    {
        private static readonly string BodyTemplate = LoadTemplate("Airbnb", "StaysPdpSections.json");

        public async Task<JsonDocument> GetPageAsync(string sourceId, DateOnly checkIn, DateOnly checkOut, CancellationToken ct)
        {
            // verplichte graphql variabelen (request-body fields) die meegegeven moeten worden 
            // stayListingId en demandStayListingId zijn beide base64 van het sourceId met een eigen voorvoegsel
            string stayListingId = Convert.ToBase64String(Encoding.UTF8.GetBytes("StayListing:" + sourceId));
            string demandStayListingId = Convert.ToBase64String(Encoding.UTF8.GetBytes("DemandStayListing:" + sourceId));

            SearchParameterOptions search = options.Value.SearchParameters;

            // body aanmaken met alle benodigde request-body fields
            string body = BodyTemplate
                // sourceId variaties en persisted query hash
                .Replace("{{stayListingId}}", stayListingId)
                .Replace("{{demandStayListingId}}", demandStayListingId)
                .Replace("{{hash}}", hashProvider.Hash)

                // zoekparameters
                .Replace("{{checkIn}}", checkIn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                .Replace("{{checkOut}}", checkOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                .Replace("{{adultCount}}", search.Adults.ToString())
                .Replace("{{childrenCount}}", search.Children.ToString())
                .Replace("{{petCount}}", search.Pets.ToString());

            // request versturen (via de basisklasse). de response wordt nog niet uitgelezen, omdat eerst op een verlopen hash gecontroleerd moet worden\
            // in plaats van PostAsync van de basisklasse te gebruiken (die SendAsync en ReadJsonAsync in 1 methode uitvoert), wordt hier tussendoor eerst een check op de persisted query hash gedaan
            using HttpResponseMessage response = await SendAsync(body, ct);

            // de api operatie geeft response 400 'persisted_query_not_found' terug wanneer de meegegeven hash in de request body verlopen is
            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                string errorBody = await response.Content.ReadAsStringAsync(ct);
                if (errorBody.Contains("persisted_query_not_found") || errorBody.Contains("PersistedQueryNotFound"))
                {
                    string previousHash = hashProvider.Hash;
                    await hashProvider.RefreshAsync(sourceId);
                    try
                    {
                        // request één keer herhalen met de nieuwe hash
                        return await GetPageAsync(sourceId, checkIn, checkOut, ct);
                    }
                    catch (GraphQLErrorException)
                    {
                        // de website gebruikt een nieuwere versie van de query met andere variabelen dan de template. alleen het handmatig bijwerken van de template en de parser helpt dan
                        string newHash = hashProvider.Hash;
                        hashProvider.Restore(previousHash);
                        throw new OutdatedHashException("StaysPdpSections: refreshed hash " + newHash + " does not work with the request template (GraphQL error), template and parser need to be updated manually");
                    }
                }
            }

            // statuscode controleren, response uitlezen als JSON en controleren op GraphQL-fouten (in de basisklasse)
            return await ReadJsonAsync(response, ct);
        }
    }
}