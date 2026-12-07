using FluentValidation.TestHelper;
using ONEVO.Application.Features.CoreHr.Employee.Commands.AddDependent;
using ONEVO.Application.Features.CoreHr.Employee.Commands.AddEmergencyContact;
using ONEVO.Application.Features.CoreHr.Employee.Commands.UpdatePersonalInformation;

namespace ONEVO.Tests.Unit.Features.CoreHr.Employee;

/// <summary>The profile dialog's phone, date of birth, gender and timezone rules.</summary>
public sealed class ProfileValidatorsTests
{
    private static UpdatePersonalInformationCommand Personal(
        string? phone = "+94771234567", DateOnly? dob = null, string? gender = null, string? zone = null) =>
        new("Jane", "Doe", phone, dob, gender, null, zone, [], "v1");

    private readonly UpdatePersonalInformationCommandValidator _personal = new();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("+94771234567")]
    [InlineData("+919876543210")]
    public void Phone_BlankOrE164_Passes(string? phone)
        => _personal.TestValidate(Personal(phone)).ShouldNotHaveValidationErrorFor(x => x.Phone);

    [Theory]
    [InlineData("0771234567")]
    [InlineData("+94 77 123 4567")]
    [InlineData("+0771234567")]
    [InlineData("+12345")]
    [InlineData("+9477123456789012")]
    public void Phone_NotE164_Fails(string phone)
        => _personal.TestValidate(Personal(phone)).ShouldHaveValidationErrorFor(x => x.Phone);

    [Fact]
    public void DateOfBirth_InTheFuture_Fails()
        => _personal.TestValidate(Personal(dob: DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2)))
            .ShouldHaveValidationErrorFor(x => x.DateOfBirth);

    [Theory]
    [InlineData(null)]
    [InlineData("male")]
    [InlineData("Female")]
    [InlineData("other")]
    public void Gender_KnownOrBlank_Passes(string? gender)
        => _personal.TestValidate(Personal(gender: gender)).ShouldNotHaveValidationErrorFor(x => x.Gender);

    [Fact]
    public void Gender_Unknown_Fails()
        => _personal.TestValidate(Personal(gender: "robot")).ShouldHaveValidationErrorFor(x => x.Gender);

    [Fact]
    public void Timezone_KnownOrBlank_Passes()
    {
        _personal.TestValidate(Personal(zone: "Asia/Colombo")).ShouldNotHaveValidationErrorFor(x => x.DisplayTimezone);
        _personal.TestValidate(Personal(zone: null)).ShouldNotHaveValidationErrorFor(x => x.DisplayTimezone);
    }

    [Fact]
    public void Timezone_Unknown_Fails()
        => _personal.TestValidate(Personal(zone: "Mars/Olympus")).ShouldHaveValidationErrorFor(x => x.DisplayTimezone);

    [Fact]
    public void EmergencyContact_PhoneMustBeE164()
    {
        var validator = new AddEmergencyContactCommandValidator();
        var ok = Make<AddEmergencyContactCommand>("+94771234567");
        var bad = Make<AddEmergencyContactCommand>("077-123 4567");
        validator.TestValidate(ok).ShouldNotHaveValidationErrorFor(x => x.Phone);
        validator.TestValidate(bad).ShouldHaveValidationErrorFor(x => x.Phone);
    }

    [Fact]
    public void Dependent_PhoneOptionalButE164()
    {
        var validator = new AddDependentCommandValidator();
        validator.TestValidate(Make<AddDependentCommand>(null)).ShouldNotHaveValidationErrorFor(x => x.Phone);
        validator.TestValidate(Make<AddDependentCommand>("12ab")).ShouldHaveValidationErrorFor(x => x.Phone);
    }

    private static T Make<T>(string? phone) => typeof(T).Name switch
    {
        nameof(AddEmergencyContactCommand) => (T)(object)new AddEmergencyContactCommand("Ana", "Sister", phone!, null, false),
        _ => (T)(object)new AddDependentCommand("Kid", "child", new DateOnly(2015, 1, 1), false, phone),
    };
}
