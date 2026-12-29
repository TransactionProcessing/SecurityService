using DotNet.Testcontainers.Builders;
using TransactionProcessing.UnionResults;
using SecurityService.DataTransferObjects;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using System.Runtime.InteropServices;

namespace SecurityService.IntergrationTests.Common
{
    using Client;
    using TransactionProcessing.Shared.HealthChecks;
    using TransactionProcessing.Shared.IntegrationTesting;
    using TransactionProcessing.Shared.IntegrationTesting.TestContainers;
    using TransactionProcessing.Shared.Serialisation;
    using Shouldly;
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Net.Security;
    using System.Net.Http;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// 
    /// </summary>
    /// <seealso cref="TransactionProcessing.Shared.IntegrationTesting.DockerHelper" />
    public class DockerHelper : TransactionProcessing.Shared.IntegrationTesting.Docker.NewDockerHelper
    {
        private SecurityService.IntegrationTesting.Helpers.IntegrationTestCertificate? _httpsTestCertificate;

        #region Fields

        /// <summary>
        /// The security service client
        /// </summary>
        public ISecurityServiceClient SecurityServiceClient;
        public HttpClient httpClient = new HttpClient();
        public String AccessToken;
        /// <summary>
        /// The security service test UI container name
        /// </summary>
        public String SecurityServiceTestUIContainerName;

        /// <summary>
        /// The security service test UI port
        /// </summary>
        public Int32 SecurityServiceTestUIPort;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="DockerHelper"/> class.
        /// </summary>
        /// <param name="logger">The logger.</param>
        public DockerHelper() : base()
        {
            StringSerialiser.Initialise(new SystemTextJsonSerializer(SystemTextJsonSerializer.GetDefaultJsonSerializerOptions()));
        }

        #endregion

        #region Methods

        public Func<String, String> securityServiceBaseAddressResolver;

        public override void SetupContainerNames()
        {
            base.SetupContainerNames();

            // Setup the container names
            this.ContainerNames[ContainerType.SecurityService] = $"identity-server";
            this.SecurityServiceTestUIContainerName = $"securityservicetestui{this.TestId:N}";
        }

        public override async Task CreateSubscriptions(CancellationToken cancellationToken)
        {
            // Nothing to set up here
        }

        String Serialise(Object arg)
        {
            return StringSerialiser.Serialise<Object>(arg, new SerialiserOptions(SerialiserPropertyFormat.SnakeCase));
        }

        Object Deserialise(String arg, Type type)
        {
            return StringSerialiser.DeserializeObject<Object>(arg, type, new SerialiserOptions(SerialiserPropertyFormat.SnakeCase));
        }

        /// <summary>
        /// Starts the containers for scenario run.
        /// </summary>
        /// <param name="scenarioName">Name of the scenario.</param>
        public override async Task StartContainersForScenarioRun(String scenarioName, DockerServices dockerServices, CancellationToken cancellationToken)
        {
            this.Trace($"Test Id is {this.TestId} and Scenario {scenarioName}");

            this._httpsTestCertificate = SecurityService.IntegrationTesting.Helpers.IntegrationTestCertificate.Create();

                await base.StartContainersForScenarioRun(scenarioName,dockerServices, cancellationToken);

                if (this.IntegrationTestCertificate is null)
                {
                    throw new InvalidOperationException("Integration test certificate was not initialised.");
                }

                await StartContainer(SetupSecurityServiceTestUIContainer, this.TestNetworks);

                securityServiceBaseAddressResolver = api => $"https://localhost:{this.HostPorts[ContainerType.SecurityService]}";

                this.httpClient = this.CreateHttpClient();
                this.SecurityServiceClient = new SecurityServiceClient(securityServiceBaseAddressResolver, this.httpClient, Serialise, Deserialise);

                TransactionProcessing.UnionResults.Result<SecurityService.DataTransferObjects.TokenResponse> bootstrapToken = await this.SecurityServiceClient.GetToken("management-bootstrap", "management-bootstrap-secret", CancellationToken.None);
                if (bootstrapToken.Value is not Success<TokenResponse> { Value.AccessToken: { } accessToken } || String.IsNullOrWhiteSpace(accessToken))
                {
                    throw new InvalidOperationException($"Unable to obtain the integration-test management bootstrap token: {bootstrapToken.GetErrorMessage() ?? "No error details were returned."}");
                }

                this.AccessToken = accessToken;

                DockerHelper.AddEntryToHostsFile("127.0.0.1", this.ContainerNames[ContainerType.SecurityService]);
        }

