# Themes

Every user can choose how the app looks, on **My Profile** and on the **dashboard** (next to the quick actions):

| Choice | What it does |
|---|---|
| Standard | The normal look. |
| Transparent | A picture shows through the header, menus, pages and widgets. |
| Background (only with Transparent) | The picture: one of the app's own (Waves, Beach, Mountains, City at night, Forest) or the user's own photo. |
| Tiled dashboard (tick box, only with Transparent) | The dashboard widgets become flat Windows-style tiles on a dark wall. The picture shows only through the tiles, and the key numbers are solid colour tiles. The widgets and their places do not change. |

## Choosing a background

1. Choose **Transparent**, then press **Background**.
2. Pick one of the five pictures, or **Use my own photo** to upload a JPEG, PNG or WebP.
3. After an upload the menu also has **My photo**, **Use another photo** and **Remove my photo**. Removing the photo while it is on brings back Waves.

- The choice is saved to the user's account, so it is the same on every device.
- Only the user who uploaded a photo can see it. Each user has one photo; a new one replaces it.
- With the tiled dashboard on, the picture spreads across the tiles. The tiles are darker over a user's own photo, so the white text stays readable on a bright one.
- The demo guest can use the five pictures, but can't upload a photo.

## How it works

- `app/src/app/core/theme/theme.service.ts` holds the choice and puts the classes `theme-glass` and `dashboard-tiles` on `<html>`.
- `app/src/styles/glass-theme.css` is the whole look. Without `theme-glass` nothing in it applies.
- `app/src/styles/backgrounds/` holds the app's own pictures. Soft, mid-tone pictures keep the text readable. To add one: put the file there, add it to `glass-theme.css` (`[data-background='...']`), to `BACKGROUNDS` in the theme service and to `UserTheme.Backgrounds` in the API.
- `app/src/app/shared/theme-picker/` is the picker used in both places.
- Charts are drawn on a canvas that CSS can't reach, so `chart-widget` picks its own colours for the tiles.

## Where the choice is saved

`GET` / `PUT /api/v1/theme-settings` read and save it in the `UserThemes` collection (one document per user, `_id` = user id; created on the first save). The browser also remembers it per user (`theme_settings_<user id>` in local storage), so the look is there at once on the next visit.

A user's own photo is in the `UserBackgroundPhotos` collection, one per user: a new one replaces it. The browser shrinks it to at most 1920 pixels first; the API accepts JPEG, PNG and WebP up to 2 MB (decided from the bytes) and gives a photo only to the user who uploaded it (`POST`, `GET` and `DELETE /api/v1/theme-settings/photo`).

The demo guest is one shared account, so a guest's choice is kept in the browser only, and a guest can't upload a photo. The same goes for a sign-in without an account id.

## Adding a widget

On a tile all text turns white and backgrounds become see-through automatically. If the widget has a mark whose colour means something, add its class to the exceptions in `glass-theme.css`; if it has a small label or count that needs a background, add it to the "lighter patch" list. Check the widget with the tiles on.
