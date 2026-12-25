using PropertyMaster.Domain.SystemSettings;

namespace PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories
{
    public interface IUserThemeRepository
    {
        /// <summary>The user's saved theme; null when they never chose one.</summary>
        Task<UserTheme?> GetAsync(int userId, CancellationToken cancellationToken);
        Task SaveAsync(UserTheme theme, CancellationToken cancellationToken);

        /// <summary>The id of the user's background photo, without loading the photo; null when there is none.</summary>
        Task<string?> GetPhotoIdAsync(int userId, CancellationToken cancellationToken);
        Task<UserBackgroundPhoto?> GetPhotoAsync(int userId, string photoId, CancellationToken cancellationToken);
        Task SavePhotoAsync(UserBackgroundPhoto photo, CancellationToken cancellationToken);
        Task DeletePhotoAsync(int userId, CancellationToken cancellationToken);
    }
}