        public override async Task StopContainersForScenarioRun(DockerServices dockerServices)
        {
            try
            {
                await base.StopContainersForScenarioRun(dockerServices).ConfigureAwait(false);
            }
            finally
            {
                this._httpsTestCertificate?.Dispose();
                this._httpsTestCertificate = null;
            }
        }

        protected async Task DoTestUIHealthCheck()
        {
            await Retry.For(async () => {
                                this.Trace($"About to do health check for Test UI");

                                TransactionProcessing.UnionResults.Result<String> healthCheck =
                                    await this.HealthCheckClient.PerformHealthCheck("https", "127.0.0.1", this.SecurityServiceTestUIPort, CancellationToken.None);

                                var healthResponse = healthCheck.Value.ShouldBeOfType<Success<String>>($"Health check for Test UI failed with [{healthCheck.GetErrorMessage()}]");
                                HealthCheckResult result = StringSerialiser.Deserialise<HealthCheckResult>(healthResponse.Value);

                                this.Trace($"health check complete for Test UI result is [{healthCheck}]");

                                result.Status.ShouldBe(HealthCheckStatus.Healthy.ToString(), $"Service Type: Test UI Details {healthCheck}");
                                this.Trace($"health check complete for Test UI");
                            },
                            TimeSpan.FromMinutes(3),
                            TimeSpan.FromSeconds(20));
        }

        protected async Task StartContainer(Func<ContainerBuilder> buildContainerFunc, List<INetwork> networkServices) {
            try {
                var containerBuilder = buildContainerFunc();

                foreach (INetwork networkService in networkServices) {
                    containerBuilder = containerBuilder.WithNetwork(networkService);
                }
                IContainer builtContainer = containerBuilder.Build();
                await builtContainer.StartAsync();
                this.Trace($"Test UI Container Started");

                this.SecurityServiceTestUIPort = builtContainer.GetMappedPublicPort(5004);

                this.Containers.AddRange(new List<(DockerServices, IContainer)> {
                    (DockerServices.None,builtContainer)
                });

                await this.DoTestUIHealthCheck();
            }
            catch (Exception ex) {
                this.Error($"Error starting container [{buildContainerFunc.Method.Name}]", ex);
                throw;
            }
        }

        /// <summary>
        /// Adds the entry to hosts file.
        /// </summary>
        /// <param name="ipaddress">The ipaddress.</param>
        /// <param name="hostname">The hostname.</param>
        private static void AddEntryToHostsFile(String ipaddress,
                                                String hostname)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                using(StreamWriter w = File.AppendText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts")))
                {
                    w.WriteLine($"{ipaddress} {hostname}");
                }
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                DockerHelper.ExecuteBashCommand($"echo {ipaddress} {hostname} | sudo tee -a /etc/hosts");
            }
        }

        /// <summary>
        /// Executes the bash command.
        /// </summary>
        /// <param name="command">The command.</param>
        /// <returns></returns>
        private static void ExecuteBashCommand(String command)
        {
            // according to: https://stackoverflow.com/a/15262019/637142
            // thans to this we will pass everything as one command
            command = command.Replace("\"", "\"\"");

            var proc = new Process
                       {
                           StartInfo = new ProcessStartInfo
                                       {
                                           FileName = "/bin/bash",
                                           Arguments = "-c \"" + command + "\"",
                                           UseShellExecute = false,
                                           RedirectStandardOutput = true,
                                           CreateNoWindow = true
                                       }
                       };
            Console.WriteLine(proc.StartInfo.Arguments);

            proc.Start();
            proc.WaitForExit();
        }
        
