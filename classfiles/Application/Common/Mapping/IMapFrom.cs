namespace PropertyMaster.Application.Common.Mapping;

/// <summary>
/// For DTOs that are created from a domain entity: each one says how in its own FromEntity.
/// </summary>
/// <typeparam name="TEntity">Type of the domain entity this DTO maps from.</typeparam>
/// <typeparam name="TDto">The DTO itself.</typeparam>
public interface IMapFrom<TEntity, TDto> where TDto : IMapFrom<TEntity, TDto>
{
    static abstract TDto FromEntity(TEntity entity);
}
