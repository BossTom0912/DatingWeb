using Microsoft.Extensions.DependencyInjection;

namespace DatingWeb.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        return services;
    }
}