        private ContainerBuilder SetupSecurityServiceTestUIContainer(){

            if (this.IntegrationTestCertificate is null)
            {
                throw new InvalidOperationException("Integration test certificate was not initialised before test UI setup.");
            }

            var clientDetails = ("estateUIClient", "Secret1");
            Dictionary<String, String> environmentVariables = new Dictionary<String, String>();
            environmentVariables.Add($"AppSettings:Authority", $"https://identity-server:{DockerPorts.SecurityServicePort}");
            environmentVariables.Add($"AppSettings:ClientId",clientDetails.Item1);
            environmentVariables.Add($"AppSettings:ClientSecret",clientDetails.Item2);
            var certificate = this._httpsTestCertificate ?? throw new InvalidOperationException("UI test certificate was not initialised.");
            environmentVariables.Add("ServiceOptions:KestrelOptions:Path", certificate.GetContainerCertificatePath());
            environmentVariables.Add("ServiceOptions:KestrelOptions:Password", certificate.Password);
            environmentVariables.Add("SSL_CERT_FILE", certificate.ContainerRootCertificatePath);
            //environmentVariables.Add("urls","https://*:5004");
            environmentVariables.Add("Logging:LogLevel:Microsoft","Information");
            environmentVariables.Add("Logging:LogLevel:Default","Information");
            environmentVariables.Add("Logging:EventLog:LogLevel:Default","None");



            ContainerBuilder securityServiceTestUIContainer = new ContainerBuilder("securityservicetestui")
                .WithName(this.SecurityServiceTestUIContainerName)
                .WithEnvironment(environmentVariables)
                .WithResourceMapping(certificate.CertificateDirectory, certificate.ContainerCertificateDirectory)
                .WithPortBinding(5004, true);

            return securityServiceTestUIContainer;
        }
        
        public override ContainerBuilder ConfigureSecurityServiceContainer()
        {
            if (this.IntegrationTestCertificate is null)
            {
                throw new InvalidOperationException("Integration test certificate was not initialised before container setup.");
            }

            Dictionary<String, String> environmentVariables = this.GetCommonEnvironmentVariables();
            String origin = $"https://{this.ContainerNames[ContainerType.SecurityService]}:{DockerPorts.SecurityServicePort}";
            environmentVariables["ASPNETCORE_ENVIRONMENT"] = "IntegrationTest";
            environmentVariables["urls"] = $"https://*:{DockerPorts.SecurityServicePort}";
            var certificate = this._httpsTestCertificate ?? throw new InvalidOperationException("UI test certificate was not initialised.");
            environmentVariables["ServiceOptions:KestrelOptions:Path"] = certificate.GetContainerCertificatePath();
            environmentVariables["ServiceOptions:KestrelOptions:Password"] = certificate.Password;
            environmentVariables["ServiceOptions:PasswordOptions:RequiredLength"] = "6";
            environmentVariables["ServiceOptions:PasswordOptions:RequireDigit"] = "false";
            environmentVariables["ServiceOptions:PasswordOptions:RequireUpperCase"] = "false";
            environmentVariables["ServiceOptions:UserOptions:RequireUniqueEmail"] = "false";
            environmentVariables["ServiceOptions:UserOptions:UseProvidedPasswordForEmailUsers"] = "true";
            environmentVariables["ServiceOptions:SignInOptions:RequireConfirmedEmail"] = "false";
            environmentVariables["ServiceOptions:ManagementBootstrap:Enabled"] = "true";
            environmentVariables["ServiceOptions:ManagementBootstrap:ClientId"] = "management-bootstrap";
            environmentVariables["ServiceOptions:ManagementBootstrap:ClientSecret"] = "management-bootstrap-secret";
            environmentVariables["ServiceOptions:OAuth:LegacyGrantTypeClients:password:0"] = "merchantClient";
            environmentVariables["ServiceOptions:OAuth:LegacyGrantTypeClients:hybrid:0"] = "testclient2";
            environmentVariables["ServiceOptions:OAuth:EnableLegacyGrantTypes"] = "true";

            foreach (KeyValuePair<String, String> variable in this.GetAdditionalVariables(ContainerType.SecurityService))
            {
                environmentVariables[variable.Key] = variable.Value;
            }

            environmentVariables["ServiceOptions:PublicOrigin"] = origin;
            environmentVariables["ServiceOptions:IssuerUrl"] = origin;

            var imageDetailsResult = this.GetImageDetails(ContainerType.SecurityService);
            if (imageDetailsResult.Value is not Success<(String imageName, Boolean useLatest)> imageDetails)
            {
                throw new InvalidOperationException($"Image details not found for {ContainerType.SecurityService}");
            }


            // The browser and the UI container both use the same issuer URL.
            return new ContainerBuilder(imageDetails.Value.imageName)
                .WithName(this.ContainerNames[ContainerType.SecurityService])
                .WithEnvironment(environmentVariables)
                .WithPortBinding(DockerPorts.SecurityServicePort, DockerPorts.SecurityServicePort)
                .WithResourceMapping(certificate.CertificateDirectory, certificate.ContainerCertificateDirectory)
                .MountHostFolder(this.HostTraceFolder);
        }

