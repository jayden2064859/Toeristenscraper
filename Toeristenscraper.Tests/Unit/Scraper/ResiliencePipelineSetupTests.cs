using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Polly.CircuitBreaker;
using Polly.Timeout;
using Toeristenscraper.Scraper.Configuration;
using Toeristenscraper.Scraper.Transport;
using Toeristenscraper.Tests.Fakes;

namespace Toeristenscraper.Tests.Unit.Scraper
{
    public class ResiliencePipelineSetupTests
    {
        private const string TestUrl = "https://test.local/";

        // maakt een HttpClient met dezelfde resilience-pipeline als de scraper, met de nepserver als laatste stap
        // de aantallen zijn gelijk aan appsettings.json, alleen de wachttijden staan op 0 en de time-out op 1 seconde, zodat de tests niet lang duren
        private static HttpClient CreateClient(FakeResponseHandler handler)
        {
            ResilienceOptions resilience = new ResilienceOptions
            {
                MaxRetries = 3,
                RetryDelaySeconds = 0, // normaal 2
                RateLimitMaxRetries = 1,
                RateLimitDelaySeconds = 0, // normaal 30
                CircuitFailureRatio = 1.0,
                CircuitMinimumThroughput = 3,
                CircuitSamplingSeconds = 120,
                CircuitBreakDurationSeconds = 60,
                TimeoutSeconds = 1 // normaal 10
            };

            ServiceCollection services = new ServiceCollection();
            services.AddLogging();
            services.Configure<ScraperOptions>(options => options.Resilience = resilience);
            services.AddHttpClient("test")
                .ConfigurePrimaryHttpMessageHandler(() => handler)
                .AddResilienceHandler("test", ResiliencePipelineSetup.Configure);

            ServiceProvider provider = services.BuildServiceProvider();
            IHttpClientFactory factory = provider.GetRequiredService<IHttpClientFactory>();
            return factory.CreateClient("test");
        }

        // UT-14: "Een request met een 5xx-statuscode of een time-out wordt maximaal 3 keer opnieuw geprobeerd, en een request met statuscode 429 maximaal 1 keer."
        // elke poging geeft een 500: de eerste poging en 3 nieuwe pogingen, daarna komt de 500 terug
        [Fact]
        [Trait("Testcase", "UT-14")]
        public async Task UT14_ServerErrorEveryAttempt_RetriedThreeTimes()
        {
            // arrange
            FakeResponseHandler handler = new FakeResponseHandler(HttpStatusCode.InternalServerError);
            HttpClient client = CreateClient(handler);

            // act
            HttpResponseMessage response = await client.GetAsync(TestUrl);

            // assert
            Assert.Equal(4, handler.Attempts);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        }

        // UT-14: "Slaagt een nieuwe poging, dan is het resultaat gewoon bruikbaar."
        // drie keer een 500, en de vierde poging (de laatste die mag) slaagt
        [Fact]
        [Trait("Testcase", "UT-14")]
        public async Task UT14_ServerErrorThreeTimes_SucceedsOnLastAttempt()
        {
            // arrange
            FakeResponseHandler handler = new FakeResponseHandler(HttpStatusCode.InternalServerError, HttpStatusCode.InternalServerError, HttpStatusCode.InternalServerError, HttpStatusCode.OK);
            HttpClient client = CreateClient(handler);

            // act
            HttpResponseMessage response = await client.GetAsync(TestUrl);

            // assert
            Assert.Equal(4, handler.Attempts);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        // UT-14: "Een request met een 5xx-statuscode of een time-out wordt maximaal 3 keer opnieuw geprobeerd, en een request met statuscode 429 maximaal 1 keer."
        // elke poging geeft een 429: de eerste poging en 1 nieuwe poging. 2 pogingen is onder het minimum van 3, dus het circuit blijft dicht
        [Fact]
        [Trait("Testcase", "UT-14")]
        public async Task UT14_TooManyRequestsEveryAttempt_RetriedOnce()
        {
            // arrange
            FakeResponseHandler handler = new FakeResponseHandler(HttpStatusCode.TooManyRequests);
            HttpClient client = CreateClient(handler);

            // act
            HttpResponseMessage response = await client.GetAsync(TestUrl);

            // assert
            Assert.Equal(2, handler.Attempts);
            Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        }

        // UT-14: "Een request met een 5xx-statuscode of een time-out wordt maximaal 3 keer opnieuw geprobeerd, en een request met statuscode 429 maximaal 1 keer."
        // de nepserver antwoordt nooit: elke poging wordt na 1 seconde afgebroken en opnieuw geprobeerd, tot 4 pogingen
        [Fact]
        [Trait("Testcase", "UT-14")]
        public async Task UT14_TimeoutEveryAttempt_RetriedThreeTimes()
        {
            // arrange
            FakeResponseHandler handler = new FakeResponseHandler(HttpStatusCode.OK) { NeverResponds = true };
            HttpClient client = CreateClient(handler);

            // act en assert
            await Assert.ThrowsAsync<TimeoutRejectedException>(() => client.GetAsync(TestUrl));
            Assert.Equal(4, handler.Attempts);
        }

        // UT-14: "Een 404 of een andere 4xx-statuscode wordt niet opnieuw geprobeerd."
        // alleen de eerste poging, daarna komt de statuscode direct terug
        [Theory]
        [Trait("Testcase", "UT-14")]
        [InlineData(HttpStatusCode.NotFound)]   // 404
        [InlineData(HttpStatusCode.BadRequest)] // 400
        [InlineData(HttpStatusCode.Forbidden)]  // 403
        public async Task UT14_ClientError_NotRetried(HttpStatusCode statusCode)
        {
            // arrange
            FakeResponseHandler handler = new FakeResponseHandler(statusCode);
            HttpClient client = CreateClient(handler);

            // act
            HttpResponseMessage response = await client.GetAsync(TestUrl);

            // assert
            Assert.Equal(1, handler.Attempts);
            Assert.Equal(statusCode, response.StatusCode);
        }

        // UT-14: "Geven 3 pogingen binnen de meetperiode allemaal een 429, dan opent het circuit en wordt de volgende poging geweigerd."
        // eerste request: poging 1 en 2 geven een 429. tweede request: poging 3 opent het circuit en de nieuwe poging wordt geweigerd
        [Fact]
        [Trait("Testcase", "UT-14")]
        public async Task UT14_ThreeTooManyRequests_OpensCircuit()
        {
            // arrange
            FakeResponseHandler handler = new FakeResponseHandler(HttpStatusCode.TooManyRequests);
            HttpClient client = CreateClient(handler);
            HttpResponseMessage firstResponse = await client.GetAsync(TestUrl);

            // act en assert
            await Assert.ThrowsAsync<BrokenCircuitException>(() => client.GetAsync(TestUrl));
            Assert.Equal(HttpStatusCode.TooManyRequests, firstResponse.StatusCode);
            Assert.Equal(3, handler.Attempts); // de vierde poging komt niet meer bij de nepserver aan
        }
    }
}