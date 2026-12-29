using System.Net;

namespace Toeristenscraper.Tests.Fakes
{
    // nepserver voor de resilience-tests: geeft per poging een ingestelde statuscode terug en telt het aantal pogingen,
    // zodat zonder echte requests te zien is hoe vaak een request opnieuw wordt geprobeerd
    public class FakeResponseHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode[] statusCodes;

        public int Attempts { get; private set; } // aantal pogingen dat bij de nepserver is aangekomen
        public bool NeverResponds { get; set; } // bij true antwoordt de nepserver nooit, zodat de time-out afgaat

        // statuscode per poging, na de laatste wordt de laatste statuscode herhaald
        public FakeResponseHandler(params HttpStatusCode[] statusCodes)
        {
            this.statusCodes = statusCodes;
        }

        // telt de poging en geeft de statuscode van deze poging terug, of wacht tot de time-out de poging afbreekt
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Attempts += 1;

            if (NeverResponds)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            int index = Math.Min(Attempts - 1, statusCodes.Length - 1);
            return new HttpResponseMessage(statusCodes[index]);
        }
    }
}