        //public override ContainerBuilder SetupSecurityServiceContainer()
        //{
        //    this.Trace("About to Start Security Container");

        //    if (this.IntegrationTestCertificate is null)
        //    {
        //        throw new InvalidOperationException("Integration test certificate was not initialised before container setup.");
        //    }

        //    this._httpsTestCertificate = SecurityService.IntegrationTesting.Helpers.IntegrationTestCertificate.Create();
        //    System.IO.File.Copy(this._httpsTestCertificate.ServerCertificatePath, System.IO.Path.Combine(this.IntegrationTestCertificate.CertificateDirectory, "aspnetapp-web-api.pfx"), overwrite: true);
        //    System.IO.File.Copy(this._httpsTestCertificate.RootCertificatePath, System.IO.Path.Combine(this.IntegrationTestCertificate.CertificateDirectory, "integration-root.crt"), overwrite: true);

        //    var environmentVariables = this.GetCommonEnvironmentVariables();
        //    environmentVariables.Add($"ServiceOptions:PublicOrigin",$"https://{this.SecurityServiceContainerName}:{DockerPorts.SecurityServiceDockerPort}");
        //    environmentVariables.Add($"ServiceOptions:IssuerUrl",$"https://{this.SecurityServiceContainerName}:{DockerPorts.SecurityServiceDockerPort}");
        //    environmentVariables.Add("ASPNETCORE_ENVIRONMENT","IntegrationTest");
        //    environmentVariables.Add($"urls",$"https://*:{DockerPorts.SecurityServiceDockerPort}");
        //    environmentVariables.Add("ServiceOptions:KestrelOptions:Path", this.IntegrationTestCertificate.GetContainerCertificatePath());
        //    environmentVariables.Add("ServiceOptions:KestrelOptions:Password", this.IntegrationTestCertificate.Password);

        //    environmentVariables.Add($"ServiceOptions:PasswordOptions:RequiredLength","6");
        //    environmentVariables.Add($"ServiceOptions:PasswordOptions:RequireDigit","false");
        //    environmentVariables.Add($"ServiceOptions:PasswordOptions:RequireUpperCase","false");
        //    environmentVariables.Add($"ServiceOptions:UserOptions:RequireUniqueEmail","false");
        //    environmentVariables.Add("ServiceOptions:UserOptions:UseProvidedPasswordForEmailUsers", "true");
        //    environmentVariables.Add($"ServiceOptions:SignInOptions:RequireConfirmedEmail","false");
        //    environmentVariables.Add("ServiceOptions:ManagementBootstrap:Enabled", "true");
        //    environmentVariables.Add("ServiceOptions:ManagementBootstrap:ClientId", "management-bootstrap");
        //    environmentVariables.Add("ServiceOptions:ManagementBootstrap:ClientSecret", "management-bootstrap-secret");

