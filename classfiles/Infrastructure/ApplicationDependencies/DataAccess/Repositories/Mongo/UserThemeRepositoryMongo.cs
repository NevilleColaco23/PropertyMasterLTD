using MongoDB.Driver;
using PropertyMaster.Application;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Domain.SystemSettings;

namespace PropertyMaster.Infrastructure.ApplicationDependencies.DataAccess.Repositories.Mongo;

public class UserThemeRepositoryMongo : IUserThemeRepository
{
    private readonly IMongoCollection<UserTheme> _themes;
    private readonly IMongoCollection<UserBackgroundPhoto> _photos;

    public UserThemeRepositoryMongo(IMongoDatabase database)
    {
        _themes = database.GetCollection<UserTheme>(MongoCollections.UserThemesCollection);
        _photos = database.GetCollection<UserBackgroundPhoto>(MongoCollections.UserBackgroundPhotosCollection);
    }

    public async Task<UserTheme?> GetAsync(int userId, CancellationToken cancellationToken)
        => await _themes.Find(x => x.UserId == userId).FirstOrDefaultAsync(cancellationToken);

    public Task SaveAsync(UserTheme theme, CancellationToken cancellationToken)
        => _themes.ReplaceOneAsync(x => x.UserId == theme.UserId, theme, new ReplaceOptions { IsUpsert = true }, cancellationToken);

    public async Task<string?> GetPhotoIdAsync(int userId, CancellationToken cancellationToken)
        => await _photos.Find(x => x.UserId == userId).Project(x => x.PhotoId).FirstOrDefaultAsync(cancellationToken);

    public async Task<UserBackgroundPhoto?> GetPhotoAsync(int userId, string photoId, CancellationToken cancellationToken)
        => await _photos.Find(x => x.UserId == userId && x.PhotoId == photoId).FirstOrDefaultAsync(cancellationToken);

    public Task SavePhotoAsync(UserBackgroundPhoto photo, CancellationToken cancellationToken)
        => _photos.ReplaceOneAsync(x => x.UserId == photo.UserId, photo, new ReplaceOptions { IsUpsert = true }, cancellationToken);

    public Task DeletePhotoAsync(int userId, CancellationToken cancellationToken)
        => _photos.DeleteOneAsync(x => x.UserId == userId, cancellationToken);
}
