namespace DatingWeb.Application.Food;

public interface IFoodRouletteRandomizer
{
    int NextIndex(int candidateCount);
}
