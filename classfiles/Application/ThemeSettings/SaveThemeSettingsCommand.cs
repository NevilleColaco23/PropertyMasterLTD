using System.ComponentModel.DataAnnotations;
using PropertyMaster.Application.Common.Dependencies.DataAccess.Repositories;
using PropertyMaster.Domain.SystemSettings;

namespace PropertyMaster.Application.ThemeSettings;

public class SaveThemeSettingsRequest
{
    [Required, RegularExpression($"{UserTheme.Light}|{UserTheme.Glass}", ErrorMessage = "Unknown theme.")]
    public string Theme { get; init; } = null!;

    public bool DashboardTiles { get; init; }

    [Required, RegularExpression($"{UserTheme.Backgrounds}|{UserTheme.Photo}", ErrorMessage = "Unknown background.")]
    public string Background { get; init; } = UserTheme.Waves;
}

public record SaveThemeSettingsCommand(int UserId, string Theme, bool DashboardTiles, string Background) : IRequest<Unit>;

public class SaveThemeSettingsCommandHandler : IRequestHandler<SaveThemeSettingsCommand, Unit>
{
    private readonly IUserThemeRepository _themes;

    public SaveThemeSettingsCommandHandler(IUserThemeRepository themes) => _themes = themes;

    public async Task<Unit> Handle(SaveThemeSettingsCommand request, CancellationToken cancellationToken)
    {
        await _themes.SaveAsync(new UserTheme
        {
            UserId = request.UserId,
            Theme = request.Theme,
            DashboardTiles = request.DashboardTiles,
            Background = request.Background,
            UpdatedAt = DateTime.UtcNow
        }, cancellationToken);

        return Unit.Value;
    }
}
