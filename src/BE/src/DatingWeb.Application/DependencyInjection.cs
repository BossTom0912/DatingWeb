using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using Microsoft.Extensions.DependencyInjection;

namespace DatingWeb.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton<PagingOptions>();
        services.AddSingleton<IDaysTogetherCalculator, DaysTogetherCalculator>();
        return services;
    }
}
