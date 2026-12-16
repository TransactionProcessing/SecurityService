using TransactionProcessing.CertificateDefaults;

namespace SecurityService.Configuration;

public static class SecurityServiceHttps
{
    public static void Configure(WebApplicationBuilder builder)
    {
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServiceOptions:KestrelOptions:ReloadEnabled"] = "true"
        });
        builder.WebHost.ConfigureTransactionProcessingHttps();
    }
}
