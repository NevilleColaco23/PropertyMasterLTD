using PropertyMaster.Domain.Common;
using System.Linq.Expressions;
using static PropertyMaster.Application.Models.PagingMongoModel;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories.Common;

public interface IRepository<TEntity, in TId> where TEntity : IEntity<TId>
{
    /// <summary>
    /// Returns the entity corresponding to the given ID, or default if not found.
    /// </summary>
    Task<TEntity?> GetByIdAsync(TId id);

    Task<IEnumerable<TEntity>> GetFiltered(Expression<Func<TEntity, bool>> filter, bool readOnly = false);

    Task<TEntity> Add(TEntity entity, CancellationToken ct = default);

    Task<TEntity> Update(TEntity entity, CancellationToken ct = default);

    void Remove(TEntity entity);

    PagedResult<T> GetPagedListBy<T>(string tableName, INamedQuery filterQuery);

    #region  Get data by INamedQuery

    IList<T> GetListBy<T>(string tableName, INamedQuery filterQuery = null);

    #endregion
}
