using FluentValidation.TestHelper;
using ONEVO.Application.Features.CoreHr.Employee.Commands.AddMyDocument;
using ONEVO.Application.Features.DevPlatform.AppCatalog.Commands.SetGlobalApplicationLogo;
using ONEVO.Application.Features.Leave.Request.Commands.UploadLeaveDocument;
using ONEVO.Application.Features.Monitoring.Screenshots.Commands.SubmitPeriodicScreenshot;
using ONEVO.Application.Features.Storage.File.Commands.UploadFile;
using ONEVO.Application.Features.Storage.File.Validation;
using ONEVO.Application.Features.WorkManagement.Objectives.Commands.UploadObjectiveAsset;
using ONEVO.Application.Features.WorkManagement.Tasks.Commands.CreateTaskPendingUpload;
using static ONEVO.Tests.Unit.Features.Validation.Remaining.ValidationTestData;

namespace ONEVO.Tests.Unit.Features.Validation.Remaining;

/// <summary>Task 19b: file uploads.</summary>
public sealed class UploadValidatorTests
{
    // ---- Uploads ----

    [Fact]
    public void Uploads_AtLimits_Pass()
    {
        new UploadFileCommandValidator().TestValidate(new UploadFileCommand("avatar", S(255), S(150), EmptyStream())).ShouldNotHaveAnyValidationErrors();
        new CreateTaskPendingUploadCommandValidator().TestValidate(new CreateTaskPendingUploadCommand("task_attachment", "a.pdf", "application/pdf", EmptyStream()))
            .ShouldNotHaveAnyValidationErrors();
        new UploadObjectiveAssetCommandValidator().TestValidate(new UploadObjectiveAssetCommand(Guid.NewGuid(), "a.png", "image/png", EmptyStream()))
            .ShouldNotHaveAnyValidationErrors();
        new UploadLeaveDocumentCommandValidator().TestValidate(new UploadLeaveDocumentCommand("note.pdf", "application/pdf", EmptyStream()))
            .ShouldNotHaveAnyValidationErrors();
        new SubmitPeriodicScreenshotCommandValidator().TestValidate(new SubmitPeriodicScreenshotCommand("s.jpg", "image/jpeg", EmptyStream(), DateTimeOffset.UtcNow))
            .ShouldNotHaveAnyValidationErrors();
        new SetGlobalApplicationLogoCommandValidator().TestValidate(new SetGlobalApplicationLogoCommand(Guid.NewGuid(), [], S(100), Guid.NewGuid()))
            .ShouldNotHaveAnyValidationErrors();
        new AddMyDocumentCommandValidator().TestValidate(new AddMyDocumentCommand(Guid.NewGuid(), "passport", S(150))).ShouldNotHaveAnyValidationErrors();
    }

    [Fact]
    public void Uploads_OverLimits_Fail()
    {
        var file = new UploadFileCommandValidator().TestValidate(new UploadFileCommand(S(101), S(256), S(151), EmptyStream()));
        file.ShouldHaveValidationErrorFor(x => x.Purpose);
        file.ShouldHaveValidationErrorFor(x => x.FileName);
        file.ShouldHaveValidationErrorFor(x => x.ContentType);

        new CreateTaskPendingUploadCommandValidator().TestValidate(new CreateTaskPendingUploadCommand("x", S(256), "a/b", EmptyStream()))
            .ShouldHaveValidationErrorFor(x => x.OriginalFileName);
        new UploadObjectiveAssetCommandValidator().TestValidate(new UploadObjectiveAssetCommand(Guid.NewGuid(), "a.png", S(151), EmptyStream()))
            .ShouldHaveValidationErrorFor(x => x.ContentType);
        new UploadLeaveDocumentCommandValidator().TestValidate(new UploadLeaveDocumentCommand(S(256), "a/b", EmptyStream()))
            .ShouldHaveValidationErrorFor(x => x.FileName);
        new SubmitPeriodicScreenshotCommandValidator().TestValidate(new SubmitPeriodicScreenshotCommand("s.jpg", S(151), EmptyStream(), DateTimeOffset.UtcNow))
            .ShouldHaveValidationErrorFor(x => x.ContentType);
        new SetGlobalApplicationLogoCommandValidator().TestValidate(new SetGlobalApplicationLogoCommand(Guid.NewGuid(), [], S(101), Guid.NewGuid()))
            .ShouldHaveValidationErrorFor(x => x.ContentType);
        var doc = new AddMyDocumentCommandValidator().TestValidate(new AddMyDocumentCommand(Guid.NewGuid(), S(101), S(151)));
        doc.ShouldHaveValidationErrorFor(x => x.DocumentType);
        doc.ShouldHaveValidationErrorFor(x => x.Name);
    }
}
