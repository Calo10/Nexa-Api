using NexaApi.Admin.DTOs.Licenses;

namespace NexaApi.Admin.Services;

public interface ILicensesService
{
    Task<LicenseMatrixDto> GetMatrixAsync(CancellationToken cancellationToken = default);
}
