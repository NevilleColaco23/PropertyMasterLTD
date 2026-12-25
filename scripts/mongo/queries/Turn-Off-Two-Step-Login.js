// Turn-Off-Two-Step-Login.js
//
// Switches two-step login off for a user who lost their phone and their recovery codes. Use it only when no system
// admin can do it in the app (User Account Master, "Switch off two-step login"), for example when the only system admin
// is locked out. The app also signs the user out everywhere and logs who did it; this query does neither.
//
// First make sure that the user really asked for this: afterwards the password alone is enough to log in. If the phone
// was stolen, also set a new password (Set-User-Password.js): that ends the open sessions.
//
// How to use it, in the shell inside MongoDB Compass:
//   1. Paste this whole file and press Enter. That only defines the command; nothing changes yet.
//   2. Run:  turnOffTwoStepLogin("name@example.com")
//
// The user can switch it on again on their Profile page. Never save a real email in this file.
//
// The database is ListingDB, the app's default (AppSettings:MongoDbDatabaseName). Change it below if yours differs.

function turnOffTwoStepLogin(email) {
  if (!email) return "Nothing changed: type an email.";
  var data = db.getSiblingDB("ListingDB");
  var found = data.getCollection("Users").find({ Email: email }).collation({ locale: "en", strength: 2 }).toArray();
  if (found.length !== 1) return "Nothing changed: found " + found.length + " users with that email";

  var u = found[0];
  if (data.getCollection("TwoFactorLogins").deleteOne({ _id: u._id }).deletedCount !== 1)
    return "Nothing changed: " + u.UserName + " (id " + u._id + ") does not have two-step login on.";
  return "Two-step login is off for " + u.UserName + " (id " + u._id + ").";
}
