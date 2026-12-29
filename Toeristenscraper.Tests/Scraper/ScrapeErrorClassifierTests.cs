using Npgsql;
using Polly.CircuitBreaker;
using System.Net;
using System.Net.Sockets;
using Toeristenscraper.Scraper.Exceptions;
using Toeristenscraper.Scraper.Orchestration;

namespace Toeristenscraper.Tests.Scraper
{
    public class ScrapeErrorClassifierTests
    {
        // een serverfout bij één listing slaat alleen die listing over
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

        // een GraphQL-fout bij één listing slaat alleen die listing over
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
    }
}