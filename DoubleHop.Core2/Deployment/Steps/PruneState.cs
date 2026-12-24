namespace DoubleHop.Core2.Deployment.Steps;

/// <summary>Сколько мусора накопилось в docker на узле.</summary>
/// <param name="Images">Сколько всего образов.</param>
/// <param name="Dangling">Сколько «висячих» образов (без тега: остатки пересборок).</param>
internal sealed record PruneState(int Images, int Dangling)
{
    /// <summary>Чистить нечего: висячих образов нет и кэш трогать не нужно.</summary>
    public bool IsClean(bool pruneBuildCache) => Dangling == 0 && !pruneBuildCache;
}