        //    environmentVariables.Add("ConnectionStrings:PersistedGrantDbContext",this.SetConnectionString($"PersistedGrantStore-{this.TestId}", this.UseSecureSqlServerDatabase));
        //    environmentVariables.Add("ConnectionStrings:ConfigurationDbContext", this.SetConnectionString( $"Configuration-{this.TestId}", this.UseSecureSqlServerDatabase));
        //    environmentVariables.Add("ConnectionStrings:AuthenticationDbContext", this.SetConnectionString($"Authentication-{this.TestId}", this.UseSecureSqlServerDatabase));

        //    Dictionary<String, String> additionalEnvironmentVariables = this.GetAdditionalVariables(ContainerType.SecurityService);

        //    if (additionalEnvironmentVariables != null)
        //    {
        //        foreach (KeyValuePair<String, String> additionalEnvironmentVariable in additionalEnvironmentVariables) {
        //            environmentVariables.Add(additionalEnvironmentVariable.Key, additionalEnvironmentVariable.Value);
        //        }
        //    }

        //    var imageDetailsResult = this.GetImageDetails(ContainerType.SecurityService);
        //    if (imageDetailsResult.Value is not Success<(String imageName, Boolean useLatest)> imageDetails)
        //        throw new Exception($"Image details not found for {ContainerType.SecurityService}");

        //    ContainerBuilder securityServiceContainer = new ContainerBuilder(imageDetails.Value.imageName)
        //        .WithName(this.SecurityServiceContainerName)
        //        .WithEnvironment(environmentVariables)
        //        .WithPortBinding(DockerPorts.SecurityServiceDockerPort, DockerPorts.SecurityServiceDockerPort)
        //        .WithResourceMapping(this.IntegrationTestCertificate.CertificateDirectory, this.IntegrationTestCertificate.ContainerCertificateDirectory)
        //        .MountHostFolder(this.HostTraceFolder);

        //    return securityServiceContainer;
        //}

        private HttpClient CreateHttpClient()
        {
            if (this._httpsTestCertificate is null)
            {
                throw new InvalidOperationException("Integration test certificate was not initialised before HttpClient creation.");
            }

            using X509Certificate2 expectedCertificate = X509CertificateLoader.LoadPkcs12FromFile(
                this._httpsTestCertificate.ServerCertificatePath,
                this._httpsTestCertificate.Password,
                X509KeyStorageFlags.EphemeralKeySet);
            String expectedThumbprint = expectedCertificate.Thumbprint;

            HttpClientHandler handler = new()
            {
                ServerCertificateCustomValidationCallback = (_, certificate, _, sslPolicyErrors) =>
                    certificate is not null
                    && String.Equals(certificate.GetCertHashString(), expectedThumbprint, StringComparison.OrdinalIgnoreCase)
                    && (sslPolicyErrors & (SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateNotAvailable)) == SslPolicyErrors.None
            };
            return new HttpClient(handler, disposeHandler: true);
        }
        
        #endregion

        //public override Dictionary<String, String> GetAdditionalVariables(ContainerType containerType) {
        //    Dictionary<String, String> variables = base.GetAdditionalVariables(containerType);
        //    if (containerType == ContainerType.CallbackHandler) {
        //        variables["ASPNETCORE_ENVIRONMENT"] = "IntegrationTest";
        //    }

        //    variables["CONFIG_SERVICE_URL"] = $"https://{this.ConfigServiceContainerName}:{DockerPorts.ConfigServiceDockerPort}";

        //    return variables;
        //}
    }
}
