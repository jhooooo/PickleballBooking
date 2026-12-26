using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using PickleballBooking.Web.Models;

namespace PickleballBooking.Web.Controllers;

public sealed class AccountController(
    ILogger<AccountController> logger,
    UserManager<IdentityUser>? userManager = null,
    SignInManager<IdentityUser>? signInManager = null) : Controller
{
    private static readonly EventId IdentityUnavailableEvent = new(1000, "IdentityUnavailable");
    private static readonly EventId RegistrationRejectedEvent = new(1001, "RegistrationRejected");
    private static readonly EventId RegistrationSucceededEvent = new(1002, "RegistrationSucceeded");
    private static readonly EventId SignInFailedEvent = new(1003, "SignInFailed");
    private static readonly EventId SignInLockedOutEvent = new(1004, "SignInLockedOut");
    private static readonly EventId SignInSucceededEvent = new(1005, "SignInSucceeded");
    private static readonly EventId SignOutSucceededEvent = new(1006, "SignOutSucceeded");

    [HttpGet]
    public IActionResult Register()
    {
        return userManager is null
            ? IdentityUnavailable(nameof(Register))
            : View(new RegisterViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        if (userManager is null)
        {
            return IdentityUnavailable(nameof(Register));
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var email = model.Email.Trim();
        var user = new IdentityUser
        {
            UserName = email,
            Email = email
        };
        var result = await userManager.CreateAsync(user, model.Password);

        if (!result.Succeeded)
        {
            var errorCodes = string.Join(", ", result.Errors.Select(error => error.Code));
            logger.LogWarning(
                RegistrationRejectedEvent,
                "Registration did not complete. Identity error codes: {ErrorCodes}",
                errorCodes);

            var passwordErrors = result.Errors
                .Where(error => error.Code.StartsWith("Password", StringComparison.Ordinal))
                .ToArray();
            if (passwordErrors.Length > 0)
            {
                foreach (var error in passwordErrors)
                {
                    ModelState.AddModelError(nameof(model.Password), error.Description);
                }

                return View(model);
            }
        }
        else
        {
            logger.LogInformation(RegistrationSucceededEvent, "Registration completed.");
        }

        TempData["RegistrationMessage"] = "Continue by signing in, or return to registration if needed.";
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (userManager is null || signInManager is null)
        {
            return IdentityUnavailable(nameof(Login));
        }

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (userManager is null || signInManager is null)
        {
            return IdentityUnavailable(nameof(Login));
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var result = await signInManager.PasswordSignInAsync(
            model.Email.Trim(),
            model.Password,
            model.RememberMe,
            lockoutOnFailure: true);

        if (result.Succeeded)
        {
            logger.LogInformation(SignInSucceededEvent, "Sign-in succeeded.");
            return Url.IsLocalUrl(model.ReturnUrl)
                ? LocalRedirect(model.ReturnUrl!)
                : RedirectToAction("Index", "Home");
        }

        if (result.IsLockedOut)
        {
            logger.LogWarning(SignInLockedOutEvent, "Sign-in was rejected because the account is locked out.");
        }
        else
        {
            logger.LogInformation(SignInFailedEvent, "Sign-in failed.");
        }

        ModelState.AddModelError(string.Empty, result.IsLockedOut
            ? "This account is temporarily locked. Try again later."
            : "The email address or password is incorrect.");
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        if (signInManager is not null)
        {
            await signInManager.SignOutAsync();
            logger.LogInformation(SignOutSucceededEvent, "Sign-out succeeded.");
        }
        else
        {
            return IdentityUnavailable(nameof(Logout));
        }

        return RedirectToAction("Index", "Home");
    }

    private IActionResult IdentityUnavailable(string operation)
    {
        logger.LogError(
            IdentityUnavailableEvent,
            "Cannot process account operation {Operation} because Identity services are unavailable.",
            operation);
        return View("DatabaseUnavailable");
    }
}