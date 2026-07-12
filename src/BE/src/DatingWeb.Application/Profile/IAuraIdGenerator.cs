namespace DatingWeb.Application.Profile;

public interface IAuraIdGenerator
{
    Task<string?> GenerateUniqueAuraIdAsync(CancellationToken cancellationToken);
}
