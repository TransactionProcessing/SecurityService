using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using MessagingService.Client;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.IdentityModel.Tokens;
using SecurityService.BusinessLogic;
using SecurityService.BusinessLogic.Requests;
using SecurityService.Database.DbContexts;
using SecurityService.Database.Entities;

namespace SecurityService.UnitTests.Infrastructure;

public static class TestServiceProviderFactory
{
    static TestServiceProviderFactory() => TestStaticLogger.Initialize();

    public static ServiceProvider Create(
        string databaseName,
        UserManager<ApplicationUser>? userManager = null,
        SignInManager<ApplicationUser>? signInManager = null,
        Action<ServiceOptions>? configureOptions = null,
        TimeSpan? passwordTokenLifespan = null,
        bool useSqlite = false,
        SaveChangesInterceptor? saveChangesInterceptor = null,
        string environmentName = "UnitTest")
    {
        var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa);
        
        var services = new ServiceCollection();
        var signingCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256);
        services.AddSingleton(signingCredentials);
        services.Configure<ServiceOptions>(options => {
            options.ClientId = "client";
            options.ClientSecret = "SECRET";
            options.IssuerUrl = "https://localhost:5001";
            options.InMemoryDatabaseName = databaseName;
            options.SeedDefaultScopes = true;
            configureOptions?.Invoke(options);
        });
        services.AddSingleton<IClientJwtService, ClientJwtService>();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment
        {
            EnvironmentName = environmentName,
            ApplicationName = typeof(TestServiceProviderFactory).Assembly.GetName().Name
        });
        services.AddLogging();
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        if (passwordTokenLifespan.HasValue)
            services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = passwordTokenLifespan.Value);
        SqliteConnection? sqliteConnection = null;
        if (useSqlite)
        {
            sqliteConnection = new SqliteConnection($"Data Source=file:{databaseName};Mode=Memory;Cache=Shared");
            sqliteConnection.Open();
            services.AddSingleton(sqliteConnection);
        }

        services.AddDbContext<SecurityServiceDbContext>(options =>
        {
            if (useSqlite)
            {
                options.UseSqlite(sqliteConnection!);
            }
            else
            {
                options.UseInMemoryDatabase(databaseName);
            }

            if (saveChangesInterceptor is not null)
            {
                options.AddInterceptors(saveChangesInterceptor);
            }

            options.UseOpenIddict();
        });
        services.AddIdentity<ApplicationUser, IdentityRole>()
            .AddEntityFrameworkStores<SecurityServiceDbContext>()
            .AddDefaultTokenProviders();
        services.AddOpenIddict()
            .AddCore(options =>
            {
                options.UseEntityFrameworkCore().UseDbContext<SecurityServiceDbContext>();
            }).AddServer(serverOptions => {
                serverOptions.AddSigningKey(key);
            });
        services.AddMediatR(configuration => configuration.RegisterServicesFromAssembly(typeof(SecurityServiceCommands).Assembly));
        services.AddSingleton<IMessagingServiceClient, TestMessagingServiceClient>();
        if (userManager != null)
            services.AddSingleton(userManager);
        
        if (signInManager != null)
            services.AddSingleton(signInManager);
        

        var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<SecurityServiceDbContext>();
        dbContext.Database.EnsureCreated();
        return provider;
    }
}
