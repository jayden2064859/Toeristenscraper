using Microsoft.Extensions.Logging;

namespace Toeristenscraper.Tests.Fakes
{
    // logger die elke logregel met niveau en tekst bewaart, zodat een test kan controleren wat er gelogd is
    public class ListLogger : ILogger
    {
        public List<LogLevel> Levels { get; } = new List<LogLevel>();
        public List<string> Messages { get; } = new List<string>();

        // slaat het niveau en de volledig ingevulde tekst van de logregel op
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Messages) // bij een run loggen twee platforms tegelijk
            {
                Levels.Add(logLevel);
                Messages.Add(formatter(state, exception));
            }
        }

        // alle niveaus worden gelogd
        public bool IsEnabled(LogLevel logLevel)
        {
            return true;
        }

        // scopes zijn niet nodig voor de tests
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }
    }

    // dezelfde logger voor klassen die een ILogger<T> verwachten, zoals de orchestrator
    public class ListLogger<T> : ListLogger, ILogger<T>
    {
    }
}