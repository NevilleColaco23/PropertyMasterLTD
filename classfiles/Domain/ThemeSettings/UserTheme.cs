using MongoDB.Bson.Serialization.Attributes;

namespace PropertyMaster.Domain.SystemSettings;

/// <summary>How the app looks for one user. One document per user: the id is the user id.</summary>
public class UserTheme
{
    public const string Light = "light";
    public const string Glass = "glass";

    // The app's own pictures are in app/src/styles/backgrounds
    public const string Waves = "waves";
    public const string Photo = "photo";
    public const string Backgrounds = "waves|beach|mountains|city|forest";

    [BsonId]
    public int UserId { get; set; }

    /// <summary><see cref="Light"/> (the standard look) or <see cref="Glass"/> (transparent).</summary>
    public string Theme { get; set; } = Light;

    /// <summary>Show the dashboard widgets as Windows-style tiles. Only used with <see cref="Glass"/>.</summary>
    public bool DashboardTiles { get; set; }

    /// <summary>The picture behind the pages: one of the app's own (<see cref="Backgrounds"/>) or the user's <see cref="Photo"/>.</summary>
    public string Background { get; set; } = Waves;

    public DateTime UpdatedAt { get; set; }
}

/// <summary>The one photo a user has uploaded as background. The id is the user id; a new photo replaces the old one.</summary>
public class UserBackgroundPhoto
{
    [BsonId]
    public int UserId { get; set; }

    /// <summary>New for every upload, so a browser can keep a photo it has and still notices a new one.</summary>
    public string PhotoId { get; set; } = null!;

    public string ContentType { get; set; } = null!;
    public byte[] Data { get; set; } = null!;
    public DateTime UploadedAt { get; set; }
}
