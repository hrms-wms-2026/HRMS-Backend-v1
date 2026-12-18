using MediatR;
using ONEVO.Application.Common.Models;

namespace ONEVO.Application.Features.InfrastructureModule.CountryDefaults.Queries.GetCountryDefaults;

public sealed class GetCountryDefaultsQueryHandler
    : IRequestHandler<GetCountryDefaultsQuery, Result<CountryDefaultsDto>>
{
    public Task<Result<CountryDefaultsDto>> Handle(
        GetCountryDefaultsQuery request, CancellationToken ct)
    {
        // The endpoint is alpha-2 only (the admin wizard converts before calling); alpha-3 lookups
        // are for the legal entity defaults seeder.
        var defaults = request.CountryCode.Trim().Length == 2
            ? CountryDefaultsCatalog.Find(request.CountryCode)
            : null;
        return defaults is not null
            ? Task.FromResult(Result<CountryDefaultsDto>.Success(defaults))
            : Task.FromResult(Result<CountryDefaultsDto>.NotFound(
                $"Country '{request.CountryCode}' is not in the supported country list."));
    }
}
