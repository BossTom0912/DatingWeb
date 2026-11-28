using System.Security.Cryptography;
using DatingWeb.Application.Food;

namespace DatingWeb.Infrastructure.Food;

public sealed class CryptoFoodRouletteRandomizer : IFoodRouletteRandomizer
{
    public int NextIndex(int candidateCount)
    {
        if (candidateCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(candidateCount), "Candidate count must be greater than zero.");
        }

        return RandomNumberGenerator.GetInt32(candidateCount);
    }
}
