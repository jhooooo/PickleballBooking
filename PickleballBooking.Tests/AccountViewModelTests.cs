using System.ComponentModel.DataAnnotations;
using PickleballBooking.Web.Models;

namespace PickleballBooking.Tests;

public sealed class AccountViewModelTests
{
    [Fact]
    public void RegisterViewModel_AcceptsMatchingRequiredFieldsAndValidEmail()
    {
        var model = new RegisterViewModel
        {
            Email = "player@example.com",
            Password = "Secure-pass1!",
            ConfirmPassword = "Secure-pass1!"
        };

        Assert.Empty(Validate(model));
    }

    [Fact]
    public void RegisterViewModel_RejectsInvalidEmail()
    {
        var model = new RegisterViewModel
        {
            Email = "not-an-email",
            Password = "Secure-pass1!",
            ConfirmPassword = "Secure-pass1!"
        };

        var errors = Validate(model);

        Assert.Contains(errors, error => error.MemberNames.Contains(nameof(RegisterViewModel.Email)));
    }

    [Fact]
    public void RegisterViewModel_RejectsMismatchedPasswordConfirmation()
    {
        var model = new RegisterViewModel
        {
            Email = "player@example.com",
            Password = "Secure-pass1!",
            ConfirmPassword = "Different-pass1!"
        };

        var errors = Validate(model);

        Assert.Contains(errors, error => error.MemberNames.Contains(nameof(RegisterViewModel.ConfirmPassword)));
    }

    [Fact]
    public void LoginViewModel_RequiresEmailAndPassword()
    {
        var errors = Validate(new LoginViewModel());

        Assert.Contains(errors, error => error.MemberNames.Contains(nameof(LoginViewModel.Email)));
        Assert.Contains(errors, error => error.MemberNames.Contains(nameof(LoginViewModel.Password)));
    }

    private static List<ValidationResult> Validate(object model)
    {
        var validationResults = new List<ValidationResult>();
        var context = new ValidationContext(model);

        Validator.TryValidateObject(model, context, validationResults, validateAllProperties: true);

        return validationResults;
    }
}
