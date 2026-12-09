using NexaApi.Admin.DTOs.Organizations;

namespace NexaApi.Admin.DTOs.Licenses;

public record ProductRefDto(string Key, string Name, string? Color, bool IsConfigured);

public record LicenseRowDto(
    Guid OrgId,
    string OrgName,
    string OrgStatus,
    List<ProductLicenseDto> Products);

public record LicenseMatrixDto(List<ProductRefDto> Products, List<LicenseRowDto> Rows);
