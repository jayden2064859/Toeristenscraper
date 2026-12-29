using Npgsql;
using Polly.CircuitBreaker;
using System.Net;
using System.Net.Sockets;
using Toeristenscraper.Scraper.Exceptions;
using Toeristenscraper.Scraper.Orchestration;
using Polly.Timeout;

namespace Toeristenscraper.Tests.Unit.Scraper
{
    public class ScrapeErrorClassifierTests
    {
        // UT-04: "Een fout bij één listing (zoals statuscode 500) slaat alleen die listing over."
        [Fact]
        [Trait("Testcase", "UT-04")]
        public void UT04_ServerError_SkipsOnlyListing()
        {
            // arrange
            HttpRequestException error = new HttpRequestException("server error", null, HttpStatusCode.InternalServerError); // 500

            // act en assert
            Assert.False(ScrapeErrorClassifier.StopsPlatform(error));
            Assert.True(ScrapeErrorClassifier.IsExpectedListingError(error));
        }

        [Fact]
        [Trait("Testcase", "UT-04")]
        public void UT04_GraphQLError_SkipsOnlyListing()
        {
            // arrange
            GraphQLErrorException error = new GraphQLErrorException("response contains GraphQL error");

            // act en assert
            Assert.False(ScrapeErrorClassifier.StopsPlatform(error));
            Assert.True(ScrapeErrorClassifier.IsExpectedListingError(error));
        }

        // een onverwachte fout slaat de listing over, maar telt niet als verwachte fout (dus loggen met stacktrace)
        [Fact]
        [Trait("Testcase", "UT-04")]
        public void UT04_UnexpectedError_SkipsListingWithStackTrace()
        {
            // arrange
            InvalidOperationException error = new InvalidOperationException("unexpected");

            // act en assert
            Assert.False(ScrapeErrorClassifier.StopsPlatform(error));
            Assert.False(ScrapeErrorClassifier.IsExpectedListingError(error));
        }


        // UT-04: "Een fout die het platform raakt (zoals 404, blokkade of database onbereikbaar) stopt het platform"
        // een 404 betekent dat de operatie niet meer bestaat, dus het platform stopt
        [Fact]
        [Trait("Testcase", "UT-04")]
        public void UT04_NotFound_StopsPlatform()
        {
            // arrange
            HttpRequestException error = new HttpRequestException("not found", null, HttpStatusCode.NotFound);

            // act en assert
            Assert.True(ScrapeErrorClassifier.StopsPlatform(error));
        }

        // een open circuit breaker (te veel 429) stopt het platform
        [Fact]
        [Trait("Testcase", "UT-04")]
        public void UT04_OpenCircuitBreaker_StopsPlatform()
        {
            // arrange
            BrokenCircuitException error = new BrokenCircuitException();

            // act en assert
            Assert.True(ScrapeErrorClassifier.StopsPlatform(error));
        }

        // een verouderde hash die niet te vernieuwen is, stopt het platform
        [Fact]
        [Trait("Testcase", "UT-04")]
        public void UT04_OutdatedHash_StopsPlatform()
        {
            // arrange
            OutdatedHashException error = new OutdatedHashException("hash could not be renewed");

            // act en assert
            Assert.True(ScrapeErrorClassifier.StopsPlatform(error));
        }

        // een geblokkeerde request stopt het platform
        [Fact]
        [Trait("Testcase", "UT-04")]
        public void UT04_Blocked_StopsPlatform()
        {
            // arrange
            BlockedException error = new BlockedException("request blocked");

            // act en assert
            Assert.True(ScrapeErrorClassifier.StopsPlatform(error));
        }

        // een onbereikbare database stopt het platform, ook als de fout in een andere fout verpakt zit
        [Fact]
        [Trait("Testcase", "UT-04")]
        public void UT04_DatabaseUnavailable_StopsPlatform()
        {
            // arrange
            NpgsqlException databaseError = new NpgsqlException("connection failed", new SocketException()); // tijdelijke fout
            Exception error = new Exception("save failed", databaseError); // zoals EF Core de fout doorgeeft

            // act en assert
            Assert.True(ScrapeErrorClassifier.StopsPlatform(error));
        }

        // een verkeerd databasewachtwoord stopt het platform
        [Fact]
        [Trait("Testcase", "UT-04")]
        public void UT04_WrongDatabasePassword_StopsPlatform()
        {
            // arrange
            PostgresException error = new PostgresException("password authentication failed", "FATAL", "FATAL", "28P01");

            // act en assert
            Assert.True(ScrapeErrorClassifier.StopsPlatform(error));
        }

        // een 429 na de nieuwe poging en andere 4xx-statuscodes slaan alleen de listing over
        [Theory]
        [Trait("Testcase", "UT-04")]
        [InlineData(HttpStatusCode.TooManyRequests)] // 429
        [InlineData(HttpStatusCode.BadRequest)]      // 400
        [InlineData(HttpStatusCode.Forbidden)]       // 403
        public void UT04_OtherHttpError_SkipsOnlyListing(HttpStatusCode statusCode)
        {
            // arrange
            HttpRequestException error = new HttpRequestException("http error", null, statusCode);

            // act en assert
            Assert.False(ScrapeErrorClassifier.StopsPlatform(error));
            Assert.True(ScrapeErrorClassifier.IsExpectedListingError(error));
        }

        // een time-out na alle pogingen slaat alleen de listing over
        [Fact]
        [Trait("Testcase", "UT-04")]
        public void UT04_Timeout_SkipsOnlyListing()
        {
            // arrange
            TimeoutRejectedException error = new TimeoutRejectedException();

            // act en assert
            Assert.False(ScrapeErrorClassifier.StopsPlatform(error));
        }

        // alleen een onbereikbare database stopt het platform, een andere databasefout (een dubbele sleutel) niet
        [Fact]
        [Trait("Testcase", "UT-04")]
        public void UT04_OtherDatabaseError_DoesNotStopPlatform()
        {
            // arrange
            PostgresException error = new PostgresException("duplicate key value violates unique constraint", "ERROR", "ERROR", "23505");

            // act en assert
            Assert.False(ScrapeErrorClassifier.StopsPlatform(error));
        }
    }
}