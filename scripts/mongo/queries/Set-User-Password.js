// Set-User-Password.js
//
// Sets a new password for a login, for example when its email address can't receive the "Forgot password?" email.
// It also clears a lock after wrong passwords, ends the user's sessions and revokes their API tokens, like a reset in
// the app. A login that an admin deactivated stays deactivated (see Unlock-User.js).
//
// How to use it, in the shell inside MongoDB Compass:
//   1. Paste this whole file and press Enter. That only defines the command; nothing changes yet.
//   2. Run:  setPassword("name@example.com", "the new password")
//
// It accepts ANY password, also ones the app would refuse (the app asks for 8 characters with a number), so choose a
// strong one. The password can stay in the shell's history. Never save a real email or password in this file.
//
// The database is ListingDB, the app's default (AppSettings:MongoDbDatabaseName). Change it below if yours differs.

function setPassword(email, password) {
  if (!password) return "Nothing changed: type a password.";
  var data = db.getSiblingDB("ListingDB"), users = data.getCollection("Users");
  var found = users.find({ Email: email }).collation({ locale: "en", strength: 2 }).toArray();
  if (found.length !== 1) return "Nothing changed: found " + found.length + " users with that email";

  var crypto = require("crypto");
  var hex = function (b) { return Array.from(b).map(function (x) { return (x < 16 ? "0" : "") + x.toString(16); }).join(""); };
  var stamp = function () { return hex(crypto.randomBytes(16)); };
  var salt = crypto.randomBytes(16);
  // ASP.NET Identity password hash, version 3: HMAC-SHA512, 100000 rounds, 16-byte salt; then written as base64,
  // because the Compass shell has no Buffer
  var bytes = [1, 0, 0, 0, 2, 0, 1, 134, 160, 0, 0, 0, 16]
    .concat(Array.from(salt), Array.from(crypto.pbkdf2Sync(password, salt, 100000, 32, "sha512")));
  var abc = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/", hash = "";
  for (var i = 0; i < bytes.length; i += 3) {
    var n = bytes[i] * 65536 + (bytes[i + 1] || 0) * 256 + (bytes[i + 2] || 0);
    hash += abc[n >> 18] + abc[(n >> 12) & 63] + (i + 1 < bytes.length ? abc[(n >> 6) & 63] : "=") + (i + 2 < bytes.length ? abc[n & 63] : "=");
  }

  var u = found[0], end = u.LockoutEnd;
  // The app stores the end of the lock as [.NET ticks, offset]
  if (Array.isArray(end)) end = new Date((Number(end[0]) - 621355968000000000) / 10000);
  var deactivated = !!end && end.getFullYear() > 2070;
  var set = { PasswordHash: hash, SecurityStamp: stamp(), ConcurrencyStamp: stamp(), AccessFailedCount: 0 };
  if (!deactivated) set.LockoutEnd = null;

  if (users.updateOne({ _id: u._id }, { $set: set }).matchedCount !== 1) return "Nothing changed.";
  data.getCollection("ApiTokens").updateMany({ userId: String(u._id), revokedAt: null }, { $set: { revokedAt: new Date() } });
  return "Password changed for " + u.UserName + " (id " + u._id + ")." + (deactivated ? " The login is still deactivated." : "")
    + (u.EmailConfirmed ? "" : " The email is not confirmed yet, so they can't log in.");
}
