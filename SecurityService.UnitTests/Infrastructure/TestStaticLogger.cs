using NLog;
using NLog.Config;
using NLog.Targets;
using Logger = TransactionProcessing.Shared.Logger.Logger;

namespace SecurityService.UnitTests.Infrastructure;

internal static class TestStaticLogger
{
    private static readonly LogFactory Factory = new();
    internal static readonly MemoryTarget Target = new() { Layout = "${message}" };

    static TestStaticLogger()
    {
        var configuration = new LoggingConfiguration();
        configuration.AddRule(LogLevel.Warn, LogLevel.Fatal, Target);
        Factory.Configuration = configuration;
        Logger.Initialise(Factory.GetLogger("SecurityService tests"), "securityservice");
    }

    internal static void Initialize() { }
}
