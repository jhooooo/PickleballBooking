using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PickleballBooking.Web.Controllers;
using PickleballBooking.Web.Models;
using IdentitySignInResult = Microsoft.AspNetCore.Identity.SignInResult;

namespace PickleballBooking.Tests;

public sealed class AccountControllerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Register_ReturnsSameGenericOutcomeForIdentitySuccessOrFailure(bool succeeded)
    {
        var identityResult = succeeded
            ? IdentityResult.Success
            : IdentityResult.Failed(new IdentityError
            {
                Code = "DuplicateEmail",
                Description = "An account with this email already exists."
            });
        var userManager = new StubUserManager(identityResult);
        var controller = new AccountController(
            NullLogger<AccountController>.Instance,
            userManager)
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new StubTempDataProvider())
        };

        var result = await controller.Register(new RegisterViewModel
        {
            Email = " player@example.com ",
            Password = "Secure-pass1!",
            ConfirmPassword = "Secure-pass1!"
        });

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(AccountController.Login), redirect.ActionName);
        Assert.Equal(
            "Continue by signing in, or return to registration if needed.",
            controller.TempData["RegistrationMessage"]);
        Assert.Empty(controller.ModelState);
        Assert.Equal("player@example.com", userManager.CreatedUser?.Email);
        Assert.Equal("player@example.com", userManager.CreatedUser?.UserName);
    }

    [Fact]
    public async Task Register_InvalidModelDoesNotCallIdentity()
    {
        var userManager = new StubUserManager(IdentityResult.Success);
        var controller = CreateController(userManager);
        controller.ModelState.AddModelError(nameof(RegisterViewModel.Email), "Invalid email.");

        var result = await controller.Register(new RegisterViewModel
        {
            Email = "not-an-email",
            Password = "Secure-pass1!",
            ConfirmPassword = "Secure-pass1!"
        });

        Assert.IsType<ViewResult>(result);
        Assert.Equal(0, userManager.CreateCalls);
        Assert.Null(userManager.CreatedUser);
    }

    [Fact]
    public async Task Register_PasswordRuleErrorsStayOnRegistrationAndAreShown()
    {
        const string passwordError = "Passwords must be at least 8 characters.";
        var userManager = new StubUserManager(IdentityResult.Failed(new IdentityError
        {
            Code = "PasswordTooShort",
            Description = passwordError
        }));
        var controller = CreateController(userManager);
        var model = new RegisterViewModel
        {
            Email = "player@example.com",
            Password = "short",
            ConfirmPassword = "short"
        };

        var result = await controller.Register(model);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Null(view.ViewName);
        Assert.Same(model, view.Model);
        Assert.Contains(
            controller.ModelState[nameof(RegisterViewModel.Password)]!.Errors,
            error => error.ErrorMessage == passwordError);
        Assert.Null(controller.TempData["RegistrationMessage"]);
    }

    [Fact]
    public async Task Register_WhenIdentityThrows_PropagatesExceptionForCentralHandling()
    {
        var expected = new InvalidOperationException("Identity store unavailable.");
        var controller = CreateController(new StubUserManager(IdentityResult.Success, expected));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            controller.Register(new RegisterViewModel
            {
                Email = "player@example.com",
                Password = "Secure-pass1!",
                ConfirmPassword = "Secure-pass1!"
            }));

        Assert.Same(expected, exception);
    }

    [Fact]
    public async Task Login_WhenIdentityIsUnavailable_ReturnsDatabaseUnavailableViewAndLogsError()
    {
        var logger = new CapturingLogger<AccountController>();
        var controller = new AccountController(logger);

        var result = await controller.Login(new LoginViewModel());

        Assert.Equal("DatabaseUnavailable", Assert.IsType<ViewResult>(result).ViewName);
        var log = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, log.Level);
        Assert.Contains("Login", log.Message);
    }

    [Theory]
    [InlineData(false, "The email address or password is incorrect.")]
    [InlineData(true, "This account is temporarily locked. Try again later.")]
    public async Task Login_FailedOrLockedOutShowsExpectedGenericMessage(
        bool isLockedOut,
        string expectedMessage)
    {
        var userManager = new StubUserManager(IdentityResult.Success);
        var signInManager = new StubSignInManager(
            userManager,
            isLockedOut ? IdentitySignInResult.LockedOut : IdentitySignInResult.Failed);
        var controller = new AccountController(
            NullLogger<AccountController>.Instance,
            userManager,
            signInManager);

        var result = await controller.Login(new LoginViewModel
        {
            Email = " player@example.com ",
            Password = "wrong-password"
        });

        Assert.IsType<ViewResult>(result);
        Assert.Contains(controller.ModelState[string.Empty]!.Errors, error =>
            error.ErrorMessage == expectedMessage);
        Assert.Equal("player@example.com", signInManager.AttemptedUserName);
        Assert.True(signInManager.LockoutOnFailure);
    }

    [Fact]
    public async Task Login_InvalidModelDoesNotAttemptSignIn()
    {
        var userManager = new StubUserManager(IdentityResult.Success);
        var signInManager = new StubSignInManager(userManager, IdentitySignInResult.Success);
        var controller = new AccountController(
            NullLogger<AccountController>.Instance,
            userManager,
            signInManager);
        controller.ModelState.AddModelError(nameof(LoginViewModel.Email), "Invalid email.");

        var result = await controller.Login(new LoginViewModel
        {
            Email = "not-an-email",
            Password = "password"
        });

        Assert.IsType<ViewResult>(result);
        Assert.Equal(0, signInManager.SignInCalls);
    }

    [Theory]
    [InlineData(null, "/")]
    [InlineData("https://example.com", "/")]
    [InlineData("/Bookings/Mine", "/Bookings/Mine")]
    public async Task Login_SuccessRedirectsToLocalReturnUrlOrReactHome(string? returnUrl, string expected)
    {
        var userManager = new StubUserManager(IdentityResult.Success);
        var controller = new AccountController(
            NullLogger<AccountController>.Instance,
            userManager,
            new StubSignInManager(userManager, IdentitySignInResult.Success))
        {
            Url = new UrlHelper(new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()))
        };

        var result = await controller.Login(new LoginViewModel
        {
            Email = "player@example.com",
            Password = "password",
            ReturnUrl = returnUrl
        });

        Assert.Equal(expected, Assert.IsType<LocalRedirectResult>(result).Url);
    }

    [Fact]
    public async Task Logout_RedirectsToReactHome()
    {
        var userManager = new StubUserManager(IdentityResult.Success);
        var controller = new AccountController(
            NullLogger<AccountController>.Instance,
            userManager,
            new StubSignInManager(userManager, IdentitySignInResult.Success));

        Assert.Equal("/", Assert.IsType<LocalRedirectResult>(await controller.Logout()).Url);
    }

    [Fact]
    public async Task Register_LogsIdentityErrorCodesWithoutLoggingEmailOrErrorDescription()
    {
        const string email = "player@example.com";
        const string errorDescription = "An account with this email already exists.";
        var logger = new CapturingLogger<AccountController>();
        var controller = new AccountController(
            logger,
            new StubUserManager(IdentityResult.Failed(new IdentityError
            {
                Code = "DuplicateEmail",
                Description = errorDescription
            })))
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new StubTempDataProvider())
        };

        await controller.Register(new RegisterViewModel
        {
            Email = email,
            Password = "Secure-pass1!",
            ConfirmPassword = "Secure-pass1!"
        });

        var log = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, log.Level);
        Assert.Contains("DuplicateEmail", log.Message);
        Assert.DoesNotContain(email, log.Message);
        Assert.DoesNotContain(errorDescription, log.Message);
    }

    private static AccountController CreateController(StubUserManager userManager)
    {
        return new AccountController(NullLogger<AccountController>.Instance, userManager)
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new StubTempDataProvider())
        };
    }

    private sealed class StubUserManager(IdentityResult createResult, Exception? createException = null)
        : UserManager<IdentityUser>(
            new StubUserStore(),
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            new PasswordHasher<IdentityUser>(),
            [],
            [],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            new ServiceCollection().BuildServiceProvider(),
            NullLogger<UserManager<IdentityUser>>.Instance)
    {
        public int CreateCalls { get; private set; }

        public IdentityUser? CreatedUser { get; private set; }

        public override Task<IdentityResult> CreateAsync(IdentityUser user, string password)
        {
            CreateCalls++;
            CreatedUser = user;
            if (createException is not null)
            {
                return Task.FromException<IdentityResult>(createException);
            }

            return Task.FromResult(createResult);
        }
    }

    private sealed class StubSignInManager(
        UserManager<IdentityUser> userManager,
        IdentitySignInResult signInResult)
        : SignInManager<IdentityUser>(
            userManager,
            new HttpContextAccessor(),
            new UserClaimsPrincipalFactory<IdentityUser>(
                userManager,
                Microsoft.Extensions.Options.Options.Create(new IdentityOptions())),
            Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
            NullLogger<SignInManager<IdentityUser>>.Instance,
            new AuthenticationSchemeProvider(
                Microsoft.Extensions.Options.Options.Create(new AuthenticationOptions())),
            new DefaultUserConfirmation<IdentityUser>())
    {
        public int SignInCalls { get; private set; }

        public string? AttemptedUserName { get; private set; }

        public bool LockoutOnFailure { get; private set; }

        public override Task<IdentitySignInResult> PasswordSignInAsync(
            string userName,
            string password,
            bool isPersistent,
            bool lockoutOnFailure)
        {
            SignInCalls++;
            AttemptedUserName = userName;
            LockoutOnFailure = lockoutOnFailure;
            return Task.FromResult(signInResult);
        }

        public override Task SignOutAsync() => Task.CompletedTask;
    }

    private sealed class StubUserStore : IUserStore<IdentityUser>
    {
        public Task<IdentityResult> CreateAsync(IdentityUser user, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityResult> UpdateAsync(IdentityUser user, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityResult> DeleteAsync(IdentityUser user, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string> GetUserIdAsync(IdentityUser user, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string?> GetUserNameAsync(IdentityUser user, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SetUserNameAsync(IdentityUser user, string? userName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string?> GetNormalizedUserNameAsync(IdentityUser user, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SetNormalizedUserNameAsync(IdentityUser user, string? normalizedName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public void Dispose()
        {
        }
    }

    private sealed class StubTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception)));
        }
    }

}
