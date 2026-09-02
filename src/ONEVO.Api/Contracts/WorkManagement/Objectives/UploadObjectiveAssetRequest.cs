using Microsoft.AspNetCore.Http;

namespace ONEVO.Api.Contracts.WorkManagement.Objectives;

public class UploadObjectiveAssetRequest
{
    public IFormFile File { get; set; } = null!;
}
