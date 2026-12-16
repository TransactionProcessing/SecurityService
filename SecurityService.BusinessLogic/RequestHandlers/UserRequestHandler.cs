using MediatR;
using TransactionProcessing.Pagination;
using MessagingService.Client;
using MessagingService.DataTransferObjects;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using SecurityService.BusinessLogic.Requests;
using SecurityService.Database.DbContexts;
using SecurityService.Database.Entities;
using SecurityService.DataTransferObjects;
using SecurityService.Models;
using TransactionProcessing.UnionResults;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using TransactionProcessing.Shared.Logger;

namespace SecurityService.BusinessLogic.RequestHandlers;

public sealed class UserRequestHandler :
    IRequestHandler<SecurityServiceCommands.CreateUserCommand, Result>,
    IRequestHandler<SecurityServiceQueries.GetUserQuery, Result<UserDetails>>,
    IRequestHandler<SecurityServiceQueries.GetUsersQuery, Result<PagedResponse<UserDetails>>>,
    IRequestHandler<SecurityServiceCommands.ChangeUserPasswordCommand, Result<ChangeUserPasswordResult>>,
    IRequestHandler<SecurityServiceCommands.ConfirmUserEmailAddressCommand, Result>,
    IRequestHandler<SecurityServiceCommands.SendWelcomeEmailCommand, Result>,
    IRequestHandler<SecurityServiceCommands.ProcessPasswordResetConfirmationCommand, Result<String>>,
    IRequestHandler<SecurityServiceCommands.ProcessPasswordResetRequestCommand, Result>,
    IRequestHandler<SecurityServiceCommands.ProcessAccountActivationCommand, Result>
{
    private readonly UserManager<ApplicationUser> UserManager;
    private readonly IPasswordHasher<ApplicationUser> PasswordHasher;
    private readonly IOptions<ServiceOptions> Options;
    private readonly IMessagingServiceClient MessagingServiceClient;
    private readonly IClientJwtService ClientJwtService;
    private readonly SecurityServiceDbContext DbContext;
    private readonly IHostEnvironment HostEnvironment;


    public UserRequestHandler(UserManager<ApplicationUser> userManager, IPasswordHasher<ApplicationUser> passwordHasher,
                              IOptions<ServiceOptions> options, IMessagingServiceClient messagingServiceClient,
                              IClientJwtService clientJwtService,
                              SecurityServiceDbContext dbContext,
                              IHostEnvironment hostEnvironment) {

        

        this.UserManager = userManager;
        this.PasswordHasher = passwordHasher;
        this.Options = options;
        this.MessagingServiceClient = messagingServiceClient;
        this.ClientJwtService = clientJwtService;
        this.DbContext = dbContext;
        this.HostEnvironment = hostEnvironment;
    }

    private TokenResponse TokenResponse;

    private async Task<TokenResponse> GetToken()
    {
        // Get a token to talk to the estate service
        String clientId = this.Options.Value.ClientId;

        if (this.TokenResponse == null) {
            String clientToken = this.ClientJwtService.CreateClientAssertion(clientId, this.Options.Value.IssuerUrl, 60);
            this.TokenResponse = TokenResponse.Create(clientToken, null, 3600, DateTimeOffset.Now, DateTimeOffset.Now.AddSeconds(3600));
        }

        return this.TokenResponse;
    }

    private async Task<Result> SendConfirmationEmail(ApplicationUser newIdentityUser, CancellationToken cancellationToken)
    {
        // If we are here we have created the user
        String confirmationToken = await this.UserManager.GenerateEmailConfirmationTokenAsync(newIdentityUser);
        confirmationToken = UrlEncoder.Default.Encode(confirmationToken);
        String uri = $"{this.Options.Value.PublicOrigin}/Account/ConfirmEmail?userName={newIdentityUser.UserName}&confirmationToken={confirmationToken}";

        TokenResponse token = await this.GetToken();
        SendEmailRequest emailRequest = this.BuildEmailConfirmationRequest(newIdentityUser, uri);
        Result sendEmailResult = await this.MessagingServiceClient.SendEmail(token.AccessToken, emailRequest, cancellationToken);
        if (!sendEmailResult.IsSuccess()) {
            Logger.LogWarning("Error sending email to {emailaddress} as part of user creation {result}", newIdentityUser.Email, sendEmailResult);
            return Results.Fail(sendEmailResult.GetErrorMessage()!);
        }

        return Results.Ok();
    }

    private SendEmailRequest BuildEmailConfirmationRequest(ApplicationUser user,
                                                           String emailConfirmationToken)
    {
        StringBuilder mesasgeBuilder = new();

        mesasgeBuilder.Append("<html>");
        mesasgeBuilder.Append("<body>");
        mesasgeBuilder.Append("<p><strong>Thank you for registering</strong></p>");
        mesasgeBuilder.Append("<p></p>");
        mesasgeBuilder.Append($"<p>Please <a href=\"{emailConfirmationToken}\">click here</a> to confirm your email address.</p>");
        mesasgeBuilder.Append("<p>Thanks for your registration.</p>");
        mesasgeBuilder.Append("</body>");
        mesasgeBuilder.Append("</html>");

        SendEmailRequest request = new()
        {
            Body = mesasgeBuilder.ToString(),
            ConnectionIdentifier = Guid.NewGuid(),
            FromAddress = "golfhandicapping@btinternet.com",
            IsHtml = true,
            Subject = "Email Address Confirmation",
            ToAddresses = new List<String>{
                user.Email,
                "stuart_ferguson1@outlook.com"
            }
        };

        return request;
    }

    private SendEmailRequest BuildActivationEmail(string emailAddress,
                                                  string activationUri)
    {
        StringBuilder mesasgeBuilder = new StringBuilder();
        mesasgeBuilder.AppendLine("<html><body>");
        mesasgeBuilder.AppendLine("<p>Welcome to Transaction Processing System</p>");
        mesasgeBuilder.AppendLine("<p></p>");
        mesasgeBuilder.AppendLine("<p>Please activate your account by choosing a password:</p>");
        mesasgeBuilder.AppendLine("<table>");
        mesasgeBuilder.AppendLine("<tr><td><strong>User Name</strong></td></tr>");
        mesasgeBuilder.AppendLine($"<tr><td id=\"username\">{emailAddress}</td></tr>");
        mesasgeBuilder.AppendLine($"<tr><td><a href=\"{activationUri}\">Activate account</a></td></tr>");
        mesasgeBuilder.AppendLine("</table>");
        mesasgeBuilder.AppendLine("</body></html>");

        SendEmailRequest request = new()
        {
            Body = mesasgeBuilder.ToString(),
            ConnectionIdentifier = Guid.NewGuid(),
            FromAddress = "golfhandicapping@btinternet.com",
            IsHtml = true,
            Subject = "Welcome to Transaction Processing",
            ToAddresses = new List<string>
            {
                emailAddress,
                "stuart_ferguson1@outlook.com"
            }
        };

        return request;
    }

    public async Task<Result> Handle(SecurityServiceCommands.CreateUserCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.UserName)) {
            command = command with { UserName = command.EmailAddress };
        }

        var existingUser = await this.UserManager.FindByNameAsync(command.UserName);
        if (existingUser is not null)
        {
            return Results.Conflict($"A user named '{command.UserName}' already exists.");
        }

        var newIdentityUser = new ApplicationUser
        {
            UserName = command.UserName,
            Email = command.EmailAddress,
            PhoneNumber = command.PhoneNumber,
            GivenName = command.GivenName,
            MiddleName = command.MiddleName,
            FamilyName = command.FamilyName,
            EmailConfirmed = string.IsNullOrWhiteSpace(command.EmailAddress),
            RegistrationDateTime = DateTime.UtcNow,
        };

        bool hasEmailAddress = String.IsNullOrWhiteSpace(command.EmailAddress) == false;
        bool shouldUseProvidedPassword = hasEmailAddress == false ||
                                          (this.HostEnvironment.IsEnvironment("IntegrationTest") &&
                                           this.Options.Value.UserOptions.UseProvidedPasswordForEmailUsers);
        if (shouldUseProvidedPassword)
        {
            Result<String> passwordValueResult = String.IsNullOrEmpty(command.Password)
                ? PasswordGenerator.GenerateRandomPassword(this.Options.Value.PasswordOptions)
                : Results.Ok(command.Password);

            if (passwordValueResult.Value is not Success<String> password)
                return Results.Fail(passwordValueResult.GetErrors().FirstOrDefault()?.Message ?? "Unable to generate password.");

            newIdentityUser.PasswordHash = this.PasswordHasher.HashPassword(newIdentityUser, password.Value);

            if (String.IsNullOrEmpty(newIdentityUser.PasswordHash))
                return Results.Fail("Error generating password hash value, hash was null or empty");
        }

        // Create the User
        Result createResult = await this.CreateUser(newIdentityUser);
        Result addRolesToUserResult = await this.AddRolesToUser(newIdentityUser, command.Roles);
        Result addClaimsToUserResult = await this.AddClaimsToUser(newIdentityUser, command);

        Result result = (createResult.IsSuccess(), addRolesToUserResult.IsSuccess(), addClaimsToUserResult.IsSuccess()) switch
        {
            (true, true, true) => hasEmailAddress ? await SendConfirmationEmail(newIdentityUser, cancellationToken) : Results.Ok(),
            _ => await this.DeleteUser(createResult, addRolesToUserResult, addClaimsToUserResult, newIdentityUser)
        };
        return result; }

    private async Task<Result> DeleteUser(Result createResult, Result addRolesToUserResult, Result addClaimsToUserResult, ApplicationUser identityUserToDelete)
    {
        // User has been created so need to remove this
        IdentityResult deleteResult = await this.UserManager.DeleteAsync(identityUserToDelete);

        if (deleteResult.Succeeded == false)
        {
            return Results.Fail($"Error deleting user {identityUserToDelete.UserName} as part of cleanup {deleteResult}");
        }

        return Results.Fail($"At least one part of the user creation failed - createResult: {createResult.IsSuccess()} addRolesToUserResult: {addRolesToUserResult.IsSuccess()} addClaimsToUserResult: {addClaimsToUserResult.IsSuccess()}");
    }

    private async Task<Result> CreateUser(ApplicationUser newIdentityUser)
    {
        var createResult = await this.UserManager.CreateAsync(newIdentityUser);

        if (!createResult.Succeeded)
        {
            return Results.Fail($"Error creating user {newIdentityUser.UserName} {createResult}");
        }
        return Results.Ok();
    }

    private async Task<Result> AddRolesToUser(ApplicationUser newIdentityUser, List<String> roles)
    {
        // Add the requested roles to the user
        if (roles != null && roles.Any())
        {
            List<string> missingRoles = new();
            foreach (string role in roles.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (await this.UserManager.IsInRoleAsync(newIdentityUser, role))
                {
                    continue;
                }

                IdentityRole? existingRole = await this.DbContext.Roles.SingleOrDefaultAsync(item => item.NormalizedName == role.ToUpperInvariant());
                if (existingRole == null)
                {
                    missingRoles.Add(role);
                }
            }

            if (missingRoles.Count > 0)
            {
                return Results.Fail($"Error adding roles [{String.Join(",", missingRoles)}] to user {newIdentityUser.UserName} because the roles do not exist");
            }

            IdentityResult addRolesResult = await this.UserManager.AddToRolesAsync(newIdentityUser, roles);

            if (!addRolesResult.Succeeded)
            {
                return Results.Fail($"Error adding roles [{String.Join(",", roles)}] to user {newIdentityUser.UserName} {addRolesResult}");
            }
        }

        return Results.Ok();
    }

    private async Task<Result> AddClaimsToUser(ApplicationUser newIdentityUser, SecurityServiceCommands.CreateUserCommand command)
    {
        // Add the requested claims
        List<Claim> claimsToAdd = new List<Claim>();
        if (command.Claims != null)
        {
            foreach (KeyValuePair<String, String> claim in command.Claims)
            {
                claimsToAdd.Add(new Claim(claim.Key, claim.Value));
            }
        }

        // Add the email address and role as claims
        if (command.Roles != null)
        {
            foreach (String requestRole in command.Roles)
            {
                claimsToAdd.Add(new Claim(  ClaimTypes.Role, requestRole));
            }
        }

        claimsToAdd.Add(new Claim(ClaimTypes.Email, command.EmailAddress));
        claimsToAdd.Add(new Claim(ClaimTypes.GivenName, command.GivenName));
        claimsToAdd.Add(new Claim(ClaimTypes.Surname, command.FamilyName));

        if (String.IsNullOrEmpty(command.MiddleName) == false)
        {
            claimsToAdd.Add(new Claim("middle_name", command.MiddleName));
        }

        var addClaimsResult = await this.UserManager.AddClaimsAsync(newIdentityUser, claimsToAdd);

        if (!addClaimsResult.Succeeded)
        {
            List<String> claimList = new List<String>();
            claimsToAdd.ForEach(c => claimList.Add($"Name: {c.Type} Value: {c.Value}"));
            return Results.Fail($"Error adding claims [{String.Join(",", claimsToAdd)}] to user {newIdentityUser.UserName} {addClaimsResult}");
        }

        return Results.Ok();
    }

    public async Task<Result<UserDetails>> Handle(SecurityServiceQueries.GetUserQuery query, CancellationToken cancellationToken)
    {
        var user = await this.UserManager.Users.SingleOrDefaultAsync(item => item.Id == query.UserId, cancellationToken);
        return user is null
            ? new Error(ErrorType.NotFound, $"No user found with id '{query.UserId}'.")
            : Results.Ok(await this.MapAsync(user));
    }

    public async Task<Result<PagedResponse<UserDetails>>> Handle(SecurityServiceQueries.GetUsersQuery query, CancellationToken cancellationToken)
    {
        PaginationRequest pagination = query.Pagination ?? new();
        if (pagination.Validate() is { } error)
            return new Error(ErrorType.Validation, error);

        var usersQuery = this.UserManager.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.UserName))
            usersQuery = usersQuery.Where(user => user.UserName != null && user.UserName.Contains(query.UserName));
        var page = await usersQuery.OrderBy(user => user.UserName).ThenBy(user => user.Id).Paginate(pagination, cancellationToken);
        var results = new List<UserDetails>();
        foreach (var user in page.Items)
            results.Add(await this.MapAsync(user));
        return Results.Ok(PagedResponse<UserDetails>.Create(results, pagination, page.TotalCount));
    }

    private async Task<UserDetails> MapAsync(ApplicationUser user)
    {
        var claims = await this.UserManager.GetClaimsAsync(user);
        var roles = await this.UserManager.GetRolesAsync(user);

        return new UserDetails(
            user.Id,
            user.UserName ?? string.Empty,
            user.Email,
            user.PhoneNumber,
            user.GivenName,
            user.MiddleName,
            user.FamilyName,
            user.RegistrationDateTime,
            claims.GroupBy(claim => claim.Type, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.OrdinalIgnoreCase),
            roles.ToArray());
    }

    public async Task<Result> Handle(SecurityServiceCommands.ConfirmUserEmailAddressCommand command,
                                     CancellationToken cancellationToken)
    {
        ApplicationUser? identityUser = await this.UserManager.FindByNameAsync(command.UserName);

        if (identityUser == null)
        {
            return Results.NotFound($"No user found with username {command.UserName}");
        }

        IdentityResult result = await this.UserManager.ConfirmEmailAsync(identityUser, command.ConfirmEmailToken);
        if (result.Succeeded == false)
        {
            return Results.Fail($"Errors during confirm email for user [{command.UserName}]");
        }

        return Results.Ok();
    }

    public async Task<Result> Handle(SecurityServiceCommands.SendWelcomeEmailCommand command,
                                     CancellationToken cancellationToken)
    {
        ApplicationUser? user = await this.UserManager.FindByNameAsync(command.Username);
        if (user == null)
        {
            return Results.NotFound($"No user found with username {command.Username}");
        }

        return await this.SendActivationEmail(user, cancellationToken);
    }

    public async Task<Result> Handle(SecurityServiceCommands.ResendWelcomeEmailCommand command,
                                     CancellationToken cancellationToken)
    {
        ApplicationUser? user = await this.UserManager.FindByNameAsync(command.Username);
        if (user == null)
        {
            return Results.NotFound($"No user found with username {command.Username}");
        }

        if (user.EmailConfirmed == false)
            return await this.SendConfirmationEmail(user, cancellationToken);

        return await this.SendActivationEmail(user, cancellationToken);
    }

    private async Task<Result> SendActivationEmail(ApplicationUser user, CancellationToken cancellationToken)
    {
        String activationToken = await this.UserManager.GeneratePasswordResetTokenAsync(user);
        String emailAddress = user.Email ?? user.UserName ?? string.Empty;
        String uri = QueryHelpers.AddQueryString(
            $"{this.Options.Value.PublicOrigin}/Account/ActivateAccount",
            new Dictionary<string, string?>
            {
                ["userName"] = user.UserName,
                ["activationToken"] = activationToken
            });

        TokenResponse token = await this.GetToken();
        SendEmailRequest emailRequest = this.BuildActivationEmail(emailAddress, uri);
        Result sendEmailResult = await this.MessagingServiceClient.SendEmail(token.AccessToken, emailRequest, cancellationToken);
        if (!sendEmailResult.IsSuccess())
            return Results.Fail(sendEmailResult.GetErrorMessage()!);

        return Results.Ok();
    }

    public async Task<Result> Handle(SecurityServiceCommands.ProcessAccountActivationCommand command,
                                     CancellationToken cancellationToken)
    {
        ApplicationUser? user = await this.UserManager.FindByNameAsync(command.Username);
        if (user == null)
            return Results.NotFound($"User '{command.Username}' was not found.");

        IdentityResult result = await this.UserManager.ResetPasswordAsync(user, command.Token, command.Password);
        if (result.Succeeded == false)
            return Results.Fail("The account activation link is invalid or has expired.");

        return Results.Ok();
    }




    public static class PasswordGenerator {
        public static Result<string> GenerateRandomPassword(PasswordOptions? opts = null) {
            opts ??= DefaultOptions();

            var categories = BuildCategories(opts);
            var result = ValidateUniqueCharRequirement(opts, categories);
            if (!result.IsSuccess())
                return result.GetErrors()[0];

            var chars = new List<char>();

            AddRequiredCategoryChars(chars, categories);
            FillRemainingChars(chars, opts, categories);
            SecureShuffle(chars);

            return Results.Ok<String>(new string(chars.ToArray()));
        }

        private static PasswordOptions DefaultOptions() =>
            new() {
                RequiredLength = 8,
                RequireDigit = true,
                RequireLowercase = true,
                RequireNonAlphanumeric = true,
                RequireUppercase = true
            };

        private static List<string> BuildCategories(PasswordOptions opts) {
            var list = new List<string>();
            if (opts.RequireUppercase) list.Add("ABCDEFGHJKLMNOPQRSTUVWXYZ");
            if (opts.RequireLowercase) list.Add("abcdefghijkmnopqrstuvwxyz");
            if (opts.RequireDigit) list.Add("0123456789");
            if (opts.RequireNonAlphanumeric) list.Add("!@$?_-");
            if (!list.Any()) list.Add("abcdefghijkmnopqrstuvwxyz0123456789");
            return list;
        }

        private static Result ValidateUniqueCharRequirement(PasswordOptions opts,
                                                            List<string> categories) {
            var all = string.Concat(categories).Distinct().Count();
            if (opts.RequiredUniqueChars > all)
                return Results.Fail($"RequiredUniqueChars ({opts.RequiredUniqueChars}) exceeds available unique characters ({all}).");

            return Results.Ok();
        }

        private static void AddRequiredCategoryChars(List<char> chars,
                                                     List<string> categories) {
            foreach (var cat in categories)
                chars.Add(cat[RandomNumberGenerator.GetInt32(cat.Length)]);
        }

        private static void FillRemainingChars(List<char> chars,
                                               PasswordOptions opts,
                                               List<string> categories) {
            while (chars.Count < opts.RequiredLength || chars.Distinct().Count() < opts.RequiredUniqueChars) {
                var set = categories[RandomNumberGenerator.GetInt32(categories.Count)];
                chars.Add(set[RandomNumberGenerator.GetInt32(set.Length)]);
            }
        }

        private static void SecureShuffle(List<char> chars) {
            for (int i = chars.Count - 1; i > 0; i--) {
                int j = RandomNumberGenerator.GetInt32(i + 1);
                (chars[i], chars[j]) = (chars[j], chars[i]);
            }
        }

    }

    public async Task<Result<ChangeUserPasswordResult>> Handle(SecurityServiceCommands.ChangeUserPasswordCommand command,
                                                               CancellationToken cancellationToken) {
        // Find the user based on the user name passed in
        ApplicationUser user = await this.UserManager.FindByNameAsync(command.UserName);

        if (user == null) {
            // this prevents giving away info to a potential hacker...
            return new Error(ErrorType.NotFound, $"User '{command.UserName}' was not found.");
        }

        IdentityResult result = await this.UserManager.ChangePasswordAsync(user,
            command.CurrentPassword,
            command.NewPassword);

        if (result.Succeeded == false)
        {
            // Log any errors
            StringBuilder errors = new StringBuilder();
            foreach (IdentityError identityError in result.Errors)
            {
                errors.AppendLine($"Code {identityError.Code} Description {identityError.Description}");
            }

            return new Error(ErrorType.Failure, $"Errors during password change for user [{command.UserName}] and Client [{command.ClientId}]: {errors}");
        }

        // build the redirect uri
        var client = await this.DbContext.ClientDefinitions.Where(c => c.ClientId == command.ClientId).SingleOrDefaultAsync(cancellationToken);

        if (client == null) {
            return new Error(ErrorType.Validation, $"Client not found for clientId {command.ClientId}");
        }

        return Results.Ok(new ChangeUserPasswordResult { IsSuccessful = true, RedirectUri = client.ClientUri });
    }

    public async Task<Result> Handle(SecurityServiceCommands.ProcessPasswordResetRequestCommand command,
                                     CancellationToken cancellationToken) {
        // Find the user based on the user name passed in
        ApplicationUser user = await this.UserManager.FindByNameAsync(command.Username);

        if (user == null) {
            return Results.Ok();
        }

        // User has been found so send an email with reset details
        String resetToken = await this.UserManager.GeneratePasswordResetTokenAsync(user);
        String uri = QueryHelpers.AddQueryString(
            $"{this.Options.Value.PublicOrigin}/Account/ResetPassword",
            new Dictionary<string, string?>
            {
                ["userName"] = user.UserName,
                ["resetToken"] = resetToken,
                ["clientId"] = command.ClientId
            });

        TokenResponse token = await this.GetToken();
        SendEmailRequest emailRequest = this.BuildPasswordResetEmailRequest(user, uri);

        Result result = await this.MessagingServiceClient.SendEmail(token.AccessToken, emailRequest, cancellationToken);
        if (!result.IsSuccess())
            return Results.Fail(result.GetErrorMessage()!);

        return Results.Ok();
    }

    private SendEmailRequest BuildPasswordResetEmailRequest(ApplicationUser user,
                                                            String resetToken)
    {
        StringBuilder mesasgeBuilder = new StringBuilder();

        mesasgeBuilder.Append("<html>");
        mesasgeBuilder.Append("<body>");
        mesasgeBuilder.Append("<p><strong>Thanks for your password reset request</strong></p>");
        mesasgeBuilder.Append("<p></p>");
        mesasgeBuilder.Append($"<p>Please <a href=\"{resetToken}\">click here</a> to confirm this password reset was from you.</p>");
        mesasgeBuilder.Append("<p>Thanks for your password reset request.</p>");
        mesasgeBuilder.Append("</body>");
        mesasgeBuilder.Append("</html>");

        SendEmailRequest request = new()
        {
            Body = mesasgeBuilder.ToString(),
            ConnectionIdentifier = Guid.NewGuid(),
            FromAddress = "golfhandicapping@btinternet.com",
            IsHtml = true,
            Subject = "Password Reset Requested",
            ToAddresses = new List<String>{
                user.Email,
                "stuart_ferguson1@outlook.com"
            }
        };

        return request;
    }

    public async Task<Result<String>> Handle(SecurityServiceCommands.ProcessPasswordResetConfirmationCommand command,
                                             CancellationToken cancellationToken) {
        // Find the user based on the user name passed in
        ApplicationUser user = await this.UserManager.FindByNameAsync(command.Username);

        if (user == null)
        {
            // this prevents giving away info to a potential hacker...
            return new Error(ErrorType.NotFound, $"user not found for username {command.Username}");
        }

        IdentityResult result = await this.UserManager.ResetPasswordAsync(user, command.Token, command.Password);

        // handle the result... 
        if (result.Succeeded == false)
        {
            // Log any errors
            StringBuilder errors = new StringBuilder();
            foreach (IdentityError identityError in result.Errors)
            {
                errors.AppendLine($"Code {identityError.Code} Description {identityError.Description}");
            }

            return new Error(ErrorType.Failure, $"Errors during password reset for user [{command.Username}] and Client [{command.ClientId}]: {errors}");
        }

        // build the redirect uri
        var client = await this.DbContext.ClientDefinitions.Where(c => c.ClientId == command.ClientId).SingleOrDefaultAsync(cancellationToken);

        if (client == null)
        {
            return new Error(ErrorType.Validation, $"Client not found for clientId {command.ClientId}");
        }

        return Results.Ok<String>(client.ClientUri);
    }
}
